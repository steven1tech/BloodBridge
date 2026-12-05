using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using BloodBridge.Data;
using BloodBridge.Infrastructure;
using BloodBridge.Models;
using BloodBridge.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

// نفس الفاصلة العشرية (.) لكل المستخدمين عشان إحداثيات الخريطة متتلخبطش
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);

// MVC + حماية CSRF على كل POST
builder.Services.AddControllersWithViews(o =>
{
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    o.ModelMetadataDetailsProviders.Add(new LocalizedDisplayNameProvider());   // أسماء الحقول بالعربي/الإنجليزي
});

// قاعدة البيانات (Code First)
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// Identity: تسجيل الدخول + الأدوار
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(o =>
{
    o.Password.RequiredLength = 6;
    o.Password.RequireDigit = true;
    o.Password.RequireUppercase = false;
    o.Password.RequireNonAlphanumeric = false;
    o.User.RequireUniqueEmail = true;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// بنضيف HospitalId و FullName جوه الـ Cookie
builder.Services.AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, AppClaimsFactory>();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/AccessDenied";

    // نحتفظ بفحص Identity الأصلي (Security Stamp) ونضيف عليه فحصنا:
    // لو الأدمن عطّل المستخدم أو أوقف المستشفى، الجلسة الحالية تنتهي فوراً (مش بس عند الدخول الجديد)
    var identityValidator = o.Events.OnValidatePrincipal;
    o.Events.OnValidatePrincipal = async ctx =>
    {
        if (identityValidator != null) await identityValidator(ctx);
        if (ctx.Principal == null) return;

        var userId = ctx.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var state = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsActive, HospitalOk = u.Hospital == null || u.Hospital.IsVerified })
            .FirstOrDefaultAsync();

        if (state == null || !state.IsActive || !state.HospitalOk)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    };
});

// خدماتنا
builder.Services.AddScoped<UnitService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<NearbySearchService>();
builder.Services.AddScoped<ActivityLogger>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddHostedService<ExpiryWatcher>();   // تحذيرات الصلاحية وإنهاء الطلبات المتأخرة

var app = builder.Build();

// إنشاء الداتا بيز + البيانات التجريبية
using (var scope = app.Services.CreateScope())
{
    await SeedData.InitializeAsync(scope.ServiceProvider);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// صفحة 404 / 403 شكلها مظبوط بدل الصفحة البيضاء
app.UseStatusCodePagesWithReExecute("/Home/Status", "?code={0}");

app.UseHttpsRedirection();
app.UseStaticFiles();

// اللغة الحالية + ثقافة التواريخ (شهور وأيام بالعربي) لكل طلب
app.Use(async (ctx, next) =>
{
    var lang = Language.Detect(ctx);
    Language.Current = lang;
    var culture = Language.CultureFor(lang);
    CultureInfo.CurrentCulture = culture;
    CultureInfo.CurrentUICulture = culture;
    await next();
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
