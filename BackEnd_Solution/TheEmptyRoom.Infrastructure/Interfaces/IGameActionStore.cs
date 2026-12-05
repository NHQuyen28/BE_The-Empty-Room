namespace TheEmptyRoom.Infrastructure.Interfaces;

public static class PendingGameActionTypes
{
    public const string ReturnFromStore = "RETURN_FROM_STORE";
}

public sealed class PendingGameAction
{
    public string Type { get; init; } = PendingGameActionTypes.ReturnFromStore;
    public long OrderCode { get; init; }
    public string ItemKey { get; init; } = string.Empty;
    public DateTime RequestedAt { get; init; } = DateTime.UtcNow;
}

public interface IGameActionStore
{
    void SetPendingAction(string userId, PendingGameAction action, TimeSpan? ttl = null);
    PendingGameAction? ConsumePendingAction(string userId);
}
