using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class PaymentRepository : IPaymentRepository
{
    private readonly MongoDbContext _context;

    public PaymentRepository(MongoDbContext context) => _context = context;

    public async Task<Payment> CreateAsync(Payment payment)
    {
        await _context.Payments.InsertOneAsync(payment);
        return payment;
    }

    public async Task<Payment?> GetByOrderCodeAsync(long orderCode)
    {
        return await _context.Payments
            .Find(payment => payment.OrderCode == orderCode)
            .FirstOrDefaultAsync();
    }

    public async Task<Payment?> GetByOrderCodeForUserAsync(long orderCode, string userId)
    {
        return await _context.Payments
            .Find(payment => payment.OrderCode == orderCode && payment.UserId == userId)
            .FirstOrDefaultAsync();
    }

    public async Task<bool> MarkPaidAsync(long orderCode, string? reference)
    {
        var filter = Builders<Payment>.Filter.And(
            Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode),
            Builders<Payment>.Filter.Ne(payment => payment.Status, PaymentStatus.Paid));
        var update = Builders<Payment>.Update
            .Set(payment => payment.Status, PaymentStatus.Paid)
            .Set(payment => payment.Reference, reference)
            .Set(payment => payment.PaidAt, DateTime.UtcNow);

        var result = await _context.Payments.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> UpdateCheckoutDetailsAsync(long orderCode, string checkoutUrl, string? paymentLinkId)
    {
        var filter = Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode);
        var update = Builders<Payment>.Update
            .Set(payment => payment.CheckoutUrl, checkoutUrl)
            .Set(payment => payment.PaymentLinkId, paymentLinkId);

        var result = await _context.Payments.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }

    public async Task<bool> UpdateStatusAsync(long orderCode, string status)
    {
        var filter = Builders<Payment>.Filter.Eq(payment => payment.OrderCode, orderCode);
        var update = Builders<Payment>.Update.Set(payment => payment.Status, status);

        var result = await _context.Payments.UpdateOneAsync(filter, update);
        return result.ModifiedCount > 0;
    }
}