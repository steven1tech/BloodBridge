namespace BloodBridge.Models;

// مساعدات صغيرة لعرض صلاحية الوحدات في الـ Views
public static class UnitUi
{
    public static string ExpClass(this BloodUnit u) => u.IsExpired ? "gone" : u.IsExpiringSoon ? "soon" : "ok";

    public static string ExpText(this BloodUnit u) =>
        u.IsExpired ? $"Expired {-u.DaysLeft}d ago"
        : u.DaysLeft == 0 ? "Expires today"
        : u.DaysLeft == 1 ? "1 day left"
        : $"{u.DaysLeft} days left";

    public static string RowClass(this BloodUnit u) => u.IsExpired ? "row-expired" : u.IsExpiringSoon ? "row-soon" : "";

    // عدّ تنازلي لموعد "Required by" في طلبات الدم
    public static string DeadlineText(DateTime? when)
    {
        if (when == null) return "No deadline";
        var span = when.Value - DateTime.Now;
        if (span.TotalSeconds < 0) return "Overdue";
        if (span.TotalHours < 1) return $"in {Math.Max(1, (int)span.TotalMinutes)} min";
        if (span.TotalHours < 48) return $"in {(int)span.TotalHours} h";
        return $"in {(int)span.TotalDays} days";
    }

    public static string DeadlineClass(DateTime? when)
    {
        if (when == null) return "";
        var span = when.Value - DateTime.Now;
        return span.TotalSeconds < 0 ? "late" : span.TotalHours < 24 ? "near" : "";
    }
}
