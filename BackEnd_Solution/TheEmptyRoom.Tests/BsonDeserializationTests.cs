using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using TheEmptyRoom.Infrastructure.Models;
using Xunit;

namespace TheEmptyRoom.Tests;

public class BsonDeserializationTests
{
    [Fact]
    public void Payment_CanDeserialize_LegacyPascalCaseDocument_WithoutException()
    {
        // Sample document structure from existing MongoDB EmptyRoomDB.Payments
        var json = """
        {
            "_id": { "$oid": "6a8c00d4b36825b4b1df32a1" },
            "UserId": { "$oid": "6a85ed0bfe74d50891c427be" },
            "PaidItemId": { "$oid": "6a881911120be679321cf297" },
            "OrderCode": { "$numberLong": "1787560147" },
            "Amount": { "$numberDecimal": "2000" },
            "Description": "EMPTYROOM116634",
            "CheckoutUrl": "https://pay.payos.vn/web/8710285306e54295b84e8e276cb2d87a",
            "PaymentLinkId": "8710285306e54295b84e8e276cb2d87a",
            "Status": "Pending",
            "Reference": "REF-123",
            "CreatedAt": { "$date": "2026-08-24T08:29:08.432Z" },
            "PaidAt": null,
            "orderCode": { "$numberLong": "1787560147" }
        }
        """;

        var document = BsonDocument.Parse(json);
        var payment = BsonSerializer.Deserialize<Payment>(document);

        Assert.NotNull(payment);
        Assert.Equal("6a8c00d4b36825b4b1df32a1", payment.Id);
        Assert.Equal("6a85ed0bfe74d50891c427be", payment.UserId);
        Assert.Equal(1787560147, payment.OrderCode);
        Assert.Equal(2000, payment.Amount);
        Assert.Equal("EMPTYROOM116634", payment.Description);
        Assert.Equal("https://pay.payos.vn/web/8710285306e54295b84e8e276cb2d87a", payment.CheckoutUrl);
        Assert.Equal("8710285306e54295b84e8e276cb2d87a", payment.PaymentLinkId);
        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Equal("REF-123", payment.TransactionRef);
    }

    [Fact]
    public void Payment_CanDeserialize_NewCamelCaseDocument_WithoutException()
    {
        var json = """
        {
            "_id": { "$oid": "6a8c00d4b36825b4b1df32a1" },
            "userId": { "$oid": "6a85ed0bfe74d50891c427be" },
            "username": "survivor_alex",
            "userEmail": "alex@ter.com",
            "itemKey": "SKIN_PRIME_GOLD",
            "itemName": "Hazmat Prime Gold",
            "orderCode": { "$numberLong": "1787560147" },
            "amount": { "$numberDecimal": "150000" },
            "paymentGateway": "PayOS",
            "status": "success",
            "transactionRef": "TXN_789"
        }
        """;

        var document = BsonDocument.Parse(json);
        var payment = BsonSerializer.Deserialize<Payment>(document);

        Assert.NotNull(payment);
        Assert.Equal("6a85ed0bfe74d50891c427be", payment.UserId);
        Assert.Equal("survivor_alex", payment.Username);
        Assert.Equal("SKIN_PRIME_GOLD", payment.ItemKey);
        Assert.Equal(150000, payment.Amount);
        Assert.Equal("success", payment.Status);
        Assert.Equal("TXN_789", payment.TransactionRef);
    }

    [Fact]
    public void User_CanDeserialize_WithExtraElements_WithoutException()
    {
        var json = """
        {
            "_id": { "$oid": "6a85afb17e2c7de9ed97c5cb" },
            "username": "testuser",
            "email": "test@gmail.com",
            "password": "$2a$12$example_hash_here",
            "createdAt": { "$date": "2026-08-19T13:00:00.000Z" },
            "SomeLegacyField": "random_data",
            "AnotherUnusedAttribute": 12345
        }
        """;

        var document = BsonDocument.Parse(json);
        var user = BsonSerializer.Deserialize<User>(document);

        Assert.NotNull(user);
        Assert.Equal("testuser", user.Username);
        Assert.Equal("test@gmail.com", user.Email);
    }
}
