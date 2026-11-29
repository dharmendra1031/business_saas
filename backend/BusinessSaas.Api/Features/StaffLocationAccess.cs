using System.Security.Claims;
using BusinessSaas.Api.Data;

namespace BusinessSaas.Api.Features;

internal static class StaffLocationAccess
{
    internal static IQueryable<BusinessLocation> Locations(AppDbContext db, long businessId, ClaimsPrincipal user) =>
        Locations(db, businessId, long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0);

    // Keep this composable authorization query tracking-neutral; callers choose tracking.
    internal static IQueryable<BusinessLocation> Locations(AppDbContext db, long businessId, long userId) =>
        db.BusinessLocations.Where(location => location.BusinessId == businessId &&
            db.BusinessUsers.Any(member => member.BusinessId == businessId && member.UserId == userId &&
                (member.RoleCode == "Owner" || ((member.RoleCode == "Manager" || member.RoleCode == "Cashier") &&
                    db.BusinessUserLocations.Any(grant => grant.BusinessUserId == member.Id && grant.LocationId == location.Id)))));
}
