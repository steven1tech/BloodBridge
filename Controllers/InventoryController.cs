using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using BloodBridge.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

// مخزون بنك الدم: كل وحدة (كيس) ليها رقم وتفاصيل وتاريخ صلاحية
[Authorize(Roles = Roles.BloodBank)]
public class InventoryController : Controller
{
    private readonly AppDbContext _db;
    private readonly UnitService _units;
    private readonly ActivityLogger _log;
    private readonly NotificationService _notify;

    public InventoryController(AppDbContext db, UnitService units, ActivityLogger log, NotificationService notify)
    {
        _db = db; _units = units; _log = log; _notify = notify;
    }

    private int Hid => User.GetHospitalId()!.Value;

    public async Task<IActionResult> Index()
    {
        var vm = new InventoryIndexVM
        {
            Stock = await _units.GetStockAsync(Hid),
            Units = await _db.BloodUnits
                .Where(u => u.HospitalId == Hid && u.Status == UnitStatus.Available)
                .OrderBy(u => u.ExpiryDate).ThenBy(u => u.Id).ToListAsync(),
            Recent = await _db.BloodUnits
                .Where(u => u.HospitalId == Hid && u.Status != UnitStatus.Available)
                .OrderByDescending(u => u.Id).Take(30).ToListAsync(),
            Pending = await _db.InventoryUpdates
                .Where(u => u.HospitalId == Hid && u.Status == UpdateStatus.Pending)
                .OrderByDescending(u => u.CreatedAt).ToListAsync()
        };
        vm.ExpiringSoon = vm.Units.Count(u => u.IsExpiringSoon);
        vm.Expired = vm.Units.Count(u => u.IsExpired);
        return View(vm);
    }

    [HttpGet]
    public IActionResult Add() => View(new AddUnitsVM());

    [HttpPost]
    public async Task<IActionResult> Add(AddUnitsVM vm)
    {
        if (vm.CollectedAt.Date > DateTime.Today)
            ModelState.AddModelError(nameof(vm.CollectedAt), "Collection date can't be in the future.");
        if (vm.ExpiryDate.Date <= vm.CollectedAt.Date)
            ModelState.AddModelError(nameof(vm.ExpiryDate), "Expiry must be after the collection date.");
        if (vm.ExpiryDate.Date < DateTime.Today)
            ModelState.AddModelError(nameof(vm.ExpiryDate), "These units are already expired.");
        if (!ModelState.IsValid) return View(vm);

        // Manager: الوحدات بتتضاف فوراً. Staff: بتروح للموافقة.
        if (User.IsInRole(Roles.Manager))
        {
            await _units.AddAsync(Hid, vm.BloodGroup, vm.Component, vm.Quantity, vm.CollectedAt, vm.ExpiryDate, vm.VolumeMl,
                notes: string.IsNullOrWhiteSpace(vm.Notes) ? "Added manually" : vm.Notes);
            await _log.LogAsync(User, "Added blood units", $"{vm.Quantity} x {vm.BloodGroup.Label()} {vm.Component.Label()}");
            TempData["Success"] = $"{vm.Quantity} unit(s) added to stock.";
        }
        else
        {
            _db.InventoryUpdates.Add(new InventoryUpdate
            {
                HospitalId = Hid, BloodGroup = vm.BloodGroup, Component = vm.Component, Quantity = vm.Quantity,
                VolumeMl = vm.VolumeMl, CollectedAt = vm.CollectedAt.Date, ExpiryDate = vm.ExpiryDate.Date,
                Notes = vm.Notes, RequestedBy = User.GetFullName()
            });
            await _db.SaveChangesAsync();
            await _notify.ToManagersAsync(Hid, $"{User.GetFullName()} submitted {vm.Quantity} x {vm.BloodGroup.Label()} {vm.Component.Label()} for approval.", "/Inventory");
            TempData["Success"] = "Submitted. A blood bank manager must approve it before the units appear in stock.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Approve(int id)
    {
        var u = await _db.InventoryUpdates.FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == Hid);
        if (u == null || u.Status != UpdateStatus.Pending) return NotFound();

        await _units.AddAsync(Hid, u.BloodGroup, u.Component, u.Quantity, u.CollectedAt, u.ExpiryDate, u.VolumeMl,
            notes: $"{(string.IsNullOrWhiteSpace(u.Notes) ? "Batch" : u.Notes)} (added by {u.RequestedBy}, approved by {User.GetFullName()})");
        u.Status = UpdateStatus.Approved;
        await _db.SaveChangesAsync();
        await _log.LogAsync(User, "Approved unit batch", $"{u.Quantity} x {u.BloodGroup.Label()} {u.Component.Label()}");
        TempData["Success"] = "Batch approved and added to stock.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Reject(int id)
    {
        var u = await _db.InventoryUpdates.FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == Hid);
        if (u == null || u.Status != UpdateStatus.Pending) return NotFound();
        u.Status = UpdateStatus.Rejected;
        await _db.SaveChangesAsync();
        await _log.LogAsync(User, "Rejected unit batch", $"{u.Quantity} x {u.BloodGroup.Label()} {u.Component.Label()}");
        return RedirectToAction(nameof(Index));
    }

    // تفاصيل وحدة واحدة
    public async Task<IActionResult> UnitDetails(int id)
    {
        var unit = await _db.BloodUnits
            .Include(u => u.Donor).ThenInclude(d => d!.User)
            .Include(u => u.TransferRequest).ThenInclude(t => t!.SupplyingHospital)
            .FirstOrDefaultAsync(u => u.Id == id && u.HospitalId == Hid);
        if (unit == null) return NotFound();
        return View(unit);
    }

    [HttpPost]
    public async Task<IActionResult> Discard(int id, string? reason)
    {
        var u = await _db.BloodUnits.FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == Hid);
        if (u == null || u.Status != UnitStatus.Available) return NotFound();
        u.Status = UnitStatus.Discarded;
        u.Notes = $"{u.Notes} | Discarded by {User.GetFullName()}: {(string.IsNullOrWhiteSpace(reason) ? "no reason given" : reason)}".Trim(' ', '|');
        await _db.SaveChangesAsync();
        await _log.LogAsync(User, "Discarded blood unit", u.UnitNumber);
        TempData["Success"] = $"Unit {u.UnitNumber} was discarded.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> MarkUsed(int id)
    {
        var u = await _db.BloodUnits.FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == Hid);
        if (u == null || u.Status != UnitStatus.Available || u.IsExpired) return NotFound();
        u.Status = UnitStatus.Used;
        await _db.SaveChangesAsync();
        await _log.LogAsync(User, "Used blood unit", u.UnitNumber);
        TempData["Success"] = $"Unit {u.UnitNumber} marked as used.";
        return RedirectToAction(nameof(Index));
    }
}
