using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using BloodBridge.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

// طلبات الدم: الـ Staff بيطلب والـ Manager بيوافق. بعد الموافقة بيبدأ البحث الجغرافي.
[Authorize(Roles = Roles.BloodBank)]
public class RequestsController : Controller
{
    private readonly AppDbContext _db;
    private readonly NearbySearchService _search;
    private readonly ActivityLogger _log;
    private readonly NotificationService _notify;

    public RequestsController(AppDbContext db, NearbySearchService search, ActivityLogger log, NotificationService notify)
    {
        _db = db; _search = search; _log = log; _notify = notify;
    }

    private int Hid => User.GetHospitalId()!.Value;

    public async Task<IActionResult> Index()
    {
        var list = await _db.BloodRequests.Where(r => r.HospitalId == Hid)
            .OrderByDescending(r => r.CreatedAt).ToListAsync();
        return View(list);
    }

    [HttpGet, Authorize(Roles = Roles.BloodBank)]
    public IActionResult Create() => View(new BloodRequestVM());

    [HttpPost, Authorize(Roles = Roles.BloodBank)]
    public async Task<IActionResult> Create(BloodRequestVM vm)
    {
        if (vm.RequiredBy != null && vm.RequiredBy <= DateTime.Now)
            ModelState.AddModelError(nameof(vm.RequiredBy), "Required-by must be a future date and time.");
        if (!ModelState.IsValid) return View(vm);

        var isManager = User.IsInRole(Roles.Manager);
        var request = new BloodRequest
        {
            HospitalId = Hid, BloodGroup = vm.BloodGroup, Component = vm.Component, Quantity = vm.Quantity,
            Urgency = vm.Urgency, Reason = vm.Reason, RequiredBy = vm.RequiredBy,
            RequestedBy = User.GetFullName(), RequestedById = User.GetUserId(),
            // طلب الـ Manager بيتعتمد على طول، وطلب الـ Staff لازم موافقة
            Status = isManager ? RequestStatus.Pending : RequestStatus.PendingApproval,
            ReviewedBy = isManager ? User.GetFullName() : null,
            ReviewedAt = isManager ? DateTime.UtcNow : null
        };
        _db.BloodRequests.Add(request);
        await _db.SaveChangesAsync();
        await _log.LogAsync(User, "Created blood request",
            $"{vm.Quantity} x {vm.BloodGroup.Label()} {vm.Component.Label()} ({vm.Urgency})");

        if (isManager)
        {
            TempData["Success"] = "Request created. Now find the nearest hospitals or donors.";
        }
        else
        {
            await _notify.ToManagersAsync(Hid,
                $"{User.GetFullName()} requested {vm.Quantity} x {vm.BloodGroup.Label()} {vm.Component.Label()}. Please review.",
                $"/Requests/Details/{request.Id}");
            TempData["Success"] = "Request submitted. A blood bank manager must approve it before it goes out.";
        }
        return RedirectToAction(nameof(Details), new { id = request.Id });
    }

    [HttpPost, Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Approve(int id)
    {
        var r = await _db.BloodRequests.FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == Hid);
        if (r == null || r.Status != RequestStatus.PendingApproval) return NotFound();

        if (r.RequiredBy != null && r.RequiredBy <= DateTime.Now)
        {
            TempData["Error"] = "The required-by time has already passed. Reject this request or ask for a new one.";
            return RedirectToAction(nameof(Details), new { id });
        }

        r.Status = RequestStatus.Pending;
        r.ReviewedBy = User.GetFullName();
        r.ReviewedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        if (r.RequestedById != null)
            await _notify.ToUserAsync(r.RequestedById, $"Your request #{r.Id} was approved by {r.ReviewedBy}.", $"/Requests/Details/{r.Id}");
        await _log.LogAsync(User, "Approved blood request", $"#{r.Id}");
        TempData["Success"] = "Request approved.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Reject(int id, string? reason)
    {
        var r = await _db.BloodRequests.FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == Hid);
        if (r == null || r.Status != RequestStatus.PendingApproval) return NotFound();

        r.Status = RequestStatus.Rejected;
        r.ReviewedBy = User.GetFullName();
        r.ReviewedAt = DateTime.UtcNow;
        r.RejectReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        await _db.SaveChangesAsync();

        if (r.RequestedById != null)
            await _notify.ToUserAsync(r.RequestedById,
                r.RejectReason != null
                    ? $"Your request #{r.Id} was rejected by {r.ReviewedBy}. Reason: {r.RejectReason}"
                    : $"Your request #{r.Id} was rejected by {r.ReviewedBy}.",
                $"/Requests/Details/{r.Id}");
        await _log.LogAsync(User, "Rejected blood request", $"#{r.Id}");
        TempData["Success"] = "Request rejected.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Details(int id, double hospitalKm = 300, double donorKm = 50)
    {
        var request = await _db.BloodRequests.Include(r => r.Hospital)
            .FirstOrDefaultAsync(r => r.Id == id && r.HospitalId == Hid);
        if (request == null) return NotFound();

        var me = request.Hospital!;
        var vm = new RequestDetailsVM { Request = request, Lat = me.Latitude, Lng = me.Longitude };

        vm.Transfers = await _db.TransferRequests.Include(t => t.SupplyingHospital)
            .Where(t => t.BloodRequestId == id).OrderByDescending(t => t.CreatedAt).ToListAsync();
        vm.Donations = await _db.DonationRequests.Include(d => d.Donor).ThenInclude(d => d!.User)
            .Where(d => d.BloodRequestId == id).OrderByDescending(d => d.CreatedAt).ToListAsync();

        var inFlight = vm.Transfers
            .Where(t => t.Status == TransferStatus.Pending || t.Status == TransferStatus.Accepted || t.Status == TransferStatus.Dispatched)
            .Sum(t => t.Quantity);
        vm.Needed = Math.Max(0, request.Remaining - inFlight);

        if (request.IsOpen)
        {
            // أقرب المستشفيات اللي عندها الفصيلة + المكوّن، وأقرب المتبرعين المؤهلين
            vm.Hospitals = await _search.FindHospitalsWithBloodAsync(
                me.Latitude, me.Longitude, request.BloodGroup, request.Component, 1, hospitalKm, me.Id);
            vm.Donors = await _search.FindDonorsAsync(me.Latitude, me.Longitude, request.BloodGroup, donorKm);

            var already = vm.Donations.Select(d => d.DonorId).ToHashSet();
            vm.Donors = vm.Donors.Where(d => !already.Contains(d.Donor.Id)).ToList();
        }
        return View(vm);
    }

    [HttpPost, Authorize(Roles = Roles.BloodBank)]
    public async Task<IActionResult> Cancel(int id)
    {
        var r = await _db.BloodRequests.FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == Hid);
        if (r == null || (!r.IsOpen && r.Status != RequestStatus.PendingApproval)) return NotFound();

        // مينفعش نلغي طلب فيه دم متشحن ولسه ما اتأكدش استلامه
        if (await _db.TransferRequests.AnyAsync(t => t.BloodRequestId == id && t.Status == TransferStatus.Dispatched))
        {
            TempData["Error"] = "A transfer is on its way. Confirm receipt before cancelling this request.";
            return RedirectToAction(nameof(Details), new { id });
        }
        r.Status = RequestStatus.Cancelled;
        await _db.SaveChangesAsync();
        await _log.LogAsync(User, "Cancelled blood request", $"#{r.Id}");
        return RedirectToAction(nameof(Index));
    }

    // بعت طلب تبرع لمتبرع واحد قريب
    [HttpPost, Authorize(Roles = Roles.BloodBank)]
    public async Task<IActionResult> InviteDonor(int requestId, int donorId)
    {
        var request = await _db.BloodRequests.Include(r => r.Hospital)
            .FirstOrDefaultAsync(r => r.Id == requestId && r.HospitalId == Hid);
        var donor = await _db.Donors.FindAsync(donorId);
        if (request == null || donor == null || !request.IsOpen || donor.Latitude == null) return NotFound();

        // المتبرع في فترة الـ 90 يوم مينفعش نبعتله
        if (!donor.IsEligible)
        {
            TempData["Error"] = donor.InCooldown
                ? $"This donor donated recently and can donate again on {donor.NextEligibleDate:dd MMM yyyy}."
                : "This donor is not eligible to donate.";
            return RedirectToAction(nameof(Details), new { id = requestId });
        }

        if (await _db.DonationRequests.AnyAsync(d => d.BloodRequestId == requestId && d.DonorId == donorId))
        {
            TempData["Error"] = "This donor was already invited.";
            return RedirectToAction(nameof(Details), new { id = requestId });
        }

        var distance = Math.Round(GeoHelper.DistanceKm(
            request.Hospital!.Latitude, request.Hospital.Longitude, donor.Latitude.Value, donor.Longitude!.Value), 1);

        _db.DonationRequests.Add(new DonationRequest { BloodRequestId = requestId, DonorId = donorId, DistanceKm = distance });
        await _db.SaveChangesAsync();

        await _notify.ToUserAsync(donor.UserId,
            $"{request.Hospital.Name} needs {request.BloodGroup.Label()} {request.Component.Label()} ({distance} km away).", "/Donor/Requests");
        await _log.LogAsync(User, "Invited donor", $"request #{requestId}");
        TempData["Success"] = "Donation invitation sent.";
        return RedirectToAction(nameof(Details), new { id = requestId });
    }

    // ابعت لكل المتبرعين المؤهلين في نطاق معين (نفس الفصيلة، ومش في فترة الـ 90 يوم)
    [HttpPost, Authorize(Roles = Roles.BloodBank)]
    public async Task<IActionResult> SendToAllDonors(int requestId, double radiusKm = 50)
    {
        var request = await _db.BloodRequests.Include(r => r.Hospital)
            .FirstOrDefaultAsync(r => r.Id == requestId && r.HospitalId == Hid);
        if (request == null || !request.IsOpen) return NotFound();

        radiusKm = Math.Clamp(radiusKm, 1, 300);
        var h = request.Hospital!;
        var donors = await _search.FindDonorsAsync(h.Latitude, h.Longitude, request.BloodGroup, radiusKm);

        var already = (await _db.DonationRequests.Where(d => d.BloodRequestId == requestId)
            .Select(d => d.DonorId).ToListAsync()).ToHashSet();
        var targets = donors.Where(d => !already.Contains(d.Donor.Id)).Take(500).ToList();

        if (!targets.Any())
        {
            TempData["Error"] = $"No new eligible {request.BloodGroup.Label()} donors found within {radiusKm:0} km.";
            return RedirectToAction(nameof(Details), new { id = requestId });
        }

        foreach (var t in targets)
            _db.DonationRequests.Add(new DonationRequest { BloodRequestId = requestId, DonorId = t.Donor.Id, DistanceKm = t.DistanceKm });
        await _db.SaveChangesAsync();

        var message = request.RequiredBy != null
            ? $"{h.Name} needs {request.BloodGroup.Label()} {request.Component.Label()} ({request.Urgency}) before {request.RequiredBy:dd MMM HH:mm}. Can you help?"
            : $"{h.Name} needs {request.BloodGroup.Label()} {request.Component.Label()} ({request.Urgency}). Can you help?";
        await _notify.ToUsersAsync(targets.Select(t => t.Donor.UserId), message, "/Donor/Requests");
        await _log.LogAsync(User, "Sent request to all donors", $"request #{requestId}, {targets.Count} donors within {radiusKm:0} km");
        TempData["Success"] = $"Invitation sent to {targets.Count} eligible donor(s) within {radiusKm:0} km.";
        return RedirectToAction(nameof(Details), new { id = requestId });
    }
}
