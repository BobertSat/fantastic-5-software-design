using System.Collections.Concurrent;
using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Vaults.Tests.TestDoubles;

// The Identity module's user directory (ADR-S008): verified customers by e-mail and their SCR-16 short names.
internal sealed class FakeUserDirectory : IUserDirectory
{
    private readonly ConcurrentDictionary<string, DirectoryUser> _byEmail = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Guid, string> _names = new();
    private int _lookups;

    // How many e-mails were looked up, so a test can check that nothing was asked before the rights were checked.
    public int Lookups => _lookups;

    // When set, reading names fails, like an Identity database that can't be reached.
    public bool NamesFail { get; set; }

    public DirectoryUser Add(string email, string displayName, Guid? userId = null)
    {
        var user = new DirectoryUser(userId ?? Guid.NewGuid(), displayName);
        _byEmail[email] = user;
        _names[user.UserId] = displayName;
        return user;
    }

    public Task<DirectoryUser?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _lookups);
        return Task.FromResult(_byEmail.GetValueOrDefault(email.Trim()));
    }

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
    {
        if (NamesFail)
        {
            throw new InvalidOperationException("The identity database can't be reached.");
        }

        IReadOnlyDictionary<Guid, string> names = userIds.Distinct().Where(_names.ContainsKey).ToDictionary(id => id, id => _names[id]);
        return Task.FromResult(names);
    }
}
