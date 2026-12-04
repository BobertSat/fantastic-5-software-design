using System.Text;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Security;
using EuroGlobe.Identity.Tests.Fakes;

namespace EuroGlobe.Identity.Tests.Security;

public sealed class TotpTests
{
    // RFC 6238 Appendix B: the SHA-1 seed "12345678901234567890".
    private static readonly byte[] RfcSecret = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    [InlineData(20000000000L, "65353130")]
    public void Compute_MatchesTheRfc6238TestVectors(long unixSeconds, string expected)
    {
        var step = Totp.StepAt(DateTimeOffset.FromUnixTimeSeconds(unixSeconds));

        Assert.Equal(expected, Totp.Compute(RfcSecret, step, digits: 8));
        Assert.Equal(expected[^6..], Totp.Compute(RfcSecret, step)); // 6 digits are the last 6 of the 8
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Base32_MatchesTheRfc4648TestVectors(string text, string base32)
    {
        Assert.Equal(base32, Base32.Encode(Encoding.ASCII.GetBytes(text)));
        Assert.Equal(text, Encoding.ASCII.GetString(Base32.Decode(base32)));
    }

    [Fact]
    public void Base32_DecodeAcceptsLowerCaseAndPadding_AndRejectsOtherCharacters()
    {
        Assert.Equal("foobar", Encoding.ASCII.GetString(Base32.Decode("mzxw6ytboi======")));
        Assert.Throws<FormatException>(() => Base32.Decode("MZXW1"));
    }

    [Fact]
    public void MatchingStep_AcceptsOneStepEitherSide_ButNotTwo()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_015);
        var step = Totp.StepAt(now);

        Assert.Equal(step, Totp.MatchingStep(RfcSecret, Totp.Compute(RfcSecret, step), now));
        Assert.Equal(step - 1, Totp.MatchingStep(RfcSecret, Totp.Compute(RfcSecret, step - 1), now));
        Assert.Equal(step + 1, Totp.MatchingStep(RfcSecret, Totp.Compute(RfcSecret, step + 1), now));
        Assert.Null(Totp.MatchingStep(RfcSecret, Totp.Compute(RfcSecret, step - 2), now));
        Assert.Null(Totp.MatchingStep(RfcSecret, Totp.Compute(RfcSecret, step + 2), now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    public void MatchingStep_NotSixDigits_IsNull(string code)
    {
        Assert.Null(Totp.MatchingStep(RfcSecret, code, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void NewSecret_Is160BitsAndRandom()
    {
        Assert.Equal(20, Totp.NewSecret().Length);
        Assert.NotEqual(Totp.NewSecret(), Totp.NewSecret());
    }

    [Fact]
    public void SetupKeyAndUri_HaveTheFormatAuthenticatorAppsExpect()
    {
        Assert.Equal("MZXW-6YTB-OI", Totp.FormatSetupKey("MZXW6YTBOI"));
        Assert.Equal(
            "otpauth://totp/EuroGlobe:jonas%40example.com?secret=MZXW6YTBOI&issuer=EuroGlobe&algorithm=SHA1&digits=6&period=30",
            Totp.OtpAuthUri("EuroGlobe", "jonas@example.com", "MZXW6YTBOI"));
    }

    [Fact]
    public void Verifier_AcceptsACodeOnce_ThenOnlyLaterSteps()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_015);
        var verifier = new TotpVerifier(new FakeTimeProvider(now), TestSupport.Encryptor());
        var user = new User { TwoFactorSecret = Base32.Encode(RfcSecret) };
        var step = Totp.StepAt(now);

        Assert.True(verifier.TryUse(user, Totp.Compute(RfcSecret, step)));
        Assert.Equal(step, user.TwoFactorLastUsedStep);
        Assert.False(verifier.TryUse(user, Totp.Compute(RfcSecret, step))); // replay
        Assert.False(verifier.TryUse(user, Totp.Compute(RfcSecret, step - 1))); // older
        Assert.True(verifier.TryUse(user, " " + Totp.Compute(RfcSecret, step + 1) + " "));
    }

    [Fact]
    public void Verifier_WithoutSecretOrCode_Rejects()
    {
        var verifier = new TotpVerifier(TimeProvider.System, TestSupport.Encryptor());

        Assert.False(verifier.TryUse(new User(), "123456"));
        Assert.False(verifier.TryUse(new User { TwoFactorSecret = "MZXW6YTBOI" }, null));
        Assert.False(verifier.TryUse(new User { TwoFactorSecret = "MZXW6YTBOI" }, "000000x"));
    }
}
