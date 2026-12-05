using System.ComponentModel.DataAnnotations;

namespace BloodBridge.Models;

// رسايل "Contact us": بتروح للـ System Admin (أي حد يقدر يبعت، حتى لو مش مسجل دخول)
public enum ContactTopic { General, Technical, HospitalJoin, Account, Feedback }
public enum ContactStatus { New, Read, Resolved }

public class ContactMessage
{
    public int Id { get; set; }
    [MaxLength(450)] public string? UserId { get; set; }      // لو المرسل مسجل دخول
    [MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(200)] public string Email { get; set; } = "";
    public ContactTopic Topic { get; set; } = ContactTopic.General;
    [MaxLength(2000)] public string Message { get; set; } = "";
    public ContactStatus Status { get; set; } = ContactStatus.New;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [MaxLength(200)] public string? HandledBy { get; set; }
    public DateTime? HandledAt { get; set; }
}

public static class ContactExtensions
{
    public static string Label(this ContactTopic t) => t switch
    {
        ContactTopic.General => "General question",
        ContactTopic.Technical => "Technical problem",
        ContactTopic.HospitalJoin => "Add my hospital to Blood Bridge",
        ContactTopic.Account => "Account issue",
        ContactTopic.Feedback => "Feedback or suggestion",
        _ => t.ToString()
    };
    public static string Color(this ContactStatus s) => s switch
    {
        ContactStatus.New => "danger",
        ContactStatus.Read => "warning",
        _ => "success"
    };
}
