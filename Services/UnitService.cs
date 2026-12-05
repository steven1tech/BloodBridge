using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Services;

// كل حاجة تخص وحدات الدم (الأكياس): إضافة، حجز للنقل، استلام، وحساب المخزون
public class UnitService
{
    private readonly AppDbContext _db;
    public UnitService(AppDbContext db) => _db = db;

    public static string NewUnitNumber() => "BU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    // الوحدات المتاحة فعلاً: حالتها Available ومنتهيتش صلاحيتها
    public IQueryable<BloodUnit> InStock()
    {
        var today = DateTime.Today;
        return _db.BloodUnits.Where(u => u.Status == UnitStatus.Available && u.ExpiryDate >= today);
    }

    public Task<int> CountAsync(int hospitalId, BloodGroup group, BloodComponent component) =>
        InStock().CountAsync(u => u.HospitalId == hospitalId && u.BloodGroup == group && u.Component == component);

    public async Task<List<BloodUnit>> AddAsync(int hospitalId, BloodGroup group, BloodComponent component, int count,
        DateTime collectedAt, DateTime expiry, int volumeMl, int? donorId = null, string? notes = null)
    {
        var units = new List<BloodUnit>();
        for (int i = 0; i < count; i++)
        {
            units.Add(new BloodUnit
            {
                UnitNumber = NewUnitNumber(), HospitalId = hospitalId, BloodGroup = group, Component = component,
                VolumeMl = volumeMl, CollectedAt = collectedAt.Date, ExpiryDate = expiry.Date,
                DonorId = donorId, Notes = notes
            });
        }
        _db.BloodUnits.AddRange(units);
        await _db.SaveChangesAsync();
        return units;
    }

    // بيحجز أقدم الوحدات صلاحية الأول (FEFO) للنقل. بيرجّع false لو مفيش كمية كفاية.
    public async Task<bool> ReserveForTransferAsync(int hospitalId, BloodGroup group, BloodComponent component, int quantity, int transferId)
    {
        var units = await InStock()
            .Where(u => u.HospitalId == hospitalId && u.BloodGroup == group && u.Component == component)
            .OrderBy(u => u.ExpiryDate).ThenBy(u => u.Id)
            .Take(quantity).ToListAsync();

        if (units.Count < quantity) return false;

        foreach (var u in units)
        {
            u.Status = UnitStatus.InTransit;
            u.TransferRequestId = transferId;
        }
        await _db.SaveChangesAsync();
        return true;
    }

    // المستشفى الطالبة استلمت: الوحدات نفسها (بنفس الرقم) بتبقى في مخزونها
    public async Task<int> ReceiveTransferAsync(TransferRequest transfer, int receivingHospitalId, string fromHospitalName)
    {
        var units = await _db.BloodUnits
            .Where(u => u.TransferRequestId == transfer.Id && u.Status == UnitStatus.InTransit).ToListAsync();

        foreach (var u in units)
        {
            u.HospitalId = receivingHospitalId;
            u.Status = UnitStatus.Available;
            u.ExpiryAlerted = false;
            u.Notes = string.IsNullOrEmpty(u.Notes) ? $"Transferred from {fromHospitalName}" : $"{u.Notes} | Transferred from {fromHospitalName}";
        }
        await _db.SaveChangesAsync();
        return units.Count;
    }

    // خريطة المخزون: 3 مكوّنات × 8 فصائل
    public async Task<List<StockCell>> GetStockAsync(int hospitalId)
    {
        var today = DateTime.Today;
        var rows = await InStock().Where(u => u.HospitalId == hospitalId)
            .Select(u => new { u.BloodGroup, u.Component, u.ExpiryDate }).ToListAsync();

        var cells = new List<StockCell>();
        foreach (var comp in Enum.GetValues<BloodComponent>())
        {
            foreach (var group in Enum.GetValues<BloodGroup>())
            {
                var mine = rows.Where(r => r.Component == comp && r.BloodGroup == group).ToList();
                cells.Add(new StockCell
                {
                    Component = comp, Group = group, Quantity = mine.Count,
                    ExpiringSoon = mine.Count(r => r.ExpiryDate.Date <= today.AddDays(comp.WarnDays())),
                    NearestExpiry = mine.Count == 0 ? null : mine.Min(r => r.ExpiryDate)
                });
            }
        }
        return cells;
    }
}
