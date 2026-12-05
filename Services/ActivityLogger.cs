using System.Security.Claims;
using BloodBridge.Data;
using BloodBridge.Models;

namespace BloodBridge.Services;

// بيسجّل العمليات المهمة في Activity Log
// أحداث الموظفين وملف المستشفى (مدير المستشفى بيشوف دي بس، ومفيهاش أي حاجة عن الدم)
public static class ActivityActions
{
    public static readonly string[] StaffChanges =
    {
        "Added staff account", "Activated staff", "Deactivated staff", "Updated hospital profile", "Added hospital admin",
        "Approved donor change", "Rejected donor change"
    };
}

public class ActivityLogger
{
    private readonly AppDbContext _db;
    public ActivityLogger(AppDbContext db) => _db = db;

    public async Task LogAsync(ClaimsPrincipal user, string action, string? details = null)
    {
        _db.ActivityLogs.Add(new ActivityLog
        {
            UserName = user.GetFullName(),
            HospitalId = user.GetHospitalId(),
            Action = action,
            Details = details
        });
        await _db.SaveChangesAsync();
    }
}
