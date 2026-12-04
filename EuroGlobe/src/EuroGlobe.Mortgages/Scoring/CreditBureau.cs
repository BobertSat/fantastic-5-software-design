using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Scoring;

/// <summary>External credit agency (spec Story 1 "automated credit agency background checks", SCR-07).</summary>
internal interface ICreditBureauService
{
    Task<int> GetScoreAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>
/// Deterministic mock (ADR-M014): the same user always gets the same score, 620–850, derived from SHA-256 of
/// the user id's bytes (never <c>string.GetHashCode()</c>, which changes per process). Users listed in
/// <c>Mortgages:CreditBureau:BlockedUserIds</c> get 450, to demo a rejection.
/// </summary>
internal sealed class MockCreditBureauService(IOptions<MortgageOptions> options) : ICreditBureauService
{
    public const int LowestScore = 620;
    public const int HighestScore = 850;
    public const int BlockedScore = 450;

    public Task<int> GetScoreAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (options.Value.CreditBureau.BlockedUserIds.Contains(userId))
        {
            return Task.FromResult(BlockedScore);
        }

        var hash = SHA256.HashData(userId.ToByteArray());
        var spread = (ulong)(HighestScore - LowestScore + 1);
        return Task.FromResult(LowestScore + (int)(BinaryPrimitives.ReadUInt64BigEndian(hash) % spread));
    }
}
