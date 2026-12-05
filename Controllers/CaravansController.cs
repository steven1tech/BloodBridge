using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using BloodBridge.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

// قوافل التبرع: الـ Manager بيحدد الموعد والمكان، والنظام بيبعت إشعار لكل المتبرعين المؤهلين في المنطقة
[Authorize(Roles = Roles.BloodBank)]
public class CaravansController : Controller
{
    private readonly AppDbContext _db;
    private readonly NearbySearchService _search;
    private readonly NotificationService _notify;
    private readonly ActivityLogger _log;
    private readonly UnitService _units;

    public CaravansController(AppDbContext db, NearbySearchService search, NotificationService notify, ActivityLogger log, UnitService units)
    {
        _db = db; _search = search; _notify = notify; _log = log; _units = units;
    }

    private int Hid => User.GetHospitalId()!.Value;

    public async Task<IActionResult> Index()
    {
        var list = await _db.Campaigns.Include(c => c.Participants)
            .Where(c => c.HospitalId == Hid).OrderByDescending(c => c.StartsAt).ToListAsync();
        return View(list);
    }

    [HttpGet, Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Create()
    {
        var h = await _db.Hospitals.FindAsync(Hid);
        // الموقع المبدئي = مكان المستشفى، والـ Manager يحرّكه على الخريطة
        return View(new CaravanVM { Latitude = h!.Latitude, Longitude = h.Longitude, LocationName = h.Name });
    }

    [HttpPost, Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Create(CaravanVM vm)
    {
        if (vm.StartsAt != null && vm.StartsAt <= DateTime.Now)
            ModelState.AddModelError(nameof(vm.StartsAt), "The caravan must start in the future.");
        if (vm.EndsAt != null && vm.StartsAt != null && vm.EndsAt <= vm.StartsAt)
            ModelState.AddModelError(nameof(vm.EndsAt), "The end time must be after the start time.");
        if (!ModelState.IsValid) return View(vm);

        var c = new DonationCampaign
        {
            HospitalId = Hid, Title = vm.Title.Trim(), Description = vm.Description,
            StartsAt = vm.StartsAt!.Value, EndsAt = vm.EndsAt,
            LocationName = vm.LocationName.Trim(), Address = vm.Address,
            Latitude = vm.Latitude!.Value, Longitude = vm.Longitude!.Value,
            RadiusKm = vm.RadiusKm, TargetBloodGroup = vm.TargetBloodGroup,
            CreatedBy = User.GetFullName()
        };
        _db.Campaigns.Add(c);
        await _db.SaveChangesAsync();

        // كل متبرع مؤهل (في يوم القافلة) وجوه النطاق بيوصله إشعار
        var matches = await _search.FindDonorsForCampaignAsync(c.Latitude, c.Longitude, c.RadiusKm, c.TargetBloodGroup, c.StartsAt);
        foreach (var m in matches)
            _db.CampaignParticipations.Add(new CampaignParticipation { CampaignId = c.Id, DonorId = m.Donor.Id, DistanceKm = m.DistanceKm });
        c.NotifiedCount = matches.Count;
        await _db.SaveChangesAsync();

        var hospital = await _db.Hospitals.FindAsync(Hid);
        await _notify.ToUsersAsync(matches.Select(m => m.Donor.UserId),
            $"New donation caravan by {hospital!.Name}: \"{c.Title}\" on {c.StartsAt:dd MMM yyyy HH:mm} at {c.LocationName}. Tap to respond.",
            "/Donor/Caravans");
        await _log.LogAsync(User, "Created donation caravan", $"{c.Title}, {matches.Count} donors notified");

        TempData["Success"] = $"Caravan created. {matches.Count} eligible donor(s) within {c.RadiusKm} km were notified.";
        return RedirectToAction(nameof(Details), new { id = c.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var c = await _db.Campaigns.Include(x => x.Hospital)
            .FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == Hid);
        if (c == null) return NotFound();

        var participants = await _db.CampaignParticipations
            .Include(p => p.Donor).ThenInclude(d => d!.User)
            .Where(p => p.CampaignId == id)
            .OrderBy(p => p.Response).ThenBy(p => p.DistanceKm).ToListAsync();

        return View(new CaravanDetailsVM { Campaign = c, Participants = participants });
    }

    [HttpPost, Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Cancel(int id)
    {
        var c = await _db.Campaigns.FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == Hid);
        if (c == null || c.Status != CampaignStatus.Scheduled) return NotFound();

        c.Status = CampaignStatus.Cancelled;
        await _db.SaveChangesAsync();

        var userIds = await _db.CampaignParticipations
            .Where(p => p.CampaignId == id && p.Response != CampaignResponse.Declined)
            .Select(p => p.Donor!.UserId).ToListAsync();
        await _notify.ToUsersAsync(userIds, $"The caravan \"{c.Title}\" was cancelled.", "/Donor/Caravans");
        await _log.LogAsync(User, "Cancelled donation caravan", c.Title);
        TempData["Success"] = "Caravan cancelled and participants were notified.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // المتبرع حضر القافلة وتبرع: بنسجّل وحدة دم باسمه وبيبدأ عدّاد الـ 90 يوم
    [HttpPost]
    public async Task<IActionResult> Attend(int id)
    {
        var p = await _db.CampaignParticipations
            .Include(x => x.Campaign).Include(x => x.Donor)
            .FirstOrDefaultAsync(x => x.Id == id && x.Campaign!.HospitalId == Hid);
        if (p == null) return NotFound();

        var c = p.Campaign!;
        var donor = p.Donor!;
        if (c.Status == CampaignStatus.Cancelled || p.Response == CampaignResponse.Attended || p.Response == CampaignResponse.Deferred)
            return RedirectToAction(nameof(Details), new { id = c.Id });

        if (!donor.EligibleOn(DateTime.Today))
        {
            TempData["Error"] = $"This donor can't donate yet. Next eligible date: {donor.NextEligibleDate:dd MMM yyyy}.";
            return RedirectToAction(nameof(Details), new { id = c.Id });
        }

        p.Response = CampaignResponse.Attended;
        p.RespondedAt = DateTime.UtcNow;
        donor.LastDonationDate = DateTime.Today;
        await _db.SaveChangesAsync();

        var today = DateTime.Today;
        var comp = BloodComponent.WholeBlood;
        await _units.AddAsync(Hid, donor.BloodGroup, comp, 1, today, today.AddDays(comp.ShelfLifeDays()), comp.DefaultVolumeMl(),
            donorId: donor.Id, notes: $"Caravan: {c.Title}");

        await _notify.ToUserAsync(donor.UserId,
            $"Thank you for donating at \"{c.Title}\"! You can donate again on {donor.NextEligibleDate:dd MMM yyyy}.", "/Donor");
        await _log.LogAsync(User, "Recorded caravan donation", $"{donor.BloodGroup.Label()} at {c.Title}");
        TempData["Success"] = "Donation recorded and a unit was added to stock.";
        return RedirectToAction(nameof(Details), new { id = c.Id });
    }
}
