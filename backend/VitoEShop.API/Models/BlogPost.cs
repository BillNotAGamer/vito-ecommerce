using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace VitoEShop.API.Models;

public class BlogPost
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    public string Slug { get; set; } = default!;
    public string Title { get; set; } = default!;
    public string? Excerpt { get; set; }
    public string? Content { get; set; }
    public string? CoverImageUrl { get; set; }
    public string? Author { get; set; }
    public List<string>? Tags { get; set; }
    public string? Category { get; set; }
    public DateTime? PublishedAtUtc { get; set; }
    public bool IsPublished { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAtUtc { get; set; }
}
