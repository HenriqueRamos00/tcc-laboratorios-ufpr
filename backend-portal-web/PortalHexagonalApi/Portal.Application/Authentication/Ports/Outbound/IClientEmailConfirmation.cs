namespace Portal.Application.Authentication.Ports.Outbound;

public interface IClientEmailConfirmation
{
    Task<bool> ConfirmAsync(string token, CancellationToken cancellationToken = default);
}
