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

    [BsonElement("sortOrder")]
    public int SortOrder { get; set; } = 0;

    [BsonElement("version")]
    public long Version { get; set; } = 1;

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

    public bool HasChangedSince(decimal? expectedPrice, long? expectedVersion, DateTime? expectedUpdatedAt = null)
    {
        if (expectedPrice.HasValue && expectedPrice.Value != Price)
            return true;

        if (expectedVersion.HasValue)
            return expectedVersion.Value != Version;

        // Backward-compatible fallback for older clients that only supply ExpectedUpdatedAt without ExpectedVersion:
        // compare at millisecond precision (MongoDB BSON DateTime precision) — no 1-second blind window.
        if (expectedUpdatedAt.HasValue)
        {
            var actualMs = GetEffectiveUpdatedAtUtc().Ticks / TimeSpan.TicksPerMillisecond;
            var expectedMs = NormalizeToUtc(expectedUpdatedAt.Value).Ticks / TimeSpan.TicksPerMillisecond;
            if (actualMs != expectedMs)
                return true;
        }

        return false;
    }

    public bool HasChangedSince(decimal? expectedPrice, DateTime? expectedUpdatedAt) =>
        HasChangedSince(expectedPrice, expectedVersion: null, expectedUpdatedAt: expectedUpdatedAt);

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
