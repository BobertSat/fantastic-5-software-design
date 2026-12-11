using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>The shared <see cref="IUserDirectory"/> on PostgreSQL (SCR-16 invitations by e-mail; ADR-S008).</summary>
[Collection(PostgresCollection.Name)]
public sealed class UserDirectoryTests(PostgresFixture postgres)
{
    private async Task<IdentityDbApi> ApiAsync() => new(await postgres.CreateDatabaseAsync());

    private static async Task<T> WithDirectoryAsync<T>(IdentityDbApi api, Func<IUserDirectory, Task<T>> action)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IUserDirectory>());
    }

    private static Task SetStatusAsync(IdentityDbApi api, Guid userId, KycStatus status) =>
        api.WithDbAsync(db => db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u.SetProperty(x => x.KycStatus, status)));

    [Fact]
    public async Task FindByEmail_VerifiedUser_IsFound_WhateverTheCaseAndSpaces()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local("jonas@example.com"));
        await SetStatusAsync(api, login.UserId, KycStatus.Verified);

        var found = await WithDirectoryAsync(api, d => d.FindByEmailAsync("  Jonas@EXAMPLE.com "));

        Assert.Equal(new DirectoryUser(login.UserId, "Jonas K."), found);
    }

    [Theory]
    [InlineData(KycStatus.Pending)]
    [InlineData(KycStatus.Rejected)]
    public async Task FindByEmail_UserWhoHasNotFinishedOnboarding_IsNotFound(KycStatus status)
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local("jonas@example.com"));
        await SetStatusAsync(api, login.UserId, status);

        Assert.Null(await WithDirectoryAsync(api, d => d.FindByEmailAsync("jonas@example.com")));
    }

    [Theory]
    [InlineData("nobody@example.com")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task FindByEmail_UnknownOrEmpty_IsNotFound(string email)
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local("jonas@example.com"));
        await SetStatusAsync(api, login.UserId, KycStatus.Verified);

        Assert.Null(await WithDirectoryAsync(api, d => d.FindByEmailAsync(email)));
    }

    [Fact]
    public async Task GetDisplayNames_ReturnsTheShortNamesOfKnownUsers_AndLeavesOutUnknownIds()
    {
        await using var api = await ApiAsync();
        var jonas = await api.RegisterAndLoginAsync(TestSupport.Local("jonas@example.com"));
        var carlos = await api.RegisterAndLoginAsync(TestSupport.Foreign("carlos@example.com"));
        var unknown = Guid.NewGuid();

        var names = await WithDirectoryAsync(api, d => d.GetDisplayNamesAsync([jonas.UserId, carlos.UserId, jonas.UserId, unknown]));

        Assert.Equal(2, names.Count);
        Assert.Equal("Jonas K.", names[jonas.UserId]);
        Assert.Equal("Carlos G.", names[carlos.UserId]);
        Assert.Empty(await WithDirectoryAsync(api, d => d.GetDisplayNamesAsync([])));
    }
}
