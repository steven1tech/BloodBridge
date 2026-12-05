using BloodBridge.Data;
using BloodBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace BloodBridge.Services;

public record HospitalMatch(Hospital Hospital, int Quantity, double DistanceKm);
public record DonorMatch(Donor Donor, double DistanceKm);

// البحث الجغرافي: بيجيب المستشفيات / المتبرعين الأقرب ويرتبهم بالمسافة
public class NearbySearchService
{
    private readonly AppDbContext _db;
    public NearbySearchService(AppDbContext db) => _db = db;

    // مربع تقريبي حوالين النقطة: بيقلل الداتا اللي بنحمّلها قبل ما نحسب Haversine بالظبط
    private static (double MinLat, double MaxLat, double MinLng, double MaxLng) Box(double lat, double lng, double km)
    {
        double dLat = km / 111.0;
        double dLng = km / (111.0 * Math.Max(0.01, Math.Cos(lat * Math.PI / 180)));
        return (lat - dLat, lat + dLat, lng - dLng, lng + dLng);
    }

    // أقرب المستشفيات اللي عندها فصيلة + مكوّن (دم كامل / بلازما / صفائح) بكمية كافية
    public async Task<List<HospitalMatch>> FindHospitalsWithBloodAsync(
        double lat, double lng, BloodGroup group, BloodComponent component, int minQty, double maxKm, int? excludeHospitalId = null)
    {
        var box = Box(lat, lng, maxKm);
        double minLat = box.MinLat, maxLat = box.MaxLat, minLng = box.MinLng, maxLng = box.MaxLng;
        var today = DateTime.Today;

        // 1) نعدّ الوحدات المتاحة (مش منتهية) في كل مستشفى معتمدة جوه المربع
        var counts = await _db.BloodUnits
            .Where(u => u.BloodGroup == group && u.Component == component
                     && u.Status == UnitStatus.Available && u.ExpiryDate >= today
                     && u.HospitalId != excludeHospitalId
                     && u.Hospital!.IsVerified
                     && u.Hospital.Latitude >= minLat && u.Hospital.Latitude <= maxLat
                     && u.Hospital.Longitude >= minLng && u.Hospital.Longitude <= maxLng)
            .GroupBy(u => u.HospitalId)
            .Select(g => new { HospitalId = g.Key, Qty = g.Count() })
            .Where(x => x.Qty >= minQty)
            .ToListAsync();

        var ids = counts.Select(c => c.HospitalId).ToList();
        var hospitals = await _db.Hospitals.Where(h => ids.Contains(h.Id)).ToDictionaryAsync(h => h.Id);

        // 2) نحسب المسافة بالظبط، ونفلتر بالمسافة القصوى، ونرتب من الأقرب
        return counts
            .Select(c => new HospitalMatch(hospitals[c.HospitalId], c.Qty,
                Math.Round(GeoHelper.DistanceKm(lat, lng, hospitals[c.HospitalId].Latitude, hospitals[c.HospitalId].Longitude), 1)))
            .Where(m => m.DistanceKm <= maxKm)
            .OrderBy(m => m.DistanceKm)
            .ToList();
    }

    // المتبرعين المؤهلين حوالين نقطة (نفس الفصيلة). المتبرع في فترة الـ 90 يوم مبيظهرش.
    public async Task<List<DonorMatch>> FindDonorsAsync(double lat, double lng, BloodGroup group, double maxKm)
    {
        var box = Box(lat, lng, maxKm);
        double minLat = box.MinLat, maxLat = box.MaxLat, minLng = box.MinLng, maxLng = box.MaxLng;

        var donors = await _db.Donors
            .Include(d => d.User)
            .Where(d => d.BloodGroup == group && d.IsAvailable
                     && d.Latitude != null && d.Longitude != null
                     && d.Latitude >= minLat && d.Latitude <= maxLat
                     && d.Longitude >= minLng && d.Longitude <= maxLng
                     && d.User!.IsActive)
            .ToListAsync();

        return donors
            .Where(d => d.IsEligible)   // IsEligible محسوبة في الكود (عمر + 90 يوم)
            .Select(d => new DonorMatch(d,
                Math.Round(GeoHelper.DistanceKm(lat, lng, d.Latitude!.Value, d.Longitude!.Value), 1)))
            .Where(m => m.DistanceKm <= maxKm)
            .OrderBy(m => m.DistanceKm)
            .ToList();
    }

    // متبرعين المنطقة اللي هيتبعتلهم إشعار القافلة (لازم يكونوا مؤهلين في يوم القافلة)
    public async Task<List<DonorMatch>> FindDonorsForCampaignAsync(
        double lat, double lng, double radiusKm, BloodGroup? target, DateTime campaignDate)
    {
        var box = Box(lat, lng, radiusKm);
        double minLat = box.MinLat, maxLat = box.MaxLat, minLng = box.MinLng, maxLng = box.MaxLng;

        var donors = await _db.Donors
            .Include(d => d.User)
            .Where(d => d.IsAvailable && d.Latitude != null && d.Longitude != null
                     && d.Latitude >= minLat && d.Latitude <= maxLat
                     && d.Longitude >= minLng && d.Longitude <= maxLng
                     && d.User!.IsActive)
            .ToListAsync();

        return donors
            .Where(d => (target == null || d.BloodGroup == target) && d.EligibleOn(campaignDate))
            .Select(d => new DonorMatch(d,
                Math.Round(GeoHelper.DistanceKm(lat, lng, d.Latitude!.Value, d.Longitude!.Value), 1)))
            .Where(m => m.DistanceKm <= radiusKm)
            .OrderBy(m => m.DistanceKm)
            .ToList();
    }

    public async Task<List<HospitalMatch>> FindNearestHospitalsAsync(double lat, double lng, double maxKm)
    {
        var box = Box(lat, lng, maxKm);
        double minLat = box.MinLat, maxLat = box.MaxLat, minLng = box.MinLng, maxLng = box.MaxLng;

        var hospitals = await _db.Hospitals
            .Where(h => h.IsVerified
                     && h.Latitude >= minLat && h.Latitude <= maxLat
                     && h.Longitude >= minLng && h.Longitude <= maxLng)
            .ToListAsync();
        return hospitals
            .Select(h => new HospitalMatch(h, 0,
                Math.Round(GeoHelper.DistanceKm(lat, lng, h.Latitude, h.Longitude), 1)))
            .Where(m => m.DistanceKm <= maxKm)
            .OrderBy(m => m.DistanceKm)
            .ToList();
    }
}
