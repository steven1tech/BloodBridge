using BloodBridge.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace BloodBridge.Controllers;

// تبديل اللغة: بيحفظ الاختيار في كوكي ويرجّعك لنفس الصفحة
public class LanguageController : Controller
{
    [HttpGet]
    public IActionResult Set(string lang, string? returnUrl)
    {
        lang = lang == "ar" ? "ar" : "en";
        Response.Cookies.Append(Language.CookieName, lang, new CookieOptions
        {
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            HttpOnly = false
        });
        return LocalRedirect(!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
    }
}
