using BloodBridge.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Hospital> Hospitals => Set<Hospital>();
    public DbSet<Donor> Donors => Set<Donor>();
    public DbSet<BloodUnit> BloodUnits => Set<BloodUnit>();
    public DbSet<InventoryUpdate> InventoryUpdates => Set<InventoryUpdate>();
    public DbSet<BloodRequest> BloodRequests => Set<BloodRequest>();
    public DbSet<TransferRequest> TransferRequests => Set<TransferRequest>();
    public DbSet<DonationRequest> DonationRequests => Set<DonationRequest>();
    public DbSet<DonationCampaign> Campaigns => Set<DonationCampaign>();
    public DbSet<CampaignParticipation> CampaignParticipations => Set<CampaignParticipation>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<DonorChangeRequest> DonorChangeRequests => Set<DonorChangeRequest>();
    public DbSet<ContactMessage> ContactMessages => Set<ContactMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<Hospital>().HasIndex(h => h.LicenseNumber).IsUnique();
        b.Entity<Donor>().HasIndex(d => d.UserId).IsUnique();
        b.Entity<BloodUnit>().HasIndex(u => u.UnitNumber).IsUnique();
        b.Entity<BloodUnit>().HasIndex(u => new { u.HospitalId, u.Status, u.BloodGroup, u.Component });
        b.Entity<CampaignParticipation>().HasIndex(p => new { p.CampaignId, p.DonorId }).IsUnique();

        // تحويل الـ enums لنص في الداتا بيز عشان تتقري بسهولة
        b.Entity<BloodUnit>().Property(x => x.BloodGroup).HasConversion<string>().HasMaxLength(10);
        b.Entity<BloodUnit>().Property(x => x.Component).HasConversion<string>().HasMaxLength(20);
        b.Entity<BloodUnit>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<InventoryUpdate>().Property(x => x.BloodGroup).HasConversion<string>().HasMaxLength(10);
        b.Entity<InventoryUpdate>().Property(x => x.Component).HasConversion<string>().HasMaxLength(20);
        b.Entity<InventoryUpdate>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<Donor>().Property(x => x.BloodGroup).HasConversion<string>().HasMaxLength(10);
        b.Entity<BloodRequest>().Property(x => x.BloodGroup).HasConversion<string>().HasMaxLength(10);
        b.Entity<BloodRequest>().Property(x => x.Component).HasConversion<string>().HasMaxLength(20);
        b.Entity<BloodRequest>().Property(x => x.Urgency).HasConversion<string>().HasMaxLength(20);
        b.Entity<BloodRequest>().Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        b.Entity<TransferRequest>().Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        b.Entity<DonationRequest>().Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        b.Entity<DonationCampaign>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<DonationCampaign>().Property(x => x.TargetBloodGroup).HasConversion<string>().HasMaxLength(10);
        b.Entity<CampaignParticipation>().Property(x => x.Response).HasConversion<string>().HasMaxLength(20);

        b.Entity<DonorChangeRequest>().Property(x => x.Field).HasConversion<string>().HasMaxLength(30);
        b.Entity<DonorChangeRequest>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<ContactMessage>().Property(x => x.Topic).HasConversion<string>().HasMaxLength(30);
        b.Entity<ContactMessage>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);

        // نمنع الـ cascade delete على جداولنا (بيعمل مشاكل multiple cascade paths في SQL Server)
        foreach (var fk in b.Model.GetEntityTypes()
                     .Where(e => e.ClrType.Namespace == "BloodBridge.Models")
                     .SelectMany(e => e.GetForeignKeys()))
        {
            fk.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }
}
