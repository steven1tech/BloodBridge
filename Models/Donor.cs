using System.ComponentModel.DataAnnotations.Schema;

namespace BloodBridge.Models;

public class Donor
{
    // المدة اللي لازم تعدّي بين تبرع والتاني (بالأيام): 90 للرجل و 120 للسيدة
    public const int MaleCooldownDays = 90;
    public const int FemaleCooldownDays = 120;

    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    public BloodGroup BloodGroup { get; set; }

    // نسخة من نوع المستخدم (ApplicationUser.Gender) عشان حساب فترة الانتظار ميحتاجش Include للمستخدم في كل استعلام.
    // بتتحدث مع المستخدم عند التسجيل وعند تعديل الجنس من البروفايل.
    public Gender Gender { get; set; } = Gender.Male;

    public DateTime DateOfBirth { get; set; }
    public DateTime? LastDonationDate { get; set; }
    public bool IsAvailable { get; set; } = true;

    public string? Address { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    [NotMapped] public int CooldownDays => Gender == Gender.Female ? FemaleCooldownDays : MaleCooldownDays;

    public const int MinAge = 18;

    // العمر بالسنين الكاملة (بيراعي ميعاد عيد الميلاد بالظبط)
    public static int AgeOf(DateTime dob)
    {
        var today = DateTime.Today;
        var age = today.Year - dob.Year;
        if (dob.Date > today.AddYears(-age)) age--;
        return age;
    }
    public static bool MeetsMinAge(DateTime dob) => AgeOf(dob) >= MinAge;

    [NotMapped] public int Age => AgeOf(DateOfBirth);

    // أول يوم يقدر فيه يتبرع تاني
    [NotMapped]
    public DateTime? NextEligibleDate => LastDonationDate?.Date.AddDays(CooldownDays);

    // العدّاد: بينقص يوم بعد يوم لحد ما يوصل صفر
    [NotMapped]
    public int DaysUntilEligible => NextEligibleDate == null
        ? 0
        : Math.Max(0, (int)Math.Ceiling((NextEligibleDate.Value - DateTime.Today).TotalDays));

    [NotMapped] public bool InCooldown => DaysUntilEligible > 0;

    // نسبة اكتمال العدّاد 0..100 (بتستخدم في الدايرة)
    [NotMapped]
    public int CooldownProgress => LastDonationDate == null
        ? 100
        : Math.Clamp(100 - DaysUntilEligible * 100 / CooldownDays, 0, 100);

    // مؤهل دلوقتي: عمره 18-65 ومش في فترة الانتظار
    [NotMapped] public bool IsEligible => Age >= 18 && Age <= 65 && !InCooldown;

    // هل هيكون مؤهل في تاريخ معين (للقوافل المستقبلية)؟
    public bool EligibleOn(DateTime date) =>
        Age >= 18 && Age <= 65 &&
        (LastDonationDate == null || LastDonationDate.Value.Date.AddDays(CooldownDays) <= date.Date);
}
