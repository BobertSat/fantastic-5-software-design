using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Tests.TestDoubles;

namespace EuroGlobe.Leasing.Tests.Application;

public sealed class PlaceholderTests
{
    [Fact]
    public async Task ConfiguredKyc_OnlyListedUsersAreUnverified()
    {
        var unverified = Guid.NewGuid();
        var options = LeasingOptionsLoader.Load(LeasingTestContext.Configuration(("Leasing:Kyc:UnverifiedUserIds:0", unverified.ToString())));
        var kyc = new ConfiguredKycStatus(options);

        Assert.False(await kyc.IsVerifiedAsync(unverified));
        Assert.True(await kyc.IsVerifiedAsync(Guid.NewGuid()));
    }
}
