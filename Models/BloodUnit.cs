using System.ComponentModel.DataAnnotations.Schema;

namespace BloodBridge.Models;

// كيس / وحدة دم واحدة. المخزون = عدد الوحدات المتاحة (مش رقم بنعدله بإيدينا)
public class BloodUnit
{
    public int Id { get; set; }
    public string UnitNumber { get; set; } = "";         // رقم الكيس: BU-1A2B3C4D

    public int HospitalId { get; set; }
    public Hospital? Hospital { get; set; }

    public BloodGroup BloodGroup { get; set; }
    public BloodComponent Component { get; set; }
    public int VolumeMl { get; set; }

    public DateTime CollectedAt { get; set; }
    public DateTime ExpiryDate { get; set; }
    public UnitStatus Status { get; set; } = UnitStatus.Available;

    public int? DonorId { get; set; }                     // مصدر الوحدة لو جت من متبرع
    public Donor? Donor { get; set; }
    public int? TransferRequestId { get; set; }           // لو اتنقلت من مستشفى لمستشفى
    public TransferRequest? TransferRequest { get; set; }

    public string? Notes { get; set; }
    public bool ExpiryAlerted { get; set; }               // اتبعت تحذير الانتهاء قبل كده
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [NotMapped] public int DaysLeft => (int)(ExpiryDate.Date - DateTime.Today).TotalDays;
    [NotMapped] public bool IsExpired => ExpiryDate.Date < DateTime.Today;
    // موجودة فعلاً عند المستشفى: متاحة وصلاحيتها سارية، أو في الطريق لمستشفى تانية
    [NotMapped] public bool InHand => (Status == UnitStatus.Available && !IsExpired) || Status == UnitStatus.InTransit;
    [NotMapped] public bool IsExpiringSoon => !IsExpired && DaysLeft <= Component.WarnDays();
}

// دفعة وحدات بيضيفها الـ Staff وتستنى موافقة الـ Manager
public class InventoryUpdate
{
    public int Id { get; set; }
    public int HospitalId { get; set; }
    public BloodGroup BloodGroup { get; set; }
    public BloodComponent Component { get; set; }
    public int Quantity { get; set; }
    public int VolumeMl { get; set; }
    public DateTime CollectedAt { get; set; }
    public DateTime ExpiryDate { get; set; }
    public string? Notes { get; set; }
    public UpdateStatus Status { get; set; } = UpdateStatus.Pending;
    public string RequestedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
