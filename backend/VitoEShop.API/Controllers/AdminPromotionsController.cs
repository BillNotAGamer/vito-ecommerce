using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/promotions")]
[Authorize(Roles = "Admin")]
public class AdminPromotionsController(AppDbContext db) : ControllerBase
{
    /*
    Plan (pseudocode):
    1. Inspect Create method: a parameter named `dto` is used to build a Promotion.
    2. Later in the same method a local variable `dto` is declared (`var dto = await BuildDto(...)`),
       which shadows the parameter name and causes CS0841 / CS0136 errors.
    3. Fix: rename the local variable to a different name (e.g., `createdDto` or `resultDto`).
    4. Update the CreatedAtAction return to use the new variable name.
    5. Keep rest of logic unchanged to preserve behavior.
    */

    public record PromotionDto(
        long PromotionId,
        string Name,
        string? Description,
        string Type,
        decimal DiscountValue,
        decimal? MaxDiscount,
        DateTime StartsAtUtc,
        DateTime? EndsAtUtc,
        bool IsActive,
        IReadOnlyList<long> ProductIds
    );

    [HttpGet]
    public async Task<ActionResult<IEnumerable<PromotionDto>>> List()
    {
        var promos = await db.Promotions.AsNoTracking()
            .OrderByDescending(p => p.StartsAtUtc)
            .ToListAsync();
        var ids = promos.Select(p => p.PromotionId).ToList();
        var prodMap = await db.PromotionProducts.AsNoTracking()
            .Where(pp => ids.Contains(pp.PromotionId) && pp.ProductId != null)
            .GroupBy(pp => pp.PromotionId)
            .ToDictionaryAsync(g => g.Key, g => g.Select(x => x.ProductId!.Value).ToList());

        var dtos = promos.Select(p => new PromotionDto(
            p.PromotionId,
            p.Name,
            p.Description,
            p.Type,
            p.DiscountValue,
            p.MaxDiscount,
            p.StartsAtUtc,
            p.EndsAtUtc,
            p.IsActive,
            prodMap.TryGetValue(p.PromotionId, out var list) ? list : new List<long>()
        )).ToList();

        return Ok(dtos);
    }

    public record UpsertPromotionDto(
        string Name,
        string Type,
        decimal DiscountValue,
        decimal? MaxDiscount,
        string? Description,
        DateTime StartsAtUtc,
        DateTime? EndsAtUtc,
        bool IsActive,
        List<long>? ProductIds
    );

    [HttpPost]
    public async Task<ActionResult<PromotionDto>> Create([FromBody] UpsertPromotionDto dto)
    {
        var promotion = new Promotion
        {
            Name = dto.Name.Trim(),
            Description = dto.Description,
            Type = dto.Type,
            DiscountValue = dto.DiscountValue,
            MaxDiscount = dto.MaxDiscount,
            StartsAtUtc = dto.StartsAtUtc.ToUniversalTime(),
            EndsAtUtc = dto.EndsAtUtc?.ToUniversalTime(),
            IsActive = dto.IsActive
        };
        db.Promotions.Add(promotion);
        await db.SaveChangesAsync();

        await SyncPromotionProducts(promotion.PromotionId, dto.ProductIds);

        var createdDto = await BuildDto(promotion.PromotionId);
        return CreatedAtAction(nameof(Detail), new { id = promotion.PromotionId }, createdDto);
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<PromotionDto>> Detail([FromRoute] long id)
    {
        var dto = await BuildDto(id);
        if (dto is null) return NotFound();
        return Ok(dto);
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update([FromRoute] long id, [FromBody] UpsertPromotionDto dto)
    {
        var promo = await db.Promotions.FirstOrDefaultAsync(p => p.PromotionId == id);
        if (promo is null) return NotFound();

        promo.Name = dto.Name.Trim();
        promo.Description = dto.Description;
        promo.Type = dto.Type;
        promo.DiscountValue = dto.DiscountValue;
        promo.MaxDiscount = dto.MaxDiscount;
        promo.StartsAtUtc = dto.StartsAtUtc.ToUniversalTime();
        promo.EndsAtUtc = dto.EndsAtUtc?.ToUniversalTime();
        promo.IsActive = dto.IsActive;

        await db.SaveChangesAsync();
        await SyncPromotionProducts(promo.PromotionId, dto.ProductIds);
        return NoContent();
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete([FromRoute] long id)
    {
        var promo = await db.Promotions.FirstOrDefaultAsync(p => p.PromotionId == id);
        if (promo is null) return NotFound();

        var links = await db.PromotionProducts.Where(pp => pp.PromotionId == id).ToListAsync();
        db.PromotionProducts.RemoveRange(links);
        db.Promotions.Remove(promo);
        await db.SaveChangesAsync();
        return NoContent();
    }

    private async Task SyncPromotionProducts(long promoId, List<long>? productIds)
    {
        if (productIds is null) return;
        var existing = await db.PromotionProducts.Where(pp => pp.PromotionId == promoId && pp.ProductId != null).ToListAsync();
        var req = productIds.Distinct().ToHashSet();

        var toRemove = existing.Where(pp => !req.Contains(pp.ProductId!.Value));
        db.PromotionProducts.RemoveRange(toRemove);

        var existingIds = existing.Select(pp => pp.ProductId!.Value).ToHashSet();
        var toAdd = req.Where(id => !existingIds.Contains(id))
            .Select(id => new PromotionProduct { PromotionId = promoId, ProductId = id });
        await db.PromotionProducts.AddRangeAsync(toAdd);
        await db.SaveChangesAsync();
    }

    private async Task<PromotionDto?> BuildDto(long id)
    {
        var promo = await db.Promotions.AsNoTracking().FirstOrDefaultAsync(p => p.PromotionId == id);
        if (promo is null) return null;
        var productIds = await db.PromotionProducts.AsNoTracking()
            .Where(pp => pp.PromotionId == promo.PromotionId && pp.ProductId != null)
            .Select(pp => pp.ProductId!.Value)
            .ToListAsync();
        return new PromotionDto(
            promo.PromotionId,
            promo.Name,
            promo.Description,
            promo.Type,
            promo.DiscountValue,
            promo.MaxDiscount,
            promo.StartsAtUtc,
            promo.EndsAtUtc,
            promo.IsActive,
            productIds
        );
    }
}
