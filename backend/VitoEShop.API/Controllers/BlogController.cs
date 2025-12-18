using Microsoft.AspNetCore.Mvc;
using VitoEShop.API.Models;
using VitoEShop.API.Services;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class BlogController : ControllerBase
{
    private readonly BlogService _blogService;

    public BlogController(BlogService blogService) => _blogService = blogService;

    public record BlogListItem(string Id, string Slug, string Title, string? Excerpt, string? CoverImageUrl, DateTime CreatedAtUtc, string? Author);

    [HttpGet]
    public async Task<ActionResult<IEnumerable<BlogListItem>>> List([FromQuery] int limit = 3)
    {
        try
        {
            limit = Math.Clamp(limit, 1, 24);
            var items = await _blogService.GetRecentAsync(limit);
            var list = items
                .Select(p => new BlogListItem(
                    p.Id!,
                    p.Slug,
                    p.Title,
                    p.Excerpt,
                    p.CoverImageUrl,
                    p.PublishedAtUtc ?? p.CreatedAtUtc,
                    p.Author))
                .ToList();
            return Ok(list);
        }
        catch (Exception ex)
        {
            return Problem(detail: ex.Message, statusCode: 500);
        }
    }

    [HttpGet("{slug}")]
    public async Task<ActionResult<BlogPost>> GetBySlug([FromRoute] string slug)
    {
        try
        {
            var post = await _blogService.GetBySlugAsync(slug);
            if (post is null) return NotFound();
            return Ok(post);
        }
        catch (Exception ex)
        {
            return Problem(detail: ex.Message, statusCode: 500);
        }
    }
}
