# How to run the API with Docker Compose

Run the API in Docker, from Visual Studio or the command line. It is served on **http://localhost:5000** either way, so
the frontend's `npm run dev` works with it. You only need Docker Desktop running.

The files are in `EuroGlobe/`, next to `EuroGlobe.slnx`:

| File | Database | Migrations | Demo endpoints | Simulated clock |
|---|---|---|---|---|
| `docker-compose.local.yml` | Its own PostgreSQL 17 in Docker (data kept in a volume) | Applied by the API when it starts | On (`/api/admin/...` deposit etc.) | On: `POST /api/admin/clock/advance` moves time |
| `docker-compose.supabase.yml` | The shared Supabase database | Only when you run them yourself | Off | Off |

Both run the API in **Development** with the scheduler off, so jobs run only when you start them
(`POST /api/admin/jobs/{name}/run`). The simulated clock is on only with the local database: a time jump there can't
reach anyone else's data, while on the shared Supabase database it would (ADR-J005).

## Visual Studio (local database)

1. Open `EuroGlobe.slnx`. In Solution Explorer, right-click **docker-compose** → **Set as Startup Project**.
2. Press **F5** (debug) or **Ctrl+F5**. The first start takes a minute (it downloads the images).

Visual Studio starts PostgreSQL and the API, and opens `http://localhost:5000/openapi/v1.json`. Breakpoints work as usual:
the API runs from your Debug build inside the container. To run the API without Docker again, set **EuroGlobe.Api**
as the startup project.

## Command line, local database

From `EuroGlobe/`:

```powershell
docker compose -f docker-compose.local.yml up --build
```

- Stop with **Ctrl+C**. The data stays for next time.
- Start over with an empty database: `docker compose -f docker-compose.local.yml down -v`
- Look at the data: `docker compose -f docker-compose.local.yml exec db psql -U postgres -d euroglobe`

Visual Studio and the command line share this database (both use the `euroglobe-local` project). Only one API can run
at a time, because both use port 5000.

## Command line, Supabase

1. In `EuroGlobe/`, copy `.env.example` to `.env` and fill in the connection string from Supabase → Connect →
   **Session pooler**, see [how-to-use-supabase.md](how-to-use-supabase.md). `.env` is gitignored: **never commit it**.
2. From `EuroGlobe/`:

```powershell
docker compose -f docker-compose.supabase.yml up --build
```

Migrations are **not** run automatically, because the shared database must only get migrations from `main`. Whoever merges
a PR with a new migration runs them once, from an up-to-date `main`:

```powershell
docker compose -f docker-compose.supabase.yml run --build --rm migrate
```

`--build` makes sure the image is built from the code you have checked out (main), and the Supabase file uses its own
image name, so it never reuses an image the local file built from a feature branch. With `Database:MigrateOnStartup`
the API refuses to start against Supabase.

## After pulling new code

On the command line add `--build` (as above) so the image is rebuilt; Visual Studio rebuilds by itself. The local setup
then applies any new migrations when the API starts.

## Troubleshooting

| You see | Cause / fix |
|---|---|
| `required variable SUPABASE_CONNECTION_STRING is missing` | No `EuroGlobe/.env` file, or the variable is empty: step 1. |
| `port is already allocated` / `5000` in use | The API is already running (Visual Studio, `dotnet run` or the other compose file): stop it. |
| Visual Studio: "Docker Desktop is not running" | Start Docker Desktop and press F5 again. |
| Login token stops working after a restart | Expected in Development: the token key is random per start. Log in again. |
| Old behaviour after `git pull` (command line) | You started without `--build`. |
