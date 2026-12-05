using System.ComponentModel.DataAnnotations;

namespace BloodBridge.Models;

// البيانات الثابتة اللي المتبرع مبيقدرش يغيرها بنفسه: يبعت طلب لمستشفى، ومدير المستشفى هو اللي يراجع ويغيّر
public enum DonorField { BloodGroup, DateOfBirth, LastDonationDate }
public enum ChangeStatus { Pending, Approved, Rejected }

public class DonorChangeRequest
{
    public int Id { get; set; }

    public int DonorId { get; set; }
    public Donor? Donor { get; set; }

    // المستشفى اللي المتبرع اختارها تراجع الطلب (مدير المستشفى هو اللي بيقرر)
    public int HospitalId { get; set; }
    public Hospital? Hospital { get; set; }

    public DonorField Field { get; set; }

    // القيم متخزنة كنص: الفصيلة باسم الـ enum (APos)، والتواريخ yyyy-MM-dd
    [MaxLength(100)] public string OldValue { get; set; } = "";
    [MaxLength(100)] public string NewValue { get; set; } = "";
    [MaxLength(100)] public string? FinalValue { get; set; }     // القيمة اللي المستشفى طبّقتها فعلاً

    [MaxLength(500)] public string? Reason { get; set; }

    // مستند يثبت القيمة الجديدة (صورة أو PDF). بيتخزن برا wwwroot وبيتفتح بس عن طريق ProofsController بعد فحص الصلاحية
    [MaxLength(100)] public string? ProofFile { get; set; }
    [MaxLength(200)] public string? ProofName { get; set; }
    public ChangeStatus Status { get; set; } = ChangeStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
    [MaxLength(200)] public string? ReviewedBy { get; set; }
    [MaxLength(500)] public string? ReviewNote { get; set; }

    public const string DateFormat = "yyyy-MM-dd";

    // عرض القيمة للإنسان (فصيلة أو تاريخ)
    public static string Show(DonorField field, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "—";
        if (field == DonorField.BloodGroup)
            return Enum.TryParse<BloodGroup>(raw, out var g) ? g.Label() : raw;
        return DateTime.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d) ? d.ToString("dd MMM yyyy") : raw;
    }
}

public static class DonorFieldExtensions
{
    public static string Label(this DonorField f) => f switch
    {
        DonorField.BloodGroup => "Blood group",
        DonorField.DateOfBirth => "Date of birth",
        DonorField.LastDonationDate => "Last donation date",
        _ => f.ToString()
    };
    public static string Icon(this DonorField f) => f switch
    {
        DonorField.BloodGroup => "bi-droplet-half",
        DonorField.DateOfBirth => "bi-cake2",
        _ => "bi-calendar-check"
    };
    public static string Color(this ChangeStatus s) => s switch
    {
        ChangeStatus.Pending => "warning",
        ChangeStatus.Approved => "success",
        _ => "secondary"
    };
}
