using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using BloodBridge.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

// Contact us: متاحة لأي حد (حتى لو مش مسجل دخول، مثلاً مستشفى عايزة تنضم). الرسايل بتروح للـ System Admin.
[AllowAnonymous]
public class ContactController : Controller
{
    private readonly AppDbContext _db;
    private readonly NotificationService _notify;

    public ContactController(AppDbContext db, NotificationService notify)
    {
        _db = db; _notify = notify;
    }

    [HttpGet]
    public IActionResult Index(ContactTopic? topic)
    {
        var vm = new ContactVM { Topic = topic ?? ContactTopic.General };
        if (User.Identity?.IsAuthenticated == true)
        {
            vm.Name = User.GetFullName();
            vm.Email = User.Identity.Name ?? "";     // اسم المستخدم هو الإيميل
        }
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> Index(ContactVM vm, string? from)
    {
        var fromLanding = from == "landing";
        const string landingContact = "/#contact";

        // Honeypot: لو الحقل المخفي اتملا يبقى بوت. نتصرف كأن الرسالة اتبعتت من غير ما نحفظها.
        if (!string.IsNullOrWhiteSpace(vm.Website))
        {
            TempData["Success"] = "Thanks, your message was sent. The system admin will reply to you by email.";
            return fromLanding ? Redirect(landingContact) : RedirectToAction(nameof(Index));
        }

        if (!ModelState.IsValid)
        {
            if (!fromLanding) return View(vm);
            TempData["Error"] = "Please enter your name, a valid email and a message of at least 10 characters.";
            return Redirect(landingContact);
        }

        // حماية بسيطة من الإزعاج: 3 رسايل بس كل 10 دقايق لنفس الإيميل
        var email = vm.Email.Trim().ToLowerInvariant();
        var since = DateTime.UtcNow.AddMinutes(-10);
        if (await _db.ContactMessages.CountAsync(m => m.Email == email && m.CreatedAt >= since) >= 3)
        {
            if (fromLanding)
            {
                TempData["Error"] = "You've sent several messages in a row. Please wait a few minutes before sending another.";
                return Redirect(landingContact);
            }
            ModelState.AddModelError("", "You've sent several messages in a row. Please wait a few minutes before sending another.");
            return View(vm);
        }

        _db.ContactMessages.Add(new ContactMessage
        {
            UserId = User.Identity?.IsAuthenticated == true ? User.GetUserId() : null,
            Name = vm.Name.Trim(), Email = email, Topic = vm.Topic, Message = vm.Message.Trim()
        });
        await _db.SaveChangesAsync();
        await _notify.ToAdminsAsync($"New contact message from {vm.Name.Trim()}.", "/Admin/Messages");

        TempData["Success"] = "Thanks, your message was sent. The system admin will reply to you by email.";
        return fromLanding ? Redirect(landingContact) : RedirectToAction(nameof(Index));
    }
}
