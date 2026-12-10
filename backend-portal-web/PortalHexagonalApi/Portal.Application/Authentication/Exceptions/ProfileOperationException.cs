namespace Portal.Application.Authentication.Exceptions;

public sealed class ProfileOperationException(
    string code, int statusCode, long? retryAfterSeconds = null) : Exception(code)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public long? RetryAfterSeconds { get; } = retryAfterSeconds;
}
