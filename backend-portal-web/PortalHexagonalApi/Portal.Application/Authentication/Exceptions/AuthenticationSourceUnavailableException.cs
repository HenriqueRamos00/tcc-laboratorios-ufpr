namespace Portal.Application.Authentication.Exceptions;

public sealed class AuthenticationSourceUnavailableException : Exception
{
    public AuthenticationSourceUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
