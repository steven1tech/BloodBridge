using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

[Authorize]
public class NotificationsController : Controller
{
    private readonly AppDbContext _db;
    public NotificationsController(AppDbContext db) => _db = db;

    public async Task<IActionResult> Index()
    {
        var uid = User.GetUserId();
        var mine = _db.Notifications.Where(n => n.UserId == uid);
        // مدير المستشفى مبيشوفش أي إشعار دم (حتى لو فيه قديم في الداتا بيز)
        if (User.IsInRole(Roles.HospitalAdmin)) mine = NotificationService.WithoutBlood(mine);
        var list = await mine.OrderByDescending(n => n.CreatedAt).Take(100).ToListAsync();
        return View(list);
    }

    // بيعلّم الإشعار كمقروء ويفتح الرابط بتاعه
    [HttpPost]
    public async Task<IActionResult> Open(int id)
    {
        var uid = User.GetUserId();
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == uid);
        if (n == null) return NotFound();
        n.IsRead = true;
        await _db.SaveChangesAsync();
        return Url.IsLocalUrl(n.Url) ? Redirect(n.Url!) : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ReadAll()
    {
        var uid = User.GetUserId();
        var unread = await _db.Notifications.Where(n => n.UserId == uid && !n.IsRead).ToListAsync();
        unread.ForEach(n => n.IsRead = true);
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }
}
