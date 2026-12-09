namespace Portal.Application.Authentication.Ports.Outbound;

public interface IClientSessionStateVerifier
{
    Task<bool> IsCurrentAsync(string accountId, long credentialVersion,
        CancellationToken cancellationToken = default);
}
