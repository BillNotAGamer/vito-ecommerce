using System.Linq.Expressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/[controller]")]
[Authorize(Roles = "Admin")]
public class AdminPaymentMethodsController(AppDbContext db) : ControllerBase
{
    public record PaymentMethodDto(int Id, string Name, string Code, string? Description, bool IsActive);
    public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
    public record UpsertPaymentMethodDto(string Name, string Code, string? Description, bool IsActive);

    [HttpGet]
    public async Task<ActionResult<Paged<PaymentMethodDto>>> List(
        [FromQuery] string? q,
        [FromQuery] bool? isActive,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.PaymentMethods.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(p => p.Name.Contains(term) || p.Code.Contains(term));
        }
        if (isActive.HasValue)
        {
            query = query.Where(p => p.IsActive == isActive.Value);
        }

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(p => p.IsActive)
            .ThenBy(p => p.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(ToDtoSelector())
            .ToListAsync();

        return Ok(new Paged<PaymentMethodDto>(items, page, pageSize, total));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<PaymentMethodDto>> Get([FromRoute] int id)
    {
        var method = await db.PaymentMethods.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(ToDtoSelector())
            .FirstOrDefaultAsync();
        return method is null ? NotFound() : Ok(method);
    }

    [HttpPost]
    public async Task<ActionResult<PaymentMethodDto>> Create([FromBody] UpsertPaymentMethodDto dto)
    {
        var code = NormalizeCode(dto.Code);
        if (await db.PaymentMethods.AnyAsync(p => p.Code == code))
        {
            return Conflict(new { message = "Code already exists." });
        }

        var entity = new PaymentMethod
        {
            Name = dto.Name.Trim(),
            Code = code,
            Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
            IsActive = dto.IsActive
        };

        db.PaymentMethods.Add(entity);
        await db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { id = entity.Id }, ToDto(entity));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] UpsertPaymentMethodDto dto)
    {
        var entity = await db.PaymentMethods.FirstOrDefaultAsync(p => p.Id == id);
        if (entity is null) return NotFound();

        var code = NormalizeCode(dto.Code);
        if (!code.Equals(entity.Code, StringComparison.OrdinalIgnoreCase))
        {
            var exists = await db.PaymentMethods.AnyAsync(p => p.Code == code && p.Id != id);
            if (exists) return Conflict(new { message = "Code already exists." });
            entity.Code = code;
        }

        entity.Name = dto.Name.Trim();
        entity.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
        entity.IsActive = dto.IsActive;

        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var entity = await db.PaymentMethods.FirstOrDefaultAsync(p => p.Id == id);
        if (entity is null) return NotFound();

        entity.IsActive = false;
        await db.SaveChangesAsync();
        return NoContent();
    }

    // Changed to Expression<Func<...>> so EF Core can translate the projection into SQL.
    private static Expression<Func<PaymentMethod, PaymentMethodDto>> ToDtoSelector() =>
        p => new PaymentMethodDto(p.Id, p.Name, p.Code, p.Description, p.IsActive);

    private static PaymentMethodDto ToDto(PaymentMethod p) =>
        new(p.Id, p.Name, p.Code, p.Description, p.IsActive);

    private static string NormalizeCode(string? raw) =>
        (raw ?? string.Empty).Trim().ToUpperInvariant();
}
