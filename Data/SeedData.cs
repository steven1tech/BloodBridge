using BloodBridge.Models;
using BloodBridge.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Data;

// بيانات تجريبية بتتعمل مرة واحدة أول ما التطبيق يشتغل
public static class SeedData
{
    public static async Task InitializeAsync(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var roleMgr = sp.GetRequiredService<RoleManager<IdentityRole>>();
        var userMgr = sp.GetRequiredService<UserManager<ApplicationUser>>();

        // لو فيه Migrations بنطبقها. لو لسه معملتش واحدة، بننشئ الداتا بيز مباشرة من الـ Models
        if (db.Database.GetMigrations().Any()) await db.Database.MigrateAsync();
        else
        {
            await db.Database.EnsureCreatedAsync();
            // EnsureCreated مبيعدّلش جدول موجود: لو الداتا بيز اتعملت قبل ما نضيف HealthCheckAt، نضيف العمود هنا مرة واحدة
            await db.Database.ExecuteSqlRawAsync("IF COL_LENGTH('DonationRequests', 'HealthCheckAt') IS NULL ALTER TABLE DonationRequests ADD HealthCheckAt datetime2 NULL;");
            await db.Database.ExecuteSqlRawAsync("IF COL_LENGTH('CampaignParticipations', 'HealthCheckAt') IS NULL ALTER TABLE CampaignParticipations ADD HealthCheckAt datetime2 NULL;");
            // v6.4: نوع المستخدم + صورة البروفايل + نوع المتبرع (0 = Male، 1 = Female)
            await db.Database.ExecuteSqlRawAsync("IF COL_LENGTH('AspNetUsers', 'Gender') IS NULL ALTER TABLE AspNetUsers ADD Gender int NOT NULL CONSTRAINT DF_AspNetUsers_Gender DEFAULT 0;");
            await db.Database.ExecuteSqlRawAsync("IF COL_LENGTH('AspNetUsers', 'AvatarPath') IS NULL ALTER TABLE AspNetUsers ADD AvatarPath nvarchar(260) NULL;");
            await db.Database.ExecuteSqlRawAsync("IF COL_LENGTH('Donors', 'Gender') IS NULL ALTER TABLE Donors ADD Gender int NOT NULL CONSTRAINT DF_Donors_Gender DEFAULT 0;");
            // v6.5: جدول طلبات تغيير بيانات المتبرع + جدول رسايل Contact us (الـ enums متخزنة كنص زي باقي المشروع)
            await db.Database.ExecuteSqlRawAsync(@"IF OBJECT_ID(N'dbo.DonorChangeRequests', N'U') IS NULL
CREATE TABLE dbo.DonorChangeRequests (
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DonorChangeRequests PRIMARY KEY,
    DonorId int NOT NULL,
    HospitalId int NOT NULL,
    Field nvarchar(30) NOT NULL,
    OldValue nvarchar(100) NOT NULL,
    NewValue nvarchar(100) NOT NULL,
    FinalValue nvarchar(100) NULL,
    Reason nvarchar(500) NULL,
    Status nvarchar(20) NOT NULL,
    CreatedAt datetime2 NOT NULL,
    ReviewedAt datetime2 NULL,
    ReviewedBy nvarchar(200) NULL,
    ReviewNote nvarchar(500) NULL,
    CONSTRAINT FK_DonorChangeRequests_Donors_DonorId FOREIGN KEY (DonorId) REFERENCES dbo.Donors(Id),
    CONSTRAINT FK_DonorChangeRequests_Hospitals_HospitalId FOREIGN KEY (HospitalId) REFERENCES dbo.Hospitals(Id)
);");
            // v6.6: أسباب تأجيل التبرع + مستند إثبات طلب التغيير
            await db.Database.ExecuteSqlRawAsync("IF COL_LENGTH('DonationRequests', 'DeferralReasons') IS NULL ALTER TABLE DonationRequests ADD DeferralReasons nvarchar(200) NULL;");
            await db.Database.ExecuteSqlRawAsync("IF COL_LENGTH('CampaignParticipations', 'DeferralReasons') IS NULL ALTER TABLE CampaignParticipations ADD DeferralReasons nvarchar(200) NULL;");
            await db.Database.ExecuteSqlRawAsync(@"IF OBJECT_ID(N'dbo.ContactMessages', N'U') IS NULL
CREATE TABLE dbo.ContactMessages (
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ContactMessages PRIMARY KEY,
    UserId nvarchar(450) NULL,
    Name nvarchar(100) NOT NULL,
    Email nvarchar(200) NOT NULL,
    Topic nvarchar(30) NOT NULL,
    Message nvarchar(2000) NOT NULL,
    Status nvarchar(20) NOT NULL,
    CreatedAt datetime2 NOT NULL,
    HandledBy nvarchar(200) NULL,
    HandledAt datetime2 NULL
);");
            await db.Database.ExecuteSqlRawAsync("IF COL_LENGTH('DonorChangeRequests', 'ProofFile') IS NULL ALTER TABLE DonorChangeRequests ADD ProofFile nvarchar(100) NULL;");
            await db.Database.ExecuteSqlRawAsync("IF COL_LENGTH('DonorChangeRequests', 'ProofName') IS NULL ALTER TABLE DonorChangeRequests ADD ProofName nvarchar(200) NULL;");
        }

        foreach (var role in Roles.All)
            if (!await roleMgr.RoleExistsAsync(role))
                await roleMgr.CreateAsync(new IdentityRole(role));

        if (await userMgr.FindByEmailAsync("admin@bloodbridge.test") == null)
            await CreateUser(userMgr, "admin@bloodbridge.test", "System Admin", "Admin@123", Roles.Admin);

        // مدير المستشفى ملوش علاقة بالدم: نمسح أي إشعار دم قديم كان اتبعتله قبل ما نفصله (بيتنفذ كل تشغيل وآمن لو مفيش حاجة)
        var hospAdminRoleId = await db.Roles.Where(r => r.Name == Roles.HospitalAdmin).Select(r => r.Id).FirstOrDefaultAsync();
        if (hospAdminRoleId != null)
        {
            var oldBlood = await NotificationService.ForHospitalAdminBloodNoise(db.Notifications
                    .Where(n => db.UserRoles.Any(ur => ur.UserId == n.UserId && ur.RoleId == hospAdminRoleId)))
                .ToListAsync();
            if (oldBlood.Count > 0) { db.Notifications.RemoveRange(oldBlood); await db.SaveChangesAsync(); }
        }

        if (await db.Hospitals.AnyAsync()) return;

        var today = DateTime.Today;

        // مستشفيات تجريبية (إحداثيات تقريبية)
        var hospitals = new[]
        {
            new Hospital { Name = "Minya University Hospital", LicenseNumber = "LIC-001", Address = "Minya", Latitude = 28.1099, Longitude = 30.7503, IsVerified = true, Phone = "0862000001" },
            new Hospital { Name = "Minya General Hospital",    LicenseNumber = "LIC-002", Address = "Minya", Latitude = 28.0871, Longitude = 30.7618, IsVerified = true, Phone = "0862000002" },
            new Hospital { Name = "Assiut University Hospital", LicenseNumber = "LIC-003", Address = "Assiut", Latitude = 27.1809, Longitude = 31.1837, IsVerified = true, Phone = "0882000003" },
            new Hospital { Name = "Beni Suef University Hospital", LicenseNumber = "LIC-004", Address = "Beni Suef", Latitude = 29.0661, Longitude = 31.0994, IsVerified = true, Phone = "0822000004" },
            new Hospital { Name = "Kasr Alainy Hospital",      LicenseNumber = "LIC-005", Address = "Cairo", Latitude = 30.0307, Longitude = 31.2297, IsVerified = true, Phone = "0222000005" },
            new Hospital { Name = "Suspended Demo Hospital",      LicenseNumber = "LIC-006", Address = "Mallawi", Latitude = 27.7310, Longitude = 30.8410, IsVerified = false },
        };
        db.Hospitals.AddRange(hospitals);
        await db.SaveChangesAsync();

        var groups = Enum.GetValues<BloodGroup>();
        var comps = Enum.GetValues<BloodComponent>();
        for (int i = 0; i < hospitals.Length; i++)
        {
            var h = hospitals[i];
            var n = i + 1;
            await CreateUser(userMgr, $"hospital{n}.admin@bloodbridge.test", $"{h.Name} Admin", "Pass@123", Roles.HospitalAdmin, h.Id);
            await CreateUser(userMgr, $"hospital{n}.manager@bloodbridge.test", $"{h.Name} Manager", "Pass@123", Roles.Manager, h.Id);
            await CreateUser(userMgr, $"hospital{n}.staff@bloodbridge.test", $"{h.Name} Staff", "Pass@123", Roles.Staff, h.Id);

            // وحدات دم تجريبية: كل وحدة ليها تاريخ سحب وصلاحية (بعضها قرب يخلص عشان نجرّب التحذير)
            for (int c = 0; c < comps.Length; c++)
            {
                var shelf = comps[c].ShelfLifeDays();
                for (int g = 0; g < groups.Length; g++)
                {
                    var qty = (n * 5 + g * 3 + c * 4) % 12;   // 0..11 وحدة
                    for (int k = 0; k < qty; k++)
                    {
                        var ago = (k * 7 + g * 3 + n) % shelf;           // من 0 لـ shelf-1 يوم فاتت
                        var collected = today.AddDays(-ago);
                        db.BloodUnits.Add(new BloodUnit
                        {
                            UnitNumber = UnitService.NewUnitNumber(), HospitalId = h.Id,
                            BloodGroup = groups[g], Component = comps[c], VolumeMl = comps[c].DefaultVolumeMl(),
                            CollectedAt = collected, ExpiryDate = collected.AddDays(shelf),
                            Status = UnitStatus.Available, Notes = "Seed data"
                        });
                    }
                }
            }
        }
        await db.SaveChangesAsync();

        // متبرعين تجريبيين حوالين المنيا (اتنين منهم عندهم تبرع قريب عشان نجرّب عدّاد الـ 90 يوم)
        var donors = new (string Name, BloodGroup G, double Lat, double Lng, int? DaysSinceDonation, Gender Sex)[]
        {
            ("Mafde Ashak",  BloodGroup.OPos,  28.1150, 30.7550, null, Gender.Male),
            ("Mona Hassan",  BloodGroup.APos,  28.0950, 30.7700, 30,   Gender.Female),
            ("Omar Khaled",  BloodGroup.ONeg,  28.1300, 30.7400, 100,  Gender.Male),
            ("Sara Ibrahim", BloodGroup.BPos,  28.0800, 30.7900, 75,   Gender.Female),   // 75 يوم: لسه في فترة الـ 120 يوم للسيدات
            ("Youssef Adel", BloodGroup.ABPos, 28.1000, 30.7300, null, Gender.Male),
            ("Nada Mostafa", BloodGroup.OPos,  27.1900, 31.1900, null, Gender.Female),
        };
        for (int i = 0; i < donors.Length; i++)
        {
            var d = donors[i];
            var user = await CreateUser(userMgr, $"donor{i + 1}@bloodbridge.test", d.Name, "Pass@123", Roles.Donor, null, d.Sex);
            db.Donors.Add(new Donor
            {
                UserId = user.Id, BloodGroup = d.G, Gender = d.Sex, DateOfBirth = today.AddYears(-(25 + i * 3)),
                LastDonationDate = d.DaysSinceDonation == null ? null : today.AddDays(-d.DaysSinceDonation.Value),
                Latitude = d.Lat, Longitude = d.Lng, Address = "Sample address", IsAvailable = true
            });
        }
        await db.SaveChangesAsync();

        // قافلة تجريبية من مستشفى المنيا الجامعي
        db.Campaigns.Add(new DonationCampaign
        {
            HospitalId = hospitals[0].Id, Title = "Minya Corniche donation day",
            Description = "Walk-in donation caravan. Bring your ID. Light snacks provided.",
            StartsAt = today.AddDays(7).AddHours(10), EndsAt = today.AddDays(7).AddHours(16),
            LocationName = "Minya Corniche", Address = "Nile Corniche, Minya",
            Latitude = 28.1020, Longitude = 30.7440, RadiusKm = 30, CreatedBy = "Seed"
        });
        await db.SaveChangesAsync();
    }

    private static async Task<ApplicationUser> CreateUser(UserManager<ApplicationUser> um, string email,
        string name, string password, string role, int? hospitalId = null, Gender gender = Gender.Male)
    {
        var user = new ApplicationUser
        {
            UserName = email, Email = email, FullName = name,
            EmailConfirmed = true, HospitalId = hospitalId, Gender = gender
        };
        var result = await um.CreateAsync(user, password);
        if (!result.Succeeded)
            throw new Exception("Seed failed: " + string.Join(", ", result.Errors.Select(e => e.Description)));
        await um.AddToRoleAsync(user, role);
        return user;
    }
}
