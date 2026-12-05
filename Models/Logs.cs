namespace BloodBridge.Models;

public class ActivityLog
{
    public int Id { get; set; }
    public string UserName { get; set; } = "";
    public int? HospitalId { get; set; }
    public string Action { get; set; } = "";
    public string? Details { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Notification
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string Message { get; set; } = "";
    public string? Url { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
