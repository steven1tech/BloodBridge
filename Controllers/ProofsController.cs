using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

// مستندات إثبات طلبات التغيير: متخزنة برا wwwroot ومبتتفتحش غير من هنا بعد فحص الصلاحية:
// صاحب الطلب (المتبرع)، مدير المستشفى اللي الطلب جاله، أو الـ System Admin.
[Authorize]
public class ProofsController : Controller
{
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;

    public ProofsController(AppDbContext db, IWebHostEnvironment env) { _db = db; _env = env; }

    public async Task<IActionResult> Get(int id)
    {
        var r = await _db.DonorChangeRequests.Include(x => x.Donor).FirstOrDefaultAsync(x => x.Id == id);
        if (r == null || string.IsNullOrEmpty(r.ProofFile)) return NotFound();

        var allowed = User.IsInRole(Roles.Admin)
            || (User.IsInRole(Roles.HospitalAdmin) && r.HospitalId == User.GetHospitalId())
            || (User.IsInRole(Roles.Donor) && r.Donor!.UserId == User.GetUserId());
        if (!allowed) return Forbid();

        var path = Path.Combine(UploadHelper.ProofFolder(_env), Path.GetFileName(r.ProofFile));
        if (!System.IO.File.Exists(path)) return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, no-store";
        return PhysicalFile(path, UploadHelper.ContentTypeFor(Path.GetExtension(path)));
    }
}
