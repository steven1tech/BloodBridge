using Microsoft.AspNetCore.Identity;

namespace BloodBridge.Models;

// المستخدم: بيرث من IdentityUser (Email, PasswordHash, PhoneNumber ... جاهزين)
public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public Gender Gender { get; set; } = Gender.Male;
    public string? AvatarPath { get; set; }          // مسار صورة البروفايل تحت wwwroot (مثلاً /uploads/avatars/xxx.jpg)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // موظفي المستشفى / بنك الدم بس هم اللي عندهم HospitalId
    public int? HospitalId { get; set; }
    public Hospital? Hospital { get; set; }
}
