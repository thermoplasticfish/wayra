# Development, Configuration & Testing Guide

This guide covers everything needed to configure, run, build, and test Wayra locally and on mobile devices.

---

## 1. Prerequisites

- **.NET 11 SDK** (`net11.0` target framework across all projects; C# `latest`, nullable enabled, implicit usings enabled via `Directory.Build.props`).
- **Optional for device builds**:
  - `.NET` `ios` and `android` workloads (`dotnet workload install ios android`)
  - Xcode (macOS) for iOS Simulator / device builds
  - Android SDK / Emulator for Android builds
- **Recommended IDE**: JetBrains Rider (shared `.run/` configurations are committed to the repo) or Visual Studio / VS Code with C# Dev Kit.

---

## 2. Configuration Reference

### Backend (`src/Wayra.API/appsettings.json`)

```json
{
  "Storage": {
    "DataDirectory": ".local/wayra-data",
    "SeedDefaultAccount": true
  },
  "Jwt": {
    "Issuer": "Wayra.API",
    "Audience": "Wayra.Mobile",
    "AccessTokenMinutes": 30,
    "RefreshTokenDays": 7
  }
}
```

| Key | Default | Description |
| --- | --- | --- |
| `Storage:DataDirectory` | `.local/wayra-data` | Folder for `accounts.json`, `sessions.json`, `dev-jwt.key`, and `trips/{accountId}.json`. Relative paths resolve against `Wayra.API` content root. |
| `Storage:SeedDefaultAccount` | `true` | Ensures default local dev account `dev@wayra.com` / `12345678` exists on startup. Set to `false` in production. |
| `Jwt:SigningKey` | *(unset in dev)* | Symmetric HMAC-SHA256 signing key (minimum 32 UTF-8 bytes). **Required** outside `Development`; in `Development`, auto-generated and cached at `{DataDirectory}/dev-jwt.key`. |
| `Jwt:Issuer` | `Wayra.API` | Expected JWT `iss` claim. |
| `Jwt:Audience` | `Wayra.Mobile` | Expected JWT `aud` claim. |
| `Jwt:AccessTokenMinutes` | `30` | Access JWT lifetime in minutes. |
| `Jwt:RefreshTokenDays` | `7` | Refresh session lifetime in days. |

`src/Wayra.API/Properties/launchSettings.json` runs the API at `http://localhost:5180` with `ASPNETCORE_ENVIRONMENT=Development`.

### Mobile Client (`WayraClientOptions`)

| Environment Variable | Default | Description |
| --- | --- | --- |
| `WAYRA_API_URL` | `http://localhost:5180` | Base URL for `Wayra.API`. For Android Emulator targeting host machine, use `http://10.0.2.2:5180`. For production, use HTTPS (`requireHttps: true`). |

---

## 3. Running Locally

### Option A: JetBrains Rider (Recommended)
Open `Wayra.sln`. The `.run/` folder provides three shared run configurations:
- **`Wayra Full Stack`** — Compound configuration launching `Wayra.API` and `Wayra.Mobile.Preview` together.
- **`Wayra.API`** — Runs the ASP.NET Core backend on `http://localhost:5180`.
- **`Wayra.Mobile.Preview`** — Runs the `390x844` phone-proportioned Avalonia preview app.

### Option B: CLI (Two Terminals)

Terminal 1 — Start the API:
```sh
dotnet run --project src/Wayra.API/Wayra.API.csproj
```

Terminal 2 — Start the Mobile Preview runner:
```sh
dotnet run --project src/Wayra.Mobile.Preview/Wayra.Mobile.Preview.csproj
```

To sign in immediately during local development (when `Storage:SeedDefaultAccount` is `true`):
- **Email**: `dev@wayra.com`
- **Password**: `12345678`

Or switch to **Create account** in the app to register a fresh account—accounts and trips persist across API restarts in `src/Wayra.API/.local/wayra-data/`.

---

## 4. Building & Running Mobile Device Targets

The iOS and Android heads are grouped in `Wayra.Mobile.Devices.sln` so `Wayra.sln` stays buildable on machines without mobile workloads installed.

```sh
dotnet workload install ios android
dotnet restore Wayra.Mobile.Devices.sln
dotnet build src/Wayra.Mobile.iOS/Wayra.Mobile.iOS.csproj -f net11.0-ios
dotnet build src/Wayra.Mobile.Android/Wayra.Mobile.Android.csproj -f net11.0-android
```

---

## 5. Automated Test Suites

Run the full solution build and test suite:

```sh
dotnet restore Wayra.sln
dotnet build Wayra.sln
dotnet test Wayra.sln
```

### What Each Test Project Covers

1. **`tests/Wayra.Domain.Tests`** (`TripAndValidationTests.cs`)
   - Calendar `Nights` and `TotalDays` calculations for same-day trips and DST transitions.
   - Credential normalization and validation (`ValidateCredentials`).
   - Trip validation (`ValidateTrip`: blank name/destination, reversed dates, notes length, budget bounds).
   - Trip event validation (`ValidateTripEvent`: date bounds, minute ranges `0..1439` / `1..1440`, category restrictions, cost validation).
   - Money string parsing (`ParseMoneyInput`: currency symbol stripping, thousands separators, decimal precision).

2. **`tests/Wayra.API.Tests`** (`WayraApiIntegrationTests.cs`)
   - Uses `IsolatedWayraApiFactory` (`WebApplicationFactory<Program>` pointed at a temporary `DataDirectory` cleaned up on disposal).
   - Default dev account seeding, duplicate registration `409 Conflict`, and verification that passwords are never written in plaintext to `accounts.json`.
   - End-to-end persistence across full server restarts (`FileWayraStore` reload of accounts, per-account `trips/{id}.json`, events, and sessions).
   - Authentication flows: register, login, refresh token rotation, single-use replay rejection, logout revocation, and login rate limiting (`429`).
   - Ownership isolation: cross-account reads/updates/deletes return `404`.
   - Trip & event CRUD, `409 events_out_of_range` date-shrink guard, budget updates, and BFF screen payloads (`/shell`, `/trips`, `/workspace`, `/itinerary`, `/budget`).

3. **`tests/Wayra.Mobile.Tests`**
   - **`MobileClientAndViewModelTests.cs`**: Uses `StubHttpHandler` and `InMemorySessionStore` / temporary `LocalProtectedSessionStore` to verify `LoginViewModel` (sign-in, register, password confirmation, session persistence), `AuthService` token refresh & revocation, `WayraApiClient` read-retry vs. no-replay write behavior, `MainViewModel` user-switch isolation, `AppShellViewModel` navigation, `TripWorkspaceViewModel` day stepping and details editing, `EventEditorViewModel` & `TimePickerModalViewModel`, and `BudgetOverviewViewModel` donut arc math and inline budget editing.
   - **`CalendarSheetViewModelTests.cs`**: 42-cell grid layout, two-tap range selection, tapping an earlier date resets start date, range bands, presets (`Weekend`, `5N`, `1W`, `2W`, `SameDay`), month navigation, and bounded `SingleDate` mode.

---

## 6. Extending Wayra

- **Adding a new screen**:
  1. Add screen/mutation DTOs in `src/Wayra.Domain/Contracts/`.
  2. Add the endpoint in `src/Wayra.API/Endpoints/` (extracting `userId` via `principal.GetRequiredUserId()`).
  3. Add the typed method to `IWayraApiClient` / `WayraApiClient`.
  4. Create the ViewModel (`CommunityToolkit.Mvvm`) and AXAML View (`x:DataType` compiled bindings) in `src/Wayra.Mobile/`, and register the `DataTemplate` in `src/Wayra.Mobile/App.axaml`.
  5. Add tests in `Wayra.API.Tests` and `Wayra.Mobile.Tests`.
- **Swapping persistence to Supabase**:
  - Implement `IUserRepository`, `IRefreshSessionRepository`, and `ITripRepository` backed by Supabase Auth + PostgreSQL (matching the schema in `supabase/migrations/`), and swap the singleton registration in `src/Wayra.API/Program.cs` without changing `Wayra.Domain` or `Wayra.Mobile`.
- **Production mobile secure storage**:
  - Implement `ISessionStore` using iOS Keychain in `Wayra.Mobile.iOS` and Android Keystore in `Wayra.Mobile.Android`, passing it to `AddWayraMobile(..., customSessionStore: ...)` in platform startup.
