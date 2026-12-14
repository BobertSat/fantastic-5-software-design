using System.Globalization;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Vaults.Application;

/// <summary>
/// Vault setup (SCR-15/16): create, invite, answer, finalize (which opens the group account) and read.
/// Every change is made under a row lock on the vault and audited.
/// </summary>
internal sealed class VaultService(
    VaultsDbContext db,
    ICurrentUser currentUser,
    IVaultAccountGateway gateway,
    IAuditLog audit,
    IClock clock,
    IOptions<VaultsOptions> options,
    IUserDirectory directory,
    ILogger<VaultService> logger) : IVaultService
{
    internal const string EntityType = "Vault";

    public async Task<VaultView> CreateAsync(CreateVaultRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = currentUser.RequireUserId();
        var settings = options.Value;
        var members = (request.Members ?? []).Concat(await ResolveEmailsAsync(request.MemberEmails, cancellationToken)).ToList();
        var vault = Vault.Create(request.Name, request.Currency, userId, request.Threshold ?? settings.DefaultThreshold,
            members, settings.MaxMembers, clock.UtcNow);

        db.Vaults.Add(vault);
        await db.SaveChangesAsync(cancellationToken);
        await audit.LogAsync(userId, "VAULT_CREATED", EntityType, vault.Id.ToString(),
            $"{vault.Name}: threshold {vault.Threshold}, {vault.Members.Count - 1} invited", cancellationToken);
        return await ToViewAsync(vault, cancellationToken);
    }

    public Task<VaultView> InviteAsync(Guid vaultId, Guid userId, CancellationToken cancellationToken = default) =>
        ChangeAsync(vaultId, (vault, actor, now) =>
        {
            vault.Invite(actor, userId, options.Value.MaxMembers, now);
            return ("VAULT_MEMBER_INVITED", $"Invited {userId}");
        }, cancellationToken);

    public async Task<VaultView> InviteByEmailAsync(Guid vaultId, string? email, CancellationToken cancellationToken = default)
    {
        // The caller must be allowed to invite before the e-mail is looked up; otherwise anyone could use this endpoint
        // to test which e-mails have an account (ADR-S008).
        var userId = currentUser.RequireUserId();
        var vault = await db.Vaults.AsNoTracking().Include(v => v.Members).SingleOrDefaultAsync(v => v.Id == vaultId, cancellationToken);
        if (vault is null || !vault.IsVisibleTo(userId))
        {
            throw VaultNotFoundException.Vault(vaultId);
        }

        vault.EnsureCanInvite(userId);
        if (string.IsNullOrWhiteSpace(email))
        {
            throw VaultValidationException.For("email", "Enter the e-mail of the person to invite.");
        }

        var user = await directory.FindByEmailAsync(email, cancellationToken)
            ?? throw VaultValidationException.For("email", NoCustomer(email));
        return await InviteAsync(vaultId, user.UserId, cancellationToken);
    }

    // The same message for an unknown e-mail and for a customer who hasn't finished onboarding (ADR-S008).
    private static string NoCustomer(string email) => $"There is no verified EuroGlobe customer with the e-mail {email.Trim()}.";

    private async Task<IReadOnlyList<Guid>> ResolveEmailsAsync(IReadOnlyList<string>? emails, CancellationToken cancellationToken)
    {
        var ids = new List<Guid>();
        var unknown = new List<string>();
        foreach (var email in (emails ?? []).Where(e => !string.IsNullOrWhiteSpace(e)))
        {
            if (await directory.FindByEmailAsync(email, cancellationToken) is { } user)
            {
                ids.Add(user.UserId);
            }
            else
            {
                unknown.Add(NoCustomer(email));
            }
        }

        if (unknown.Count > 0)
        {
            throw new VaultValidationException(new Dictionary<string, string[]> { ["memberEmails"] = [.. unknown] });
        }

        return ids;
    }

    public Task<VaultView> AcceptAsync(Guid vaultId, CancellationToken cancellationToken = default) =>
        ChangeAsync(vaultId, (vault, actor, now) =>
        {
            vault.Accept(actor, now);
            return ("VAULT_INVITATION_ACCEPTED", null);
        }, cancellationToken);

    public Task<VaultView> DeclineAsync(Guid vaultId, CancellationToken cancellationToken = default) =>
        ChangeAsync(vaultId, (vault, actor, now) =>
        {
            vault.Decline(actor, now);
            return ("VAULT_INVITATION_DECLINED", null);
        }, cancellationToken);

    public async Task<VaultView> FinalizeAsync(Guid vaultId, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var vault = await LockVisibleAsync(vaultId, userId, cancellationToken);

        // Check every rule before an account is opened, so a refused finalize leaves nothing behind.
        vault.EnsureCanFinalize(userId);
        VaultAccount account;
        try
        {
            account = await gateway.OpenGroupAccountAsync(vault.CreatedBy, vault.Currency, cancellationToken);
        }
        catch (VaultAccountException ex)
        {
            throw AccountUnavailable(ex);
        }

        vault.Finalize(userId, account.AccountId, account.Iban, clock.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await audit.LogAsync(userId, "VAULT_FINALIZED", EntityType, vault.Id.ToString(),
            $"Group account {account.AccountId}, IBAN {account.Iban}", cancellationToken);
        return await ToViewAsync(vault, cancellationToken);
    }

    public async Task<IReadOnlyList<VaultView>> GetMyVaultsAsync(CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        var vaults = await db.Vaults.AsNoTracking()
            .Include(v => v.Members)
            .Where(v => v.Members.Any(m => m.UserId == userId && m.Status != MemberStatus.Declined))
            .OrderByDescending(v => v.CreatedAt)
            .ThenBy(v => v.Id)
            .ToListAsync(cancellationToken);

        var views = new List<VaultView>(vaults.Count);
        foreach (var vault in vaults)
        {
            views.Add(await ToViewAsync(vault, cancellationToken));
        }

        return views;
    }

    public async Task<VaultView> GetAsync(Guid vaultId, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        var vault = await db.Vaults.AsNoTracking().Include(v => v.Members).SingleOrDefaultAsync(v => v.Id == vaultId, cancellationToken);
        if (vault is null || !vault.IsVisibleTo(userId))
        {
            throw VaultNotFoundException.Vault(vaultId);
        }

        return await ToViewAsync(vault, cancellationToken);
    }

    private async Task<VaultView> ChangeAsync(
        Guid vaultId,
        Func<Vault, Guid, DateTimeOffset, (string Action, string? Details)> change,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var vault = await LockVisibleAsync(vaultId, userId, cancellationToken);
        var (action, details) = change(vault, userId, clock.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await audit.LogAsync(userId, action, EntityType, vault.Id.ToString(), details, cancellationToken);
        return await ToViewAsync(vault, cancellationToken);
    }

    // Row lock until commit: concurrent changes to one vault (two accepts at the member limit, two finalizes) run one at a time.
    private async Task<Vault> LockVisibleAsync(Guid vaultId, Guid userId, CancellationToken cancellationToken)
    {
        var vault = await db.LockVaultAsync(vaultId, cancellationToken);
        if (vault is null || !vault.IsVisibleTo(userId))
        {
            throw VaultNotFoundException.Vault(vaultId);
        }

        return vault;
    }

    private async Task<VaultView> ToViewAsync(Vault vault, CancellationToken cancellationToken)
    {
        decimal? balance = null;
        decimal? available = null;
        if (vault is { Status: VaultStatus.Active, AccountId: { } accountId })
        {
            try
            {
                balance = await gateway.GetBalanceAsync(accountId, cancellationToken);
                available = await gateway.GetAvailableBalanceAsync(accountId, cancellationToken);
            }
            catch (VaultAccountException ex)
            {
                // The vault is still shown; only its balances are unknown (e.g. the account was closed or can't be read).
                logger.LogWarning(ex, "Could not read the account of vault {VaultId}", vault.Id);
                balance = available = null;
            }
        }

        return ToView(vault, balance, available, await NamesAsync(vault, cancellationToken));
    }

    // Names are a nicety: if the Identity module can't be read, the vault is still shown, without them.
    private async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(Vault vault, CancellationToken cancellationToken)
    {
        try
        {
            return await directory.GetDisplayNamesAsync(vault.Members.Select(m => m.UserId).ToList(), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not read the member names of vault {VaultId}", vault.Id);
            return new Dictionary<Guid, string>();
        }
    }

    internal static VaultView ToView(Vault vault, decimal? balance, decimal? available, IReadOnlyDictionary<Guid, string> names) => new(
        vault.Id, vault.Name, vault.Currency, vault.Status, vault.Threshold, vault.CreatedBy, vault.CreatedAt, vault.Iban,
        balance, available,
        vault.Members
            .OrderBy(m => m.Role)
            .ThenBy(m => m.InvitedAt)
            .ThenBy(m => m.UserId)
            .Select(m => new VaultMemberView(m.UserId, m.Role, m.Status, m.InvitedAt, m.RespondedAt, names.GetValueOrDefault(m.UserId)))
            .ToList());

    internal static VaultRuleViolationException AccountUnavailable(VaultAccountException ex) =>
        new(VaultErrorCodes.VaultAccountUnavailable, "The vault's account could not be used: " + ex.Message, ex);

    internal static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
