using EuroGlobe.Identity.Application;

namespace EuroGlobe.Identity.Tests.Application;

/// <summary>The SCR-16 style display name of the user directory (ADR-S008).</summary>
public sealed class UserDirectoryNameTests
{
    [Theory]
    [InlineData("Jonas Kazlauskas", "Jonas K.")]
    [InlineData("Carlos Ruiz Garcia", "Carlos G.")]
    [InlineData("  ona   testaitė ", "ona T.")]
    [InlineData("Madonna", "Madonna")]
    [InlineData("   ", "")]
    public void DisplayName_IsTheFirstNameAndTheLastNameInitial(string fullName, string expected) =>
        Assert.Equal(expected, UserDirectory.DisplayName(fullName));
}
