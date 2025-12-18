using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/categories")]
[Authorize(Roles = "Admin")]
public class AdminCategoriesController(AppDbContext db) : ControllerBase
{
    public record CategoryDto(int CategoryId, int? ParentId, string Name, string Slug, bool IsActive, int SortOrder);

    [HttpGet]
    public async Task<ActionResult<IEnumerable<CategoryDto>>> List()
    {
        var items = await db.Categories.AsNoTracking()
            .OrderBy(c => c.SortOrder)
            .Select(c => new CategoryDto(c.CategoryId, c.ParentId, c.Name, c.Slug, c.IsActive, c.SortOrder))
            .ToListAsync();
        return Ok(items);
    }

    public record UpsertCategoryDto(string Name, string Slug, int? ParentId, bool IsActive, int SortOrder);

    [HttpPost]
    public async Task<ActionResult<CategoryDto>> Create([FromBody] UpsertCategoryDto dto)
    {
        var slug = NormalizeSlug(dto.Slug);
        if (await db.Categories.AnyAsync(c => c.Slug == slug))
            return Conflict(new { message = "Slug already exists." });

        var cat = new Category
        {
            Name = dto.Name.Trim(),
            Slug = slug,
            ParentId = dto.ParentId,
            IsActive = dto.IsActive,
            SortOrder = dto.SortOrder
        };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(List), new CategoryDto(cat.CategoryId, cat.ParentId, cat.Name, cat.Slug, cat.IsActive, cat.SortOrder));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] UpsertCategoryDto dto)
    {
        var cat = await db.Categories.FirstOrDefaultAsync(c => c.CategoryId == id);
        if (cat is null) return NotFound();

        var slug = NormalizeSlug(dto.Slug);
        if (!string.Equals(slug, cat.Slug, StringComparison.OrdinalIgnoreCase) &&
            await db.Categories.AnyAsync(c => c.Slug == slug))
        {
            return Conflict(new { message = "Slug already exists." });
        }

        cat.Name = dto.Name.Trim();
        cat.Slug = slug;
        cat.ParentId = dto.ParentId;
        cat.IsActive = dto.IsActive;
        cat.SortOrder = dto.SortOrder;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var cat = await db.Categories.FirstOrDefaultAsync(c => c.CategoryId == id);
        if (cat is null) return NotFound();
        db.Categories.Remove(cat);
        await db.SaveChangesAsync();
        return NoContent();
    }

    private static string NormalizeSlug(string slug) =>
        (slug ?? string.Empty).Trim().ToLowerInvariant().Replace(' ', '-');
}

