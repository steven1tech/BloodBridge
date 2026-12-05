using BloodBridge.Infrastructure;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace BloodBridge.Models;

public enum BloodGroup { APos, ANeg, BPos, BNeg, ABPos, ABNeg, OPos, ONeg }

// مكوّنات الدم: دم كامل / بلازما / صفائح دموية
public enum BloodComponent { WholeBlood, Plasma, Platelets }

public enum Urgency { Normal, Urgent, Emergency }

// PendingApproval = الـ Staff عمل الطلب ومستني موافقة الـ Manager
// Pending = الطلب معتمد ومفتوح
public enum RequestStatus { PendingApproval, Pending, PartiallyFulfilled, Fulfilled, Cancelled, Rejected, Expired }

public enum TransferStatus { Pending, Accepted, Rejected, Dispatched, Received }
// Deferred = المتبرع عنده سبب طبي مؤقت يمنع التبرع (اكتشفه الفحص الصحي): الدعوة اتسحبت منه والمستشفى عرفت السبب
public enum DonationStatus { Pending, Accepted, Rejected, Completed, Deferred }
public enum UpdateStatus { Pending, Approved, Rejected }
public enum UnitStatus { Available, InTransit, Used, Expired, Discarded }
public enum CampaignStatus { Scheduled, Cancelled, Completed }
public enum CampaignResponse { Notified, Going, Declined, Attended, Deferred }
public enum Gender { Male, Female }

public static class Roles
{
    public const string Admin = "Admin";
    public const string HospitalAdmin = "HospitalAdmin";
    public const string Manager = "BloodBankManager";
    public const string Staff = "BloodBankStaff";
    public const string Donor = "Donor";

    public static readonly string[] All = { Admin, HospitalAdmin, Manager, Staff, Donor };

    // اختصارات بنستخدمها في [Authorize(Roles = ...)]
    public const string BloodBank = Manager + "," + Staff;

    // اسم الدور بشكل مقروء
    public static string Label(string role) => role switch
    {
        Admin => "System Admin",
        HospitalAdmin => "Hospital Admin",
        Manager => "Blood Bank Manager",
        Staff => "Blood Bank Staff",
        Donor => "Donor",
        _ => role
    };
}

public static class EnumExtensions
{
    // A+ بدل APos
    public static string Label(this BloodGroup g) => g switch
    {
        BloodGroup.APos => "A+", BloodGroup.ANeg => "A-",
        BloodGroup.BPos => "B+", BloodGroup.BNeg => "B-",
        BloodGroup.ABPos => "AB+", BloodGroup.ABNeg => "AB-",
        BloodGroup.OPos => "O+", _ => "O-"
    };

    public static string Label(this BloodComponent c) => c switch
    {
        BloodComponent.WholeBlood => "Whole blood",
        BloodComponent.Plasma => "Plasma",
        _ => "Platelets"
    };

    public static string Icon(this BloodComponent c) => c switch
    {
        BloodComponent.WholeBlood => "bi-droplet-fill",
        BloodComponent.Plasma => "bi-moisture",
        _ => "bi-record-circle"
    };

    // مدة الصلاحية الافتراضية (بالأيام) لكل مكوّن
    public static int ShelfLifeDays(this BloodComponent c) => c switch
    {
        BloodComponent.WholeBlood => 35,
        BloodComponent.Plasma => 365,
        _ => 5            // الصفائح عمرها قصير جداً
    };

    // نبدأ نحذّر قبل الانتهاء بكام يوم
    public static int WarnDays(this BloodComponent c) => c switch
    {
        BloodComponent.WholeBlood => 7,
        BloodComponent.Plasma => 30,
        _ => 2
    };

    public static int DefaultVolumeMl(this BloodComponent c) => c switch
    {
        BloodComponent.WholeBlood => 450,
        BloodComponent.Plasma => 250,
        _ => 300
    };

    // تاريخ UTC بصيغة ISO: الجافاسكربت بيحوّله لتوقيت جهاز المستخدم
    public static string Iso(this DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("o");
    public static string? Iso(this DateTime? d) => d?.Iso();

    public static string Color(this Urgency u) => u switch
    {
        Urgency.Emergency => "danger", Urgency.Urgent => "warning", _ => "secondary"
    };

    public static string Color(this RequestStatus s) => s switch
    {
        RequestStatus.Fulfilled => "success", RequestStatus.PartiallyFulfilled => "info",
        RequestStatus.Cancelled => "secondary", RequestStatus.Expired => "secondary",
        RequestStatus.Rejected => "danger", _ => "warning"
    };

    public static string Label(this RequestStatus s) => s switch
    {
        RequestStatus.PendingApproval => "Awaiting approval",
        RequestStatus.Pending => "Open",
        RequestStatus.PartiallyFulfilled => "Partially fulfilled",
        _ => s.ToString()
    };

    public static string Color(this TransferStatus s) => s switch
    {
        TransferStatus.Received => "success", TransferStatus.Dispatched => "info",
        TransferStatus.Accepted => "primary", TransferStatus.Rejected => "danger", _ => "warning"
    };

    public static string Color(this DonationStatus s) => s switch
    {
        DonationStatus.Completed => "success", DonationStatus.Accepted => "primary",
        DonationStatus.Rejected => "danger", DonationStatus.Deferred => "info", _ => "warning"
    };

    public static string Color(this UpdateStatus s) => s switch
    {
        UpdateStatus.Approved => "success", UpdateStatus.Rejected => "danger", _ => "warning"
    };

    public static string Color(this UnitStatus s) => s switch
    {
        UnitStatus.Available => "success", UnitStatus.InTransit => "info",
        UnitStatus.Used => "primary", UnitStatus.Expired => "danger", _ => "secondary"
    };

    public static string Color(this CampaignStatus s) => s switch
    {
        CampaignStatus.Scheduled => "success", CampaignStatus.Completed => "secondary", _ => "danger"
    };

    public static string Color(this CampaignResponse s) => s switch
    {
        CampaignResponse.Going => "success", CampaignResponse.Attended => "primary",
        CampaignResponse.Declined => "secondary", CampaignResponse.Deferred => "info", _ => "warning"
    };
}

public static class SelectLists
{
    public static List<SelectListItem> BloodGroups() =>
        Enum.GetValues<BloodGroup>().Select(g => new SelectListItem(g.Label(), g.ToString())).ToList();

    // النص بيتترجم حسب اللغة الحالية، والقيمة (Value) بتفضل بالإنجليزي عشان الـ binding
    public static List<SelectListItem> Components() =>
        Enum.GetValues<BloodComponent>().Select(c => new SelectListItem(Translator.T(c.Label()), c.ToString())).ToList();

    public static List<SelectListItem> Genders() =>
        Enum.GetValues<Gender>().Select(g => new SelectListItem(Translator.T(g.ToString()), g.ToString())).ToList();

    public static List<SelectListItem> Urgencies() =>
        Enum.GetValues<Urgency>().Select(u => new SelectListItem(Translator.T(u.ToString()), u.ToString())).ToList();
}
