using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

[BsonIgnoreExtraElements]
public class NewsPost
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("subtitle")]
    public string? Subtitle { get; set; }

    [BsonElement("category")]
    public string Category { get; set; } = "patch"; // patch, devlog, incident, community

    [BsonElement("author")]
    public string Author { get; set; } = "Ban Quản Trị TER";

    [BsonElement("authorRole")]
    public string AuthorRole { get; set; } = "Admin";

    [BsonElement("readTime")]
    public string ReadTime { get; set; } = "3 PHÚT ĐỌC";

    [BsonElement("summary")]
    public string Summary { get; set; } = string.Empty;

    [BsonElement("bodyText")]
    public string BodyText { get; set; } = string.Empty;

    [BsonElement("imageUrl")]
    public string? ImageUrl { get; set; }

    [BsonElement("status")]
    public string Status { get; set; } = "draft"; // published, draft

    [BsonElement("pinned")]
    public bool Pinned { get; set; } = false;

    [BsonElement("viewsCount")]
    public int ViewsCount { get; set; } = 0;

    [BsonElement("lastEditedBy")]
    public string? LastEditedBy { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime? UpdatedAt { get; set; }
}
