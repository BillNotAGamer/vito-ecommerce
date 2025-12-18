using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitoEShop.API.Data;
using VitoEShop.API.Extensions;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/admin/products")]
[Authorize(Roles = "Admin")]
public class AdminProductsController(AppDbContext db, IWebHostEnvironment env) : ControllerBase
{
    private static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".webp",
        ".gif"
    };  
    private const long MaxImageBytes = 10 * 1024 * 1024;
    public record ProductListItem(
        long ProductId,
        string Title,
        string Slug,
        string Status,
        string? Brand,
        DateTime CreatedAtUtc,
        int VariantCount,
        int TotalStock
    );

    public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

    [HttpGet]
    public async Task<ActionResult<Paged<ProductListItem>>> List(
        [FromQuery] string? q,
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.Products.AsNoTracking();

        var normalizedStatus = NormalizeStatusOrNull(status);
        if (normalizedStatus is null)
        {
            query = query.Where(p => p.Status != "deleted");
        }
        else
        {
            query = query.Where(p => p.Status == normalizedStatus);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(p => p.Title.Contains(term) || (p.Sku != null && p.Sku.Contains(term)));
        }

        var total = await query.CountAsync();
        var products = await query
            .OrderByDescending(p => p.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var ids = products.Select(p => p.ProductId).ToList();
        var variantCounts = await db.ProductVariants.AsNoTracking()
            .Where(v => ids.Contains(v.ProductId))
            .GroupBy(v => v.ProductId)
            .Select(g => new { ProductId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProductId, x => x.Count);

        var stockByProduct = await (from inv in db.Inventory.AsNoTracking()
                                    join variant in db.ProductVariants.AsNoTracking() on inv.VariantId equals variant.VariantId
                                    where ids.Contains(variant.ProductId)
                                    select new { variant.ProductId, Stock = inv.OnHand - inv.Reserved })
            .GroupBy(x => x.ProductId)
            .Select(g => new { ProductId = g.Key, Stock = g.Sum(x => x.Stock) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Stock);

        var items = products.Select(p => new ProductListItem(
            p.ProductId,
            p.Title,
            p.Slug,
            p.Status,
            p.Brand,
            p.CreatedAtUtc,
            variantCounts.TryGetValue(p.ProductId, out var cnt) ? cnt : 0,
            stockByProduct.TryGetValue(p.ProductId, out var stock) ? stock : 0
        )).ToList();

        return Ok(new Paged<ProductListItem>(items, page, pageSize, total));
    }

    public record ProductDetailDto(
        long ProductId,
        string Title,
        string Slug,
        string? Description,
        string? Material,
        string? Brand,
        string Status,
        IReadOnlyList<int> CategoryIds,
        IReadOnlyList<ProductImageDto> Images,
        IReadOnlyList<VariantDto> Variants,
        IReadOnlyList<long> PromotionIds,
        IReadOnlyList<ActivityLogDto> Activity
    );

    public record ProductImageDto(
        long ImageId,
        string Url,
        string? AltText,
        int SortOrder,
        bool IsPrimary
    );

    public record ActivityLogDto(
        DateTime CreatedAtUtc,
        string Action,
        string? Detail,
        string ActorName
    );

    public record UploadProductImageDto(
        IFormFile? File,
        string? Url,
        string? AltText,
        bool? IsPrimary,
        int? SortOrder
    );

    public record UpdateProductImageDto(
        string? AltText,
        bool? IsPrimary,
        int? SortOrder
    );

    public record ReorderImagesDto(List<ImageOrderDto> Items);

    public record ImageOrderDto(long ImageId, int SortOrder);

    public record UpdateProductPromotionsDto(List<long> PromotionIds);

    public record VariantDto(
        long VariantId,
        string Sku,
        string? Size,
        string? Color,
        decimal Price,
        decimal? CompareAtPrice,
        bool IsActive,
        int Stock
    );

    [HttpGet("{id:long}")]
    public async Task<ActionResult<ProductDetailDto>> Detail([FromRoute] long id)
    {
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == id);
        if (product is null) return NotFound();

        var categoryIds = await db.Set<ProductCategory>().AsNoTracking()
            .Where(pc => pc.ProductId == product.ProductId)
            .Select(pc => pc.CategoryId)
            .ToListAsync();

        var imageEntities = await db.ProductImages.AsNoTracking()
            .Where(i => i.ProductId == product.ProductId)
            .OrderBy(i => i.SortOrder)
            .ToListAsync();
        var images = imageEntities.Select(i => new ProductImageDto(
            i.ImageId,
            ImageUrlHelper.ResolveImageUrl(Request, i.Url),
            i.AltText,
            i.SortOrder,
            i.IsPrimary
        )).ToList();

        var variants = await db.ProductVariants.AsNoTracking()
            .Where(v => v.ProductId == product.ProductId)
            .Select(v => new { v.VariantId, v.Sku, v.Size, v.Color, v.Price, v.CompareAtPrice, v.IsActive })
            .ToListAsync();

        var variantIds = variants.Select(v => v.VariantId).ToList();
        var stock = await db.Inventory.AsNoTracking()
            .Where(inv => variantIds.Contains(inv.VariantId))
            .GroupBy(inv => inv.VariantId)
            .Select(g => new { VariantId = g.Key, Stock = g.Sum(x => x.OnHand - x.Reserved) })
            .ToDictionaryAsync(x => x.VariantId, x => x.Stock);

        var promotionIds = await db.PromotionProducts.AsNoTracking()
            .Where(pp => pp.ProductId == product.ProductId && pp.VariantId == null)
            .Select(pp => pp.PromotionId)
            .ToListAsync();

        var activityLogs = await db.AdminActivityLogs.AsNoTracking()
            .Where(a => a.Entity == "Product" && a.EntityId == product.ProductId.ToString())
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(15)
            .ToListAsync();
        var actorIds = activityLogs.Select(a => a.ActorUserId).Distinct().ToList();
        var actorNames = actorIds.Count > 0
            ? await db.Users.AsNoTracking()
                .Where(u => actorIds.Contains(u.UserId))
                .ToDictionaryAsync(u => u.UserId, u => u.FullName)
            : new Dictionary<Guid, string>();
        var activity = activityLogs.Select(a => new ActivityLogDto(
            a.CreatedAtUtc,
            a.Action,
            a.Detail,
            actorNames.TryGetValue(a.ActorUserId, out var name) ? name : "System"
        )).ToList();

        var dto = new ProductDetailDto(
            product.ProductId,
            product.Title,
            product.Slug,
            product.Description,
            product.Material,
            product.Brand,
            product.Status,
            categoryIds,
            images,
            variants.Select(v => new VariantDto(
                v.VariantId,
                v.Sku,
                v.Size,
                v.Color,
                v.Price,
                v.CompareAtPrice,
                v.IsActive,
                stock.TryGetValue(v.VariantId, out var s) ? s : 0
            )).ToList(),
            promotionIds,
            activity
        );

        return Ok(dto);
    }

    public record UpsertProductDto(
        string Title,
        string Slug,
        string? Description,
        string? Material,
        string? Brand,
        string Status,
        List<int>? CategoryIds
    );

    [HttpPost]
    public async Task<ActionResult<ProductDetailDto>> Create([FromBody] UpsertProductDto dto)
    {
        var slug = dto.Slug?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(slug))
        {
            return BadRequest(new { message = "Slug is required." });
        }

        if (await db.Products.AnyAsync(p => p.Slug == slug))
        {
            return Conflict(new { message = "Slug already exists" });
        }

        var status = NormalizeStatus(dto.Status);
        if (status == "active")
        {
            status = "draft";
        }

        var product = new Product
        {
            Title = dto.Title.Trim(),
            Slug = slug,
            Description = dto.Description,
            Material = dto.Material,
            Brand = dto.Brand,
            Status = status
        };

        db.Products.Add(product);
        await db.SaveChangesAsync();

        await SyncCategoriesAsync(product.ProductId, dto.CategoryIds);

        await LogActivityAsync("ProductCreated", product.ProductId, $"Created {product.Title}");
        return await Detail(product.ProductId);
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update([FromRoute] long id, [FromBody] UpsertProductDto dto)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.ProductId == id);
        if (product is null) return NotFound();

        if (!string.IsNullOrWhiteSpace(dto.Slug) && dto.Slug != product.Slug)
        {
            var normalized = dto.Slug.Trim().ToLowerInvariant();
            if (await db.Products.AnyAsync(p => p.Slug == normalized && p.ProductId != id))
                return Conflict(new { message = "Slug already exists" });
            product.Slug = normalized;
        }

        product.Title = dto.Title ?? product.Title;
        product.Description = dto.Description;
        product.Material = dto.Material;
        product.Brand = dto.Brand;
        if (!string.IsNullOrWhiteSpace(dto.Status))
        {
            var normalizedStatus = NormalizeStatus(dto.Status);
            if (normalizedStatus == "active" && !await HasSellableInventoryAsync(product.ProductId))
            {
                return BadRequest(new { message = "At least one active variant with available stock is required before activating this product." });
            }
            product.Status = normalizedStatus;
        }
        product.UpdatedAtUtc = DateTime.UtcNow;

        await db.SaveChangesAsync();
        await SyncCategoriesAsync(product.ProductId, dto.CategoryIds);
        await LogActivityAsync("ProductUpdated", product.ProductId, "Updated product details");
        return NoContent();
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete([FromRoute] long id)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.ProductId == id);
        if (product is null) return NotFound();

        if (product.Status == "deleted")
        {
            return NoContent();
        }

        product.Status = "deleted";
        product.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        await LogActivityAsync("ProductDeleted", id, $"Soft deleted {product.Title}");
        return NoContent();
    }

    [HttpPost("{id:long}/images")]
    [RequestSizeLimit(10_000_000)]
    public async Task<ActionResult<ProductImageDto>> UploadImage([FromRoute] long id, [FromForm] UploadProductImageDto dto)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.ProductId == id);
        if (product is null) return NotFound();

        string? storedUrl = null;
        if (dto.File != null && dto.File.Length > 0)
        {
            try
            {
                storedUrl = await SaveProductImageAsync(dto.File);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }
        else if (!string.IsNullOrWhiteSpace(dto.Url))
        {
            storedUrl = dto.Url.Trim();
        }

        if (string.IsNullOrWhiteSpace(storedUrl))
        {
            return BadRequest(new { message = "Image file or URL is required." });
        }

        var currentMax = await db.ProductImages
            .Where(i => i.ProductId == id)
            .Select(i => (int?)i.SortOrder)
            .MaxAsync() ?? -1;

        var image = new ProductImage
        {
            ProductId = id,
            Url = storedUrl,
            AltText = dto.AltText,
            SortOrder = dto.SortOrder ?? currentMax + 1,
            IsPrimary = dto.IsPrimary ?? false
        };

        if (!await db.ProductImages.AnyAsync(i => i.ProductId == id))
        {
            image.IsPrimary = true;
        }
        else if (image.IsPrimary)
        {
            var existing = await db.ProductImages.Where(i => i.ProductId == id && i.IsPrimary).ToListAsync();
            foreach (var entry in existing)
            {
                entry.IsPrimary = false;
            }
        }

        db.ProductImages.Add(image);
        await db.SaveChangesAsync();

        await LogActivityAsync("ProductImageAdded", id, $"Added image {image.ImageId}");
        var dtoResponse = new ProductImageDto(
            image.ImageId,
            ImageUrlHelper.ResolveImageUrl(Request, image.Url),
            image.AltText,
            image.SortOrder,
            image.IsPrimary
        );
        return CreatedAtAction(nameof(Detail), new { id }, dtoResponse);
    }

    [HttpPut("{id:long}/images/{imageId:long}")]
    public async Task<IActionResult> UpdateImage([FromRoute] long id, [FromRoute] long imageId, [FromBody] UpdateProductImageDto dto)
    {
        var image = await db.ProductImages.FirstOrDefaultAsync(i => i.ProductId == id && i.ImageId == imageId);
        if (image is null) return NotFound();

        if (dto.AltText != null)
        {
            image.AltText = dto.AltText;
        }
        if (dto.SortOrder.HasValue)
        {
            image.SortOrder = dto.SortOrder.Value;
        }
        if (dto.IsPrimary.HasValue)
        {
            if (dto.IsPrimary.Value && !image.IsPrimary)
            {
                var others = await db.ProductImages.Where(i => i.ProductId == id && i.ImageId != imageId && i.IsPrimary).ToListAsync();
                foreach (var entry in others)
                {
                    entry.IsPrimary = false;
                }
                image.IsPrimary = true;
            }
            else if (!dto.IsPrimary.Value && image.IsPrimary)
            {
                image.IsPrimary = false;
            }
        }

        await db.SaveChangesAsync();
        await EnsurePrimaryImageAsync(id);
        await LogActivityAsync("ProductImageUpdated", id, $"Updated image {imageId}");
        return NoContent();
    }

    [HttpDelete("{id:long}/images/{imageId:long}")]
    public async Task<IActionResult> DeleteImage([FromRoute] long id, [FromRoute] long imageId)
    {
        var image = await db.ProductImages.FirstOrDefaultAsync(i => i.ProductId == id && i.ImageId == imageId);
        if (image is null) return NotFound();

        db.ProductImages.Remove(image);
        await db.SaveChangesAsync();
        await DeletePhysicalFileIfLocal(image.Url);
        await EnsurePrimaryImageAsync(id);
        await LogActivityAsync("ProductImageDeleted", id, $"Deleted image {imageId}");
        return NoContent();
    }

    [HttpPost("{id:long}/images/reorder")]
    public async Task<IActionResult> ReorderImages([FromRoute] long id, [FromBody] ReorderImagesDto dto)
    {
        if (dto?.Items is null || dto.Items.Count == 0)
        {
            return BadRequest(new { message = "No images to reorder." });
        }

        var imageMap = await db.ProductImages.Where(i => i.ProductId == id).ToDictionaryAsync(i => i.ImageId);
        foreach (var item in dto.Items)
        {
            if (imageMap.TryGetValue(item.ImageId, out var image))
            {
                image.SortOrder = item.SortOrder;
            }
        }

        await db.SaveChangesAsync();
        await LogActivityAsync("ProductImagesReordered", id, "Reordered gallery");
        return NoContent();
    }

    [HttpPut("{id:long}/promotions")]
    public async Task<IActionResult> UpdateProductPromotions([FromRoute] long id, [FromBody] UpdateProductPromotionsDto dto)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.ProductId == id);
        if (product is null) return NotFound();

        var requested = dto.PromotionIds?.Distinct().ToList() ?? new List<long>();
        var existing = await db.PromotionProducts
            .Where(pp => pp.ProductId == id && pp.VariantId == null)
            .ToListAsync();

        var toRemove = existing.Where(pp => !requested.Contains(pp.PromotionId));
        db.PromotionProducts.RemoveRange(toRemove);

        var existingIds = existing.Select(pp => pp.PromotionId).ToHashSet();
        var toAddIds = requested.Where(pid => !existingIds.Contains(pid)).ToList();
        if (toAddIds.Count > 0)
        {
            var validPromotions = await db.Promotions
                .Where(p => toAddIds.Contains(p.PromotionId))
                .Select(p => p.PromotionId)
                .ToListAsync();
            var newLinks = validPromotions.Select(pid => new PromotionProduct
            {
                ProductId = id,
                PromotionId = pid
            });
            await db.PromotionProducts.AddRangeAsync(newLinks);
        }

        await db.SaveChangesAsync();
        await LogActivityAsync("ProductPromotionsUpdated", id, "Updated promotion assignments");
        return NoContent();
    }

    private async Task SyncCategoriesAsync(long productId, List<int>? requested)
    {
        if (requested is null) return;
        var existing = await db.Set<ProductCategory>().Where(pc => pc.ProductId == productId).ToListAsync();
        var reqSet = requested.ToHashSet();
        var toRemove = existing.Where(pc => !reqSet.Contains(pc.CategoryId));
        db.RemoveRange(toRemove);

        var existingIds = existing.Select(pc => pc.CategoryId).ToHashSet();
        var newOnes = reqSet.Where(id => !existingIds.Contains(id)).Select(id => new ProductCategory { ProductId = productId, CategoryId = id });
        await db.Set<ProductCategory>().AddRangeAsync(newOnes);
        await db.SaveChangesAsync();
    }

    public record UpsertVariantDto(
        string Sku,
        string? Size,
        string? Color,
        decimal Price,
        decimal? CompareAtPrice,
        bool IsActive,
        int? InitialStock
    );

    [HttpPost("{id:long}/variants")]
    public async Task<ActionResult<VariantDto>> CreateVariant([FromRoute] long id, [FromBody] UpsertVariantDto dto)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.ProductId == id);
        if (product is null) return NotFound();

        if (string.IsNullOrWhiteSpace(dto.Sku))
        {
            return BadRequest(new { message = "SKU is required." });
        }

        var sku = dto.Sku.Trim();
        if (await db.ProductVariants.AnyAsync(v => v.ProductId == id && v.Sku == sku))
        {
            return Conflict(new { message = "SKU already exists for this product." });
        }

        var variant = new ProductVariant
        {
            ProductId = product.ProductId,
            Sku = sku,
            Size = string.IsNullOrWhiteSpace(dto.Size) ? null : dto.Size.Trim(),
            Color = string.IsNullOrWhiteSpace(dto.Color) ? null : dto.Color.Trim(),
            Price = dto.Price,
            CompareAtPrice = dto.CompareAtPrice,
            IsActive = dto.IsActive
        };

        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();

        if (dto.InitialStock.HasValue)
        {
            await UpsertInventoryAsync(variant.VariantId, dto.InitialStock.Value);
        }

        var stock = await GetVariantStockAsync(variant.VariantId);
        await LogActivityAsync("VariantCreated", product.ProductId, $"Created variant {variant.Sku}");
        return CreatedAtAction(nameof(Detail), new { id = product.ProductId }, new VariantDto(
            variant.VariantId,
            variant.Sku,
            variant.Size,
            variant.Color,
            variant.Price,
            variant.CompareAtPrice,
            variant.IsActive,
            stock
        ));
    }

    [HttpPut("variants/{variantId:long}")]
    public async Task<IActionResult> UpdateVariant([FromRoute] long variantId, [FromBody] UpsertVariantDto dto)
    {
        var variant = await db.ProductVariants.FirstOrDefaultAsync(v => v.VariantId == variantId);
        if (variant is null) return NotFound();

        if (!string.IsNullOrWhiteSpace(dto.Sku) && !dto.Sku.Equals(variant.Sku, StringComparison.OrdinalIgnoreCase))
        {
            var normalizedSku = dto.Sku.Trim();
            if (await db.ProductVariants.AnyAsync(v => v.ProductId == variant.ProductId && v.Sku == normalizedSku && v.VariantId != variantId))
            {
                return Conflict(new { message = "SKU already exists for this product." });
            }
            variant.Sku = normalizedSku;
        }
        variant.Size = string.IsNullOrWhiteSpace(dto.Size) ? null : dto.Size.Trim();
        variant.Color = string.IsNullOrWhiteSpace(dto.Color) ? null : dto.Color.Trim();
        variant.Price = dto.Price;
        variant.CompareAtPrice = dto.CompareAtPrice;
        variant.IsActive = dto.IsActive;
        variant.UpdatedAtUtc = DateTime.UtcNow;

        await db.SaveChangesAsync();

        if (dto.InitialStock.HasValue)
        {
            await UpsertInventoryAsync(variant.VariantId, dto.InitialStock.Value);
        }

        await LogActivityAsync("VariantUpdated", variant.ProductId, $"Updated variant {variant.Sku}");
        await EnsureActiveStateAsync(variant.ProductId);
        return NoContent();
    }

    [HttpDelete("variants/{variantId:long}")]
    public async Task<IActionResult> DeleteVariant([FromRoute] long variantId)
    {
        var variant = await db.ProductVariants.FirstOrDefaultAsync(v => v.VariantId == variantId);
        if (variant is null) return NotFound();

        var images = await db.VariantImages.Where(vi => vi.VariantId == variantId).ToListAsync();
        var inventories = await db.Inventory.Where(inv => inv.VariantId == variantId).ToListAsync();
        var promoLinks = await db.PromotionProducts.Where(pp => pp.VariantId == variantId).ToListAsync();

        db.VariantImages.RemoveRange(images);
        db.Inventory.RemoveRange(inventories);
        db.PromotionProducts.RemoveRange(promoLinks);
        db.ProductVariants.Remove(variant);
        await db.SaveChangesAsync();

        foreach (var img in images)
        {
            await DeletePhysicalFileIfLocal(img.Url);
        }

        await LogActivityAsync("VariantDeleted", variant.ProductId, $"Deleted variant {variant.Sku}");
        await EnsureActiveStateAsync(variant.ProductId);
        return NoContent();
    }

    public record UpdateInventoryDto(int Stock);

    [HttpPut("variants/{variantId:long}/inventory")]
    public async Task<IActionResult> UpdateInventory([FromRoute] long variantId, [FromBody] UpdateInventoryDto dto)
    {
        if (dto.Stock < 0)
        {
            return BadRequest(new { message = "Stock must be zero or greater." });
        }

        var variant = await db.ProductVariants.AsNoTracking().FirstOrDefaultAsync(v => v.VariantId == variantId);
        if (variant is null) return NotFound();

        await UpsertInventoryAsync(variantId, dto.Stock);
        await LogActivityAsync("InventoryUpdated", variant.ProductId, $"Updated stock for {variant.Sku} to {dto.Stock}");
        await EnsureActiveStateAsync(variant.ProductId);
        return NoContent();
    }

    private async Task UpsertInventoryAsync(long variantId, int onHand)
    {
        var inventory = await db.Inventory.FirstOrDefaultAsync(i => i.VariantId == variantId && i.WarehouseId == 1);
        if (inventory == null)
        {
            inventory = new Inventory { WarehouseId = 1, VariantId = variantId, OnHand = onHand, Reserved = 0 };
            db.Inventory.Add(inventory);
        }
        else
        {
            inventory.OnHand = onHand;
            inventory.UpdatedAtUtc = DateTime.UtcNow;
        }

        await db.SaveChangesAsync();
    }

    private async Task<int> GetVariantStockAsync(long variantId)
    {
        return await db.Inventory.AsNoTracking()
            .Where(i => i.VariantId == variantId)
            .SumAsync(i => i.OnHand - i.Reserved);
    }

    private static string NormalizeStatus(string? status)
    {
        var normalized = status?.Trim().ToLowerInvariant();
        return normalized is "draft" or "active" or "archived" or "deleted" ? normalized! : "draft";
    }

    private static string? NormalizeStatusOrNull(string? status)
    {
        var normalized = status?.Trim().ToLowerInvariant();
        return normalized is "draft" or "active" or "archived" or "deleted" ? normalized : null;
    }

    private async Task<bool> HasSellableInventoryAsync(long productId)
    {
        var query = from variant in db.ProductVariants.AsNoTracking()
                    where variant.ProductId == productId && variant.IsActive
                    join inventory in db.Inventory.AsNoTracking()
                        on variant.VariantId equals inventory.VariantId into invGroup
                    from inv in invGroup.DefaultIfEmpty()
                    let stock = inv == null ? 0 : inv.OnHand - inv.Reserved
                    select stock;
        return await query.AnyAsync(stock => stock > 0);
    }

    private async Task EnsureActiveStateAsync(long productId)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.ProductId == productId);
        if (product is null) return;
        if (product.Status == "active" && !await HasSellableInventoryAsync(productId))
        {
            product.Status = "draft";
            product.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
    }

    private Guid? GetActorUserId()
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(sub, out var id) ? id : null;
    }

    private async Task LogActivityAsync(string action, long productId, string? detail = null)
    {
        var actorId = GetActorUserId();
        if (actorId is null) return;
        db.AdminActivityLogs.Add(new AdminActivityLog
        {
            ActorUserId = actorId.Value,
            Action = action,
            Entity = "Product",
            EntityId = productId.ToString(),
            Detail = detail,
            CreatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private string GetUploadsRoot()
    {
        var root = env.WebRootPath;
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.Combine(env.ContentRootPath, "wwwroot");
        }
        var uploads = Path.Combine(root!, "uploads", "products");
        Directory.CreateDirectory(uploads);
        return uploads;
    }

    private async Task<string> SaveProductImageAsync(IFormFile file)
    {
        if (file.Length <= 0 || file.Length > MaxImageBytes)
        {
            throw new InvalidOperationException("Image exceeds the allowed size.");
        }

        var ext = Path.GetExtension(file.FileName);
        if (!AllowedImageExtensions.Contains(ext))
        {
            throw new InvalidOperationException("Unsupported image format.");
        }

        var uploadsRoot = GetUploadsRoot();
        var fileName = $"{Guid.NewGuid():N}{ext.ToLowerInvariant()}";
        var path = Path.Combine(uploadsRoot, fileName);
        await using var stream = System.IO.File.Create(path);
        await file.CopyToAsync(stream);
        return $"/uploads/products/{fileName}";
    }

    private Task DeletePhysicalFileIfLocal(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return Task.CompletedTask;
        if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return Task.CompletedTask;

        var root = env.WebRootPath;
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.Combine(env.ContentRootPath, "wwwroot");
        }
        var relative = url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(root!, relative);
        if (System.IO.File.Exists(fullPath))
        {
            System.IO.File.Delete(fullPath);
        }
        return Task.CompletedTask;
    }

    private async Task EnsurePrimaryImageAsync(long productId)
    {
        var hasPrimary = await db.ProductImages.AnyAsync(i => i.ProductId == productId && i.IsPrimary);
        if (hasPrimary) return;
        var next = await db.ProductImages
            .Where(i => i.ProductId == productId)
            .OrderBy(i => i.SortOrder)
            .FirstOrDefaultAsync();
        if (next != null)
        {
            next.IsPrimary = true;
            await db.SaveChangesAsync();
        }
    }
}
