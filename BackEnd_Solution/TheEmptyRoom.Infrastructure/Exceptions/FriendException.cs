namespace TheEmptyRoom.Infrastructure.Exceptions;

public class FriendException : Exception
{
    public int StatusCode { get; }
    public string ErrorCode { get; }

    public FriendException(int statusCode, string errorCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }
}

public sealed class DuplicateFriendshipException : Exception
{
    public DuplicateFriendshipException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

