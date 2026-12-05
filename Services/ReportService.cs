using BloodBridge.Data;
using BloodBridge.Models;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Services;

// الفترة اللي التقرير بيغطيها
public enum ReportPeriod { Month, Year, All }

// بيطلّع تقارير Excel (كل قسم في Sheet لوحده). كل دور بياخد تقرير مناسب له:
//   Admin        → SystemReportAsync (النظام كله) + HospitalReportAsync (لكل مستشفى)
//   HospitalAdmin→ UsersReportAsync  (موظفين مستشفاه والتغييرات فيهم)
//   Manager      → HospitalReportAsync (مستخدمين + قوافل + دم + طلبات + نقل + تبرعات) + InventoryReportAsync
//   Staff        → InventoryReportAsync (كل الدم اللي عند المستشفى)
public class ReportService
{
    private readonly AppDbContext _db;
    public ReportService(AppDbContext db) => _db = db;

    public const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static DateTime? SinceOf(ReportPeriod p) => p switch
    {
        ReportPeriod.Month => DateTime.UtcNow.AddMonths(-1),
        ReportPeriod.Year => DateTime.UtcNow.AddYears(-1),
        _ => null
    };

    public static string PeriodLabel(ReportPeriod p) => p switch
    {
        ReportPeriod.Month => "Last 30 days",
        ReportPeriod.Year => "Last 12 months",
        _ => "All time"
    };

    // أسباب التأجيل كنص مقروء (من مفاتيح الفحص الصحي)
    private static string Reasons(string? csv) =>
        string.Join("; ", HealthScreening.FromCsv(csv).Select(q => q.Short));

    private static string Slug(string name, string fallback)
    {
        var slug = new string(name.Where(char.IsLetterOrDigit).ToArray());
        return slug.Length == 0 ? fallback : slug;
    }

    private async Task<Dictionary<string, string>> RoleLabelsAsync()
    {
        var rows = await (from ur in _db.UserRoles join r in _db.Roles on ur.RoleId equals r.Id
                          select new { ur.UserId, r.Name }).ToListAsync();
        return rows.GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => Roles.Label(x.Name!))));
    }

    // =====================================================================
    // 1) تقرير النظام كله (System Admin)
    // =====================================================================
    public async Task<(byte[] Bytes, string FileName)> SystemReportAsync(ReportPeriod period)
    {
        var since = SinceOf(period);
        var today = DateTime.Today;

        var hospitals = await _db.Hospitals.OrderBy(h => h.Name).ToListAsync();
        var users = await _db.Users.Include(u => u.Hospital).OrderBy(u => u.FullName).ToListAsync();
        var roleOf = await RoleLabelsAsync();
        var donorCount = await _db.Donors.CountAsync();

        var stock = (await _db.BloodUnits.Where(u => u.Status == UnitStatus.Available).ToListAsync())
            .Where(u => !u.IsExpired).ToList();

        var requests = await _db.BloodRequests.Include(r => r.Hospital)
            .Where(r => since == null || r.CreatedAt >= since).OrderByDescending(r => r.CreatedAt).ToListAsync();
        var transfers = await _db.TransferRequests
            .Include(t => t.BloodRequest).ThenInclude(r => r!.Hospital).Include(t => t.SupplyingHospital)
            .Where(t => since == null || t.CreatedAt >= since).OrderByDescending(t => t.CreatedAt).ToListAsync();
        var donations = await _db.DonationRequests
            .Include(d => d.BloodRequest).ThenInclude(r => r!.Hospital).Include(d => d.Donor).ThenInclude(x => x!.User)
            .Where(d => since == null || d.CreatedAt >= since).OrderByDescending(d => d.CreatedAt).ToListAsync();
        var campaigns = await _db.Campaigns.Include(c => c.Hospital).Include(c => c.Participants)
            .Where(c => since == null || c.StartsAt >= since).OrderByDescending(c => c.StartsAt).ToListAsync();

        string RoleOf(string id) => roleOf.TryGetValue(id, out var r) ? r : "";
        int UsersWith(string role) => users.Count(u => RoleOf(u.Id).Contains(Roles.Label(role)));

        using var wb = new XLWorkbook();

        // ---------- Overview ----------
        Sheet(wb, "Overview", new[] { "Item", "Value" }, new List<object?[]>
        {
            new object?[] { "Report", "System report" },
            new object?[] { "Period", PeriodLabel(period) },
            new object?[] { "Generated (UTC)", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") },
            new object?[] { "", "" },
            new object?[] { "Hospitals (total)", hospitals.Count },
            new object?[] { "Hospitals (active)", hospitals.Count(h => h.IsVerified) },
            new object?[] { "Hospitals (suspended)", hospitals.Count(h => !h.IsVerified) },
            new object?[] { "", "" },
            new object?[] { "Users (total)", users.Count },
            new object?[] { "Users (active)", users.Count(u => u.IsActive) },
            new object?[] { "System admins", UsersWith(Roles.Admin) },
            new object?[] { "Hospital admins", UsersWith(Roles.HospitalAdmin) },
            new object?[] { "Blood bank managers", UsersWith(Roles.Manager) },
            new object?[] { "Blood bank staff", UsersWith(Roles.Staff) },
            new object?[] { "Donors", donorCount },
            new object?[] { "New users in period", users.Count(u => since == null || u.CreatedAt >= since) },
            new object?[] { "", "" },
            new object?[] { "Units in stock (now)", stock.Count },
            new object?[] { "Units expiring soon (now)", stock.Count(u => u.IsExpiringSoon) },
            new object?[] { "", "" },
            new object?[] { "Blood requests (period)", requests.Count },
            new object?[] { "Transfers (period)", transfers.Count },
            new object?[] { "Transfers received (period)", transfers.Count(t => t.Status == TransferStatus.Received) },
            new object?[] { "Donor invitations (period)", donations.Count },
            new object?[] { "Donations completed (period)", donations.Count(d => d.Status == DonationStatus.Completed) },
            new object?[] { "Caravans (period)", campaigns.Count },
        });

        // ---------- Hospitals ----------
        Sheet(wb, "Hospitals",
            new[] { "Hospital", "Status", "Address", "Phone", "Users", "Units in stock", "Expiring soon", "Open requests",
                    "Transfers supplied", "Transfers received", "Donations completed", "Caravans" },
            hospitals.Select(h => new object?[]
            {
                h.Name, h.IsVerified ? "Active" : "Suspended", h.Address, h.Phone,
                users.Count(u => u.HospitalId == h.Id),
                stock.Count(u => u.HospitalId == h.Id),
                stock.Count(u => u.HospitalId == h.Id && u.IsExpiringSoon),
                requests.Count(r => r.HospitalId == h.Id && r.IsOpen),
                transfers.Count(t => t.SupplyingHospitalId == h.Id),
                transfers.Count(t => t.BloodRequest!.HospitalId == h.Id),
                donations.Count(d => d.BloodRequest!.HospitalId == h.Id && d.Status == DonationStatus.Completed),
                campaigns.Count(c => c.HospitalId == h.Id)
            }).ToList());

        // ---------- Users ----------
        Sheet(wb, "Users", new[] { "Name", "Email", "Phone", "Role", "Gender", "Hospital", "Active", "Created (UTC)" },
            users.Select(u => new object?[] { u.FullName, u.Email, u.PhoneNumber, RoleOf(u.Id), u.Gender.ToString(),
                u.Hospital?.Name, u.IsActive ? "Yes" : "No", u.CreatedAt }).ToList());

        // ---------- Transactions ----------
        Sheet(wb, "Transfers",
            new[] { "#", "From (supplier)", "To (requester)", "Component", "Blood group", "Units", "Distance (km)", "Status", "Created (UTC)" },
            transfers.Select(t => new object?[] { t.Id, t.SupplyingHospital!.Name, t.BloodRequest!.Hospital!.Name,
                t.BloodRequest.Component.Label(), t.BloodRequest.BloodGroup.Label(), t.Quantity, t.DistanceKm,
                t.Status.ToString(), t.CreatedAt }).ToList());

        Sheet(wb, "Requests",
            new[] { "#", "Hospital", "Component", "Blood group", "Quantity", "Fulfilled", "Urgency", "Status", "Required by", "Created (UTC)" },
            requests.Select(r => new object?[] { r.Id, r.Hospital!.Name, r.Component.Label(), r.BloodGroup.Label(), r.Quantity,
                r.FulfilledQuantity, r.Urgency.ToString(), r.Status.Label(), r.RequiredBy, r.CreatedAt }).ToList());

        Sheet(wb, "Donations",
            new[] { "Hospital", "Donor", "Blood group", "Request #", "Status", "Temporary medical reason", "Created (UTC)", "Completed (UTC)" },
            donations.Select(d => new object?[] { d.BloodRequest!.Hospital!.Name, d.Donor!.User!.FullName, d.Donor.BloodGroup.Label(),
                d.BloodRequestId, d.Status.ToString(), Reasons(d.DeferralReasons), d.CreatedAt, d.CompletedAt }).ToList());

        Sheet(wb, "Caravans",
            new[] { "Hospital", "Title", "Starts", "Venue", "Target group", "Status", "Notified", "Going", "Attended", "Deferred (medical)" },
            campaigns.Select(c => new object?[] { c.Hospital!.Name, c.Title, c.StartsAt, c.LocationName,
                c.TargetBloodGroup?.Label() ?? "All", c.Status.ToString(), c.NotifiedCount,
                c.Participants.Count(p => p.Response == CampaignResponse.Going),
                c.Participants.Count(p => p.Response == CampaignResponse.Attended),
                c.Participants.Count(p => p.Response == CampaignResponse.Deferred) }).ToList());

        return (ToBytes(wb), $"system-report-{today:yyyy-MM-dd}.xlsx");
    }

    // =====================================================================
    // 2) تقرير مستشفى كامل (Manager لمستشفاه / Admin لأي مستشفى)
    //    مستخدمين وأدوارهم + قوافل + وحدات وفصائل + طلبات + نقل (طلبنا/وصلنا) + تبرعات
    // =====================================================================
    public async Task<(byte[] Bytes, string FileName)> HospitalReportAsync(int hospitalId, ReportPeriod period = ReportPeriod.All)
    {
        var h = await _db.Hospitals.FirstAsync(x => x.Id == hospitalId);
        var today = DateTime.Today;
        var since = SinceOf(period);

        var units = await LoadUnitsAsync(hospitalId);
        var requests = await _db.BloodRequests.Where(r => r.HospitalId == hospitalId && (since == null || r.CreatedAt >= since))
            .OrderByDescending(r => r.CreatedAt).ToListAsync();
        var transfers = await _db.TransferRequests
            .Include(t => t.BloodRequest).ThenInclude(r => r!.Hospital)
            .Include(t => t.SupplyingHospital)
            .Where(t => (t.SupplyingHospitalId == hospitalId || t.BloodRequest!.HospitalId == hospitalId) && (since == null || t.CreatedAt >= since))
            .OrderByDescending(t => t.CreatedAt).ToListAsync();
        var donations = await _db.DonationRequests
            .Include(d => d.BloodRequest).Include(d => d.Donor).ThenInclude(x => x!.User)
            .Where(d => d.BloodRequest!.HospitalId == hospitalId && (since == null || d.CreatedAt >= since))
            .OrderByDescending(d => d.CreatedAt).ToListAsync();
        var campaigns = await _db.Campaigns.Include(c => c.Participants)
            .Where(c => c.HospitalId == hospitalId && (since == null || c.StartsAt >= since))
            .OrderByDescending(c => c.StartsAt).ToListAsync();

        var staff = await _db.Users.Where(u => u.HospitalId == hospitalId).OrderBy(u => u.FullName).ToListAsync();
        var roleOf = await RoleLabelsAsync();

        var available = units.Where(u => u.Status == UnitStatus.Available && !u.IsExpired).ToList();

        using var wb = new XLWorkbook();

        Sheet(wb, "Summary", new[] { "Item", "Value" }, new List<object?[]>
        {
            new object?[] { "Hospital", h.Name },
            new object?[] { "License number", h.LicenseNumber },
            new object?[] { "Address", h.Address },
            new object?[] { "Phone", h.Phone },
            new object?[] { "Location (lat, lng)", $"{h.Latitude:0.0000}, {h.Longitude:0.0000}" },
            new object?[] { "Status", h.IsVerified ? "Active" : "Suspended" },
            new object?[] { "Period", PeriodLabel(period) },
            new object?[] { "Report generated (UTC)", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") },
            new object?[] { "", "" },
            new object?[] { "Users", staff.Count },
            new object?[] { "Available units (now)", available.Count },
            new object?[] { "Units expiring soon (now)", available.Count(u => u.IsExpiringSoon) },
            new object?[] { "Expired units", units.Count(u => u.Status == UnitStatus.Expired) },
            new object?[] { "", "" },
            new object?[] { "Blood requests (period)", requests.Count },
            new object?[] { "Open blood requests", requests.Count(r => r.IsOpen) },
            new object?[] { "Requests awaiting approval", requests.Count(r => r.Status == RequestStatus.PendingApproval) },
            new object?[] { "Transfers we requested (period)", transfers.Count(t => t.BloodRequest!.HospitalId == hospitalId) },
            new object?[] { "Transfers requested from us (period)", transfers.Count(t => t.SupplyingHospitalId == hospitalId) },
            new object?[] { "Donor invitations (period)", donations.Count },
            new object?[] { "Completed donations (period)", donations.Count(d => d.Status == DonationStatus.Completed) },
            new object?[] { "Caravans (period)", campaigns.Count },
        });

        Sheet(wb, "Users", new[] { "Name", "Role", "Email", "Phone", "Gender", "Active", "Created (UTC)" },
            staff.Select(u => new object?[] { u.FullName, roleOf.TryGetValue(u.Id, out var r) ? r : "", u.Email, u.PhoneNumber,
                u.Gender.ToString(), u.IsActive ? "Yes" : "No", u.CreatedAt }).ToList());

        Sheet(wb, "Caravans",
            new[] { "Title", "Starts", "Venue", "Radius (km)", "Target group", "Status", "Notified", "Going", "Attended", "Deferred (medical)" },
            campaigns.Select(c => new object?[] { c.Title, c.StartsAt, c.LocationName, c.RadiusKm,
                c.TargetBloodGroup?.Label() ?? "All", c.Status.ToString(), c.NotifiedCount,
                c.Participants.Count(p => p.Response == CampaignResponse.Going),
                c.Participants.Count(p => p.Response == CampaignResponse.Attended),
                c.Participants.Count(p => p.Response == CampaignResponse.Deferred) }).ToList());

        Sheet(wb, "Stock", StockHeaders, StockRows(available));
        Sheet(wb, "Units", UnitHeaders, UnitRows(units));

        Sheet(wb, "Requests",
            new[] { "#", "Component", "Blood group", "Quantity", "Fulfilled", "Urgency", "Status", "Required by", "Requested by", "Reviewed by", "Created (UTC)", "Reason" },
            requests.Select(r => new object?[] { r.Id, r.Component.Label(), r.BloodGroup.Label(), r.Quantity, r.FulfilledQuantity,
                r.Urgency.ToString(), r.Status.Label(), r.RequiredBy, r.RequestedBy, r.ReviewedBy, r.CreatedAt, r.Reason }).ToList());

        Sheet(wb, "Transfers",
            new[] { "#", "Direction", "From", "To", "Component", "Blood group", "Units", "Distance (km)", "Status", "Created (UTC)" },
            transfers.Select(t => new object?[] { t.Id,
                t.SupplyingHospitalId == hospitalId ? "Requested from us (we supply)" : "We requested (we receive)",
                t.SupplyingHospital!.Name, t.BloodRequest!.Hospital!.Name, t.BloodRequest.Component.Label(),
                t.BloodRequest.BloodGroup.Label(), t.Quantity, t.DistanceKm, t.Status.ToString(), t.CreatedAt }).ToList());

        Sheet(wb, "Donations",
            new[] { "Donor", "Blood group", "Request #", "Distance (km)", "Status", "Health check", "Temporary medical reason", "Created (UTC)", "Completed (UTC)" },
            donations.Select(d => new object?[] { d.Donor!.User!.FullName, d.Donor.BloodGroup.Label(), d.BloodRequestId,
                d.DistanceKm, d.Status.ToString(), d.HealthCheckAt != null ? "Passed" : "", Reasons(d.DeferralReasons), d.CreatedAt, d.CompletedAt }).ToList());

        return (ToBytes(wb), $"{Slug(h.Name, "hospital")}-report-{today:yyyy-MM-dd}.xlsx");
    }

    // =====================================================================
    // 3) تقرير المخزون (Staff + Manager): كل الدم اللي عند المستشفى بالتفصيل
    //    ملخص + مصفوفة الفصائل + شيت لكل نوع (دم كامل / بلازما / صفائح) بكل كيس وتفاصيله + قرب الانتهاء + السجل + الدفعات
    // =====================================================================
    public async Task<(byte[] Bytes, string FileName)> InventoryReportAsync(int hospitalId)
    {
        var h = await _db.Hospitals.FirstAsync(x => x.Id == hospitalId);
        var units = await LoadUnitsAsync(hospitalId);

        var available = units.Where(u => u.Status == UnitStatus.Available && !u.IsExpired).ToList();
        var held = units.Where(u => u.InHand).OrderBy(u => u.BloodGroup).ThenBy(u => u.ExpiryDate).ToList();      // موجود فعلاً (متاح أو في الطريق)
        var history = units.Where(u => !u.InHand).OrderByDescending(u => u.ExpiryDate).ToList();                  // مستخدم / منتهي / متشال
        var batches = await _db.InventoryUpdates.Where(u => u.HospitalId == hospitalId).OrderByDescending(u => u.CreatedAt).ToListAsync();

        using var wb = new XLWorkbook();

        // ---------- الملخص ----------
        var summary = new List<object?[]>
        {
            new object?[] { "Hospital", h.Name },
            new object?[] { "Report", "Blood inventory report" },
            new object?[] { "Generated (UTC)", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") },
            new object?[] { "", "" },
            new object?[] { "Available units", available.Count },
            new object?[] { "Expiring soon", available.Count(u => u.IsExpiringSoon) },
            new object?[] { "In transit", units.Count(u => u.Status == UnitStatus.InTransit) },
            new object?[] { "Expired", units.Count(u => u.Status == UnitStatus.Expired) },
            new object?[] { "Used", units.Count(u => u.Status == UnitStatus.Used) },
            new object?[] { "Discarded", units.Count(u => u.Status == UnitStatus.Discarded) },
            new object?[] { "Total volume available (ml)", available.Sum(u => u.VolumeMl) },
            new object?[] { "", "" },
        };
        foreach (var comp in Enum.GetValues<BloodComponent>())
        {
            var mine = available.Where(u => u.Component == comp).ToList();
            summary.Add(new object?[] { $"{comp.Label()}: available units", mine.Count });
            summary.Add(new object?[] { $"{comp.Label()}: volume (ml)", mine.Sum(u => u.VolumeMl) });
            summary.Add(new object?[] { $"{comp.Label()}: expiring soon", mine.Count(u => u.IsExpiringSoon) });
        }
        Sheet(wb, "Summary", new[] { "Item", "Value" }, summary);

        // ---------- مصفوفة: كل فصيلة (صف) × المنتج (عمود) ----------
        var comps = Enum.GetValues<BloodComponent>();
        var headers = new[] { "Blood group" }.Concat(comps.Select(c => c.Label())).Concat(new[] { "Total", "Expiring soon", "Total volume (ml)" }).ToArray();
        var byGroup = new List<object?[]>();
        foreach (var g in Enum.GetValues<BloodGroup>())
        {
            var mine = available.Where(u => u.BloodGroup == g).ToList();
            var row = new List<object?> { g.Label() };
            row.AddRange(comps.Select(c => (object?)mine.Count(u => u.Component == c)));
            row.Add(mine.Count);
            row.Add(mine.Count(u => u.IsExpiringSoon));
            row.Add(mine.Sum(u => u.VolumeMl));
            byGroup.Add(row.ToArray());
        }
        Sheet(wb, "By blood group", headers, byGroup);

        // ---------- تفصيل المخزون: منتج × فصيلة ----------
        Sheet(wb, "Stock detail", StockHeaders, StockRows(available));

        // ---------- شيت لكل نوع: كل كيس بتفاصيله ----------
        foreach (var comp in comps)
            Sheet(wb, comp.Label(), UnitHeaders, UnitRows(held.Where(u => u.Component == comp).ToList()));

        // ---------- قرب الانتهاء + السجل + الدفعات ----------
        Sheet(wb, "Expiring soon", UnitHeaders, UnitRows(available.Where(u => u.IsExpiringSoon).OrderBy(u => u.ExpiryDate).ToList()));
        Sheet(wb, "History", UnitHeaders, UnitRows(history));
        Sheet(wb, "Batches", new[] { "Added (UTC)", "Component", "Blood group", "Quantity", "Volume (ml)", "Collected", "Expiry", "Status", "Requested by", "Notes" },
            batches.Select(b => new object?[] { b.CreatedAt, b.Component.Label(), b.BloodGroup.Label(), b.Quantity, b.VolumeMl,
                b.CollectedAt, b.ExpiryDate, b.Status.ToString(), b.RequestedBy, b.Notes }).ToList());

        return (ToBytes(wb), $"{Slug(h.Name, "hospital")}-inventory-{DateTime.Today:yyyy-MM-dd}.xlsx");
    }

    // =====================================================================
    // 4) تقرير مستخدمين المستشفى (Hospital Admin): بياناتهم والتغييرات خلال الفترة
    // =====================================================================
    public async Task<(byte[] Bytes, string FileName)> UsersReportAsync(int hospitalId, ReportPeriod period)
    {
        var h = await _db.Hospitals.FirstAsync(x => x.Id == hospitalId);
        var since = SinceOf(period);

        var users = await _db.Users.Where(u => u.HospitalId == hospitalId).OrderBy(u => u.FullName).ToListAsync();
        var roleOf = await RoleLabelsAsync();
        var changes = await _db.ActivityLogs
            .Where(a => a.HospitalId == hospitalId && ActivityActions.StaffChanges.Contains(a.Action) && (since == null || a.CreatedAt >= since))
            .OrderByDescending(a => a.CreatedAt).ToListAsync();

        string RoleOf(string id) => roleOf.TryGetValue(id, out var r) ? r : "";
        bool IsNew(ApplicationUser u) => since != null && u.CreatedAt >= since;

        using var wb = new XLWorkbook();

        Sheet(wb, "Summary", new[] { "Item", "Value" }, new List<object?[]>
        {
            new object?[] { "Hospital", h.Name },
            new object?[] { "Report", "Users report" },
            new object?[] { "Period", PeriodLabel(period) },
            new object?[] { "Generated (UTC)", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") },
            new object?[] { "", "" },
            new object?[] { "Users (total)", users.Count },
            new object?[] { "Active", users.Count(u => u.IsActive) },
            new object?[] { "Disabled", users.Count(u => !u.IsActive) },
            new object?[] { "Hospital admins", users.Count(u => RoleOf(u.Id).Contains(Roles.Label(Roles.HospitalAdmin))) },
            new object?[] { "Blood bank managers", users.Count(u => RoleOf(u.Id).Contains(Roles.Label(Roles.Manager))) },
            new object?[] { "Blood bank staff", users.Count(u => RoleOf(u.Id).Contains(Roles.Label(Roles.Staff))) },
            new object?[] { "Male", users.Count(u => u.Gender == Gender.Male) },
            new object?[] { "Female", users.Count(u => u.Gender == Gender.Female) },
            new object?[] { "", "" },
            new object?[] { "New users in period", users.Count(IsNew) },
            new object?[] { "Accounts activated in period", changes.Count(c => c.Action == "Activated staff") },
            new object?[] { "Accounts deactivated in period", changes.Count(c => c.Action == "Deactivated staff") },
            new object?[] { "Total changes in period", changes.Count },
        });

        Sheet(wb, "Users", new[] { "Name", "Role", "Email", "Phone", "Gender", "Active", "Created (UTC)", "New in period" },
            users.Select(u => new object?[] { u.FullName, RoleOf(u.Id), u.Email, u.PhoneNumber, u.Gender.ToString(),
                u.IsActive ? "Yes" : "No", u.CreatedAt, IsNew(u) ? "Yes" : "" }).ToList());

        Sheet(wb, "Changes", new[] { "When (UTC)", "By", "Change", "Details" },
            changes.Select(c => new object?[] { c.CreatedAt, c.UserName, c.Action, c.Details }).ToList());

        return (ToBytes(wb), $"{Slug(h.Name, "hospital")}-users-{DateTime.Today:yyyy-MM-dd}.xlsx");
    }

    // ---------------- مشترك ----------------
    // كل وحدات المستشفى ومعاها مصدرها (متبرع أو نقل من مستشفى تانية)
    private Task<List<BloodUnit>> LoadUnitsAsync(int hospitalId) =>
        _db.BloodUnits
            .Include(u => u.Donor).ThenInclude(d => d!.User)
            .Include(u => u.TransferRequest).ThenInclude(t => t!.SupplyingHospital)
            .Where(u => u.HospitalId == hospitalId)
            .OrderBy(u => u.ExpiryDate).ToListAsync();

    private static readonly string[] StockHeaders =
        { "Component", "Blood group", "Available units", "Expiring soon", "Total volume (ml)", "Oldest collection", "Nearest expiry", "Latest expiry" };

    private static List<object?[]> StockRows(List<BloodUnit> available)
    {
        var rows = new List<object?[]>();
        foreach (var comp in Enum.GetValues<BloodComponent>())
            foreach (var g in Enum.GetValues<BloodGroup>())
            {
                var mine = available.Where(u => u.Component == comp && u.BloodGroup == g).ToList();
                rows.Add(new object?[] { comp.Label(), g.Label(), mine.Count, mine.Count(u => u.IsExpiringSoon), mine.Sum(u => u.VolumeMl),
                    mine.Count == 0 ? null : mine.Min(u => u.CollectedAt),
                    mine.Count == 0 ? null : mine.Min(u => u.ExpiryDate),
                    mine.Count == 0 ? null : mine.Max(u => u.ExpiryDate) });
            }
        return rows;
    }

    private static readonly string[] UnitHeaders =
        { "Unit number", "Component", "Blood group", "Volume (ml)", "Collected", "Expiry", "Days left", "Expiry state", "Status", "Source", "Added (UTC)", "Notes" };

    private static string SourceOf(BloodUnit u) =>
        u.Donor?.User != null ? $"Donor: {u.Donor.User.FullName}"
        : u.TransferRequest?.SupplyingHospital != null ? $"Transfer from {u.TransferRequest.SupplyingHospital.Name}"
        : "Added by staff";

    private static string ExpiryState(BloodUnit u) =>
        u.Status is UnitStatus.Available or UnitStatus.InTransit
            ? (u.IsExpired ? "Expired" : u.IsExpiringSoon ? "Expiring soon" : "OK") : "";

    private static List<object?[]> UnitRows(List<BloodUnit> units) =>
        units.Select(u => new object?[] { u.UnitNumber, u.Component.Label(), u.BloodGroup.Label(), u.VolumeMl,
            u.CollectedAt, u.ExpiryDate, u.InHand ? u.DaysLeft : null, ExpiryState(u), u.Status.ToString(), SourceOf(u), u.CreatedAt, u.Notes }).ToList();

    private static byte[] ToBytes(XLWorkbook wb)
    {
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Sheet(XLWorkbook wb, string name, string[] headers, List<object?[]> rows)
    {
        var ws = wb.Worksheets.Add(name);
        for (int c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];

        var head = ws.Row(1);
        head.Style.Font.Bold = true;
        head.Style.Font.FontColor = XLColor.White;
        head.Style.Fill.BackgroundColor = XLColor.FromHtml("#C00A0A");

        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < headers.Length; c++)
            {
                var cell = ws.Cell(r + 2, c + 1);
                var v = c < rows[r].Length ? rows[r][c] : null;
                switch (v)
                {
                    case null: break;
                    case DateTime d: cell.Value = d; cell.Style.DateFormat.Format = "yyyy-MM-dd HH:mm"; break;
                    case int i: cell.Value = i; break;
                    case double dd: cell.Value = dd; break;
                    case bool b: cell.Value = b; break;
                    default: cell.Value = v.ToString() ?? ""; break;
                }
            }
        }
        ws.Columns().AdjustToContents();
        ws.SheetView.FreezeRows(1);
    }
}
