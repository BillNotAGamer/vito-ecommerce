using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using VitoEShop.API.Extensions;
using static VitoEShop.API.Models.Entities;
using Microsoft.AspNetCore.Authorization;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProductsController(AppDbContext db) : ControllerBase
{
    public record ProductListItem(long ProductId, string Title, string Slug, string? Brand, decimal? MinPrice, decimal? MaxPrice, string? ImageUrl);
    public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

    [HttpGet]
    public async Task<ActionResult<Paged<ProductListItem>>> List(
        [FromQuery] string? q,
        [FromQuery] string? categorySlug,
        [FromQuery] string? sizes,
        [FromQuery] string? colors,
        [FromQuery] decimal? priceMin,
        [FromQuery] decimal? priceMax,
        [FromQuery] string? sort = "newest",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 24)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 60);

        var products = db.Products.AsNoTracking().Where(p => p.Status == "active");

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            products = products.Where(p => p.Title.Contains(term) || (p.Brand != null && p.Brand.Contains(term)));
        }

        if (!string.IsNullOrWhiteSpace(categorySlug))
        {
            var cat = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == categorySlug);
            if (cat is not null)
            {
                var catId = cat.CategoryId;
                products = products.Where(p => db.Set<ProductCategory>().Any(pc => pc.ProductId == p.ProductId && pc.CategoryId == catId));
            }
        }

        // Variant-based filters: size, color, price range
        var variantQuery = db.ProductVariants.AsNoTracking().Where(v => v.IsActive);
        bool needVariantFilter = false;
        HashSet<string>? sizeSet = null;
        HashSet<string>? colorSet = null;

        if (!string.IsNullOrWhiteSpace(sizes))
        {
            sizeSet = sizes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                           .Select(s => s.ToLowerInvariant()).ToHashSet();
            if (sizeSet.Count > 0)
            {
                needVariantFilter = true;
                variantQuery = variantQuery.Where(v => v.Size != null && sizeSet.Contains(v.Size.ToLower()));
            }
        }

        if (!string.IsNullOrWhiteSpace(colors))
        {
            colorSet = colors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                             .Select(s => s.ToLowerInvariant()).ToHashSet();
            if (colorSet.Count > 0)
            {
                needVariantFilter = true;
                variantQuery = variantQuery.Where(v => v.Color != null && colorSet.Contains(v.Color.ToLower()));
            }
        }

        if (priceMin.HasValue)
        {
            needVariantFilter = true;
            variantQuery = variantQuery.Where(v => v.Price >= priceMin.Value);
        }
        if (priceMax.HasValue)
        {
            needVariantFilter = true;
            variantQuery = variantQuery.Where(v => v.Price <= priceMax.Value);
        }

        if (needVariantFilter)
        {
            var productWithMatchingVariants = variantQuery.Select(v => v.ProductId).Distinct();
            products = products.Where(p => productWithMatchingVariants.Contains(p.ProductId));
        }

        // Sorting
        products = sort switch
        {
            "price_asc" => products.OrderBy(p => db.ProductVariants.Where(v => v.ProductId == p.ProductId && v.IsActive).Min(v => (decimal?)v.Price)),
            "price_desc" => products.OrderByDescending(p => db.ProductVariants.Where(v => v.ProductId == p.ProductId && v.IsActive).Max(v => (decimal?)v.Price)),
            _ => products.OrderByDescending(p => p.CreatedAtUtc)
        };

        var total = await products.CountAsync();
        var pageItems = await products.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var ids = pageItems.Select(p => p.ProductId).ToList();

        // Compute price ranges for returned products
        var priceRanges = await db.ProductVariants.AsNoTracking()
            .Where(v => ids.Contains(v.ProductId) && v.IsActive)
            .GroupBy(v => v.ProductId)
            .Select(g => new
            {
                ProductId = g.Key,
                MinPrice = g.Min(x => (decimal?)x.Price),
                MaxPrice = g.Max(x => (decimal?)x.Price)
            })
            .ToDictionaryAsync(x => x.ProductId);

        // Pick primary or first image
        var rawImages = await db.ProductImages.AsNoTracking()
            .Where(i => ids.Contains(i.ProductId))
            .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder)
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Url = g.First().Url })
            .ToListAsync();
        var imageByProduct = rawImages.ToDictionary(
            x => x.ProductId,
            x => ImageUrlHelper.ResolveImageUrl(Request, x.Url));

        var resultItems = pageItems.Select(p => new ProductListItem(
            p.ProductId,
            p.Title,
            p.Slug,
            p.Brand,
            priceRanges.TryGetValue(p.ProductId, out var pr) ? pr.MinPrice : null,
            priceRanges.TryGetValue(p.ProductId, out pr) ? pr.MaxPrice : null,
            imageByProduct.TryGetValue(p.ProductId, out var u) ? u : null
        )).ToList();

        return Ok(new Paged<ProductListItem>(resultItems, page, pageSize, total));
    }

    public record ProductDetail(
        long ProductId,
        string Title,
        string Slug,
        string? Description,
        string? Material,
        string? Brand,
        IReadOnlyList<string> Categories,
        IReadOnlyList<ProductImageDto> Images,
        IReadOnlyList<VariantDto> Variants
    );
    public record ProductImageDto(long ImageId, string Url, string? AltText, int SortOrder, bool IsPrimary);
    public record VariantDto(long VariantId, string Sku, string? Size, string? Color, decimal Price, decimal? CompareAtPrice, int Stock);

    [HttpGet("{slug}")]
    public async Task<ActionResult<ProductDetail>> GetBySlug([FromRoute] string slug)
    {
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug && p.Status == "active");
        if (product is null) return NotFound();

        var categories = await (from pc in db.Set<ProductCategory>().AsNoTracking()
                                join c in db.Categories.AsNoTracking() on pc.CategoryId equals c.CategoryId
                                where pc.ProductId == product.ProductId
                                orderby c.SortOrder
                                select c.Name).ToListAsync();

        var imageEntities = await db.ProductImages.AsNoTracking()
            .Where(i => i.ProductId == product.ProductId)
            .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder)
            .ToListAsync();
        var images = imageEntities
            .Select(i => new ProductImageDto(
                i.ImageId,
                ImageUrlHelper.ResolveImageUrl(Request, i.Url),
                i.AltText,
                i.SortOrder,
                i.IsPrimary))
            .ToList();

        // Variants + stock
        var variantList = await db.ProductVariants.AsNoTracking()
            .Where(v => v.ProductId == product.ProductId && v.IsActive)
            .Select(v => new { v.VariantId, v.Sku, v.Size, v.Color, v.Price, v.CompareAtPrice })
            .ToListAsync();

        var vIds = variantList.Select(v => v.VariantId).ToList();
        var stocks = await db.Inventory.AsNoTracking()
            .Where(inv => vIds.Contains(inv.VariantId))
            .GroupBy(inv => inv.VariantId)
            .Select(g => new { VariantId = g.Key, Stock = g.Sum(x => x.OnHand - x.Reserved) })
            .ToDictionaryAsync(x => x.VariantId, x => x.Stock);

        var variants = variantList
            .Select(v => new VariantDto(v.VariantId, v.Sku, v.Size, v.Color, v.Price, v.CompareAtPrice,
                                         stocks.TryGetValue(v.VariantId, out var s) ? s : 0))
            .ToList();

        var dto = new ProductDetail(
            product.ProductId,
            product.Title,
            product.Slug,
            product.Description,
            product.Material,
            product.Brand,
            categories,
            images,
            variants
        );

        return Ok(dto);
    }

    public record SuggestItem(string Title, string Slug, string? ImageUrl);
    [HttpGet("suggest")]
    public async Task<ActionResult<IEnumerable<SuggestItem>>> Suggest([FromQuery] string term, [FromQuery] int limit = 5)
    {
        if (string.IsNullOrWhiteSpace(term)) return Ok(Array.Empty<SuggestItem>());
        limit = Math.Clamp(limit, 1, 20);
        var q = term.Trim();
        var products = await db.Products.AsNoTracking()
            .Where(p => p.Status == "active" && (p.Title.Contains(q) || (p.Brand != null && p.Brand.Contains(q))))
            .OrderByDescending(p => p.CreatedAtUtc)
            .Take(limit)
            .ToListAsync();
        var ids = products.Select(p => p.ProductId).ToList();
        var suggestionImages = await db.ProductImages.AsNoTracking()
            .Where(i => ids.Contains(i.ProductId))
            .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder)
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Url = g.First().Url })
            .ToListAsync();
        var imageByProduct = suggestionImages.ToDictionary(
            x => x.ProductId,
            x => ImageUrlHelper.ResolveImageUrl(Request, x.Url));
        var items = products.Select(p => new SuggestItem(p.Title, p.Slug, imageByProduct.TryGetValue(p.ProductId, out var u) ? u : null)).ToList();
        return Ok(items);
    }

    public record FacetsResponse(IReadOnlyList<string> Sizes, IReadOnlyList<string> Colors, IReadOnlyList<string> Brands, decimal? PriceMin, decimal? PriceMax);
    [HttpGet("facets")]
    public async Task<ActionResult<FacetsResponse>> Facets([FromQuery] string? q, [FromQuery] string? categorySlug)
    {
        var products = db.Products.AsNoTracking().Where(p => p.Status == "active");
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            products = products.Where(p => p.Title.Contains(term) || (p.Brand != null && p.Brand.Contains(term)));
        }
        if (!string.IsNullOrWhiteSpace(categorySlug))
        {
            var cat = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == categorySlug);
            if (cat is not null)
            {
                var catId = cat.CategoryId;
                products = products.Where(p => db.Set<ProductCategory>().Any(pc => pc.ProductId == p.ProductId && pc.CategoryId == catId));
            }
        }
        var productIds = await products.Select(p => p.ProductId).ToListAsync();
        if (productIds.Count == 0)
            return Ok(new FacetsResponse(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), null, null));

        var brands = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.ProductId) && p.Brand != null)
            .Select(p => p.Brand!)
            .Distinct()
            .OrderBy(s => s)
            .ToListAsync();

        var variants = db.ProductVariants.AsNoTracking()
            .Where(v => v.IsActive && productIds.Contains(v.ProductId));

        var sizes = await variants.Where(v => v.Size != null).Select(v => v.Size!).Distinct().OrderBy(s => s).ToListAsync();
        var colors = await variants.Where(v => v.Color != null).Select(v => v.Color!).Distinct().OrderBy(s => s).ToListAsync();
        var priceMin = await variants.MinAsync(v => (decimal?)v.Price);
        var priceMax = await variants.MaxAsync(v => (decimal?)v.Price);

        return Ok(new FacetsResponse(sizes, colors, brands, priceMin, priceMax));
    }

    public record HomeSections(
        IReadOnlyList<ProductListItem> New,
        IReadOnlyList<ProductListItem> Discounted,
        IReadOnlyList<ProductListItem> BestSelling
    );

    [HttpGet("home")]
    public async Task<ActionResult<HomeSections>> Home([FromQuery] int limit = 8)
    {
        limit = Math.Clamp(limit, 1, 24);

        // New
        var newProducts = await db.Products.AsNoTracking()
            .Where(p => p.Status == "active")
            .OrderByDescending(p => p.CreatedAtUtc)
            .Take(limit)
            .ToListAsync();

        // Discounted: products with any variant having CompareAtPrice > Price
        var discountedProductIds = await db.ProductVariants.AsNoTracking()
            .Where(v => v.IsActive && v.CompareAtPrice.HasValue && v.CompareAtPrice.Value > v.Price)
            .GroupBy(v => v.ProductId)
            .Select(g => new { ProductId = g.Key, MaxDiscount = g.Max(x => x.CompareAtPrice!.Value - x.Price) })
            .OrderByDescending(x => x.MaxDiscount)
            .Take(limit)
            .Select(x => x.ProductId)
            .ToListAsync();

        var discountedProducts = await db.Products.AsNoTracking()
            .Where(p => discountedProductIds.Contains(p.ProductId))
            .ToListAsync();

        // BestSelling: by order items quantity
        var bestProductIds = await db.OrderItems.AsNoTracking()
            .GroupBy(oi => oi.ProductId)
            .Select(g => new { ProductId = g.Key, Qty = g.Sum(x => x.Quantity) })
            .OrderByDescending(x => x.Qty)
            .Take(limit)
            .Select(x => x.ProductId)
            .ToListAsync();

        var bestProducts = await db.Products.AsNoTracking()
            .Where(p => bestProductIds.Contains(p.ProductId))
            .ToListAsync();

        IReadOnlyList<ProductListItem> BuildList(IReadOnlyList<Product> prods)
        {
            var ids = prods.Select(p => p.ProductId).ToList();
            if (ids.Count == 0) return Array.Empty<ProductListItem>();

            var priceRanges = db.ProductVariants.AsNoTracking()
                .Where(v => ids.Contains(v.ProductId) && v.IsActive)
                .GroupBy(v => v.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    MinPrice = g.Min(x => (decimal?)x.Price),
                    MaxPrice = g.Max(x => (decimal?)x.Price)
                })
                .ToDictionary(x => x.ProductId);

            var imageByProduct = db.ProductImages.AsNoTracking()
                .Where(i => ids.Contains(i.ProductId))
                .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder)
                .GroupBy(i => i.ProductId)
                .Select(g => new { ProductId = g.Key, Url = g.First().Url })
                .AsEnumerable()
                .ToDictionary(x => x.ProductId, x => ImageUrlHelper.ResolveImageUrl(Request, x.Url));

            return prods.Select(p => new ProductListItem(
                p.ProductId,
                p.Title,
                p.Slug,
                p.Brand,
                priceRanges.TryGetValue(p.ProductId, out var pr) ? pr.MinPrice : null,
                priceRanges.TryGetValue(p.ProductId, out pr) ? pr.MaxPrice : null,
                imageByProduct.TryGetValue(p.ProductId, out var u) ? u : null
            )).ToList();
        }

        var sections = new HomeSections(
            BuildList(newProducts),
            BuildList(discountedProducts),
            BuildList(bestProducts)
        );

        return Ok(sections);
    }

    [HttpGet("{slug}/related")]
    public async Task<ActionResult<IEnumerable<ProductListItem>>> Related([FromRoute] string slug, [FromQuery] int limit = 8)
    {
        limit = Math.Clamp(limit, 1, 24);
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug);
        if (product is null) return NotFound();

        var catIds = await db.Set<ProductCategory>().AsNoTracking()
            .Where(pc => pc.ProductId == product.ProductId)
            .Select(pc => pc.CategoryId).ToListAsync();

        var related = await db.Products.AsNoTracking()
            .Where(p => p.Status == "active" && p.ProductId != product.ProductId && db.Set<ProductCategory>().Any(pc => pc.ProductId == p.ProductId && catIds.Contains(pc.CategoryId)))
            .OrderByDescending(p => p.CreatedAtUtc)
            .Take(limit)
            .ToListAsync();

        var ids = related.Select(p => p.ProductId).ToList();
        var priceRanges = await db.ProductVariants.AsNoTracking()
            .Where(v => ids.Contains(v.ProductId) && v.IsActive)
            .GroupBy(v => v.ProductId)
            .Select(g => new { ProductId = g.Key, MinPrice = g.Min(x => (decimal?)x.Price), MaxPrice = g.Max(x => (decimal?)x.Price) })
            .ToDictionaryAsync(x => x.ProductId);

        var relatedImages = await db.ProductImages.AsNoTracking()
            .Where(i => ids.Contains(i.ProductId))
            .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder)
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Url = g.First().Url })
            .ToListAsync();
        var imageByProduct = relatedImages.ToDictionary(
            x => x.ProductId,
            x => ImageUrlHelper.ResolveImageUrl(Request, x.Url));

        var items = related.Select(p => new ProductListItem(
            p.ProductId,
            p.Title,
            p.Slug,
            p.Brand,
            priceRanges.TryGetValue(p.ProductId, out var pr) ? pr.MinPrice : null,
            priceRanges.TryGetValue(p.ProductId, out pr) ? pr.MaxPrice : null,
            imageByProduct.TryGetValue(p.ProductId, out var u) ? u : null
        )).ToList();

        return Ok(items);
    }

    public record ReviewDto(long ReviewId, byte Rating, string? Title, string? Content, DateTime CreatedAtUtc, string? CustomerName);
    public record CreateReviewDto(byte Rating, string? Title, string? Content);

    [HttpGet("{slug}/reviews")]
    public async Task<ActionResult<IEnumerable<ReviewDto>>> GetReviews([FromRoute] string slug)
    {
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug);
        if (product is null) return NotFound();

        var reviews = await db.ProductReviews.AsNoTracking()
            .Where(r => r.ProductId == product.ProductId && (r.IsApproved || !r.IsApproved))
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync();

        // Try to map customer name if exists
        var customerIds = reviews.Select(r => r.CustomerId).Distinct().ToList();
        var names = await db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.CustomerId))
            .ToDictionaryAsync(c => c.CustomerId, c => c.FullName);

        var dtos = reviews.Select(r => new ReviewDto(r.ReviewId, r.Rating, r.Title, r.Content, r.CreatedAtUtc, names.TryGetValue(r.CustomerId, out var n) ? n : null)).ToList();
        return Ok(dtos);
    }

    [Authorize]
    [HttpPost("{slug}/reviews")]
    public async Task<ActionResult<ReviewDto>> CreateReview([FromRoute] string slug, [FromBody] CreateReviewDto dto)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Slug == slug);
        if (product is null) return NotFound();
        if (dto.Rating < 1 || dto.Rating > 5) return BadRequest(new { message = "Rating must be 1-5" });

        // Find or create Customer by email
        var email = User.Claims.FirstOrDefault(c => c.Type == System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Email)?.Value;
        var name = User.Identity?.Name ?? email ?? "Customer";
        if (string.IsNullOrWhiteSpace(email)) return Unauthorized();

        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Email == email);
        if (customer == null)
        {
            customer = new Customer { Email = email, FullName = name };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
        }

        var review = new ProductReview
        {
            ProductId = product.ProductId,
            CustomerId = customer.CustomerId,
            Rating = dto.Rating,
            Title = dto.Title,
            Content = dto.Content,
            IsApproved = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        db.ProductReviews.Add(review);
        await db.SaveChangesAsync();

        return Ok(new ReviewDto(review.ReviewId, review.Rating, review.Title, review.Content, review.CreatedAtUtc, customer.FullName));
    }
}
