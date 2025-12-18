using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CategoriesController(AppDbContext db) : ControllerBase
{
    public record CategoryDto(int CategoryId, int? ParentId, string Name, string Slug, bool IsActive, int SortOrder);

    [HttpGet]
    public async Task<ActionResult<IEnumerable<CategoryDto>>> GetAll()
    {
        var items = await db.Categories.AsNoTracking()
            .OrderBy(c => c.SortOrder)
            .Select(c => new CategoryDto(c.CategoryId, c.ParentId, c.Name, c.Slug, c.IsActive, c.SortOrder))
            .ToListAsync();
        return Ok(items);
    }
}

