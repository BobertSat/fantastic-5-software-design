# EuroGlobe web frontend

React + TypeScript + Vite. It talks only to the EuroGlobe API, see [ADR-F001](../docs/decisions/ADR-F001-react-web-frontend.md).

Screens so far:

- **Register** (SCR-01A/B/C): local citizen, foreign resident or business, with the API's field errors shown next to each field.
- **2FA setup** (SCR-02): QR code + setup key, then the first code. This makes the user Verified and opens their EUR account.
- **Login** (with the 2FA code when it's on). A registered user who hasn't finished 2FA is sent to the setup.
- **Dashboard** (SCR-05): balances, accounts, investments, history, yield estimate.
- **Accounts**: my accounts (IBAN, currency, balances) and opening one in EUR, USD or GBP. Each account opens its page with the latest transactions.
- **Card payment** (SCR-22): pay a merchant with one of my cards (stands in for a shop's card terminal, ADR-P001), then the receipt with the round-up, View in Ledger and Go to Portfolio.
- **Investments** (SCR-23): portfolio and holdings, 30-day history, buying with a 2FA code, latest orders.
- **Round-ups** (SCR-24): on/off, multiplier and the split between assets; what happened to each round-up.

## Run it locally

You need [Node.js](https://nodejs.org) 22 or newer (`node --version`).

1. Start the API in Visual Studio (**Ctrl+F5**). With the **http** profile nothing else is needed. With the **https**
   profile, run `$env:VITE_API_PROXY = "https://localhost:5001"` in the terminal before `npm run dev`.
2. In a terminal (VS: **View → Terminal**), from the repository root:

```powershell
cd frontend
```

```powershell
npm install
```

```powershell
npm run dev
```

3. Open http://localhost:5173, click **Create an account**, and use made-up details (a valid test personal code is
   `39405120001`). Then scan the QR code with an authenticator app (Google or Microsoft Authenticator).

`npm install` is needed only the first time and after someone changes `package.json`.

In development the browser only talks to Vite, and Vite forwards every `/api/...` request to the API, so the
API needs no CORS settings for this. If your API runs elsewhere, set `VITE_API_PROXY` first, e.g.
`$env:VITE_API_PROXY = "https://localhost:5001"`.

## Tests

```powershell
npm test
```

```powershell
npm run coverage
```

`coverage` fails below 70% (team rule). Tests use Vitest + Testing Library with a fake `fetch`, so they don't need
the API or a database.

## Where things are

| Path | What |
|---|---|
| `src/api/` | `client.ts` (fetch + login token + problem-details errors), `types.ts` (mirrors of the API's JSON), `endpoints.ts` |
| `src/auth/` | the login session (sessionStorage) and the route guard |
| `src/pages/` | one file per screen, with its test next to it |
| `src/components/` | shared pieces (layout, history chart, form field, page section) |
| `src/api/useLoad.ts` | loads data when a page opens, with `reload()` after a change |

Adding a screen: add its calls to `endpoints.ts` and types to `types.ts`, a page in `src/pages/` with a test, and a
route in `App.tsx`.
