using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VitoEShop.API.Models;
using VitoEShop.API.Services;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/blog")]
[Authorize(Roles = "Admin")]
public class AdminBlogController(BlogService blogService) : ControllerBase
{
    public record AdminBlogPostListItem(string Id, string Title, string Slug, string? Category, DateTime? PublishedAt, bool IsPublished);

    public record AdminBlogPostDto(
        string Id,
        string Title,
        string Slug,
        string? Excerpt,
        string? Content,
        string? CoverImageUrl,
        string? Author,
        string? Category,
        IReadOnlyList<string>? Tags,
        DateTime? PublishedAt,
        bool IsPublished,
        DateTime CreatedAtUtc,
        DateTime? UpdatedAtUtc
    );

    public record AdminBlogPostCreateDto(
        string Title,
        string Slug,
        string? Excerpt,
        string? Content,
        string? CoverImageUrl,
        string? Author,
        string? Category,
        List<string>? Tags,
        bool IsPublished,
        DateTime? PublishedAt
    );

    public record AdminBlogPostUpdateDto(
        string Title,
        string Slug,
        string? Excerpt,
        string? Content,
        string? CoverImageUrl,
        string? Author,
        string? Category,
        List<string>? Tags,
        bool IsPublished,
        DateTime? PublishedAt
    );

    public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, long Total);

    [HttpGet("posts")]
    public async Task<ActionResult<Paged<AdminBlogPostListItem>>> List(
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var (items, total) = await blogService.GetPagedAsync(search, page, pageSize, HttpContext.RequestAborted);
        var list = items.Select(p => new AdminBlogPostListItem(
            p.Id!,
            p.Title,
            p.Slug,
            p.Category,
            p.PublishedAtUtc ?? p.CreatedAtUtc,
            p.IsPublished
        )).ToList();

        return Ok(new Paged<AdminBlogPostListItem>(list, page, pageSize, total));
    }

    [HttpGet("posts/{id}")]
    public async Task<ActionResult<AdminBlogPostDto>> GetById([FromRoute] string id)
    {
        var post = await blogService.GetByIdAsync(id, HttpContext.RequestAborted);
        if (post is null) return NotFound();

        return Ok(ToDto(post));
    }

    [HttpPost("posts")]
    public async Task<ActionResult<AdminBlogPostDto>> Create([FromBody] AdminBlogPostCreateDto dto)
    {
        var normalizedSlug = NormalizeSlug(dto.Slug);
        if (string.IsNullOrWhiteSpace(dto.Title?.Trim()) || string.IsNullOrWhiteSpace(normalizedSlug))
        {
            return BadRequest(new { message = "Title and slug are required." });
        }

        if (await blogService.SlugExistsAsync(normalizedSlug, cancellationToken: HttpContext.RequestAborted))
        {
            return Conflict(new { message = "Slug already exists." });
        }

        var post = new BlogPost
        {
            Title = dto.Title.Trim(),
            Slug = normalizedSlug,
            Excerpt = dto.Excerpt,
            Content = dto.Content,
            CoverImageUrl = dto.CoverImageUrl,
            Author = dto.Author,
            Category = NormalizeCategory(dto.Category),
            Tags = NormalizeTags(dto.Tags),
            IsPublished = dto.IsPublished,
            PublishedAtUtc = dto.IsPublished ? dto.PublishedAt ?? DateTime.UtcNow : null
        };

        await blogService.CreateAsync(post, HttpContext.RequestAborted);
        return CreatedAtAction(nameof(GetById), new { id = post.Id }, ToDto(post));
    }

    [HttpPut("posts/{id}")]
    public async Task<IActionResult> Update([FromRoute] string id, [FromBody] AdminBlogPostUpdateDto dto)
    {
        var post = await blogService.GetByIdAsync(id, HttpContext.RequestAborted);
        if (post is null) return NotFound();

        var normalizedSlug = NormalizeSlug(dto.Slug);
        if (string.IsNullOrWhiteSpace(dto.Title?.Trim()) || string.IsNullOrWhiteSpace(normalizedSlug))
        {
            return BadRequest(new { message = "Title and slug are required." });
        }

        if (!normalizedSlug.Equals(post.Slug, StringComparison.OrdinalIgnoreCase) &&
            await blogService.SlugExistsAsync(normalizedSlug, id, HttpContext.RequestAborted))
        {
            return Conflict(new { message = "Slug already exists." });
        }

        post.Title = dto.Title.Trim();
        post.Slug = normalizedSlug;
        post.Excerpt = dto.Excerpt;
        post.Content = dto.Content;
        post.CoverImageUrl = dto.CoverImageUrl;
        post.Author = dto.Author;
        post.Category = NormalizeCategory(dto.Category);
        post.Tags = NormalizeTags(dto.Tags);
        post.IsPublished = dto.IsPublished;
        post.PublishedAtUtc = dto.IsPublished
            ? dto.PublishedAt ?? post.PublishedAtUtc ?? DateTime.UtcNow
            : null;

        var updated = await blogService.UpdateAsync(post, HttpContext.RequestAborted);
        if (!updated) return NotFound();
        return NoContent();
    }

    [HttpDelete("posts/{id}")]
    public async Task<IActionResult> Delete([FromRoute] string id)
    {
        var deleted = await blogService.DeleteAsync(id, HttpContext.RequestAborted);
        if (!deleted) return NotFound();
        return NoContent();
    }

    private static AdminBlogPostDto ToDto(BlogPost post)
    {
        return new AdminBlogPostDto(
            post.Id!,
            post.Title,
            post.Slug,
            post.Excerpt,
            post.Content,
            post.CoverImageUrl,
            post.Author,
            post.Category,
            post.Tags,
            post.PublishedAtUtc ?? post.CreatedAtUtc,
            post.IsPublished,
            post.CreatedAtUtc,
            post.UpdatedAtUtc
        );
    }

    private static string NormalizeSlug(string? slug) =>
        (slug ?? string.Empty).Trim().ToLowerInvariant().Replace(' ', '-');

    private static string? NormalizeCategory(string? category) =>
        string.IsNullOrWhiteSpace(category) ? null : category.Trim();

    private static List<string>? NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags is null) return null;
        var cleaned = tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return cleaned.Count == 0 ? null : cleaned;
    }
}

