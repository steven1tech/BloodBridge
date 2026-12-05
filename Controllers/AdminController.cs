using BloodBridge.Data;
using BloodBridge.Infrastructure;
using BloodBridge.Models;
using BloodBridge.Services;
using BloodBridge.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

[Authorize(Roles = Roles.Admin)]
public class AdminController : Controller
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ActivityLogger _log;
    private readonly NotificationService _notify;
    private readonly UnitService _units;
    private readonly ReportService _reports;

    public AdminController(AppDbContext db, UserManager<ApplicationUser> users, ActivityLogger log,
        NotificationService notify, UnitService units, ReportService reports)
    {
        _db = db; _users = users; _log = log; _notify = notify; _units = units; _reports = reports;
    }

    // مفاتيح التصنيف في صفحة المستخدمين
    private static readonly string[] FilterKeys = { "all", "admin", "hospitaladmin", "manager", "staff", "donor", "disabled" };

    // خريطة: كل مستخدم وأدواره (استعلام واحد بدل استعلام لكل مستخدم)
    private async Task<Dictionary<string, List<string>>> RoleMapAsync()
    {
        var rows = await (from ur in _db.UserRoles
                          join r in _db.Roles on ur.RoleId equals r.Id
                          select new { ur.UserId, Role = r.Name }).ToListAsync();
        return rows.GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Role!).ToList());
    }

    // ---------- المستخدمين (مصنّفين) ----------
    public async Task<IActionResult> Users(string filter = "all")
    {
        if (!FilterKeys.Contains(filter)) filter = "all";

        var all = await _db.Users.Include(u => u.Hospital).OrderBy(u => u.FullName).ToListAsync();
        var map = await RoleMapAsync();
        List<string> RolesOf(ApplicationUser u) => map.TryGetValue(u.Id, out var l) ? l : new List<string>();

        bool Match(ApplicationUser u, string key) => key switch
        {
            "admin" => RolesOf(u).Contains(Roles.Admin),
            "hospitaladmin" => RolesOf(u).Contains(Roles.HospitalAdmin),
            "manager" => RolesOf(u).Contains(Roles.Manager),
            "staff" => RolesOf(u).Contains(Roles.Staff),
            "donor" => RolesOf(u).Contains(Roles.Donor),
            "disabled" => !u.IsActive,
            _ => true
        };

        var vm = new UsersVM { Filter = filter };
        foreach (var key in FilterKeys) vm.Counts[key] = all.Count(u => Match(u, key));
        vm.Users = all.Where(u => Match(u, filter))
            .Select(u => new UserRow(u, string.Join(", ", RolesOf(u).Select(r => Translator.T(Roles.Label(r)))))).ToList();
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> ToggleUser(string id, string? filter)
    {
        var user = await _users.FindByIdAsync(id);
        if (user == null) return NotFound();
        if (user.Id == User.GetUserId())
        {
            TempData["Error"] = "You cannot disable your own account.";
            return RedirectToAction(nameof(Users), new { filter });
        }
        user.IsActive = !user.IsActive;
        await _users.UpdateAsync(user);
        await _log.LogAsync(User, user.IsActive ? "Activated user" : "Deactivated user", user.Email);
        TempData["Success"] = user.IsActive ? $"{user.FullName} was enabled." : $"{user.FullName} was disabled.";
        return RedirectToAction(nameof(Users), new { filter });
    }

    // ---------- المستشفيات ----------
    public async Task<IActionResult> Hospitals()
    {
        var list = await _db.Hospitals.OrderBy(h => h.IsVerified).ThenBy(h => h.Name).ToListAsync();

        // أرقام سريعة لكل مستشفى
        var today = DateTime.Today;
        ViewBag.UnitCounts = await _db.BloodUnits
            .Where(u => u.Status == UnitStatus.Available && u.ExpiryDate >= today)
            .GroupBy(u => u.HospitalId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        ViewBag.StaffCounts = await _db.Users.Where(u => u.HospitalId != null)
            .GroupBy(u => u.HospitalId!.Value).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        return View(list);
    }

    // صفحة مستقلة لكل مستشفى بكل تفاصيلها
    public async Task<IActionResult> HospitalDetails(int id)
    {
        var h = await _db.Hospitals.FirstOrDefaultAsync(x => x.Id == id);
        if (h == null) return NotFound();

        var map = await RoleMapAsync();
        var staff = await _db.Users.Where(u => u.HospitalId == id).OrderBy(u => u.FullName).ToListAsync();

        var vm = new AdminHospitalVM
        {
            Hospital = h,
            Staff = staff.Select(u => new UserRow(u,
                string.Join(", ", (map.TryGetValue(u.Id, out var l) ? l : new List<string>()).Select(r => Translator.T(Roles.Label(r)))))).ToList(),
            Stock = await _units.GetStockAsync(id)
        };
        vm.TotalUnits = vm.Stock.Sum(c => c.Quantity);
        vm.ExpiringSoon = vm.Stock.Sum(c => c.ExpiringSoon);

        vm.CompletedDonations = await _db.DonationRequests.CountAsync(d => d.BloodRequest!.HospitalId == id && d.Status == DonationStatus.Completed);
        vm.Caravans = await _db.Campaigns.CountAsync(c => c.HospitalId == id);

        // عدد المتبرعين في دايرة 50 كم
        var donorPoints = await _db.Donors.Where(d => d.Latitude != null && d.Longitude != null)
            .Select(d => new { d.Latitude, d.Longitude }).ToListAsync();
        vm.DonorsNearby = donorPoints.Count(d => GeoHelper.DistanceKm(h.Latitude, h.Longitude, d.Latitude!.Value, d.Longitude!.Value) <= 50);

        vm.Requests = await _db.BloodRequests.Where(r => r.HospitalId == id).OrderByDescending(r => r.CreatedAt).Take(8).ToListAsync();
        vm.Transfers = await _db.TransferRequests
            .Include(t => t.BloodRequest).ThenInclude(r => r!.Hospital).Include(t => t.SupplyingHospital)
            .Where(t => t.SupplyingHospitalId == id || t.BloodRequest!.HospitalId == id)
            .OrderByDescending(t => t.CreatedAt).Take(8).ToListAsync();
        vm.Activity = await _db.ActivityLogs.Where(a => a.HospitalId == id).OrderByDescending(a => a.CreatedAt).Take(8).ToListAsync();
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> SetVerified(int id, bool verified, string? returnTo)
    {
        var h = await _db.Hospitals.FindAsync(id);
        if (h == null) return NotFound();
        h.IsVerified = verified;
        await _db.SaveChangesAsync();
        await _log.LogAsync(User, verified ? "Approved hospital" : "Suspended hospital", h.Name);
        if (verified)
            await _notify.ToHospitalAsync(h.Id, "Your hospital has been approved. Welcome to Blood Bridge!", null, includeAdmins: true);
        TempData["Success"] = verified ? $"{h.Name} was approved." : $"{h.Name} was suspended.";
        return returnTo == "details" ? RedirectToAction(nameof(HospitalDetails), new { id }) : RedirectToAction(nameof(Hospitals));
    }

    // ---------- طلبات تغيير بيانات المتبرعين (للمتابعة: القرار لمدير المستشفى المختارة) ----------
    public async Task<IActionResult> DonorRequests()
    {
        var list = await _db.DonorChangeRequests
            .Include(r => r.Donor).ThenInclude(d => d!.User).Include(r => r.Hospital)
            .OrderBy(r => r.Status == ChangeStatus.Pending ? 0 : 1).ThenByDescending(r => r.CreatedAt)
            .Take(300).ToListAsync();
        return View(list);
    }

    // ---------- رسايل Contact us ----------
    public async Task<IActionResult> Messages(string? filter)
    {
        filter = (filter ?? "all").ToLowerInvariant();
        var all = _db.ContactMessages.AsQueryable();
        var vm = new MessagesVM
        {
            Filter = filter,
            Counts = new Dictionary<string, int>
            {
                ["all"] = await all.CountAsync(),
                ["new"] = await all.CountAsync(m => m.Status == ContactStatus.New),
                ["read"] = await all.CountAsync(m => m.Status == ContactStatus.Read),
                ["resolved"] = await all.CountAsync(m => m.Status == ContactStatus.Resolved)
            }
        };
        if (filter == "new") all = all.Where(m => m.Status == ContactStatus.New);
        else if (filter == "read") all = all.Where(m => m.Status == ContactStatus.Read);
        else if (filter == "resolved") all = all.Where(m => m.Status == ContactStatus.Resolved);
        else vm.Filter = "all";

        vm.Items = await all.OrderBy(m => m.Status == ContactStatus.Resolved ? 1 : 0).ThenByDescending(m => m.CreatedAt).Take(200).ToListAsync();
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> SetMessageStatus(int id, ContactStatus status, string? filter)
    {
        var m = await _db.ContactMessages.FindAsync(id);
        if (m == null) return NotFound();
        m.Status = status;
        m.HandledBy = status == ContactStatus.New ? null : User.GetFullName();
        m.HandledAt = status == ContactStatus.New ? null : DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Messages), new { filter });
    }

    [HttpPost]
    public async Task<IActionResult> DeleteMessage(int id, string? filter)
    {
        var m = await _db.ContactMessages.FindAsync(id);
        if (m != null) { _db.ContactMessages.Remove(m); await _db.SaveChangesAsync(); }
        TempData["Success"] = "Message deleted.";
        return RedirectToAction(nameof(Messages), new { filter });
    }

    // ---------- إنشاء مستشفى + حساب Hospital Admin (الـ System Admin بس) ----------
    [HttpGet]
    public IActionResult CreateHospital() => View(new CreateHospitalVM());

    [HttpPost]
    public async Task<IActionResult> CreateHospital(CreateHospitalVM vm)
    {
        if (!ModelState.IsValid) return View(vm);

        if (await _db.Hospitals.AnyAsync(h => h.LicenseNumber == vm.LicenseNumber))
        {
            ModelState.AddModelError(nameof(vm.LicenseNumber), "This license number is already registered.");
            return View(vm);
        }
        if (await _users.FindByEmailAsync(vm.Email) != null)
        {
            ModelState.AddModelError(nameof(vm.Email), "This email is already registered.");
            return View(vm);
        }

        // المستشفى اللي بيعملها الأدمن بتتفعّل على طول (مفيش مراجعة)
        var hospital = new Hospital
        {
            Name = vm.HospitalName.Trim(), LicenseNumber = vm.LicenseNumber.Trim(), Address = vm.Address,
            Phone = vm.Phone, Latitude = vm.Latitude!.Value, Longitude = vm.Longitude!.Value, IsVerified = true
        };
        _db.Hospitals.Add(hospital);
        await _db.SaveChangesAsync();

        var user = new ApplicationUser
        {
            UserName = vm.Email, Email = vm.Email, FullName = vm.FullName,
            PhoneNumber = vm.Phone, EmailConfirmed = true, HospitalId = hospital.Id, Gender = vm.Gender!.Value
        };
        var result = await _users.CreateAsync(user, vm.Password);
        if (!result.Succeeded)
        {
            _db.Hospitals.Remove(hospital);       // نلغي المستشفى لو إنشاء الحساب فشل
            await _db.SaveChangesAsync();
            foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
            return View(vm);
        }
        await _users.AddToRoleAsync(user, Roles.HospitalAdmin);

        await _log.LogAsync(User, "Created hospital", $"{hospital.Name} (admin: {vm.Email})");
        TempData["Success"] = $"{hospital.Name} was created together with its hospital admin account.";
        return RedirectToAction(nameof(HospitalDetails), new { id = hospital.Id });
    }

    // Hospital Admin إضافي لمستشفى موجودة
    [HttpGet]
    public async Task<IActionResult> AddHospitalAdmin(int id)
    {
        var h = await _db.Hospitals.FindAsync(id);
        if (h == null) return NotFound();
        ViewBag.HospitalName = h.Name;
        return View(new AddHospitalAdminVM { HospitalId = id });
    }

    [HttpPost]
    public async Task<IActionResult> AddHospitalAdmin(AddHospitalAdminVM vm)
    {
        var h = await _db.Hospitals.FindAsync(vm.HospitalId);
        if (h == null) return NotFound();
        ViewBag.HospitalName = h.Name;
        if (!ModelState.IsValid) return View(vm);

        var user = new ApplicationUser
        {
            UserName = vm.Email, Email = vm.Email, FullName = vm.FullName,
            PhoneNumber = vm.Phone, EmailConfirmed = true, HospitalId = h.Id, Gender = vm.Gender!.Value
        };
        var result = await _users.CreateAsync(user, vm.Password);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
            return View(vm);
        }
        await _users.AddToRoleAsync(user, Roles.HospitalAdmin);
        await _log.LogAsync(User, "Added hospital admin", $"{vm.Email} → {h.Name}");
        TempData["Success"] = "Hospital admin account created.";
        return RedirectToAction(nameof(HospitalDetails), new { id = h.Id });
    }

    // تحميل تقرير Excel كامل للمستشفى
    public async Task<IActionResult> DownloadReport(int id)
    {
        if (!await _db.Hospitals.AnyAsync(h => h.Id == id)) return NotFound();
        var (bytes, fileName) = await _reports.HospitalReportAsync(id);
        await _log.LogAsync(User, "Downloaded hospital report", fileName);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    // ---------- Activity log ----------
    public async Task<IActionResult> ActivityLog()
    {
        var logs = await _db.ActivityLogs.OrderByDescending(a => a.CreatedAt).Take(200).ToListAsync();
        return View(logs);
    }
}
