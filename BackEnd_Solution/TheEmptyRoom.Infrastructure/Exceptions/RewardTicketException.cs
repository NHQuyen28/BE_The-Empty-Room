namespace TheEmptyRoom.Infrastructure.Exceptions;

public class RewardTicketException : Exception
{
    public int StatusCode { get; }
    public string ErrorCode { get; }

    public RewardTicketException(int statusCode, string errorCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }
}

public sealed class DuplicateActiveTicketClaimException : Exception
{
    public DuplicateActiveTicketClaimException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

public sealed class DuplicateTicketCodeException : Exception
{
    public DuplicateTicketCodeException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

