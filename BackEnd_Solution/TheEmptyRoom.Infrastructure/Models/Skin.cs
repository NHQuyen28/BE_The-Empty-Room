using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheEmptyRoom.Infrastructure.Models;

public static class DefaultSkins
{
    public const string DefaultCharacterId = "kane";
}

[BsonIgnoreExtraElements]
public class Skin
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("itemKey")]
    public string ItemKey { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("category")]
    public string Category { get; set; } = "outfit";

    [BsonElement("price")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal Price { get; set; }

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    [BsonElement("imageUrl")]
    public string? ImageUrl { get; set; }

    [BsonElement("imageUrls")]
    public List<string> ImageUrls { get; set; } = new();

    [BsonElement("imagePlaceholderText")]
    public string? ImagePlaceholderText { get; set; }

    [BsonElement("status")]
    public string Status { get; set; } = "active";

    [BsonElement("salesCount")]
    public int SalesCount { get; set; } = 0;

    [BsonElement("revenue")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal Revenue { get; set; } = 0;

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime? UpdatedAt { get; set; }

    public const string ChangedOrUnavailableMessage =
        "Thông tin hoặc trạng thái trang phục đã thay đổi. Vui lòng tải lại trang trước khi thanh toán.";

    public DateTime GetEffectiveUpdatedAtUtc() => NormalizeToUtc(UpdatedAt ?? CreatedAt);

    public bool IsActiveForPurchase() =>
        string.Equals(Status, "active", StringComparison.OrdinalIgnoreCase);

    public bool HasChangedSince(decimal? expectedPrice, DateTime? expectedUpdatedAt)
    {
        if (expectedPrice.HasValue && expectedPrice.Value != Price)
            return true;

        if (expectedUpdatedAt.HasValue)
        {
            var actualUtc = GetEffectiveUpdatedAtUtc();
            var expectedUtc = NormalizeToUtc(expectedUpdatedAt.Value);
            if (Math.Abs((actualUtc - expectedUtc).TotalSeconds) > 1)
                return true;
        }

        return false;
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
