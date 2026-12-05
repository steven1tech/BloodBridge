using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BloodBridge.Services;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

public class AccountController : Controller
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;

    public AccountController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, AppDbContext db, IWebHostEnvironment env)
    {
        _users = users; _signIn = signIn; _db = db; _env = env;
    }

    // ---------- Login / Logout ----------
    [HttpGet, AllowAnonymous]
    public IActionResult Login(string? returnUrl = null) => View(new LoginVM { ReturnUrl = returnUrl });

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> Login(LoginVM vm)
    {
        if (!ModelState.IsValid) return View(vm);

        var user = await _users.FindByEmailAsync(vm.Email);
        if (user == null || !user.IsActive)
        {
            ModelState.AddModelError("", "Invalid email or the account is disabled.");
            return View(vm);
        }

        // موظفين المستشفى مينفعش يدخلوا قبل ما الأدمن يوافق على المستشفى
        if (user.HospitalId != null)
        {
            var hospital = await _db.Hospitals.FindAsync(user.HospitalId);
            if (hospital == null || !hospital.IsVerified)
            {
                ModelState.AddModelError("", "Your hospital is suspended or not approved yet. Please contact the system administrator.");
                return View(vm);
            }
        }

        var result = await _signIn.PasswordSignInAsync(user, vm.Password, vm.RememberMe, lockoutOnFailure: true);   // قفل مؤقت بعد محاولات فاشلة كتير (حماية من تخمين الباسورد)
        if (result.IsLockedOut)
        {
            ModelState.AddModelError("", "Too many failed attempts. Please try again in a few minutes.");
            return View(vm);
        }
        if (!result.Succeeded)
        {
            ModelState.AddModelError("", "Invalid email or password.");
            return View(vm);
        }
        // رجّعه للصفحة اللي كان بيحاول يفتحها (لو الرابط محلي وآمن)
        if (!string.IsNullOrEmpty(vm.ReturnUrl) && Url.IsLocalUrl(vm.ReturnUrl))
            return LocalRedirect(vm.ReturnUrl);
        return RedirectToAction("Index", "Home");
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> Logout()
    {
        await _signIn.SignOutAsync();
        return Redirect("/");
    }

    // ---------- تسجيل متبرع ----------
    [HttpGet, AllowAnonymous]
    public IActionResult RegisterDonor() => View(new RegisterDonorVM());

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> RegisterDonor(RegisterDonorVM vm)
    {
        // لازم الاتنين مع بعض: خط العرض وخط الطول
        if ((vm.Latitude == null) != (vm.Longitude == null))
            ModelState.AddModelError(nameof(vm.Latitude), "Provide both latitude and longitude, or leave both empty.");
        if (vm.DateOfBirth > DateTime.Today || vm.DateOfBirth < DateTime.Today.AddYears(-100))
            ModelState.AddModelError(nameof(vm.DateOfBirth), "Please enter a valid date of birth.");
        else if (!Donor.MeetsMinAge(vm.DateOfBirth))
            ModelState.AddModelError(nameof(vm.DateOfBirth), "You must be at least 18 years old to register as a donor.");
        if (vm.LastDonationDate != null && vm.LastDonationDate.Value.Date > DateTime.Today)
            ModelState.AddModelError(nameof(vm.LastDonationDate), "The last donation date can't be in the future.");

        if (!ModelState.IsValid) return View(vm);

        var user = new ApplicationUser
        {
            UserName = vm.Email, Email = vm.Email, FullName = vm.FullName,
            PhoneNumber = vm.Phone, EmailConfirmed = true, Gender = vm.Gender!.Value
        };
        var result = await _users.CreateAsync(user, vm.Password);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
            return View(vm);
        }

        await _users.AddToRoleAsync(user, Roles.Donor);
        _db.Donors.Add(new Donor
        {
            UserId = user.Id, BloodGroup = vm.BloodGroup, Gender = vm.Gender!.Value, DateOfBirth = vm.DateOfBirth,
            LastDonationDate = vm.LastDonationDate?.Date,
            Latitude = vm.Latitude, Longitude = vm.Longitude
        });
        await _db.SaveChangesAsync();

        await _signIn.SignInAsync(user, isPersistent: false);
        return RedirectToAction("Index", "Donor");
    }

    // ---------- Profile ----------
    private async Task<ProfilePageVM> BuildProfileAsync(ApplicationUser user, ProfileVM? edit = null)
    {
        var role = (await _users.GetRolesAsync(user)).FirstOrDefault() ?? "";
        var vm = new ProfilePageVM
        {
            Edit = edit ?? new ProfileVM { FullName = user.FullName, Phone = user.PhoneNumber },
            Email = user.Email ?? "", Gender = user.Gender, RoleKey = role, RoleLabel = Roles.Label(role),
            IsActive = user.IsActive, CreatedAt = user.CreatedAt
        };

        if (user.HospitalId != null)
        {
            var h = await _db.Hospitals.FindAsync(user.HospitalId);
            vm.HospitalName = h?.Name; vm.HospitalAddress = h?.Address; vm.HospitalPhone = h?.Phone;
        }

        if (role == Roles.Donor)
        {
            vm.Donor = await _db.Donors.FirstOrDefaultAsync(d => d.UserId == user.Id);
            if (vm.Donor != null)
            {
                // كل تبرع اتسجّل: عن طريق طلب تبرع أو قافلة
                vm.DonationsCompleted =
                    await _db.DonationRequests.CountAsync(d => d.DonorId == vm.Donor.Id && d.Status == DonationStatus.Completed) +
                    await _db.CampaignParticipations.CountAsync(p => p.DonorId == vm.Donor.Id && p.Response == CampaignResponse.Attended);
            }
        }
        return vm;
    }

    [HttpGet, Authorize]
    public async Task<IActionResult> Profile() => View(await BuildProfileAsync((await _users.GetUserAsync(User))!));

    [HttpPost, Authorize]
    public async Task<IActionResult> Profile([Bind(Prefix = "Edit")] ProfileVM vm)
    {
        var user = (await _users.GetUserAsync(User))!;
        if (!ModelState.IsValid) return View(await BuildProfileAsync(user, vm));

        user.FullName = vm.FullName.Trim();
        user.PhoneNumber = vm.Phone;
        // النوع (Gender) ثابت: بيتحدد مرة واحدة وقت إنشاء الحساب ومبيتعدلش من هنا
        await _users.UpdateAsync(user);
        await _signIn.RefreshSignInAsync(user);   // يحدّث الاسم في الـ Cookie
        TempData["Success"] = "Profile updated.";
        return RedirectToAction(nameof(Profile));
    }

    // ---------- صورة البروفايل ----------
    private const long MaxAvatarBytes = 2 * 1024 * 1024;   // 2 ميجا

    // بنتأكد من نوع الصورة من أول بايتات في الملف (مش من الامتداد ولا الـ Content-Type لأنهم بيتزوّروا)
    private static async Task<string?> DetectImageExtensionAsync(IFormFile file)
    {
        var h = new byte[12];
        await using var s = file.OpenReadStream();
        var n = await s.ReadAsync(h.AsMemory(0, 12));
        if (n >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return ".jpg";
        if (n >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return ".png";
        if (n >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F' && h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P') return ".webp";
        return null;
    }

    private string AvatarFolder => Path.Combine(_env.WebRootPath, "uploads", "avatars");

    private void DeleteAvatarFile(string? webPath)
    {
        if (string.IsNullOrEmpty(webPath) || !webPath.StartsWith("/uploads/avatars/")) return;
        var file = Path.Combine(AvatarFolder, Path.GetFileName(webPath));
        try { if (System.IO.File.Exists(file)) System.IO.File.Delete(file); } catch { /* مش مشكلة لو الملف مش موجود */ }
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> UploadAvatar(IFormFile? avatar)
    {
        if (avatar == null || avatar.Length == 0)
        {
            TempData["Error"] = "Please choose a picture first.";
            return RedirectToAction(nameof(Profile));
        }
        if (avatar.Length > MaxAvatarBytes)
        {
            TempData["Error"] = "The picture is too large. The maximum size is 2 MB.";
            return RedirectToAction(nameof(Profile));
        }
        var ext = await DetectImageExtensionAsync(avatar);
        if (ext == null)
        {
            TempData["Error"] = "Only JPG, PNG or WEBP pictures are allowed.";
            return RedirectToAction(nameof(Profile));
        }

        var user = (await _users.GetUserAsync(User))!;
        Directory.CreateDirectory(AvatarFolder);
        var fileName = $"{user.Id}-{Guid.NewGuid():N}{ext}";
        await using (var fs = System.IO.File.Create(Path.Combine(AvatarFolder, fileName)))
            await avatar.CopyToAsync(fs);

        DeleteAvatarFile(user.AvatarPath);
        user.AvatarPath = "/uploads/avatars/" + fileName;
        await _users.UpdateAsync(user);
        await _signIn.RefreshSignInAsync(user);    // الصورة الجديدة تظهر في الـ Layout فوراً
        TempData["Success"] = "Profile picture updated.";
        return RedirectToAction(nameof(Profile));
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> RemoveAvatar()
    {
        var user = (await _users.GetUserAsync(User))!;
        DeleteAvatarFile(user.AvatarPath);
        user.AvatarPath = null;
        await _users.UpdateAsync(user);
        await _signIn.RefreshSignInAsync(user);
        TempData["Success"] = "Profile picture removed.";
        return RedirectToAction(nameof(Profile));
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> ChangePassword(string? currentPassword, string? newPassword, string? confirmPassword)
    {
        if (string.IsNullOrEmpty(currentPassword) || string.IsNullOrEmpty(newPassword))
            TempData["Error"] = "Please fill in all the password fields.";
        else if (newPassword != confirmPassword)
            TempData["Error"] = "The new password and its confirmation don't match.";
        else
        {
            var user = (await _users.GetUserAsync(User))!;
            var result = await _users.ChangePasswordAsync(user, currentPassword, newPassword);
            if (result.Succeeded)
            {
                await _signIn.RefreshSignInAsync(user);
                TempData["Success"] = "Password changed.";
            }
            else TempData["Error"] = string.Join(" ", result.Errors.Select(e => e.Description));
        }
        return RedirectToAction(nameof(Profile));
    }

    [AllowAnonymous]
    public IActionResult AccessDenied() => View();
}
