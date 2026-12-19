using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface ITicketTransferRepository
{
    Task<TicketTransfer> InsertAsync(TicketTransfer transfer, IClientSessionHandle? session = null);
    Task<(List<TicketTransfer> Items, long TotalCount)> GetPagedByUserAsync(
        string userId,
        string? type = "all",
        int page = 1,
        int limit = 20);
}

