namespace Portal.Application.Authentication.Exceptions;

public sealed class LoginRequestRejectedException : Exception
{
    public LoginRequestRejectedException() : base("Os dados de login foram recusados pela fonte de autenticação.")
    {
    }
}
