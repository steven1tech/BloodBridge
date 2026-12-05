using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using BloodBridge.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

[Authorize]
public class HomeController : Controller
{
    private readonly AppDbContext _db;
    private readonly UnitService _units;

    public HomeController(AppDbContext db, UnitService units) { _db = db; _units = units; }

    // "/" بيفتح اللاند بيدج لأي زائر. لو مسجل دخول بيفتح الداشبورد حسب دوره.
    [AllowAnonymous]
    public async Task<IActionResult> Index()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return View("Landing", new LandingVM
            {
                Donors = await _db.Donors.CountAsync(),
                Hospitals = await _db.Hospitals.CountAsync(h => h.IsVerified),
                Units = await _units.InStock().CountAsync(),
                Donations = await _db.DonationRequests.CountAsync(d => d.Status == DonationStatus.Completed)
                          + await _db.CampaignParticipations.CountAsync(p => p.Response == CampaignResponse.Attended)
            });
        }

        if (User.IsInRole(Roles.Donor)) return RedirectToAction("Index", "Donor");

        if (User.IsInRole(Roles.Admin)) return View("AdminDashboard", await BuildAdminDashboardAsync());

        var hid = User.GetHospitalId()!.Value;

        // مدير المستشفى: موظفين وملف المستشفى بس، مفيش أي بيانات دم
        if (User.IsInRole(Roles.HospitalAdmin)) return View("HospitalAdminDashboard", await BuildHospitalAdminDashboardAsync(hid));

        var vm = new DashboardVM();

        // مستخدمي بنك الدم (Manager / Staff)
        var hospital = await _db.Hospitals.FindAsync(hid);
        vm.Title = hospital!.Name;

        vm.Stock = await _units.GetStockAsync(hid);
        var totalUnits = vm.Stock.Sum(c => c.Quantity);
        var expiring = vm.Stock.Sum(c => c.ExpiringSoon);
        var lowItems = vm.Stock.Count(c => c.Quantity < 5);
        var openRequests = await _db.BloodRequests.CountAsync(r => r.HospitalId == hid &&
            (r.Status == RequestStatus.Pending || r.Status == RequestStatus.PartiallyFulfilled));
        var incoming = await _db.TransferRequests.CountAsync(t => t.SupplyingHospitalId == hid &&
            (t.Status == TransferStatus.Pending || t.Status == TransferStatus.Accepted));

        vm.Cards.Add(new("Units in stock", totalUnits.ToString(), "danger"));
        vm.Cards.Add(new("Expiring soon", expiring.ToString(), expiring > 0 ? "warning" : "success"));
        vm.Cards.Add(new("Low stock items (<5)", lowItems.ToString(), "info"));
        vm.Cards.Add(new("Open blood requests", openRequests.ToString(), "primary"));
        vm.Cards.Add(new("Incoming transfers", incoming.ToString(), "success"));

        if (User.IsInRole(Roles.Manager))
        {
            var pendingRequests = await _db.BloodRequests.CountAsync(r => r.HospitalId == hid && r.Status == RequestStatus.PendingApproval);
            var pendingBatches = await _db.InventoryUpdates.CountAsync(u => u.HospitalId == hid && u.Status == UpdateStatus.Pending);
            vm.Cards.Add(new("Waiting for your approval", (pendingRequests + pendingBatches).ToString(), "warning"));
        }

        // الوحدات اللي قربت تخلص (الأقرب انتهاءً الأول)
        var today = DateTime.Today;
        var candidates = await _units.InStock()
            .Where(u => u.HospitalId == hid && u.ExpiryDate <= today.AddDays(30))
            .OrderBy(u => u.ExpiryDate).Take(80).ToListAsync();
        vm.ExpiringUnits = candidates.Where(u => u.IsExpiringSoon).Take(6).ToList();

        vm.Requests = await _db.BloodRequests.Where(r => r.HospitalId == hid)
            .OrderByDescending(r => r.CreatedAt).Take(5).ToListAsync();
        return View(vm);
    }

    // ---------- داشبورد الـ System Admin ----------
    private async Task<AdminDashboardVM> BuildAdminDashboardAsync()
    {
        var today = DateTime.Today;
        var vm = new AdminDashboardVM
        {
            NewMessages = await _db.ContactMessages.CountAsync(m => m.Status == ContactStatus.New),
            TotalUsers = await _db.Users.CountAsync(),
            ActiveUsers = await _db.Users.CountAsync(u => u.IsActive),
            Donors = await _db.Donors.CountAsync(),
            CompletedDonations = await _db.DonationRequests.CountAsync(d => d.Status == DonationStatus.Completed),
            TransfersInFlight = await _db.TransferRequests.CountAsync(t =>
                t.Status == TransferStatus.Pending || t.Status == TransferStatus.Accepted || t.Status == TransferStatus.Dispatched)
        };

        var hospitals = await _db.Hospitals.OrderBy(h => h.IsVerified).ThenBy(h => h.Name).ToListAsync();
        vm.ActiveHospitals = hospitals.Count(h => h.IsVerified);

        // كل الوحدات المتاحة في النظام (استعلام واحد) ونحسب منها كل الأرقام
        var units = await _units.InStock()
            .Select(u => new { u.HospitalId, u.BloodGroup, u.Component, u.ExpiryDate }).ToListAsync();
        bool Soon(BloodComponent c, DateTime exp) => exp.Date <= today.AddDays(c.WarnDays());
        vm.UnitsInStock = units.Count;
        vm.ExpiringSoon = units.Count(u => Soon(u.Component, u.ExpiryDate));
        foreach (var g in Enum.GetValues<BloodGroup>()) vm.StockByGroup[g] = units.Count(u => u.BloodGroup == g);
        foreach (var c in Enum.GetValues<BloodComponent>()) vm.StockByComponent[c] = units.Count(u => u.Component == c);

        var open = await _db.BloodRequests
            .Where(r => r.Status == RequestStatus.Pending || r.Status == RequestStatus.PartiallyFulfilled)
            .Select(r => new { r.HospitalId, r.Urgency }).ToListAsync();
        vm.OpenRequests = open.Count;
        vm.EmergencyRequests = open.Count(r => r.Urgency == Urgency.Emergency);
        vm.UrgentRequests = open.Count(r => r.Urgency == Urgency.Urgent);

        var camps = await _db.Campaigns.Where(c => c.Status == CampaignStatus.Scheduled).ToListAsync();
        vm.UpcomingCaravans = camps.Count(c => c.IsUpcoming);

        var staff = await _db.Users.Where(u => u.HospitalId != null)
            .GroupBy(u => u.HospitalId!.Value).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C);
        vm.Hospitals = hospitals.Select(h => new AdminHospitalRow(h,
            units.Count(u => u.HospitalId == h.Id),
            units.Count(u => u.HospitalId == h.Id && Soon(u.Component, u.ExpiryDate)),
            open.Count(r => r.HospitalId == h.Id),
            staff.TryGetValue(h.Id, out var sc) ? sc : 0)).ToList();

        // المستخدمين حسب الدور
        var roleCounts = await (from ur in _db.UserRoles join r in _db.Roles on ur.RoleId equals r.Id
                                group r by r.Name into g select new { Name = g.Key!, C = g.Count() })
                         .ToDictionaryAsync(x => x.Name, x => x.C);
        int Rc(string role) => roleCounts.TryGetValue(role, out var c) ? c : 0;
        vm.Roles = new List<RoleCount>
        {
            new("admin", "System admins", "bi-shield-lock", Rc(Roles.Admin)),
            new("hospitaladmin", "Hospital admins", "bi-building", Rc(Roles.HospitalAdmin)),
            new("manager", "Blood bank managers", "bi-person-check", Rc(Roles.Manager)),
            new("staff", "Blood bank staff", "bi-person-badge", Rc(Roles.Staff)),
            new("donor", "Donors", "bi-heart-pulse", Rc(Roles.Donor)),
        };

        vm.Activity = await _db.ActivityLogs.OrderByDescending(a => a.CreatedAt).Take(8).ToListAsync();
        return vm;
    }

    // ---------- داشبورد الـ Hospital Admin ----------
    private async Task<HospitalAdminDashboardVM> BuildHospitalAdminDashboardAsync(int hid)
    {
        var users = await _db.Users.Where(u => u.HospitalId == hid).OrderByDescending(u => u.CreatedAt).ToListAsync();
        var roleRows = await (from ur in _db.UserRoles join r in _db.Roles on ur.RoleId equals r.Id
                              where _db.Users.Any(u => u.Id == ur.UserId && u.HospitalId == hid)
                              select new { ur.UserId, Role = r.Name }).ToListAsync();
        var roleOf = roleRows.GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Role!).ToList());

        return new HospitalAdminDashboardVM
        {
            Hospital = (await _db.Hospitals.FindAsync(hid))!,
            PendingDonorRequests = await _db.DonorChangeRequests.CountAsync(r => r.HospitalId == hid && r.Status == ChangeStatus.Pending),
            StaffTotal = users.Count,
            ActiveStaff = users.Count(u => u.IsActive),
            DisabledStaff = users.Count(u => !u.IsActive),
            Managers = roleRows.Count(r => r.Role == Roles.Manager),
            StaffMembers = roleRows.Count(r => r.Role == Roles.Staff),
            LatestStaff = users.Take(6).Select(u => new UserRow(u,
                string.Join(", ", (roleOf.TryGetValue(u.Id, out var l) ? l : new List<string>())
                    .Select(r => BloodBridge.Infrastructure.Translator.T(Roles.Label(r)))))).ToList(),
            Activity = await _db.ActivityLogs
                .Where(a => a.HospitalId == hid && HospitalController.AdminActions.Contains(a.Action))
                .OrderByDescending(a => a.CreatedAt).Take(8).ToListAsync()
        };
    }

    public IActionResult Help() => View();

    [AllowAnonymous]
    public IActionResult Error() => View();

    // صفحات 404 / 403 ...
    [AllowAnonymous]
    public IActionResult Status(int code)
    {
        ViewBag.Code = code;
        return View();
    }
}
