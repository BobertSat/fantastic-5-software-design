# How to use the shared Supabase database

Day-to-day you work against **your own local Docker PostgreSQL** (ADR-J005). The shared **Supabase** database is for
integration and the demo: everyone sees the same users, accounts and investments there. The design reasons are in
[ADR-E001](../decisions/ADR-E001-shared-supabase-database.md).

> **Never commit the connection string.** It contains the database password. It goes in **User Secrets** (your
> machine only) or an **environment variable**, never in `appsettings*.json`, an `.http` file or a chat message.

## 1. Get the connection details (once, from the Supabase dashboard)

Supabase project → **Connect** (top bar) → **Connection string** → **Session pooler**. You need:

| Field | Looks like |
|---|---|
| Host | `aws-0-<region>.pooler.supabase.com` or `aws-1-<region>...`: copy it exactly |
| Port | `5432` (**not** 6543) |
| Database | `postgres` |
| User | `postgres.<project-ref>` |
| Password | the database password (ask the team lead; Project Settings → Database can reset it) |

Use the **session pooler on port 5432**:

- The job scheduler's lock (ADR-J003) is a *session* advisory lock. The transaction pooler (port 6543) hands each
  statement to a different server connection, so that lock would silently stop working.
- The "direct connection" host (`db.<project-ref>.supabase.co`) is IPv6-only on the free plan; many home and
  university networks can't reach it.

## 2. Put it in User Secrets (Visual Studio)

1. In **Solution Explorer**, right-click **EuroGlobe.Api** → **Manage User Secrets**.
2. `secrets.json` opens (it lives in your Windows profile, outside the repository). Paste, with your values:

```json
{
  "ConnectionStrings": {
    "EuroGlobe": "Host=aws-0-<region>.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.<project-ref>;Password=<password>;SSL Mode=Require;Maximum Pool Size=2;Connection Idle Lifetime=60"
  }
}
```

3. Save. In Development the API reads User Secrets automatically, and they win over `appsettings.Development.json`.

Why these settings:

- `SSL Mode=Require`: the password and bank data never cross the internet unencrypted.
- `Maximum Pool Size=2` and `Connection Idle Lifetime=60`: the free plan's pooler only has a small number of server
  connections (see Project Settings → Database → Connection pooling) shared by the whole team. Each running API
  keeps at most a few, and gives them back after a minute of idling.

To switch back to your local database, remove (or rename) the `ConnectionStrings` block in `secrets.json`.

Without Visual Studio, the same from a terminal in `EuroGlobe/`:

```powershell
dotnet user-secrets set "ConnectionStrings:EuroGlobe" "<connection string>" --project src/EuroGlobe.Api
```

## 3. Create or update the tables (migrations)

One command applies **every module's** migrations and exits. It is safe to run again; modules that are up to date are
left alone. Run it from the `EuroGlobe/` folder (VS: **View → Terminal**):

```powershell
dotnet run --project src/EuroGlobe.Api -- --migrate
```

You should see one line per module, e.g. `InvestmentsDbContext: 2 migration(s) applied: ...` or `... (up to date)`.

**Who runs it:** whoever merges a PR with a new migration runs it against Supabase right after the merge, from an
up-to-date `main`. Never from a feature branch: Supabase would then have tables that `main` doesn't know about.

## 4. Run the API against Supabase

Start the API as usual (F5). Keep the scheduler **off** (the Development default, ADR-J005), so your instance doesn't
run billing or expiry jobs on everyone's data; trigger a job by hand with `POST /api/admin/jobs/{name}/run` when you
need it. Exactly one demo instance runs with the scheduler on.

Don't use the simulated clock (`/api/admin/clock/advance`) against Supabase: your clock would move only your
instance's view of time, but the jobs you run would change everyone's data.

## Troubleshooting

| You see | Cause / fix |
|---|---|
| `Set ConnectionStrings:EuroGlobe first` | No connection string: step 2. |
| `password authentication failed` | Wrong password, or the user is `postgres` instead of `postgres.<project-ref>`. |
| `tenant/user postgres.<ref> not found` | Wrong pooler host: newer projects are on `aws-1-<region>.pooler.supabase.com`, older ones on `aws-0-...`. Copy the host from Connect → Direct → Session pooler. |
| `No such host is known` for `db.<ref>.supabase.co` | You used the direct (IPv6) host: use the session pooler host. |
| `Max client connections reached` / timeouts | Too many API instances connected; stop yours when idle or lower `Maximum Pool Size`. |
| A job runs twice or never takes its lock | Port 6543 (transaction pooler): use 5432. |
