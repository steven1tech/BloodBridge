namespace BloodBridge.Services;

// فحص الملفات المرفوعة (مستندات إثبات طلبات التغيير). بنتأكد من النوع من أول بايتات الملف مش من الامتداد.
public static class UploadHelper
{
    public const long MaxProofBytes = 5 * 1024 * 1024;   // 5 ميجا

    public static string ProofFolder(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "App_Data", "proofs");

    // يرجّع الامتداد الصح (.jpg .png .webp .pdf) أو null لو النوع مش مسموح (SVG وغيره ممنوع عمداً)
    public static async Task<string?> DetectProofExtensionAsync(IFormFile file)
    {
        var h = new byte[12];
        await using var s = file.OpenReadStream();
        var n = await s.ReadAsync(h.AsMemory(0, 12));
        if (n >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return ".jpg";
        if (n >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return ".png";
        if (n >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F' && h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P') return ".webp";
        if (n >= 4 && h[0] == 0x25 && h[1] == 0x50 && h[2] == 0x44 && h[3] == 0x46) return ".pdf";
        return null;
    }

    public static string ContentTypeFor(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream"
    };

    public static bool IsImage(string? file) =>
        file != null && (file.EndsWith(".jpg") || file.EndsWith(".png") || file.EndsWith(".webp"));
}
