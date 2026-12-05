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

// مدير المستشفى: ملف المستشفى + إدارة الموظفين
[Authorize(Roles = Roles.HospitalAdmin)]
public class HospitalController : Controller
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ActivityLogger _log;
    private readonly NotificationService _notify;

    public HospitalController(AppDbContext db, UserManager<ApplicationUser> users, ActivityLogger log, NotificationService notify)
    {
        _db = db; _users = users; _log = log; _notify = notify;
    }

    private int Hid => User.GetHospitalId()!.Value;

    // مدير المستشفى ملوش علاقة بالدم: سجل النشاط عنده بيعرض أحداث الموظفين وملف المستشفى بس
    public static readonly string[] AdminActions = ActivityActions.StaffChanges;

    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var h = await _db.Hospitals.FindAsync(Hid);
        return View(new HospitalProfileVM
        {
            Name = h!.Name, Phone = h.Phone, Address = h.Address,
            Latitude = h.Latitude, Longitude = h.Longitude
        });
    }

    [HttpPost]
    public async Task<IActionResult> Profile(HospitalProfileVM vm)
    {
        if (!ModelState.IsValid) return View(vm);
        var h = await _db.Hospitals.FindAsync(Hid);
        h!.Name = vm.Name; h.Phone = vm.Phone; h.Address = vm.Address;
        h.Latitude = vm.Latitude!.Value; h.Longitude = vm.Longitude!.Value;
        await _db.SaveChangesAsync();
        await _log.LogAsync(User, "Updated hospital profile");
        TempData["Success"] = "Hospital profile saved.";
        return RedirectToAction(nameof(Profile));
    }

    public async Task<IActionResult> Staff()
    {
        var staff = await _db.Users.Where(u => u.HospitalId == Hid).OrderBy(u => u.FullName).ToListAsync();
        var roles = new Dictionary<string, string>();
        foreach (var u in staff) roles[u.Id] = string.Join(", ", (await _users.GetRolesAsync(u)).Select(r => Translator.T(Roles.Label(r))));
        ViewBag.Roles = roles;
        return View(staff);
    }

    [HttpGet]
    public IActionResult CreateStaff() => View(new StaffVM());

    [HttpPost]
    public async Task<IActionResult> CreateStaff(StaffVM vm)
    {
        if (!ModelState.IsValid) return View(vm);

        // مدير المستشفى يقدر يضيف Manager أو Staff بس
        if (vm.Role != Roles.Manager && vm.Role != Roles.Staff)
        {
            ModelState.AddModelError(nameof(vm.Role), "Invalid role.");
            return View(vm);
        }

        var user = new ApplicationUser
        {
            UserName = vm.Email, Email = vm.Email, FullName = vm.FullName,
            PhoneNumber = vm.Phone, EmailConfirmed = true, HospitalId = Hid, Gender = vm.Gender!.Value
        };
        var result = await _users.CreateAsync(user, vm.Password);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
            return View(vm);
        }
        await _users.AddToRoleAsync(user, vm.Role);
        await _log.LogAsync(User, "Added staff account", $"{vm.Email} ({vm.Role})");
        TempData["Success"] = "Staff account created.";
        return RedirectToAction(nameof(Staff));
    }

    [HttpPost]
    public async Task<IActionResult> ToggleStaff(string id)
    {
        var user = await _users.FindByIdAsync(id);
        // لازم يكون من نفس المستشفى (حماية)
        if (user == null || user.HospitalId != Hid) return NotFound();
        if (user.Id == User.GetUserId())
        {
            TempData["Error"] = "You cannot disable your own account.";
            return RedirectToAction(nameof(Staff));
        }
        user.IsActive = !user.IsActive;
        await _users.UpdateAsync(user);
        await _log.LogAsync(User, user.IsActive ? "Activated staff" : "Deactivated staff", user.Email);
        return RedirectToAction(nameof(Staff));
    }

    public async Task<IActionResult> Activity()
    {
        var logs = await _db.ActivityLogs.Where(a => a.HospitalId == Hid && AdminActions.Contains(a.Action))
            .OrderByDescending(a => a.CreatedAt).Take(200).ToListAsync();
        return View(logs);
    }

    // ---------- طلبات المتبرعين لتغيير بياناتهم الثابتة (فصيلة / تاريخ ميلاد / آخر تبرع) ----------
    // المتبرع يختار المستشفى، ومدير المستشفى هو اللي يراجع ويطبّق التغيير (أو يرفضه)
    public async Task<IActionResult> DonorRequests()
    {
        var list = await _db.DonorChangeRequests
            .Include(r => r.Donor).ThenInclude(d => d!.User)
            .Where(r => r.HospitalId == Hid)
            .OrderBy(r => r.Status == ChangeStatus.Pending ? 0 : 1).ThenByDescending(r => r.CreatedAt)
            .Take(200).ToListAsync();
        return View(list);
    }

    private Task<DonorChangeRequest?> PendingRequestAsync(int id) =>
        _db.DonorChangeRequests.Include(r => r.Donor).ThenInclude(d => d!.User)
            .FirstOrDefaultAsync(r => r.Id == id && r.HospitalId == Hid && r.Status == ChangeStatus.Pending);

    [HttpPost]
    public async Task<IActionResult> ApproveDonorRequest(int id, string? note)
    {
        var r = await PendingRequestAsync(id);
        if (r == null) { TempData["Error"] = "This request was already reviewed."; return RedirectToAction(nameof(DonorRequests)); }

        // مدير المستشفى بيوافق أو يرفض بس: القيمة اللي بتتطبق هي اللي المتبرع طلبها بالظبط، ومفيش تعديل عليها.
        // ولازم يكون فيه مستند إثبات مرفق (طلبات قديمة من غير مستند تتقبل بالرفض بس وتتبعت من جديد).
        if (string.IsNullOrEmpty(r.ProofFile))
        {
            TempData["Error"] = "This request has no supporting document, so it can't be approved. Reject it and ask the donor to send it again with a document.";
            return RedirectToAction(nameof(DonorRequests));
        }

        var donor = r.Donor!;
        var raw = r.NewValue;
        string applied;

        switch (r.Field)
        {
            case DonorField.BloodGroup:
                if (!Enum.TryParse<BloodGroup>(raw, out var bg) || !Enum.IsDefined(bg))
                { TempData["Error"] = "Choose a valid blood group."; return RedirectToAction(nameof(DonorRequests)); }
                donor.BloodGroup = bg;
                applied = bg.ToString();
                break;

            default:
                if (!DateTime.TryParseExact(raw, DonorChangeRequest.DateFormat, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var date))
                { TempData["Error"] = "Enter a valid date."; return RedirectToAction(nameof(DonorRequests)); }

                if (r.Field == DonorField.DateOfBirth)
                {
                    if (date > DateTime.Today || date < DateTime.Today.AddYears(-100) || !Donor.MeetsMinAge(date))
                    { TempData["Error"] = "A donor must be at least 18 years old."; return RedirectToAction(nameof(DonorRequests)); }
                    donor.DateOfBirth = date.Date;
                }
                else
                {
                    if (date.Date > DateTime.Today)
                    { TempData["Error"] = "The last donation date can't be in the future."; return RedirectToAction(nameof(DonorRequests)); }
                    donor.LastDonationDate = date.Date;
                }
                applied = date.ToString(DonorChangeRequest.DateFormat);
                break;
        }

        r.Status = ChangeStatus.Approved;
        r.FinalValue = applied;
        r.ReviewedAt = DateTime.UtcNow;
        r.ReviewedBy = User.GetFullName();
        r.ReviewNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        await _db.SaveChangesAsync();

        var hospitalName = (await _db.Hospitals.FindAsync(Hid))!.Name;
        await _log.LogAsync(User, "Approved donor change",
            $"{donor.User!.FullName}: {r.Field.Label()} {DonorChangeRequest.Show(r.Field, r.OldValue)} → {DonorChangeRequest.Show(r.Field, applied)}");
        await _notify.ToUserAsync(donor.UserId, $"Your change request was approved by {hospitalName}.", "/Donor/Profile");

        TempData["Success"] = "Change applied to the donor's profile.";
        return RedirectToAction(nameof(DonorRequests));
    }

    [HttpPost]
    public async Task<IActionResult> RejectDonorRequest(int id, string? note)
    {
        var r = await PendingRequestAsync(id);
        if (r == null) { TempData["Error"] = "This request was already reviewed."; return RedirectToAction(nameof(DonorRequests)); }

        r.Status = ChangeStatus.Rejected;
        r.ReviewedAt = DateTime.UtcNow;
        r.ReviewedBy = User.GetFullName();
        r.ReviewNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        await _db.SaveChangesAsync();

        var hospitalName = (await _db.Hospitals.FindAsync(Hid))!.Name;
        await _log.LogAsync(User, "Rejected donor change", $"{r.Donor!.User!.FullName}: {r.Field.Label()}");
        await _notify.ToUserAsync(r.Donor.UserId, $"Your change request was rejected by {hospitalName}. Open your profile for details.", "/Donor/Profile");

        TempData["Success"] = "Request rejected.";
        return RedirectToAction(nameof(DonorRequests));
    }
}
