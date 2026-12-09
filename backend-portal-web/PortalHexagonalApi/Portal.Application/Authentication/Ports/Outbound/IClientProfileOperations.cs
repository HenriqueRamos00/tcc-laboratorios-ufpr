namespace Portal.Application.Authentication.Ports.Outbound;

public interface IClientProfileOperations
{
    Task<ClientProfile> GetAsync(string accountId, CancellationToken cancellationToken = default);

    Task<ClientProfile> UpdateAsync(string accountId, ClientProfileUpdate update,
        CancellationToken cancellationToken = default);

    Task ChangePasswordAsync(string accountId, string currentPassword, string newPassword,
        CancellationToken cancellationToken = default);

    Task<ClientPendingEmailChange> RequestEmailChangeAsync(string accountId, string newEmail,
        string currentPassword, CancellationToken cancellationToken = default);

    Task CancelEmailChangeAsync(string accountId, CancellationToken cancellationToken = default);

    Task<EmailChangeConfirmation> ConfirmEmailChangeAsync(string token,
        CancellationToken cancellationToken = default);
}
