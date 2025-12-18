using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/[controller]")]
[Authorize(Roles = "Admin")]
public class AdminShippingZonesController(AppDbContext db) : ControllerBase
{
    public record ShippingZoneDto(int Id, string Name, string Provinces, int RuleCount);
    public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
    public record UpsertShippingZoneDto(string Name, string Provinces);

    [HttpGet]
    public async Task<ActionResult<Paged<ShippingZoneDto>>> List(
        [FromQuery] string? q,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.ShippingZones.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(z => z.Name.Contains(term));
        }

        var total = await query.CountAsync();
        var ids = await query
            .OrderBy(z => z.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(z => z.Id)
            .ToListAsync();

        var zones = await db.ShippingZones.AsNoTracking()
            .Where(z => ids.Contains(z.Id))
            .OrderBy(z => z.Name)
            .ToListAsync();
        var ruleCounts = await db.ShippingFeeRules.AsNoTracking()
            .Where(r => ids.Contains(r.ZoneId))
            .GroupBy(r => r.ZoneId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        var items = zones.Select(z => new ShippingZoneDto(
            z.Id,
            z.Name,
            z.Provinces,
            ruleCounts.TryGetValue(z.Id, out var count) ? count : 0
        )).ToList();

        return Ok(new Paged<ShippingZoneDto>(items, page, pageSize, total));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ShippingZoneDto>> Get([FromRoute] int id)
    {
        var zone = await db.ShippingZones.AsNoTracking().FirstOrDefaultAsync(z => z.Id == id);
        if (zone is null) return NotFound();
        var ruleCount = await db.ShippingFeeRules.AsNoTracking().CountAsync(r => r.ZoneId == id);
        return Ok(new ShippingZoneDto(zone.Id, zone.Name, zone.Provinces, ruleCount));
    }

    [HttpPost]
    public async Task<ActionResult<ShippingZoneDto>> Create([FromBody] UpsertShippingZoneDto dto)
    {
        var entity = new ShippingZone
        {
            Name = dto.Name.Trim(),
            Provinces = dto.Provinces?.Trim() ?? string.Empty
        };

        db.ShippingZones.Add(entity);
        await db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = entity.Id }, new ShippingZoneDto(entity.Id, entity.Name, entity.Provinces, 0));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] UpsertShippingZoneDto dto)
    {
        var entity = await db.ShippingZones.FirstOrDefaultAsync(z => z.Id == id);
        if (entity is null) return NotFound();

        entity.Name = dto.Name.Trim();
        entity.Provinces = dto.Provinces?.Trim() ?? string.Empty;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var entity = await db.ShippingZones.FirstOrDefaultAsync(z => z.Id == id);
        if (entity is null) return NotFound();

        db.ShippingZones.Remove(entity);
        await db.SaveChangesAsync();
        return NoContent();
    }
}
