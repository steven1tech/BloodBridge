using System.ComponentModel.DataAnnotations.Schema;

namespace BloodBridge.Models;

// طلب دم من مستشفى
public class BloodRequest
{
    public int Id { get; set; }
    public int HospitalId { get; set; }
    public Hospital? Hospital { get; set; }

    public BloodGroup BloodGroup { get; set; }
    public BloodComponent Component { get; set; }
    public int Quantity { get; set; }
    public int FulfilledQuantity { get; set; }
    public Urgency Urgency { get; set; }
    public RequestStatus Status { get; set; } = RequestStatus.Pending;
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // الموعد النهائي: بعده الطلب بينتهي لوحده، وبيظهر عداد تنازلي، وبيترتب بيه للمتبرعين
    public DateTime? RequiredBy { get; set; }

    // مين عمل الطلب ومين راجعه
    public string RequestedBy { get; set; } = "";
    public string? RequestedById { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? RejectReason { get; set; }

    [NotMapped] public int Remaining => Math.Max(0, Quantity - FulfilledQuantity);
    [NotMapped] public bool IsOpen => Status == RequestStatus.Pending || Status == RequestStatus.PartiallyFulfilled;
    [NotMapped] public bool IsOverdue => IsOpen && RequiredBy != null && RequiredBy < DateTime.Now;
}

// مستشفى تانية بتوافق توفّر كمية من الدم للطلب ده
public class TransferRequest
{
    public int Id { get; set; }
    public int BloodRequestId { get; set; }
    public BloodRequest? BloodRequest { get; set; }
    public int SupplyingHospitalId { get; set; }
    public Hospital? SupplyingHospital { get; set; }

    public int Quantity { get; set; }
    public double DistanceKm { get; set; }
    public TransferStatus Status { get; set; } = TransferStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

// طلب تبرع مبعوت من المستشفى لمتبرع
public class DonationRequest
{
    public int Id { get; set; }
    public int BloodRequestId { get; set; }
    public BloodRequest? BloodRequest { get; set; }
    public int DonorId { get; set; }
    public Donor? Donor { get; set; }

    public DonationStatus Status { get; set; } = DonationStatus.Pending;
    public double DistanceKm { get; set; }
    public DateTime? HealthCheckAt { get; set; }            // المتبرع عدّى الفحص الصحي المبدئي وقت القبول
    // لو الفحص الصحي لقى سبب مؤقت يمنع التبرع: مفاتيح الأسباب (cold,antibiotics...) عشان المستشفى تعرف إنه مش تكاسل
    [System.ComponentModel.DataAnnotations.MaxLength(200)] public string? DeferralReasons { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}
