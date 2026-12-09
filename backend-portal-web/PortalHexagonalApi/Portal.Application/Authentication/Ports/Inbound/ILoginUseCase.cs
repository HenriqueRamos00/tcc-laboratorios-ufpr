namespace Portal.Application.Authentication.Ports.Inbound;

public interface ILoginUseCase
{
    Task<ClientSession?> LoginAsync(
        string email, string password, CancellationToken cancellationToken);
}
