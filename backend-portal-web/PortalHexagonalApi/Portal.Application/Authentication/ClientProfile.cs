namespace Portal.Application.Authentication;

public sealed record ClientProfile(
    string Name,
    string Email,
    string Role,
    IReadOnlyList<string> EditableFields,
    IReadOnlyList<string> Actions,
    IReadOnlyList<ClientProfileCompany>? Companies = null,
    ClientPendingEmailChange? PendingEmailChange = null,
    ClientPasswordPolicy? PasswordPolicy = null,
    bool? Active = null,
    bool? EmailConfirmed = null,
    string? Phone = null,
    string? Position = null,
    string? Unit = null,
    string? Specialty = null);

public sealed record ClientProfileCompany(string Id,
    string? Name = null,
    string? Cnpj = null);

public sealed record ClientPendingEmailChange(
    string NewEmail,
    DateTimeOffset ExpiresAt,
    bool CurrentEmailConfirmed,
    bool NewEmailConfirmed);

public sealed record ClientPasswordPolicy(
    int MinCodePoints,
    int MaxCharacters,
    int? MaxUtf8Bytes,
    bool RequiresUppercase,
    bool RequiresLowercase,
    bool RequiresDigit,
    bool RejectsBlank);

public sealed record ClientProfileUpdate(string Name, string? Phone, string? Position);

public sealed record EmailChangeConfirmation(string Status);
