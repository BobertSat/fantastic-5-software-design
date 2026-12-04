using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Tests.TestDoubles;
using Microsoft.AspNetCore.Http;

namespace EuroGlobe.Leasing.Tests.Application;

public sealed class PlaceholderTests
{
    private static Guid? UserFrom(params string[] headerValues)
    {
        var http = new DefaultHttpContext();
        if (headerValues.Length > 0)
        {
            http.Request.Headers[HeaderCurrentUser.HeaderName] = headerValues;
        }

        return new HeaderCurrentUser(new HttpContextAccessor { HttpContext = http }).UserId;
    }

    [Fact]
    public void HeaderCurrentUser_ValidGuid_IsTheUser()
    {
        var id = Guid.NewGuid();

        Assert.Equal(id, UserFrom(id.ToString()));
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("")]
    public void HeaderCurrentUser_InvalidValue_IsNobody(string value)
    {
        Assert.Null(UserFrom(value));
    }

    [Fact]
    public void HeaderCurrentUser_MissingOrRepeatedHeader_IsNobody()
    {
        Assert.Null(UserFrom());
        Assert.Null(UserFrom(Guid.NewGuid().ToString(), Guid.NewGuid().ToString()));
    }

    [Fact]
    public void HeaderCurrentUser_OutsideARequest_IsNobody()
    {
        Assert.Null(new HeaderCurrentUser(new HttpContextAccessor()).UserId);
    }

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
