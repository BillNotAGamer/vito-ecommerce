using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/users")]
[Authorize(Roles = "Admin")]
public class AdminUsersController(AppDbContext db) : ControllerBase
{
    public record UserSummary(Guid UserId, string Email, string FullName, string? Phone, bool IsActive, bool IsAdmin, IReadOnlyList<string> Roles, string? CustomerTier);
    public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

    [HttpGet]
    public async Task<ActionResult<Paged<UserSummary>>> List([FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var users = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            users = users.Where(u => u.Email.ToLower().Contains(term) || u.FullName.ToLower().Contains(term));
        }

        var total = await users.CountAsync();
        var pageItems = await users
            .OrderByDescending(u => u.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
        var ids = pageItems.Select(u => u.UserId).ToList();

        var roles = await (from ur in db.UserRoles.AsNoTracking()
                           join r in db.Roles.AsNoTracking() on ur.RoleId equals r.RoleId
                           where ids.Contains(ur.UserId)
                           select new { ur.UserId, r.Name }).ToListAsync();
        var roleMap = roles.GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Name).ToList());

        var linkedCustomers = await db.Customers.AsNoTracking()
            .Where(c => c.UserId != null && ids.Contains(c.UserId.Value))
            .Select(c => new { c.CustomerId, c.UserId })
            .ToListAsync();
        var customerIds = linkedCustomers.Select(c => c.CustomerId).ToList();
        var tierLookup = customerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.CustomerTiers.AsNoTracking()
                .Where(t => customerIds.Contains(t.CustomerId))
                .ToDictionaryAsync(t => t.CustomerId, t => t.TierCode);
        var customerByUser = linkedCustomers.ToDictionary(c => c.UserId!.Value, c => c.CustomerId);

        var summaries = pageItems.Select(u => new UserSummary(
            u.UserId,
            u.Email,
            u.FullName,
            u.Phone,
            u.IsActive,
            u.IsAdmin,
            roleMap.TryGetValue(u.UserId, out var names) ? names : new List<string>(),
            customerByUser.TryGetValue(u.UserId, out var custId) && tierLookup.TryGetValue(custId, out var tier) ? tier : null)).ToList();

        return Ok(new Paged<UserSummary>(summaries, page, pageSize, total));
    }

    public record RoleDto(int RoleId, string Name);

    [HttpGet("roles")]
    public async Task<ActionResult<IEnumerable<RoleDto>>> Roles()
    {
        var roles = await db.Roles.AsNoTracking().OrderBy(r => r.Name).Select(r => new RoleDto(r.RoleId, r.Name)).ToListAsync();
        return Ok(roles);
    }

    public record UpdateRolesDto(List<string> Roles);

    [HttpPut("{id:guid}/roles")]
    public async Task<IActionResult> UpdateRoles([FromRoute] Guid id, [FromBody] UpdateRolesDto dto)
    {
        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.UserId == id);
        if (user is null) return NotFound();

        var requested = dto.Roles?.Select(r => r.Trim()).Where(r => !string.IsNullOrWhiteSpace(r)).ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roles = await db.Roles.Where(r => requested.Contains(r.Name)).ToListAsync();

        var existing = user.UserRoles.ToList();
        db.UserRoles.RemoveRange(existing.Where(ur => roles.All(r => r.RoleId != ur.RoleId)));
        var existingRoleIds = existing.Select(ur => ur.RoleId).ToHashSet();
        foreach (var role in roles)
        {
            if (!existingRoleIds.Contains(role.RoleId))
            {
                user.UserRoles.Add(new UserRole { RoleId = role.RoleId, UserId = user.UserId });
            }
        }

        user.IsAdmin = roles.Any(r => r.Name.Equals("Admin", StringComparison.OrdinalIgnoreCase));
        await db.SaveChangesAsync();
        return NoContent();
    }
}
