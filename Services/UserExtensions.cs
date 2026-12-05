using System.Security.Claims;
using BloodBridge.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace BloodBridge.Services;

// دوال صغيرة بتسهّل قراءة بيانات المستخدم الحالي من الـ Cookie
public static class UserExtensions
{
    public static int? GetHospitalId(this ClaimsPrincipal user)
    {
        var value = user.FindFirst("HospitalId")?.Value;
        return int.TryParse(value, out var id) ? id : null;
    }

    public static string GetUserId(this ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    public static string GetFullName(this ClaimsPrincipal user) =>
        user.FindFirst("FullName")?.Value ?? user.Identity?.Name ?? "";

    // رابط صورة البروفايل (null = مفيش صورة، بنعرض الحروف الأولى)
    public static string? GetAvatarUrl(this ClaimsPrincipal user)
    {
        var v = user.FindFirst("AvatarPath")?.Value;
        return string.IsNullOrEmpty(v) ? null : v;
    }
}

// بيضيف FullName و HospitalId كـ Claims وقت تسجيل الدخول
public class AppClaimsFactory : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>
{
    public AppClaimsFactory(UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles,
        IOptions<IdentityOptions> options) : base(users, roles, options) { }

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim("FullName", user.FullName));
        if (user.HospitalId != null)
            identity.AddClaim(new Claim("HospitalId", user.HospitalId.Value.ToString()));
        if (!string.IsNullOrEmpty(user.AvatarPath))
            identity.AddClaim(new Claim("AvatarPath", user.AvatarPath));
        return identity;
    }
}
