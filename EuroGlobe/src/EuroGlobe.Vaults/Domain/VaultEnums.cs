using System.Text.Json.Serialization;

namespace EuroGlobe.Vaults.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<VaultStatus>))]
public enum VaultStatus
{
    Forming,
    Active,
}

[JsonConverter(typeof(JsonStringEnumConverter<VaultRole>))]
public enum VaultRole
{
    Admin,
    Member,
}

[JsonConverter(typeof(JsonStringEnumConverter<MemberStatus>))]
public enum MemberStatus
{
    Invited,
    Active,
    Declined,
}
