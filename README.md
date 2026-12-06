# EuroGlobe Bank

Team Fantastic 5's EuroGlobe Bank: an ASP.NET Core (.NET 10) API in [`EuroGlobe/`](EuroGlobe/) (a modular monolith with
PostgreSQL) and a React web frontend in [`frontend/`](frontend/).

## Run it locally

You need [Docker Desktop](https://www.docker.com/products/docker-desktop/) (running) and [Node.js](https://nodejs.org)
22 or newer. For Visual Studio you also need the .NET 10 SDK.

**1. Start the API and its database.** From `EuroGlobe/`:

```powershell
docker compose -f docker-compose.local.yml up --build
```

The API is on http://localhost:5000, with its own PostgreSQL in Docker. It applies the migrations when it starts, and
the demo endpoints (e.g. putting money into an account) are on. Stop it with **Ctrl+C**; the data stays for next time.

In Visual Studio instead: open `EuroGlobe/EuroGlobe.slnx`, set **docker-compose** as the startup project and press **F5**.

**2. Start the frontend.** In a second terminal, from `frontend/`:

```powershell
npm install
npm run dev
```

The frontend is on http://localhost:5173. `npm install` is needed only the first time and after `package.json` changes.

## Other ways to run it

| You want to | See |
|---|---|
| Use the shared Supabase database, or more Docker Compose details | [How to run with Docker Compose](docs/database/how-to-run-with-docker-compose.md), [How to use Supabase](docs/database/how-to-use-supabase.md) |
| Run the API without Docker (Visual Studio **http** profile) | [How to use Supabase](docs/database/how-to-use-supabase.md) for the connection string and migrations |
| Change or test the frontend | [frontend/README.md](frontend/README.md) |
| Call the API without the frontend | The `.http` files in [`EuroGlobe/src/EuroGlobe.Api/`](EuroGlobe/src/EuroGlobe.Api/) (start with `Identity.http`) |

## Tests

```powershell
dotnet test EuroGlobe/EuroGlobe.slnx
```

```powershell
cd frontend
npm test
```

Some API tests start their own PostgreSQL, so keep Docker Desktop running.

## Documentation

- [Architecture decisions (ADRs)](docs/decisions/README.md): every design decision and spec deviation.
- [How to use Accounts from your module](docs/accounts/how-to-use-accounts.md)
- [How to write a background job](docs/jobs/how-to-write-a-job.md)
- Spec and our documents: `E-Bank_Technical_Specification.pdf`, `EuroGlobe Bank Implementation.pdf`, `Evaluation.pdf`.
