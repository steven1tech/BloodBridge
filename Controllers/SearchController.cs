using BloodBridge.Data;
using BloodBridge.Models;
using BloodBridge.Services;
using BloodBridge.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BloodBridge.Controllers;

// Blood Availability Search: ابحث عن فصيلة + مكوّن في المستشفيات القريبة
[Authorize(Roles = Roles.BloodBank)]
public class SearchController : Controller
{
    private readonly AppDbContext _db;
    private readonly NearbySearchService _search;

    public SearchController(AppDbContext db, NearbySearchService search) { _db = db; _search = search; }

    public async Task<IActionResult> Index(SearchVM vm, bool go = false)
    {
        var hid = User.GetHospitalId()!.Value;
        var me = await _db.Hospitals.FindAsync(hid);
        vm.Lat = me!.Latitude;
        vm.Lng = me.Longitude;

        if (go)
        {
            vm.Searched = true;
            vm.Results = await _search.FindHospitalsWithBloodAsync(me.Latitude, me.Longitude, vm.Group, vm.Component, vm.Quantity, vm.MaxKm, hid);
        }
        return View(vm);
    }
}
