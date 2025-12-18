using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;
using VitoEShop.API.Data;
using VitoEShop.API.Models;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/dev/seed")]
public class DevSeedController(AppDbContext db, IMongoDatabase mongo, IHostEnvironment env) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Seed()
    {
        if (!env.IsDevelopment()) return Forbid();

        // categories
        var cats = new[] {
            new Category { Name = "Dresses", Slug = "dresses", SortOrder = 1 },
            new Category { Name = "Tops", Slug = "tops", SortOrder = 2 },
            new Category { Name = "Bottoms", Slug = "bottoms", SortOrder = 3 },
            new Category { Name = "Accessories", Slug = "accessories", SortOrder = 4 },
        };
        foreach (var c in cats)
        {
            if (!await db.Categories.AnyAsync(x => x.Slug == c.Slug)) db.Categories.Add(c);
        }
        await db.SaveChangesAsync();

        // products + variants
        if (!await db.Products.AnyAsync())
        {
            var dress = new Product { Title = "Silk Evening Dress", Slug = "silk-evening-dress", Brand = "Vito", Description = "Elegant silk evening dress.", Material = "100% Silk" };
            var top = new Product { Title = "Classic White Blouse", Slug = "classic-white-blouse", Brand = "Vito", Description = "Timeless white blouse.", Material = "Cotton" };
            var skirt = new Product { Title = "Pleated Midi Skirt", Slug = "pleated-midi-skirt", Brand = "Vito", Description = "Pleated skirt.", Material = "Polyester" };
            db.Products.AddRange(dress, top, skirt);
            await db.SaveChangesAsync();

            // map to categories
            var map = new List<ProductCategory>();
            map.Add(new ProductCategory { ProductId = dress.ProductId, CategoryId = db.Categories.First(c => c.Slug == "dresses").CategoryId });
            map.Add(new ProductCategory { ProductId = top.ProductId, CategoryId = db.Categories.First(c => c.Slug == "tops").CategoryId });
            map.Add(new ProductCategory { ProductId = skirt.ProductId, CategoryId = db.Categories.First(c => c.Slug == "bottoms").CategoryId });
            db.AddRange(map);

            // images
            db.ProductImages.AddRange(
                new ProductImage { ProductId = dress.ProductId, Url = "https://images.unsplash.com/photo-1516826435551-36b6b9b82c2e?q=80&w=600&auto=format&fit=crop", IsPrimary = true, SortOrder = 0 },
                new ProductImage { ProductId = top.ProductId, Url = "https://images.unsplash.com/photo-1592878904946-b3cd9f3e6a07?q=80&w=600&auto=format&fit=crop", IsPrimary = true, SortOrder = 0 },
                new ProductImage { ProductId = skirt.ProductId, Url = "https://images.unsplash.com/photo-1483985988355-763728e1935b?q=80&w=600&auto=format&fit=crop", IsPrimary = true, SortOrder = 0 }
            );

            // variants
            var sizes = new[] { "S", "M", "L" };
            var colors = new[] { "Black", "White" };
            var rnd = new Random();
            foreach (var p in new[] { dress, top, skirt })
            {
                foreach (var s in sizes)
                foreach (var c in colors)
                {
                    var price = p == dress ? 1200000 : p == top ? 450000 : 650000;
                    var compare = rnd.Next(0,2) == 0 ? (decimal?)null : price + 50000;
                    var v = new ProductVariant { ProductId = p.ProductId, Sku = $"{p.Slug}-{s}-{c}", Size = s, Color = c, Price = price, CompareAtPrice = compare, IsActive = true };
                    db.ProductVariants.Add(v);
                }
            }
            await db.SaveChangesAsync();

            // inventory
            var variants = await db.ProductVariants.ToListAsync();
            foreach (var v in variants)
            {
                db.Inventory.Add(new Inventory { WarehouseId = 1, VariantId = v.VariantId, OnHand = 25, Reserved = 0 });
            }
        }

        // admin account for dashboard access
        var adminEmail = "admin@vito.local";
        var adminUser = await db.Users.FirstOrDefaultAsync(u => u.Email == adminEmail);
        if (adminUser == null)
        {
            adminUser = new User
            {
                Email = adminEmail,
                FullName = "Vito Admin",
                PasswordHash = HashPassword("vitoadmin123"),
                IsActive = true,
                IsAdmin = true
            };
            db.Users.Add(adminUser);
            await db.SaveChangesAsync();
        }
        var adminRole = await db.Roles.FirstOrDefaultAsync(r => r.Name == "Admin");
        if (adminRole != null && !await db.UserRoles.AnyAsync(ur => ur.UserId == adminUser.UserId && ur.RoleId == adminRole.RoleId))
        {
            db.UserRoles.Add(new UserRole { UserId = adminUser.UserId, RoleId = adminRole.RoleId });
            await db.SaveChangesAsync();
        }

        // blog posts
        var posts = mongo.GetCollection<BlogPost>("BlogPosts");
        if ((await posts.CountDocumentsAsync(Builders<BlogPost>.Filter.Empty)) == 0)
        {
            await posts.InsertManyAsync(new[]
            {
                new BlogPost { Slug = "elegant-evening-attire", Title = "Elegant Evening Attire", Excerpt = "Style notes for sophisticated evenings.", CoverImageUrl = "https://images.unsplash.com/photo-1515468381879-40d0ded8100f?q=80&w=1200&auto=format&fit=crop", Author = "Vito Team", Content = "<p>Discover timeless silhouettes and refined fabrics.</p>" },
                new BlogPost { Slug = "workwear-essentials", Title = "Workwear Essentials", Excerpt = "Build a versatile wardrobe.", CoverImageUrl = "https://images.unsplash.com/photo-1547331046-5108b5937c55?q=80&w=1200&auto=format&fit=crop", Author = "Vito Team", Content = "<p>From blouses to skirts, your weekday staples.</p>" }
            });
        }

        await db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    private static byte[] HashPassword(string password)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(Encoding.UTF8.GetBytes(password));
    }
}
