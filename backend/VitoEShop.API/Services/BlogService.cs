using MongoDB.Bson;
using MongoDB.Driver;
using VitoEShop.API.Models;

namespace VitoEShop.API.Services;

public class BlogService
{
    private readonly IMongoCollection<BlogPost> _posts;

    public BlogService(IMongoDatabase db)
    {
        _posts = db.GetCollection<BlogPost>("BlogPosts");
    }

    public Task<List<BlogPost>> GetRecentAsync(int limit, CancellationToken cancellationToken = default)
    {
        var publishedFilter = Builders<BlogPost>.Filter.Ne(p => p.IsPublished, false);
        return _posts
            .Find(publishedFilter)
            .Sort(Builders<BlogPost>.Sort
                .Descending(p => p.PublishedAtUtc)
                .Descending(p => p.CreatedAtUtc))
            .Limit(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<BlogPost?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        var filter = Builders<BlogPost>.Filter.And(
            Builders<BlogPost>.Filter.Eq(p => p.Slug, slug),
            Builders<BlogPost>.Filter.Ne(p => p.IsPublished, false));
        var post = await _posts
            .Find(filter)
            .FirstOrDefaultAsync(cancellationToken);
        return post;
    }

    public async Task<BlogPost?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        var post = await _posts.Find(p => p.Id == id).FirstOrDefaultAsync(cancellationToken);
        return post;
    }

    public async Task<bool> SlugExistsAsync(string slug, string? excludeId = null, CancellationToken cancellationToken = default)
    {
        var filter = Builders<BlogPost>.Filter.Eq(p => p.Slug, slug);
        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Builders<BlogPost>.Filter.Ne(p => p.Id, excludeId);
        }

        var count = await _posts.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        return count > 0;
    }

    public async Task<(IReadOnlyList<BlogPost> Items, long Total)> GetPagedAsync(string? search, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var filter = string.IsNullOrWhiteSpace(search)
            ? Builders<BlogPost>.Filter.Empty
            : Builders<BlogPost>.Filter.Or(
                Builders<BlogPost>.Filter.Regex(p => p.Title, new BsonRegularExpression(search, "i")),
                Builders<BlogPost>.Filter.Regex(p => p.Slug, new BsonRegularExpression(search, "i"))
            );

        var total = await _posts.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var items = await _posts.Find(filter)
            .Sort(Builders<BlogPost>.Sort
                .Descending(p => p.PublishedAtUtc)
                .Descending(p => p.CreatedAtUtc))
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task<BlogPost> CreateAsync(BlogPost post, CancellationToken cancellationToken = default)
    {
        post.CreatedAtUtc = DateTime.UtcNow;
        await _posts.InsertOneAsync(post, cancellationToken: cancellationToken);
        return post;
    }

    public async Task<bool> UpdateAsync(BlogPost post, CancellationToken cancellationToken = default)
    {
        post.UpdatedAtUtc = DateTime.UtcNow;
        var result = await _posts.ReplaceOneAsync(p => p.Id == post.Id, post, cancellationToken: cancellationToken);
        return result.IsAcknowledged && result.ModifiedCount > 0;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        var result = await _posts.DeleteOneAsync(p => p.Id == id, cancellationToken: cancellationToken);
        return result.DeletedCount > 0;
    }
}
