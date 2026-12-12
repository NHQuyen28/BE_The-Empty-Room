using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IPaymentReconciliationRepository
{
    Task<PaymentReconciliation> CreateAsync(PaymentReconciliation record);
    Task<List<PaymentReconciliation>> GetPendingReviewsAsync(int limit = 50);
}

