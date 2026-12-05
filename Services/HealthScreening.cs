namespace BloodBridge.Services;

// سؤال في الفحص الصحي السريع: أي إجابة "نعم" = سبب مؤقت يمنع التبرع دلوقتي
public record ScreeningQuestion(string Key, string Group, string Icon, string Text, string Advice, string Short);

// الفحص الصحي المبدئي اللي بيظهر للمتبرع قبل ما يقبل طلب تبرع أو قافلة.
// ده فحص مبدئي بس، والقرار النهائي دايماً للفريق الطبي في بنك الدم.
// بنسجّل بس إن الفحص اتعدّى وإمتى (HealthCheckAt)، ومبنخزّنش الإجابات الصحية نفسها.
public static class HealthScreening
{
    public const string G1 = "How you feel today";
    public const string G2 = "Recent procedures";
    public const string G3 = "For women";
    public const string G4 = "Travel & previous donations";

    public static readonly ScreeningQuestion[] Questions =
    {
        new("cold", G1, "bi-thermometer-half",
            "Do you have a cold, flu, fever or sore throat right now?",
            "Please wait until you have fully recovered and have had no symptoms for a few days.",
            "Cold, flu or fever"),
        new("antibiotics", G1, "bi-capsule",
            "Are you taking antibiotics or being treated for an infection?",
            "Please wait until your treatment is finished and you have recovered.",
            "Antibiotics or infection treatment"),
        new("anemia", G1, "bi-droplet-half",
            "Have you been told you have anemia or low hemoglobin, or do you feel weak or dizzy today?",
            "Please get your hemoglobin checked and wait until you feel well before donating.",
            "Anemia, low hemoglobin or weakness"),

        new("surgery", G2, "bi-bandaid",
            "Have you had surgery in the last 6 months?",
            "Please wait until 6 months have passed since your surgery.",
            "Surgery in the last 6 months"),
        new("transfusion", G2, "bi-droplet",
            "Have you received a blood transfusion in the last 12 months?",
            "Please wait until 12 months have passed since your transfusion.",
            "Blood transfusion in the last 12 months"),
        new("bodyart", G2, "bi-brush",
            "Have you had a tattoo, piercing or cupping (hijama) in the last 6 months?",
            "Please wait until 6 months have passed since the procedure.",
            "Tattoo, piercing or cupping in the last 6 months"),

        new("pregnancy", G3, "bi-gender-female",
            "Are you pregnant, breastfeeding, or gave birth in the last 6 months? (women only)",
            "Please wait until you finish breastfeeding and 6 months after delivery.",
            "Pregnancy or breastfeeding"),

        new("malaria", G4, "bi-airplane",
            "Have you travelled to a malaria-risk area in the last 3 months?",
            "Please wait until 3 months have passed since you returned.",
            "Travel to a malaria-risk area"),
        new("donated", G4, "bi-calendar-check",
            "Have you donated blood anywhere recently? (in the last 90 days, or 120 days for women)",
            "Please wait until 90 days (120 days for women) have passed since your last donation.",
            "Recent blood donation"),
    };

    public static IEnumerable<string> Groups => Questions.Select(q => q.Group).Distinct();

    // الأسئلة اللي جاوب عليها "نعم" (مفاتيح مجهولة بتتتجاهل)
    public static List<ScreeningQuestion> Match(IEnumerable<string>? yesKeys)
    {
        var set = (yesKeys ?? Enumerable.Empty<string>()).ToHashSet();
        return Questions.Where(q => set.Contains(q.Key)).ToList();
    }

    public static List<ScreeningQuestion> FromCsv(string? csv) =>
        Match((csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
