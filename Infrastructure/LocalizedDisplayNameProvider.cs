using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace BloodBridge.Infrastructure;

// أسماء الحقول (Labels) بتتترجم لوحدها: [Display(Name="Full name")] أو اسم الخاصية نفسها
public class LocalizedDisplayNameProvider : IDisplayMetadataProvider
{
    public void CreateDisplayMetadata(DisplayMetadataProviderContext context)
    {
        if (context.Key.MetadataKind != ModelMetadataKind.Property) return;

        var display = context.Attributes.OfType<DisplayAttribute>().FirstOrDefault();
        var name = display?.Name ?? Humanize(context.Key.Name ?? "");
        context.DisplayMetadata.DisplayName = () => Translator.T(name);
    }

    // "FullName" -> "Full name"
    private static string Humanize(string name) =>
        string.IsNullOrEmpty(name) ? name : Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariantFirstUpper();
}

internal static class StringExt
{
    public static string ToLowerInvariantFirstUpper(this string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var lower = s.ToLowerInvariant();
        return char.ToUpperInvariant(lower[0]) + lower[1..];
    }
}
