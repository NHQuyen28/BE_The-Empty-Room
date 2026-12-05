using Microsoft.Extensions.Caching.Memory;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.Infrastructure.Services;

public class InMemoryGameActionStore : IGameActionStore
{
    private const string CacheKeyPrefix = "pending_game_action:";
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(60);

    private readonly IMemoryCache _memoryCache;
    private readonly object _syncLock = new();

    public InMemoryGameActionStore(IMemoryCache memoryCache)
    {
        _memoryCache = memoryCache;
    }

    public void SetPendingAction(string userId, PendingGameAction action, TimeSpan? ttl = null)
    {
        if (string.IsNullOrWhiteSpace(userId) || action is null)
        {
            return;
        }

        var cacheKey = CacheKeyPrefix + userId.Trim();
        var effectiveTtl = ttl.HasValue && ttl.Value > TimeSpan.Zero ? ttl.Value : DefaultTtl;

        lock (_syncLock)
        {
            _memoryCache.Set(
                cacheKey,
                action,
                new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = effectiveTtl
                });
        }
    }

    public PendingGameAction? ConsumePendingAction(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return null;
        }

        var cacheKey = CacheKeyPrefix + userId.Trim();

        lock (_syncLock)
        {
            if (!_memoryCache.TryGetValue(cacheKey, out PendingGameAction? action) || action is null)
            {
                return null;
            }

            _memoryCache.Remove(cacheKey);
            return action;
        }
    }
}
