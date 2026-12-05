using BloodBridge.Data;
using BloodBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Services;

// خدمة بتشتغل في الخلفية كل 30 دقيقة:
// 1) تقفل الوحدات اللي صلاحيتها خلصت  2) تحذّر من الوحدات اللي قربت تخلص
// 3) تنهي الطلبات اللي عدّى موعدها (Required by)  4) تقفل القوافل اللي انتهت
public class ExpiryWatcher : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ExpiryWatcher> _log;

    public ExpiryWatcher(IServiceScopeFactory scopes, ILogger<ExpiryWatcher> log)
    {
        _scopes = scopes; _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(10), ct); } catch (OperationCanceledException) { return; }

        while (!ct.IsCancellationRequested)
        {
            try { await RunOnceAsync(); }
            catch (Exception ex) { _log.LogError(ex, "Expiry check failed"); }

            try { await Task.Delay(TimeSpan.FromMinutes(30), ct); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task RunOnceAsync()
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notify = scope.ServiceProvider.GetRequiredService<NotificationService>();
        var today = DateTime.Today;
        var now = DateTime.Now;

        // 1) وحدات انتهت صلاحيتها
        var expired = await db.BloodUnits
            .Where(u => u.Status == UnitStatus.Available && u.ExpiryDate < today).ToListAsync();
        foreach (var u in expired) u.Status = UnitStatus.Expired;
        await db.SaveChangesAsync();
        foreach (var g in expired.GroupBy(u => u.HospitalId))
            await notify.ToManagersAsync(g.Key, $"{g.Count()} blood unit(s) expired and were removed from available stock.", "/Inventory");

        // 2) وحدات قربت تخلص (مرة واحدة لكل وحدة)
        var soon = await db.BloodUnits
            .Where(u => u.Status == UnitStatus.Available && u.ExpiryDate >= today && !u.ExpiryAlerted
                     && u.ExpiryDate <= today.AddDays(30))
            .ToListAsync();
        var warn = soon.Where(u => u.ExpiryDate.Date <= today.AddDays(u.Component.WarnDays())).ToList();
        foreach (var u in warn) u.ExpiryAlerted = true;
        await db.SaveChangesAsync();
        foreach (var g in warn.GroupBy(u => u.HospitalId))
            await notify.ToHospitalAsync(g.Key, $"{g.Count()} blood unit(s) will expire soon. Use or transfer them first.", "/Inventory");

        // 3) طلبات عدّى موعدها
        var late = await db.BloodRequests
            .Where(r => (r.Status == RequestStatus.Pending || r.Status == RequestStatus.PartiallyFulfilled)
                     && r.RequiredBy != null && r.RequiredBy < now)
            .ToListAsync();
        foreach (var r in late) r.Status = RequestStatus.Expired;
        await db.SaveChangesAsync();
        foreach (var r in late)
            await notify.ToHospitalAsync(r.HospitalId, $"Request #{r.Id} passed its required-by time and was closed.", $"/Requests/Details/{r.Id}");

        // 4) قوافل انتهت
        var campaigns = await db.Campaigns.Where(c => c.Status == CampaignStatus.Scheduled).ToListAsync();
        foreach (var c in campaigns.Where(c => (c.EndsAt ?? c.StartsAt.AddHours(8)) < now))
            c.Status = CampaignStatus.Completed;
        await db.SaveChangesAsync();
    }
}
