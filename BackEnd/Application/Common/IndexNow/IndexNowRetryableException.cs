namespace Application.Common.IndexNow;

public sealed class IndexNowRetryableException : Exception
{
    public IndexNowRetryableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
