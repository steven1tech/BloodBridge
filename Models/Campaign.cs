using System.ComponentModel.DataAnnotations.Schema;

namespace BloodBridge.Models;

// قافلة تبرع: event بيعمله الـ Manager بموعد ومكان، وبيوصل إشعار للمتبرعين في المنطقة
public class DonationCampaign
{
    public int Id { get; set; }
    public int HospitalId { get; set; }
    public Hospital? Hospital { get; set; }

    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }

    public string LocationName { get; set; } = "";
    public string? Address { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public int RadiusKm { get; set; } = 30;                  // المنطقة اللي هنبعت لمتبرعيها
    public BloodGroup? TargetBloodGroup { get; set; }        // null = كل الفصائل

    public CampaignStatus Status { get; set; } = CampaignStatus.Scheduled;
    public int NotifiedCount { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<CampaignParticipation> Participants { get; set; } = new();

    [NotMapped] public bool IsUpcoming => Status == CampaignStatus.Scheduled && (EndsAt ?? StartsAt.AddHours(8)) > DateTime.Now;
}

public class CampaignParticipation
{
    public int Id { get; set; }
    public int CampaignId { get; set; }
    public DonationCampaign? Campaign { get; set; }
    public int DonorId { get; set; }
    public Donor? Donor { get; set; }

    public CampaignResponse Response { get; set; } = CampaignResponse.Notified;
    public double DistanceKm { get; set; }
    public DateTime? HealthCheckAt { get; set; }            // المتبرع عدّى الفحص الصحي المبدئي وقت الرد بـ "جاي"
    [System.ComponentModel.DataAnnotations.MaxLength(200)] public string? DeferralReasons { get; set; }   // سبب طبي مؤقت منعه من الانضمام
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RespondedAt { get; set; }
}
