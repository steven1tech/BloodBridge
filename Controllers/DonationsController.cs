using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

// متابعة طلبات التبرع المبعوتة للمتبرعين + تسجيل إتمام التبرع
[Authorize(Roles = Roles.BloodBank)]
public class DonationsController : Controller
{
    private readonly AppDbContext _db;
    private readonly UnitService _units;
    private readonly ActivityLogger _log;
    private readonly NotificationService _notify;

    public DonationsController(AppDbContext db, UnitService units, ActivityLogger log, NotificationService notify)
    {
        _db = db; _units = units; _log = log; _notify = notify;
    }

    private int Hid => User.GetHospitalId()!.Value;

    public async Task<IActionResult> Index()
    {
        var list = await _db.DonationRequests
            .Include(d => d.BloodRequest)
            .Include(d => d.Donor).ThenInclude(d => d!.User)
            .Where(d => d.BloodRequest!.HospitalId == Hid)
            .OrderByDescending(d => d.CreatedAt).ToListAsync();
        return View(list);
    }

    // المستشفى بتلغي دعوة أو تعرض متبرع (مثلاً الكمية اتغطت)
    [HttpPost]
    public async Task<IActionResult> Decline(int id)
    {
        var d = await _db.DonationRequests
            .Include(x => x.BloodRequest).ThenInclude(r => r!.Hospital)
            .Include(x => x.Donor)
            .FirstOrDefaultAsync(x => x.Id == id && x.BloodRequest!.HospitalId == Hid);
        if (d == null || (d.Status != DonationStatus.Pending && d.Status != DonationStatus.Accepted)) return NotFound();

        d.Status = DonationStatus.Rejected;
        await _db.SaveChangesAsync();

        await _notify.ToUserAsync(d.Donor!.UserId,
            $"{d.BloodRequest!.Hospital!.Name} cancelled your donation for request #{d.BloodRequestId}.", "/Donor/Requests");
        await _log.LogAsync(User, "Cancelled donor invitation", $"request #{d.BloodRequestId}");
        return RedirectToAction(nameof(Index));
    }

    // المتبرع حضر وتبرع فعلاً: بنسجّل وحدة دم جديدة باسمه، وبيبدأ عدّاد الـ 90 يوم
    [HttpPost]
    public async Task<IActionResult> Complete(int id)
    {
        var d = await _db.DonationRequests
            .Include(x => x.BloodRequest).Include(x => x.Donor)
            .FirstOrDefaultAsync(x => x.Id == id && x.BloodRequest!.HospitalId == Hid);
        if (d == null || d.Status != DonationStatus.Accepted) return NotFound();

        var donor = d.Donor!;
        // لو المتبرع اتبرع في مكان تاني من أقل من 90 يوم مينفعش نسجّل
        if (donor.InCooldown)
        {
            TempData["Error"] = $"This donor donated recently and can donate again on {donor.NextEligibleDate:dd MMM yyyy}.";
            return RedirectToAction(nameof(Index));
        }

        var request = d.BloodRequest!;
        d.Status = DonationStatus.Completed;
        d.CompletedAt = DateTime.UtcNow;
        donor.LastDonationDate = DateTime.Today;

        if (request.IsOpen)
        {
            request.FulfilledQuantity += 1;
            request.Status = request.FulfilledQuantity >= request.Quantity
                ? RequestStatus.Fulfilled : RequestStatus.PartiallyFulfilled;
        }
        await _db.SaveChangesAsync();

        var today = DateTime.Today;
        await _units.AddAsync(Hid, donor.BloodGroup, request.Component, 1, today,
            today.AddDays(request.Component.ShelfLifeDays()), request.Component.DefaultVolumeMl(),
            donorId: donor.Id, notes: $"Donation for request #{request.Id}");

        await _notify.ToUserAsync(donor.UserId,
            $"Thank you for donating! You can donate again on {donor.NextEligibleDate:dd MMM yyyy}.", "/Donor");
        await _log.LogAsync(User, "Completed donation", $"{donor.BloodGroup.Label()} {request.Component.Label()} for request #{request.Id}");

        TempData["Success"] = "Donation recorded, a new unit was added to stock, and the donor's waiting period started.";
        return RedirectToAction(nameof(Index));
    }
}
