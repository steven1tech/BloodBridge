using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Controllers;

// تدفق النقل بين المستشفيات (بالوحدات الفعلية):
// الطالبة تبعت (Pending) -> Manager المورّدة يوافق (Accepted) -> المورّدة تشحن (الوحدات الأقدم صلاحية بتتحجز Dispatched)
// -> الطالبة تستلم (نفس الوحدات بتدخل مخزونها Received)
[Authorize(Roles = Roles.BloodBank)]
public class TransfersController : Controller
{
    private readonly AppDbContext _db;
    private readonly UnitService _units;
    private readonly ActivityLogger _log;
    private readonly NotificationService _notify;

    public TransfersController(AppDbContext db, UnitService units, ActivityLogger log, NotificationService notify)
    {
        _db = db; _units = units; _log = log; _notify = notify;
    }

    private int Hid => User.GetHospitalId()!.Value;

    private IQueryable<TransferRequest> Query() => _db.TransferRequests
        .Include(t => t.BloodRequest).ThenInclude(r => r!.Hospital)
        .Include(t => t.SupplyingHospital);

    public async Task<IActionResult> Outgoing() =>
        View(await Query().Where(t => t.BloodRequest!.HospitalId == Hid).OrderByDescending(t => t.CreatedAt).ToListAsync());

    public async Task<IActionResult> Incoming() =>
        View(await Query().Where(t => t.SupplyingHospitalId == Hid).OrderByDescending(t => t.CreatedAt).ToListAsync());

    [HttpPost, Authorize(Roles = Roles.BloodBank)]
    public async Task<IActionResult> Send(int requestId, int supplierId, int quantity)
    {
        var request = await _db.BloodRequests.Include(r => r.Hospital)
            .FirstOrDefaultAsync(r => r.Id == requestId && r.HospitalId == Hid);
        var supplier = await _db.Hospitals.FirstOrDefaultAsync(h => h.Id == supplierId && h.IsVerified);
        if (request == null || supplier == null || !request.IsOpen || supplier.Id == Hid) return NotFound();

        var stock = await _units.CountAsync(supplierId, request.BloodGroup, request.Component);

        // الكمية اللي لسه ناقصة = المطلوب - اللي وصل - اللي في الطريق (طلبات نشطة)
        var inFlight = await _db.TransferRequests
            .Where(t => t.BloodRequestId == requestId &&
                       (t.Status == TransferStatus.Pending || t.Status == TransferStatus.Accepted || t.Status == TransferStatus.Dispatched))
            .SumAsync(t => (int?)t.Quantity) ?? 0;
        var needed = Math.Max(0, request.Remaining - inFlight);

        if (quantity < 1 || quantity > needed || quantity > stock)
        {
            TempData["Error"] = needed == 0
                ? "Transfers already cover the remaining quantity of this request."
                : $"Quantity must be between 1 and {Math.Min(needed, stock)}.";
            return RedirectToAction("Details", "Requests", new { id = requestId });
        }

        var distance = Math.Round(GeoHelper.DistanceKm(
            request.Hospital!.Latitude, request.Hospital.Longitude, supplier.Latitude, supplier.Longitude), 1);

        _db.TransferRequests.Add(new TransferRequest
        {
            BloodRequestId = requestId, SupplyingHospitalId = supplierId, Quantity = quantity, DistanceKm = distance
        });
        await _db.SaveChangesAsync();

        await _notify.ToHospitalAsync(supplierId,
            $"{request.Hospital.Name} requests {quantity} x {request.BloodGroup.Label()} {request.Component.Label()} ({distance} km away).", "/Transfers/Incoming");
        await _log.LogAsync(User, "Sent transfer request",
            $"{quantity} x {request.BloodGroup.Label()} {request.Component.Label()} to {supplier.Name}");
        TempData["Success"] = "Transfer request sent.";
        return RedirectToAction(nameof(Outgoing));
    }

    private Task<TransferRequest?> AsSupplier(int id) =>
        Query().FirstOrDefaultAsync(t => t.Id == id && t.SupplyingHospitalId == Hid);

    [HttpPost, Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Accept(int id)
    {
        var t = await AsSupplier(id);
        if (t == null || t.Status != TransferStatus.Pending) return NotFound();
        t.Status = TransferStatus.Accepted;
        await _db.SaveChangesAsync();
        await _notify.ToHospitalAsync(t.BloodRequest!.HospitalId, $"{t.SupplyingHospital!.Name} accepted your request.", "/Transfers/Outgoing");
        await _log.LogAsync(User, "Accepted transfer request", $"#{t.Id}");
        return RedirectToAction(nameof(Incoming));
    }

    [HttpPost, Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Reject(int id)
    {
        var t = await AsSupplier(id);
        if (t == null || t.Status != TransferStatus.Pending) return NotFound();
        t.Status = TransferStatus.Rejected;
        await _db.SaveChangesAsync();
        await _notify.ToHospitalAsync(t.BloodRequest!.HospitalId, $"{t.SupplyingHospital!.Name} rejected your request.", "/Transfers/Outgoing");
        await _log.LogAsync(User, "Rejected transfer request", $"#{t.Id}");
        return RedirectToAction(nameof(Incoming));
    }

    [HttpPost, Authorize(Roles = Roles.BloodBank)]
    public async Task<IActionResult> Dispatch(int id)
    {
        var t = await AsSupplier(id);
        if (t == null || t.Status != TransferStatus.Accepted) return NotFound();

        var request = t.BloodRequest!;
        // بنحجز الوحدات الأقدم صلاحية الأول (FEFO)
        var ok = await _units.ReserveForTransferAsync(Hid, request.BloodGroup, request.Component, t.Quantity, t.Id);
        if (!ok)
        {
            TempData["Error"] = "Not enough valid units in stock to dispatch this transfer.";
            return RedirectToAction(nameof(Incoming));
        }
        t.Status = TransferStatus.Dispatched;
        await _db.SaveChangesAsync();
        await _notify.ToHospitalAsync(request.HospitalId,
            $"{t.SupplyingHospital!.Name} dispatched {t.Quantity} unit(s). Please confirm receipt.", "/Transfers/Outgoing");
        await _log.LogAsync(User, "Dispatched blood units", $"{t.Quantity} x {request.BloodGroup.Label()} {request.Component.Label()}");
        return RedirectToAction(nameof(Incoming));
    }

    [HttpPost, Authorize(Roles = Roles.BloodBank)]
    public async Task<IActionResult> Receive(int id)
    {
        var t = await Query().FirstOrDefaultAsync(x => x.Id == id && x.BloodRequest!.HospitalId == Hid);
        if (t == null || t.Status != TransferStatus.Dispatched) return NotFound();

        var request = t.BloodRequest!;
        var received = await _units.ReceiveTransferAsync(t, Hid, t.SupplyingHospital!.Name);   // الوحدات نفسها بتدخل مخزوننا

        t.Status = TransferStatus.Received;
        t.CompletedAt = DateTime.UtcNow;
        request.FulfilledQuantity += received;
        // لو الطلب اتلغى أو خلص قبل الاستلام منغيّرش حالته (الدم دخل المخزون بس)
        if (request.IsOpen)
        {
            request.Status = request.FulfilledQuantity >= request.Quantity
                ? RequestStatus.Fulfilled : RequestStatus.PartiallyFulfilled;
        }
        await _db.SaveChangesAsync();

        await _notify.ToHospitalAsync(t.SupplyingHospitalId, $"{request.Hospital!.Name} confirmed receipt of {received} unit(s).", "/Transfers/Incoming");
        await _log.LogAsync(User, "Received blood units", $"{received} x {request.BloodGroup.Label()} {request.Component.Label()}");
        return RedirectToAction(nameof(Outgoing));
    }
}
