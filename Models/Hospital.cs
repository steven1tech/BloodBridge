namespace BloodBridge.Models;

public class Hospital
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string LicenseNumber { get; set; } = "";
    public string? Phone { get; set; }
    public string Address { get; set; } = "";

    // الموقع الجغرافي (بنستخدمه في حساب المسافة)
    public double Latitude { get; set; }
    public double Longitude { get; set; }

    // الأدمن لازم يوافق على المستشفى قبل ما تشتغل
    public bool IsVerified { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<ApplicationUser> Users { get; set; } = new();
    public List<BloodUnit> Units { get; set; } = new();
}
