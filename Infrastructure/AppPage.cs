using System.Text.Json;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Razor;

namespace BloodBridge.Infrastructure;

// الصفحة الأساسية لكل الـ Views (متفعّلة من _ViewImports): بتدينا الدالة T() للترجمة
public abstract class AppPage<TModel> : RazorPage<TModel>
{
    public string T(string text) => Translator.T(text);
    public string T(string template, params object?[] args) => Translator.T(template, args);
    public string T(Enum value) => Translator.T(value);

    // نص مترجم جاهز للحط جوه <script> كـ JSON آمن
    public IHtmlContent J(string text) => new HtmlString(JsonSerializer.Serialize(Translator.T(text)));
    public IHtmlContent J(string template, params object?[] args) => new HtmlString(JsonSerializer.Serialize(Translator.T(template, args)));

    public bool IsAr => Language.IsArabic;
}
