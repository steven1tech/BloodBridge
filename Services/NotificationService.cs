using BloodBridge.Data;
using BloodBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Services;

public class NotificationService
{
    private readonly AppDbContext _db;
    public NotificationService(AppDbContext db) => _db = db;

    // روابط الدم: مدير المستشفى (HospitalAdmin) ملوش صلاحية عليها، فأي إشعار بيشاور عليها مبيظهرلهوش
    public static IQueryable<Notification> ForHospitalAdminBloodNoise(IQueryable<Notification> q) =>
        q.Where(n => n.Url != null && (
            n.Url.StartsWith("/Inventory") || n.Url.StartsWith("/Requests") || n.Url.StartsWith("/Transfers") ||
            n.Url.StartsWith("/Donations") || n.Url.StartsWith("/Caravans") || n.Url.StartsWith("/Search") ||
            n.Url.StartsWith("/Reports")));

    // العكس: الإشعارات اللي مسموح لمدير المستشفى يشوفها (من غير إشعارات الدم)
    public static IQueryable<Notification> WithoutBlood(IQueryable<Notification> q) =>
        q.Where(n => n.Url == null || !(
            n.Url.StartsWith("/Inventory") || n.Url.StartsWith("/Requests") || n.Url.StartsWith("/Transfers") ||
            n.Url.StartsWith("/Donations") || n.Url.StartsWith("/Caravans") || n.Url.StartsWith("/Search") ||
            n.Url.StartsWith("/Reports")));

    public async Task ToUserAsync(string userId, string message, string? url = null)
    {
        _db.Notifications.Add(new Notification { UserId = userId, Message = message, Url = url });
        await _db.SaveChangesAsync();
    }

    // إشعار لعدد كبير من المستخدمين مرة واحدة (مثلاً كل المتبرعين في منطقة)
    public async Task ToUsersAsync(IEnumerable<string> userIds, string message, string? url = null)
    {
        foreach (var id in userIds.Distinct())
            _db.Notifications.Add(new Notification { UserId = id, Message = message, Url = url });
        await _db.SaveChangesAsync();
    }

    // إشعار لكل العاملين في بنك الدم بالمستشفى (Manager + Staff). مدير المستشفى (HospitalAdmin)
    // ملوش علاقة بالدم، فمبيوصلوش إشعارات الدم غير لو includeAdmins = true (زي إشعار الموافقة على المستشفى).
    public async Task ToHospitalAsync(int hospitalId, string message, string? url = null, bool includeAdmins = false)
    {
        var adminRoleId = includeAdmins ? null
            : await _db.Roles.Where(r => r.Name == Roles.HospitalAdmin).Select(r => r.Id).FirstOrDefaultAsync();

        var userIds = await _db.Users
            .Where(u => u.HospitalId == hospitalId && u.IsActive
                     && (adminRoleId == null || !_db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == adminRoleId)))
            .Select(u => u.Id).ToListAsync();
        await ToUsersAsync(userIds, message, url);
    }

    // إشعار لمديري المستشفى (HospitalAdmin) بس: لطلبات المتبرعين وغيرها من حاجات الإدارة اللي ملهاش علاقة بالدم
    public async Task ToHospitalAdminsAsync(int hospitalId, string message, string? url = null)
    {
        var roleId = await _db.Roles.Where(r => r.Name == Roles.HospitalAdmin).Select(r => r.Id).FirstOrDefaultAsync();
        if (roleId == null) return;
        var userIds = await _db.Users
            .Where(u => u.HospitalId == hospitalId && u.IsActive
                     && _db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == roleId))
            .Select(u => u.Id).ToListAsync();
        await ToUsersAsync(userIds, message, url);
    }

    // إشعار لكل الـ System Admins (رسايل Contact us)
    public async Task ToAdminsAsync(string message, string? url = null)
    {
        var roleId = await _db.Roles.Where(r => r.Name == Roles.Admin).Select(r => r.Id).FirstOrDefaultAsync();
        if (roleId == null) return;
        var userIds = await _db.Users
            .Where(u => u.IsActive && _db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == roleId))
            .Select(u => u.Id).ToListAsync();
        await ToUsersAsync(userIds, message, url);
    }

    // إشعار للـ Managers بس في المستشفى
    public async Task ToManagersAsync(int hospitalId, string message, string? url = null)
    {
        var roleId = await _db.Roles.Where(r => r.Name == Roles.Manager).Select(r => r.Id).FirstOrDefaultAsync();
        if (roleId == null) return;

        var userIds = await _db.Users
            .Where(u => u.HospitalId == hospitalId && u.IsActive
                     && _db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == roleId))
            .Select(u => u.Id).ToListAsync();
        await ToUsersAsync(userIds, message, url);
    }
}
