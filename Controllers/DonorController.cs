using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using BloodBridge.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

[Authorize(Roles = Roles.Donor)]
public class DonorController : Controller
{
    private readonly AppDbContext _db;
    private readonly NearbySearchService _search;
    private readonly NotificationService _notify;
    private readonly IWebHostEnvironment _env;

    public DonorController(AppDbContext db, NearbySearchService search, NotificationService notify, IWebHostEnvironment env)
    {
        _db = db; _search = search; _notify = notify; _env = env;
    }

    private Task<Donor> MyDonor() => _db.Donors.FirstAsync(d => d.UserId == User.GetUserId());

    public async Task<IActionResult> Index()
    {
        var donor = await MyDonor();
        ViewBag.Pending = await _db.DonationRequests.CountAsync(d => d.DonorId == donor.Id && d.Status == DonationStatus.Pending);
        ViewBag.Completed = await _db.DonationRequests.CountAsync(d => d.DonorId == donor.Id && d.Status == DonationStatus.Completed);
        ViewBag.Caravans = (await GetCaravansAsync(donor)).Count;
        return View(donor);
    }

    // ---------------- Profile ----------------
    // البيانات الثابتة (الفصيلة، تاريخ الميلاد، آخر تبرع) للعرض بس + آخر طلبات التغيير
    private async Task LoadProfileViewDataAsync(Donor d)
    {
        ViewBag.Donor = d;
        ViewBag.Requests = await _db.DonorChangeRequests.Include(r => r.Hospital)
            .Where(r => r.DonorId == d.Id).OrderByDescending(r => r.CreatedAt).Take(8).ToListAsync();
    }

    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var d = await MyDonor();
        await LoadProfileViewDataAsync(d);
        return View(new DonorProfileVM { IsAvailable = d.IsAvailable, Address = d.Address, Latitude = d.Latitude, Longitude = d.Longitude });
    }

    [HttpPost]
    public async Task<IActionResult> Profile(DonorProfileVM vm)
    {
        var d = await MyDonor();
        if ((vm.Latitude == null) != (vm.Longitude == null))
            ModelState.AddModelError(nameof(vm.Latitude), "Provide both latitude and longitude, or leave both empty.");
        if (!ModelState.IsValid) { await LoadProfileViewDataAsync(d); return View(vm); }

        // المتبرع بيعدّل الإتاحة والموقع بس. الفصيلة وتاريخ الميلاد وآخر تبرع بتتغير بطلب لمستشفى (RequestChange)
        d.IsAvailable = vm.IsAvailable;
        d.Address = vm.Address; d.Latitude = vm.Latitude; d.Longitude = vm.Longitude;
        await _db.SaveChangesAsync();
        TempData["Success"] = "Profile saved.";
        return RedirectToAction(nameof(Profile));
    }

    // ---------------- طلب تغيير بيانات ثابتة ----------------
    private async Task LoadChangeViewDataAsync(Donor d)
    {
        var hospitals = await _db.Hospitals.Where(h => h.IsVerified).OrderBy(h => h.Name).ToListAsync();
        var items = hospitals.Select(h => new
        {
            h.Id,
            Km = d.Latitude != null && d.Longitude != null
                ? Math.Round(GeoHelper.DistanceKm(d.Latitude.Value, d.Longitude.Value, h.Latitude, h.Longitude), 1) : (double?)null,
            h.Name
        }).OrderBy(x => x.Km ?? double.MaxValue).ThenBy(x => x.Name)
          .Select(x => new SelectListItem(x.Km != null ? $"{x.Name} · {x.Km} km" : x.Name, x.Id.ToString())).ToList();

        ViewBag.Donor = d;
        ViewBag.Hospitals = items;
        ViewBag.PendingFields = await _db.DonorChangeRequests
            .Where(r => r.DonorId == d.Id && r.Status == ChangeStatus.Pending).Select(r => r.Field).ToListAsync();
    }

    [HttpGet]
    public async Task<IActionResult> RequestChange(DonorField? field)
    {
        var d = await MyDonor();
        await LoadChangeViewDataAsync(d);
        return View(new DonorChangeVM { Field = field ?? DonorField.BloodGroup });
    }

    [HttpPost]
    public async Task<IActionResult> RequestChange(DonorChangeVM vm, IFormFile? proof)
    {
        var d = await MyDonor();

        // لازم مستند يثبت القيمة الجديدة (صورة أو PDF)، وبنتأكد من نوعه من محتواه
        string? proofExt = null;
        if (proof == null || proof.Length == 0)
            ModelState.AddModelError("proof", "Attach a photo or PDF that proves the new value.");
        else if (proof.Length > UploadHelper.MaxProofBytes)
            ModelState.AddModelError("proof", "The document is too large. The maximum size is 5 MB.");
        else
        {
            proofExt = await UploadHelper.DetectProofExtensionAsync(proof);
            if (proofExt == null) ModelState.AddModelError("proof", "Only JPG, PNG, WEBP or PDF files are allowed.");
        }

        string oldValue = "", newValue = "";
        switch (vm.Field)
        {
            case DonorField.BloodGroup:
                if (vm.NewBloodGroup == null) ModelState.AddModelError(nameof(vm.NewBloodGroup), "Choose the correct blood group.");
                else if (vm.NewBloodGroup == d.BloodGroup) ModelState.AddModelError(nameof(vm.NewBloodGroup), "That is already your blood group.");
                else { oldValue = d.BloodGroup.ToString(); newValue = vm.NewBloodGroup.Value.ToString(); }
                break;

            case DonorField.DateOfBirth:
                if (vm.NewDate == null) ModelState.AddModelError(nameof(vm.NewDate), "Choose the new date.");
                else if (vm.NewDate.Value.Date > DateTime.Today || vm.NewDate.Value.Date < DateTime.Today.AddYears(-100))
                    ModelState.AddModelError(nameof(vm.NewDate), "Please enter a valid date of birth.");
                else if (!Donor.MeetsMinAge(vm.NewDate.Value.Date))
                    ModelState.AddModelError(nameof(vm.NewDate), "You must be at least 18 years old to donate.");
                else if (vm.NewDate.Value.Date == d.DateOfBirth.Date)
                    ModelState.AddModelError(nameof(vm.NewDate), "That is already your date of birth.");
                else { oldValue = d.DateOfBirth.ToString(DonorChangeRequest.DateFormat); newValue = vm.NewDate.Value.ToString(DonorChangeRequest.DateFormat); }
                break;

            case DonorField.LastDonationDate:
                if (vm.NewDate == null) ModelState.AddModelError(nameof(vm.NewDate), "Choose the new date.");
                else if (vm.NewDate.Value.Date > DateTime.Today)
                    ModelState.AddModelError(nameof(vm.NewDate), "The last donation date can't be in the future.");
                else if (vm.NewDate.Value.Date == d.LastDonationDate?.Date)
                    ModelState.AddModelError(nameof(vm.NewDate), "That is already your last donation date.");
                else { oldValue = d.LastDonationDate?.ToString(DonorChangeRequest.DateFormat) ?? ""; newValue = vm.NewDate.Value.ToString(DonorChangeRequest.DateFormat); }
                break;
        }

        var hospital = vm.HospitalId == null ? null : await _db.Hospitals.FirstOrDefaultAsync(h => h.Id == vm.HospitalId && h.IsVerified);
        if (vm.HospitalId != null && hospital == null) ModelState.AddModelError(nameof(vm.HospitalId), "Choose a hospital from the list.");

        // طلب واحد مفتوح لكل بيان (عشان محدش يزحم المستشفى بنفس الطلب)
        if (vm.Field != null && await _db.DonorChangeRequests.AnyAsync(r =>
                r.DonorId == d.Id && r.Field == vm.Field && r.Status == ChangeStatus.Pending))
            ModelState.AddModelError(nameof(vm.Field), "You already have a pending request for this. Wait for the hospital's answer first.");

        if (!ModelState.IsValid) { await LoadChangeViewDataAsync(d); return View(vm); }

        // المستند بيتحفظ برا wwwroot (مش متاح بلينك مباشر)، واسمه عشوائي
        var folder = UploadHelper.ProofFolder(_env);
        Directory.CreateDirectory(folder);
        var storedName = $"{Guid.NewGuid():N}{proofExt}";
        await using (var fs = System.IO.File.Create(Path.Combine(folder, storedName)))
            await proof!.CopyToAsync(fs);

        _db.DonorChangeRequests.Add(new DonorChangeRequest
        {
            DonorId = d.Id, HospitalId = hospital!.Id, Field = vm.Field!.Value,
            OldValue = oldValue, NewValue = newValue, Reason = string.IsNullOrWhiteSpace(vm.Reason) ? null : vm.Reason.Trim(),
            ProofFile = storedName,
            ProofName = Path.GetFileName(proof.FileName) is { Length: > 0 } n ? (n.Length > 200 ? n[..200] : n) : "document"
        });
        await _db.SaveChangesAsync();
        await _notify.ToHospitalAdminsAsync(hospital.Id,
            $"{User.GetFullName()} asked to change their data. Review it in Donor requests.", "/Hospital/DonorRequests");

        TempData["Success"] = "Your request was sent to the hospital. You will be notified when it is reviewed.";
        return RedirectToAction(nameof(Profile));
    }

    // ---------------- دعوات المستشفيات ----------------
    public async Task<IActionResult> Requests()
    {
        var donor = await MyDonor();
        var list = await _db.DonationRequests
            .Include(d => d.BloodRequest).ThenInclude(r => r!.Hospital)
            .Where(d => d.DonorId == donor.Id && d.Status != DonationStatus.Completed && d.Status != DonationStatus.Deferred)
            .OrderByDescending(d => d.CreatedAt).ToListAsync();
        ViewBag.Donor = donor;
        return View(list);
    }

    // الفحص الصحي المبدئي: لازم المتبرع يأكد إجاباته، وأي "نعم" = سبب مؤقت يمنع التبرع (والسيرفر هو اللي بيحكم مش الصفحة)
    private enum HealthResult { Passed, NotConfirmed, Deferred }

    private static HealthResult CheckHealth(string[]? flags, bool confirmed, out List<ScreeningQuestion> blockers)
    {
        blockers = HealthScreening.Match(flags);
        if (!confirmed) return HealthResult.NotConfirmed;
        return blockers.Any() ? HealthResult.Deferred : HealthResult.Passed;
    }

    private const string NotConfirmedMessage = "Please complete the health check and confirm your answers first.";

    [HttpPost]
    public async Task<IActionResult> Respond(int id, bool accept, string[]? flags = null, bool confirmed = false)
    {
        var donor = await MyDonor();
        var d = await _db.DonationRequests
            .Include(x => x.BloodRequest).ThenInclude(r => r!.Hospital)
            .FirstOrDefaultAsync(x => x.Id == id && x.DonorId == donor.Id);
        if (d == null || d.Status != DonationStatus.Pending) return NotFound();

        if (accept && !donor.IsEligible)
        {
            TempData["Error"] = donor.InCooldown
                ? $"You donated recently. You can donate again on {donor.NextEligibleDate:dd MMM yyyy}."
                : "You are not eligible to donate right now (age 18-65).";
            return RedirectToAction(nameof(Requests));
        }

        if (accept)
        {
            var hc = CheckHealth(flags, confirmed, out var blockers);
            if (hc == HealthResult.NotConfirmed)
            {
                TempData["Error"] = NotConfirmedMessage;
                return RedirectToAction(nameof(Requests));
            }
            if (hc == HealthResult.Deferred)
            {
                // سبب طبي مؤقت: الدعوة بتتسحب من المتبرع، والمستشفى بتعرف السبب (عشان متفتكرش إنه تكاسل)
                var keys = string.Join(",", blockers.Select(b => b.Key));
                d.Status = DonationStatus.Deferred;
                d.DeferralReasons = keys;
                await _db.SaveChangesAsync();
                await _notify.ToHospitalAsync(d.BloodRequest!.HospitalId,
                    $"{User.GetFullName()} can't donate right now because of a temporary medical reason. See Donor invitations for details.", "/Donations");
                TempData["Deferred"] = keys;
                return RedirectToAction(nameof(Requests));
            }
        }

        d.Status = accept ? DonationStatus.Accepted : DonationStatus.Rejected;
        if (accept) d.HealthCheckAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _notify.ToHospitalAsync(d.BloodRequest!.HospitalId,
            accept ? $"{User.GetFullName()} accepted the donation request (health check passed)." : $"{User.GetFullName()} declined the donation request.",
            "/Donations");
        return RedirectToAction(nameof(Requests));
    }

    // ---------------- القوافل ----------------
    public async Task<IActionResult> Caravans()
    {
        var donor = await MyDonor();
        if (donor.Latitude == null || donor.Longitude == null)
        {
            TempData["Error"] = "Set your location first so we can show the caravans near you.";
            return RedirectToAction(nameof(Profile));
        }
        ViewBag.Donor = donor;
        return View(await GetCaravansAsync(donor));
    }

    [HttpPost]
    public async Task<IActionResult> CaravanRespond(int id, bool going, string[]? flags = null, bool confirmed = false)
    {
        var donor = await MyDonor();
        var c = await _db.Campaigns.Include(x => x.Hospital).FirstOrDefaultAsync(x => x.Id == id);
        if (c == null || !c.IsUpcoming || donor.Latitude == null || donor.Longitude == null) return NotFound();

        var distance = Math.Round(GeoHelper.DistanceKm(donor.Latitude.Value, donor.Longitude.Value, c.Latitude, c.Longitude), 1);
        if (distance > c.RadiusKm || (c.TargetBloodGroup != null && c.TargetBloodGroup != donor.BloodGroup)) return NotFound();

        if (going)
        {
            // لازم يكون مؤهل في يوم القافلة (يعني عدّى 90 يوم على آخر تبرع)
            if (!donor.EligibleOn(c.StartsAt))
            {
                TempData["Error"] = $"You donated recently. You'll be able to donate again on {donor.NextEligibleDate:dd MMM yyyy}, which is after this caravan.";
                return RedirectToAction(nameof(Caravans));
            }
            if (!donor.IsAvailable)
            {
                TempData["Error"] = "Turn on \"Available to donate\" in your profile first.";
                return RedirectToAction(nameof(Caravans));
            }
        }

        var p = await _db.CampaignParticipations.FirstOrDefaultAsync(x => x.CampaignId == id && x.DonorId == donor.Id);
        if (p != null && p.Response == CampaignResponse.Attended) return RedirectToAction(nameof(Caravans));
        if (p == null)
        {
            p = new CampaignParticipation { CampaignId = id, DonorId = donor.Id, DistanceKm = distance };
            _db.CampaignParticipations.Add(p);
        }

        if (going)
        {
            var hc = CheckHealth(flags, confirmed, out var blockers);
            if (hc == HealthResult.NotConfirmed)
            {
                TempData["Error"] = NotConfirmedMessage;
                return RedirectToAction(nameof(Caravans));
            }
            if (hc == HealthResult.Deferred)
            {
                // سبب طبي مؤقت: القافلة بتتشال من عند المتبرع والمستشفى بتعرف السبب
                var keys = string.Join(",", blockers.Select(b => b.Key));
                p.Response = CampaignResponse.Deferred;
                p.DeferralReasons = keys;
                p.HealthCheckAt = null;
                p.RespondedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                await _notify.ToHospitalAsync(c.HospitalId,
                    $"{User.GetFullName()} can't join \"{c.Title}\" because of a temporary medical reason. Open the caravan for details.", $"/Caravans/Details/{c.Id}");
                TempData["Deferred"] = keys;
                return RedirectToAction(nameof(Caravans));
            }
        }

        p.Response = going ? CampaignResponse.Going : CampaignResponse.Declined;
        p.DeferralReasons = null;
        p.RespondedAt = DateTime.UtcNow;
        p.HealthCheckAt = going ? DateTime.UtcNow : null;
        await _db.SaveChangesAsync();

        if (going)
            await _notify.ToHospitalAsync(c.HospitalId, $"{User.GetFullName()} ({donor.BloodGroup.Label()}) is coming to \"{c.Title}\".", $"/Caravans/Details/{c.Id}");

        TempData["Success"] = going ? "See you there! The organizers were notified." : "Got it. You declined this caravan.";
        return RedirectToAction(nameof(Caravans));
    }

    // القوافل القادمة اللي المتبرع جوه نطاقها (ونفس الفصيلة لو القافلة محددة فصيلة)
    private async Task<List<CaravanMatch>> GetCaravansAsync(Donor donor)
    {
        var result = new List<CaravanMatch>();
        if (donor.Latitude == null || donor.Longitude == null) return result;

        var now = DateTime.Now;
        var camps = await _db.Campaigns.Include(c => c.Hospital)
            .Where(c => c.Status == CampaignStatus.Scheduled && c.StartsAt > now.AddDays(-1))
            .ToListAsync();
        var mine = await _db.CampaignParticipations.Where(p => p.DonorId == donor.Id)
            .ToDictionaryAsync(p => p.CampaignId, p => p.Response);

        foreach (var c in camps.Where(c => c.IsUpcoming))
        {
            var distance = Math.Round(GeoHelper.DistanceKm(donor.Latitude.Value, donor.Longitude.Value, c.Latitude, c.Longitude), 1);
            if (distance > c.RadiusKm) continue;
            if (c.TargetBloodGroup != null && c.TargetBloodGroup != donor.BloodGroup) continue;

            CampaignResponse? response = mine.TryGetValue(c.Id, out var r) ? r : null;
            if (response == CampaignResponse.Deferred) continue;     // سبب طبي مؤقت: القافلة اتسحبت من عنده
            result.Add(new CaravanMatch(c, distance, response, donor.IsAvailable && donor.EligibleOn(c.StartsAt)));
        }
        return result.OrderBy(m => m.Campaign.StartsAt).ToList();
    }

    // ---------------- الموقع ----------------
    [HttpPost]
    public async Task<IActionResult> SaveLocation(double lat, double lng)
    {
        if (lat < -90 || lat > 90 || lng < -180 || lng > 180) return BadRequest();
        var donor = await MyDonor();
        donor.Latitude = lat;
        donor.Longitude = lng;
        await _db.SaveChangesAsync();
        TempData["Success"] = "Your location was saved.";
        return RedirectToAction(nameof(Hospitals));
    }

    // Hospital Search: المستشفيات الأقرب للمتبرع
    public async Task<IActionResult> Hospitals(double? lat, double? lng)
    {
        var donor = await MyDonor();

        var useLat = lat ?? donor.Latitude;
        var useLng = lng ?? donor.Longitude;

        var located = lat != null && lng != null;   // true = موقعك الحالي من المتصفح
        ViewBag.Located = located;
        ViewBag.Lat = useLat;
        ViewBag.Lng = useLng;
        ViewBag.Source = located
            ? "Using your current location."
            : (useLat != null ? "Using the location saved in your profile." : "No location yet.");

        if (useLat == null || useLng == null)
            return View(new List<HospitalMatch>());

        return View(await _search.FindNearestHospitalsAsync(useLat.Value, useLng.Value, 300));
    }

    public async Task<IActionResult> History()
    {
        var donor = await MyDonor();
        var list = await _db.DonationRequests
            .Include(d => d.BloodRequest).ThenInclude(r => r!.Hospital)
            .Where(d => d.DonorId == donor.Id && d.Status == DonationStatus.Completed)
            .OrderByDescending(d => d.CompletedAt).ToListAsync();
        ViewBag.Attended = await _db.CampaignParticipations.Include(p => p.Campaign).ThenInclude(c => c!.Hospital)
            .Where(p => p.DonorId == donor.Id && p.Response == CampaignResponse.Attended)
            .OrderByDescending(p => p.RespondedAt).ToListAsync();
        return View(list);
    }
}
