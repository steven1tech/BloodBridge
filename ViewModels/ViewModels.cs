using System.ComponentModel.DataAnnotations;
using BloodBridge.Models;
using BloodBridge.Services;

namespace BloodBridge.ViewModels;

// ================= حسابات =================
public class LoginVM
{
    public string? ReturnUrl { get; set; }
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
    public bool RememberMe { get; set; }
}

public class RegisterDonorVM
{
    [Required, Display(Name = "Full name")] public string FullName { get; set; } = "";
    [Required, EmailAddress] public string Email { get; set; } = "";
    public string? Phone { get; set; }
    [Required] public Gender? Gender { get; set; }
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
    [Required, DataType(DataType.Password), Compare(nameof(Password))]
    [Display(Name = "Confirm password")] public string ConfirmPassword { get; set; } = "";
    [Display(Name = "Blood group")] public BloodGroup BloodGroup { get; set; }
    [Required, DataType(DataType.Date), Display(Name = "Date of birth")]
    public DateTime DateOfBirth { get; set; } = DateTime.Today.AddYears(-25);
    [DataType(DataType.Date), Display(Name = "Last donation date (if you donated before)")]
    public DateTime? LastDonationDate { get; set; }
    [Range(-90, 90)] public double? Latitude { get; set; }
    [Range(-180, 180)] public double? Longitude { get; set; }
}

// بيعمله الـ System Admin بس: مستشفى جديدة + حساب Hospital Admin بتاعها
public class CreateHospitalVM
{
    [Required, Display(Name = "Hospital name")] public string HospitalName { get; set; } = "";
    [Required, Display(Name = "License number")] public string LicenseNumber { get; set; } = "";
    [Required] public string Address { get; set; } = "";
    [Required, Range(-90, 90)] public double? Latitude { get; set; }
    [Required, Range(-180, 180)] public double? Longitude { get; set; }
    [Required, Display(Name = "Admin full name")] public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    [Required] public Gender? Gender { get; set; }
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
}

// إضافة Hospital Admin إضافي لمستشفى موجودة (برضه الـ System Admin بس)
public class AddHospitalAdminVM
{
    public int HospitalId { get; set; }
    [Required, Display(Name = "Admin full name")] public string FullName { get; set; } = "";
    [Required, EmailAddress] public string Email { get; set; } = "";
    public string? Phone { get; set; }
    [Required] public Gender? Gender { get; set; }
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
}

public class ProfileVM
{
    [Required, Display(Name = "Full name")] public string FullName { get; set; } = "";
    public string? Phone { get; set; }
}

// صفحة My profile: الفورم (Edit) + بيانات للعرض بس بيملاها الـ Controller
public class ProfilePageVM
{
    public ProfileVM Edit { get; set; } = new();
    public string Email { get; set; } = "";
    public Gender Gender { get; set; }                    // بيتحدد وقت إنشاء الحساب وملوش تعديل
    public string RoleKey { get; set; } = "";
    public string RoleLabel { get; set; } = "";
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? HospitalName { get; set; }
    public string? HospitalAddress { get; set; }
    public string? HospitalPhone { get; set; }
    public Donor? Donor { get; set; }
    public int DonationsCompleted { get; set; }
}

public class StaffVM
{
    [Required, Display(Name = "Full name")] public string FullName { get; set; } = "";
    [Required, EmailAddress] public string Email { get; set; } = "";
    public string? Phone { get; set; }
    [Required] public Gender? Gender { get; set; }
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
    [Required] public string Role { get; set; } = Roles.Staff;
}

public class HospitalProfileVM
{
    [Required, Display(Name = "Hospital name")] public string Name { get; set; } = "";
    public string? Phone { get; set; }
    [Required] public string Address { get; set; } = "";
    [Required, Range(-90, 90)] public double? Latitude { get; set; }
    [Required, Range(-180, 180)] public double? Longitude { get; set; }
}

// ================= المخزون والوحدات =================
public class StockCell
{
    public BloodGroup Group { get; set; }
    public BloodComponent Component { get; set; }
    public int Quantity { get; set; }
    public int ExpiringSoon { get; set; }
    public DateTime? NearestExpiry { get; set; }
}

public class AddUnitsVM
{
    [Display(Name = "Blood group")] public BloodGroup BloodGroup { get; set; }
    public BloodComponent Component { get; set; }
    [Range(1, 200)] public int Quantity { get; set; } = 1;
    [Range(50, 1000), Display(Name = "Volume per unit (ml)")] public int VolumeMl { get; set; } = 450;
    [Required, DataType(DataType.Date), Display(Name = "Collected on")] public DateTime CollectedAt { get; set; } = DateTime.Today;
    [Required, DataType(DataType.Date), Display(Name = "Expiry date")] public DateTime ExpiryDate { get; set; } = DateTime.Today.AddDays(35);
    [Display(Name = "Source / notes")] public string? Notes { get; set; }
}

public class InventoryIndexVM
{
    public List<StockCell> Stock { get; set; } = new();
    public List<BloodUnit> Units { get; set; } = new();       // الوحدات المتاحة
    public List<BloodUnit> Recent { get; set; } = new();      // آخر وحدات مستخدمة / منتهية / متخلص منها
    public List<InventoryUpdate> Pending { get; set; } = new();
    public int ExpiringSoon { get; set; }
    public int Expired { get; set; }
}

// ================= الطلبات =================
public class BloodRequestVM
{
    [Display(Name = "Blood group")] public BloodGroup BloodGroup { get; set; }
    public BloodComponent Component { get; set; }
    [Range(1, 100)] public int Quantity { get; set; } = 1;
    public Urgency Urgency { get; set; }
    public string? Reason { get; set; }
    [DataType(DataType.DateTime), Display(Name = "Required by")] public DateTime? RequiredBy { get; set; }
}

public class RequestDetailsVM
{
    public BloodRequest Request { get; set; } = null!;
    public double Lat { get; set; }
    public double Lng { get; set; }
    public int Needed { get; set; }      // الكمية اللي لسه محتاجة طلبات (بعد خصم اللي في الطريق)
    public List<HospitalMatch> Hospitals { get; set; } = new();
    public List<DonorMatch> Donors { get; set; } = new();
    public List<TransferRequest> Transfers { get; set; } = new();
    public List<DonationRequest> Donations { get; set; } = new();
}

public class SearchVM
{
    public BloodGroup Group { get; set; } = BloodGroup.OPos;
    public BloodComponent Component { get; set; } = BloodComponent.WholeBlood;
    public int Quantity { get; set; } = 1;
    public double MaxKm { get; set; } = 100;
    public bool Searched { get; set; }
    public double Lat { get; set; }
    public double Lng { get; set; }
    public List<HospitalMatch> Results { get; set; } = new();
}

// ================= المتبرع =================
// المتبرع بيعدّل بس: الإتاحة والعنوان والموقع. الفصيلة وتاريخ الميلاد وآخر تبرع بتتغير بطلب لمستشفى (DonorChangeVM)
public class DonorProfileVM
{
    [Display(Name = "Available to donate")] public bool IsAvailable { get; set; }
    public string? Address { get; set; }
    [Range(-90, 90)] public double? Latitude { get; set; }
    [Range(-180, 180)] public double? Longitude { get; set; }
}

// طلب تغيير بيانات ثابتة (فصيلة / تاريخ ميلاد / آخر تبرع) لمستشفى يختارها المتبرع
public class DonorChangeVM
{
    [Required] public DonorField? Field { get; set; }
    [Display(Name = "New blood group")] public BloodGroup? NewBloodGroup { get; set; }
    [DataType(DataType.Date), Display(Name = "New date")] public DateTime? NewDate { get; set; }
    [Required, Display(Name = "Hospital")] public int? HospitalId { get; set; }
    [StringLength(500)] public string? Reason { get; set; }
}

public record CaravanMatch(DonationCampaign Campaign, double DistanceKm, CampaignResponse? Response, bool CanJoin);

// ================= القوافل =================
public class CaravanVM
{
    [Required, StringLength(120)] public string Title { get; set; } = "";
    public string? Description { get; set; }
    [Required, DataType(DataType.DateTime), Display(Name = "Starts at")] public DateTime? StartsAt { get; set; }
    [DataType(DataType.DateTime), Display(Name = "Ends at")] public DateTime? EndsAt { get; set; }
    [Required, Display(Name = "Venue name")] public string LocationName { get; set; } = "";
    public string? Address { get; set; }
    [Required, Range(-90, 90)] public double? Latitude { get; set; }
    [Required, Range(-180, 180)] public double? Longitude { get; set; }
    [Range(1, 300), Display(Name = "Notify donors within (km)")] public int RadiusKm { get; set; } = 30;
    [Display(Name = "Target blood group")] public BloodGroup? TargetBloodGroup { get; set; }
}

public class CaravanDetailsVM
{
    public DonationCampaign Campaign { get; set; } = null!;
    public List<CampaignParticipation> Participants { get; set; } = new();
}

// ================= الداشبورد والتقارير =================
public record StatCard(string Label, string Value, string Color);

public class DashboardVM
{
    public string Title { get; set; } = "Dashboard";
    public List<StatCard> Cards { get; set; } = new();
    public List<StockCell> Stock { get; set; } = new();
    public List<BloodRequest> Requests { get; set; } = new();
    public List<ActivityLog> Activity { get; set; } = new();
    public List<BloodUnit> ExpiringUnits { get; set; } = new();
}

public class ReportVM
{
    public string Scope { get; set; } = "";
    public int? HospitalId { get; set; }
    public Dictionary<string, int> RequestsByStatus { get; set; } = new();
    public Dictionary<string, int> TransfersByStatus { get; set; } = new();
    public Dictionary<string, int> StockByComponent { get; set; } = new();
    public Dictionary<string, int> StockByGroup { get; set; } = new();
    public int CompletedDonations { get; set; }
    public int Caravans { get; set; }

    // v6.4: صفحة التقارير بقت حسب الدور
    public string Mode { get; set; } = "";                 // system | users | hospital | inventory
    public bool ShowRequestStats { get; set; }             // طلبات ونقل وتبرعات (الأدمن والمدير بس)
    public bool ShowStockStats { get; set; }               // مخزون (مفيش لمدير المستشفى)
    public int UsersTotal { get; set; }
    public int UsersActive { get; set; }
    public int UsersNewMonth { get; set; }
    public Dictionary<string, int> UsersByRole { get; set; } = new();
    public List<Hospital> Hospitals { get; set; } = new();  // للأدمن: تقرير لكل مستشفى
}

// ================= الأدمن =================
public record UserRow(ApplicationUser User, string RolesText);

public class UsersVM
{
    public string Filter { get; set; } = "all";
    public Dictionary<string, int> Counts { get; set; } = new();
    public List<UserRow> Users { get; set; } = new();
}

public class AdminHospitalVM
{
    public Hospital Hospital { get; set; } = null!;
    public List<UserRow> Staff { get; set; } = new();
    public List<StockCell> Stock { get; set; } = new();
    public int TotalUnits { get; set; }
    public int ExpiringSoon { get; set; }
    public int DonorsNearby { get; set; }
    public int CompletedDonations { get; set; }
    public int Caravans { get; set; }
    public List<BloodRequest> Requests { get; set; } = new();
    public List<TransferRequest> Transfers { get; set; } = new();
    public List<ActivityLog> Activity { get; set; } = new();
}


// ================= مجموعات المستخدمين (الناف + صفحة المستخدمين) =================
public static class UserGroups
{
    public static readonly (string Key, string Label, string Icon)[] All =
    {
        ("all", "All users", "bi-people"), ("admin", "System admins", "bi-shield-lock"), ("hospitaladmin", "Hospital admins", "bi-building"),
        ("manager", "Blood bank managers", "bi-person-check"), ("staff", "Blood bank staff", "bi-person-badge"),
        ("donor", "Donors", "bi-heart-pulse"), ("disabled", "Disabled", "bi-slash-circle")
    };
}

// اختيار الجنس (Male / Female) كأزرار: Name = اسم الحقل في الفورم (مثلاً "Gender" أو "Edit.Gender")
public record GenderPickerModel(string Name, Gender? Value);

// ================= داشبورد الـ System Admin =================
public record AdminHospitalRow(Hospital Hospital, int Units, int ExpiringSoon, int OpenRequests, int Staff);
public record RoleCount(string Key, string Label, string Icon, int Count);

public class AdminDashboardVM
{
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public int Donors { get; set; }
    public int ActiveHospitals { get; set; }
    public int UnitsInStock { get; set; }
    public int ExpiringSoon { get; set; }
    public int OpenRequests { get; set; }
    public int EmergencyRequests { get; set; }
    public int UrgentRequests { get; set; }
    public int TransfersInFlight { get; set; }
    public int UpcomingCaravans { get; set; }
    public int CompletedDonations { get; set; }
    public int NewMessages { get; set; }
    public List<RoleCount> Roles { get; set; } = new();
    public List<AdminHospitalRow> Hospitals { get; set; } = new();
    public Dictionary<BloodGroup, int> StockByGroup { get; set; } = new();
    public Dictionary<BloodComponent, int> StockByComponent { get; set; } = new();
    public List<ActivityLog> Activity { get; set; } = new();
}

// ================= داشبورد الـ Hospital Admin (موظفين وملف المستشفى بس، مفيش دم) =================
public class HospitalAdminDashboardVM
{
    public Hospital Hospital { get; set; } = null!;
    public int StaffTotal { get; set; }
    public int ActiveStaff { get; set; }
    public int DisabledStaff { get; set; }
    public int Managers { get; set; }
    public int StaffMembers { get; set; }
    public int PendingDonorRequests { get; set; }
    public List<UserRow> LatestStaff { get; set; } = new();
    public List<ActivityLog> Activity { get; set; } = new();
}


// ================= Contact us =================
public class ContactVM
{
    [Required, StringLength(100), Display(Name = "Your name")] public string Name { get; set; } = "";
    [Required, EmailAddress, StringLength(200), Display(Name = "Email")] public string Email { get; set; } = "";
    [Display(Name = "Topic")] public ContactTopic Topic { get; set; } = ContactTopic.General;
    [Required, StringLength(2000, MinimumLength = 10), Display(Name = "Message")] public string Message { get; set; } = "";
    public string? Website { get; set; }       // حقل مخفي (Honeypot): البوتات بتملاه والناس لا
}

public class MessagesVM
{
    public string Filter { get; set; } = "all";
    public Dictionary<string, int> Counts { get; set; } = new();
    public List<ContactMessage> Items { get; set; } = new();
}


// ================= اللاند بيدج =================
public class LandingVM
{
    public int Donors { get; set; }
    public int Hospitals { get; set; }
    public int Units { get; set; }
    public int Donations { get; set; }
}
