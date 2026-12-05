using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using BloodBridge.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

// كل دور بيشوف تقارير مناسبة له بس:
//   Admin         → تقرير النظام + تقرير لكل مستشفى
//   HospitalAdmin → تقرير مستخدمين مستشفاه والتغييرات فيهم (مفيش دم)
//   Manager       → تقرير المستشفى الكامل + تقرير المخزون
//   Staff         → تقرير المخزون (كل الدم اللي عند المستشفى)
[Authorize(Roles = Roles.Admin + "," + Roles.HospitalAdmin + "," + Roles.Manager + "," + Roles.Staff)]
public class ReportsController : Controller
{
    private readonly AppDbContext _db;
    private readonly UnitService _units;
    private readonly ReportService _reports;
    private readonly ActivityLogger _log;

    public ReportsController(AppDbContext db, UnitService units, ReportService reports, ActivityLogger log)
    {
        _db = db; _units = units; _reports = reports; _log = log;
    }

    public async Task<IActionResult> Index()
    {
        var isAdmin = User.IsInRole(Roles.Admin);
        var isHospAdmin = User.IsInRole(Roles.HospitalAdmin);
        var isManager = User.IsInRole(Roles.Manager);
        int? hid = isAdmin ? null : User.GetHospitalId();

        var vm = new ReportVM
        {
            Mode = isAdmin ? "system" : isHospAdmin ? "users" : isManager ? "hospital" : "inventory",
            Scope = hid == null ? "Whole system" : (await _db.Hospitals.FindAsync(hid))!.Name,
            HospitalId = hid,
            ShowRequestStats = isAdmin || isManager,
            ShowStockStats = !isHospAdmin
        };

        // ---- إحصائيات المخزون (الأدمن والمدير والموظف، مش مدير المستشفى) ----
        if (vm.ShowStockStats)
        {
            var stock = _units.InStock().Where(u => hid == null || u.HospitalId == hid);
            foreach (var g in await stock.GroupBy(u => u.Component).Select(g => new { g.Key, Count = g.Count() }).ToListAsync())
                vm.StockByComponent[g.Key.Label()] = g.Count;
            foreach (var g in await stock.GroupBy(u => u.BloodGroup).Select(g => new { g.Key, Count = g.Count() }).ToListAsync())
                vm.StockByGroup[g.Key.Label()] = g.Count;
        }

        // ---- طلبات ونقل وتبرعات وقوافل (الأدمن والمدير) ----
        if (vm.ShowRequestStats)
        {
            var requests = _db.BloodRequests.Where(r => hid == null || r.HospitalId == hid);
            var transfers = _db.TransferRequests.Where(t => hid == null
                || t.SupplyingHospitalId == hid || t.BloodRequest!.HospitalId == hid);
            var donations = _db.DonationRequests.Where(d => d.Status == DonationStatus.Completed
                && (hid == null || d.BloodRequest!.HospitalId == hid));

            vm.CompletedDonations = await donations.CountAsync();
            vm.Caravans = await _db.Campaigns.CountAsync(c => hid == null || c.HospitalId == hid);
            foreach (var g in await requests.GroupBy(r => r.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync())
                vm.RequestsByStatus[g.Key.Label()] = g.Count;
            foreach (var g in await transfers.GroupBy(t => t.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync())
                vm.TransfersByStatus[g.Key.ToString()] = g.Count;
        }

        // ---- مستخدمين (الأدمن على النظام كله، ومدير المستشفى على مستشفاه) ----
        if (isAdmin || isHospAdmin)
        {
            var users = _db.Users.Where(u => hid == null || u.HospitalId == hid);
            var monthAgo = DateTime.UtcNow.AddMonths(-1);
            vm.UsersTotal = await users.CountAsync();
            vm.UsersActive = await users.CountAsync(u => u.IsActive);
            vm.UsersNewMonth = await users.CountAsync(u => u.CreatedAt >= monthAgo);

            var roleRows = await (from ur in _db.UserRoles join r in _db.Roles on ur.RoleId equals r.Id
                                  join u in users on ur.UserId equals u.Id
                                  group r by r.Name into g select new { Name = g.Key!, C = g.Count() }).ToListAsync();
            foreach (var r in roleRows.OrderBy(r => r.Name)) vm.UsersByRole[Roles.Label(r.Name)] = r.C;
        }

        if (isAdmin) vm.Hospitals = await _db.Hospitals.OrderBy(h => h.Name).ToListAsync();
        return View(vm);
    }

    private async Task<IActionResult> Send((byte[] Bytes, string FileName) report, string what)
    {
        await _log.LogAsync(User, what, report.FileName);
        return File(report.Bytes, ReportService.XlsxMime, report.FileName);
    }

    // ---------- الأدمن: تقرير النظام كله ----------
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> SystemReport(ReportPeriod period = ReportPeriod.All) =>
        await Send(await _reports.SystemReportAsync(period), "Downloaded system report");

    // ---------- تقرير المستشفى: الأدمن لأي مستشفى، والمدير لمستشفاه ----------
    [Authorize(Roles = Roles.Admin + "," + Roles.Manager)]
    public async Task<IActionResult> Download(int? hospitalId, ReportPeriod period = ReportPeriod.All)
    {
        var id = User.IsInRole(Roles.Admin) ? hospitalId : User.GetHospitalId();
        if (id == null || !await _db.Hospitals.AnyAsync(h => h.Id == id)) return NotFound();
        return await Send(await _reports.HospitalReportAsync(id.Value, period), "Downloaded hospital report");
    }

    // ---------- المخزون: المدير والموظف (لمستشفاهم) ----------
    [Authorize(Roles = Roles.BloodBank)]
    public async Task<IActionResult> Inventory()
    {
        var id = User.GetHospitalId();
        if (id == null) return NotFound();
        return await Send(await _reports.InventoryReportAsync(id.Value), "Downloaded inventory report");
    }

    // ---------- مدير المستشفى: تقرير مستخدميه ----------
    [Authorize(Roles = Roles.HospitalAdmin)]
    public async Task<IActionResult> Users(ReportPeriod period = ReportPeriod.Month)
    {
        var id = User.GetHospitalId();
        if (id == null) return NotFound();
        return await Send(await _reports.UsersReportAsync(id.Value, period), "Downloaded users report");
    }
}
