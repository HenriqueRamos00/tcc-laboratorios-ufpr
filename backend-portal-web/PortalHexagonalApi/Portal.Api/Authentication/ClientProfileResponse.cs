using System.Text.Json.Serialization;

using Portal.Application.Authentication;

namespace Portal.Api.Authentication;

public sealed record ClientProfileResponse(
    string Name,
    string Email,
    string Role,
    IReadOnlyList<string> EditableFields,
    IReadOnlyList<string> Actions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ClientProfileCompanyResponse>? Companies,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClientPendingEmailChange? PendingEmailChange,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClientPasswordPolicy? PasswordPolicy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Active,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? EmailConfirmed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Phone,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Position,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Unit,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Specialty)
{
    public static ClientProfileResponse From(ClientProfile profile) => new(
        profile.Name,
        profile.Email,
        profile.Role,
        profile.EditableFields,
        profile.Actions,
        profile.Companies?.Select(ClientProfileCompanyResponse.From).ToArray(),
        profile.PendingEmailChange,
        profile.PasswordPolicy,
        profile.Active,
        profile.EmailConfirmed,
        profile.Phone,
        profile.Position,
        profile.Unit,
        profile.Specialty);
}

public sealed record ClientProfileCompanyResponse(
    string Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Cnpj)
{
    public static ClientProfileCompanyResponse From(ClientProfileCompany company) =>
        new(company.Id, company.Name, company.Cnpj);
}
