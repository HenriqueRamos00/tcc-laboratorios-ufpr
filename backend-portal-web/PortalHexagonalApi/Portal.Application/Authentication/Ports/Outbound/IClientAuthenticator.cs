namespace Portal.Application.Authentication.Ports.Outbound;

public interface IClientAuthenticator
{
    Task<ClientAuthenticationResult?> AuthenticateAsync(
        string email, string password, CancellationToken cancellationToken = default);
}
