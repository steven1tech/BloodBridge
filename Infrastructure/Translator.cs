using System.Text.RegularExpressions;

namespace BloodBridge.Infrastructure;

// الترجمة: قاموس إنجليزي -> عربي.
// - جملة ثابتة: "Dashboard" -> "لوحة التحكم"
// - جملة فيها أرقام أو أسماء: "Invitation sent to {0} donors." بتتطابق مع "Invitation sent to 5 donors." وبتتترجم
public static class Translator
{
    private sealed record Pattern(Regex Regex, string Arabic, int Groups);

    private static readonly Dictionary<string, string> Exact = new(StringComparer.Ordinal);
    private static readonly List<Pattern> Patterns = new();

    static Translator()
    {
        foreach (var (en, ar) in Translations.All)
        {
            Exact[en] = ar;
            if (en.Contains("{0}"))
            {
                var rx = Regex.Replace(Regex.Escape(en), @"\\\{(\d+)\}", m => $"(?<g{m.Groups[1].Value}>.+?)");
                Patterns.Add(new Pattern(new Regex("^" + rx + "$", RegexOptions.Singleline | RegexOptions.Compiled), ar,
                    Regex.Matches(en, @"\{\d+\}").Count));
            }
        }
        // الأطول الأول، عشان الجملة الأدق تتطابق قبل الأعم
        Patterns.Sort((a, b) => b.Regex.ToString().Length.CompareTo(a.Regex.ToString().Length));
    }

    public static string T(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        return Language.IsArabic ? Translate(text, 0) : text;
    }

    public static string T(Enum value) => T(value.ToString());

    // قالب فيه {0} {1}: بنترجم القالب الأول وبعدين نملاه بالقيم (والقيم النصية بتتترجم كمان: اسم فصيلة، حالة...)
    public static string T(string template, params object?[] args)
    {
        var translated = T(template);
        if (args.Length == 0) return translated;

        var values = args.Select(a => a switch
        {
            null => "",
            Enum e => T(e),
            string s => T(s),
            IFormattable f => f.ToString(null, Language.CultureFor(Language.Current)),
            _ => a.ToString() ?? ""
        }).ToArray();

        return Regex.Replace(translated, @"\{(\d+)\}", m =>
        {
            var i = int.Parse(m.Groups[1].Value);
            return i < values.Length ? values[i] : m.Value;
        });
    }

    private static string Translate(string text, int depth)
    {
        if (Exact.TryGetValue(text, out var ar)) return ar;

        // نفس الجملة بس حواليها مسافات
        var trimmed = text.Trim();
        if (trimmed.Length != text.Length && trimmed.Length > 0)
            return text.Replace(trimmed, Translate(trimmed, depth + 1));

        if (depth < 2)
        {
            foreach (var p in Patterns)
            {
                var m = p.Regex.Match(text);
                if (!m.Success) continue;
                return Regex.Replace(p.Arabic, @"\{(\d+)\}", g =>
                {
                    var grp = m.Groups["g" + g.Groups[1].Value];
                    return grp.Success ? Translate(grp.Value, depth + 1) : g.Value;
                });
            }
        }
        return text;
    }
}
