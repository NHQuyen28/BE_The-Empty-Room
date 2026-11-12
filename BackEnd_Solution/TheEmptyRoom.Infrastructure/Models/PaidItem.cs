using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

public class PaidItem
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("itemKey")]
    public string ItemKey { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("imageKey")]
    public string ImageKey { get; set; } = string.Empty;

    [BsonElement("price")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal Price { get; set; }

    [BsonElement("active")]
    public bool Active { get; set; } = true;
}