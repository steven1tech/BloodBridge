using System.Globalization;

namespace BloodBridge.Infrastructure;

// اللغة الحالية للطلب (عربي / إنجليزي). بنخزنها في AsyncLocal عشان أي كود (Controller أو View) يعرفها.
public static class Language
{
    public const string CookieName = "bb_lang";
    private static readonly AsyncLocal<string?> _current = new();

    public static string Current
    {
        get => _current.Value ?? "en";
        set => _current.Value = value == "ar" ? "ar" : "en";
    }

    public static bool IsArabic => Current == "ar";
    public static string Dir => IsArabic ? "rtl" : "ltr";

    // الأولوية: الكوكي اللي اختاره المستخدم، وبعدين لغة المتصفح، وبعدين الإنجليزي
    public static string Detect(HttpContext ctx)
    {
        var cookie = ctx.Request.Cookies[CookieName];
        if (cookie == "ar" || cookie == "en") return cookie;

        var header = ctx.Request.Headers.AcceptLanguage.ToString();
        return header.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en";
    }

    // ثقافة التواريخ: الشهور والأيام بالعربي، لكن الأرقام والفاصلة العشرية تفضل زي ما هي (مهم للإحداثيات)
    private static readonly CultureInfo ArabicDates = BuildArabicDates();

    private static CultureInfo BuildArabicDates()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        try
        {
            var dtf = (DateTimeFormatInfo)new CultureInfo("ar-EG").DateTimeFormat.Clone();
            if (dtf.Calendar is UmAlQuraCalendar || dtf.Calendar is HijriCalendar)
            {
                try { dtf.Calendar = new GregorianCalendar(); } catch (ArgumentOutOfRangeException) { }
            }
            culture.DateTimeFormat = dtf;
        }
        catch (CultureNotFoundException) { }
        return culture;
    }

    public static CultureInfo CultureFor(string lang) => lang == "ar" ? ArabicDates : CultureInfo.InvariantCulture;
}
