using Microsoft.Extensions.Options;

namespace EuroGlobe.Vaults;

public sealed class VaultsOptions
{
    public const string SectionName = "Vaults";

    public int MaxMembers { get; set; } = 10;

    public int DefaultThreshold { get; set; } = 2;
}

// Rejects impossible configuration at startup instead of failing on the first vault.
internal sealed class VaultsOptionsValidator : IValidateOptions<VaultsOptions>
{
    internal const int MaxMembersLimit = 50;

    public ValidateOptionsResult Validate(string? name, VaultsOptions options)
    {
        var errors = new List<string>();
        if (options.MaxMembers < Domain.Vault.MinActiveMembers || options.MaxMembers > MaxMembersLimit)
        {
            errors.Add($"MaxMembers must be between {Domain.Vault.MinActiveMembers} and {MaxMembersLimit}.");
        }

        if (options.DefaultThreshold < Domain.Vault.MinThreshold || options.DefaultThreshold > options.MaxMembers)
        {
            errors.Add($"DefaultThreshold must be between {Domain.Vault.MinThreshold} and MaxMembers.");
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors.Select(e => $"{VaultsOptions.SectionName}:{e}"));
    }
}
