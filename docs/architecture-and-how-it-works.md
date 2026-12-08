# Wayra Architecture & How Everything Works

This guide explains how every layer of Wayra is structured, how data and authentication flow end to end, and what invariants the system enforces.

---

## 1. Architectural Boundaries

Wayra follows a strict inward-pointing dependency model across three core projects plus thin platform host heads:

1. **`Wayra.Domain`** (`net11.0`)
   - Pure C# class library with **zero** dependencies on Avalonia, ASP.NET Core, HTTP, or databases.
   - Owns domain entities (`Trip`, `TripEvent`, `ExpenseCategory`), shared validation rules (`WayraValidation`), and all wire DTOs (`AuthContracts`, `ScreenContracts`, `TripMutationContracts`).
2. **`Wayra.API`** (`net11.0`, ASP.NET Core Minimal API)
   - References `Wayra.Domain`.
   - Exposes versioned `/api/v1/*` endpoints grouped into **Authentication**, **Screen BFF (Backend-for-Frontend)** queries, and **Trip/Event Mutations**.
   - Abstracts persistence behind three repository interfaces (`IUserRepository`, `IRefreshSessionRepository`, `ITripRepository`).
3. **`Wayra.Mobile`** (`net11.0`, Avalonia 12 class library)
   - References `Wayra.Domain` only—never references `Wayra.API`.
   - Owns AXAML views, styles/themes, MVVM ViewModels (`CommunityToolkit.Mvvm`), navigation state, local session storage (`ISessionStore`), and the typed HTTP client (`WayraApiClient`, `AuthService`).
4. **Platform Host Heads**
   - `Wayra.Mobile.iOS` (`net11.0-ios`): `AvaloniaAppDelegate<Wayra.Mobile.App>` using `ISingleViewApplicationLifetime`.
   - `Wayra.Mobile.Android` (`net11.0-android`): `AvaloniaMainActivity<Wayra.Mobile.App>` using `ISingleViewApplicationLifetime`.
   - `Wayra.Mobile.Preview` (`net11.0`): Desktop preview runner using `IClassicDesktopStyleApplicationLifetime` constrained to a `390x844` phone viewport for rapid local iteration without mobile simulators.

---

## 2. Startup & Initialization Lifecycle

### Backend (`Wayra.API/Program.cs`)

When `Wayra.API` starts:

1. **Storage initialization**: Resolves `Storage:DataDirectory` (default `.local/wayra-data` relative to content root) and `Storage:SeedDefaultAccount` (default `true`). Instantiates a singleton `FileWayraStore` registered for `IUserRepository`, `IRefreshSessionRepository`, and `ITripRepository`.
   - `FileWayraStore` loads `accounts.json`, each account's `trips/{accountId}.json`, and unexpired entries from `sessions.json`.
   - If `SeedDefaultAccount` is `true` and `dev@wayra.com` does not exist yet, it hashes the default dev password with PBKDF2-SHA256 and persists the account and an empty trip file.
2. **JWT & Security services**:
   - Instantiates `JwtTokenService`. If `Jwt:SigningKey` is configured, it must be at least 32 UTF-8 bytes. In `Development`, if unset, it loads or generates a 32-byte key stored in `{DataDirectory}/dev-jwt.key` so issued tokens survive local API restarts. Outside `Development`, a missing key throws on startup.
   - Registers `LoginRateLimiter` (singleton), JWT Bearer authentication, authorization, and OpenAPI (mapped in `Development`).
3. **Middleware pipeline**:
   - Global exception handler converting `UnauthorizedAccessException` into `401` (`unauthorized`) and unexpected errors into a generic `500` (`server_error`) without leaking stack traces.
   - Security header middleware applying `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, and `Cache-Control: no-store` to every response.
   - `UseAuthentication()` and `UseAuthorization()`.
4. **Endpoint mapping**: Maps `/api/v1/health`, `/api/v1/auth/*`, `/api/v1/screens/*`, and `/api/v1/trips/*`.

### Mobile Client (`Wayra.Mobile/App.axaml.cs`)

When any mobile host launches `Wayra.Mobile.App`:

1. `App.Initialize()` loads `App.axaml` (Light/Dark `ThemeDictionaries`, Lucide vector icons, control styles, and explicit `DataTemplates` mapping each ViewModel to its AXAML View).
2. `OnFrameworkInitializationCompleted()` builds the DI container via `ServiceCollectionExtensions.AddWayraMobile()`:
   - `WayraClientOptions` (reads `WAYRA_API_URL`, defaulting to `http://localhost:5180`, with a 15-second timeout).
   - `ISessionStore` (defaults to `LocalProtectedSessionStore`, writing to `{LocalApplicationData}/Wayra/session.json`).
   - `IThemeController` (`AvaloniaThemeController` switching `Application.Current.RequestedThemeVariant`).
   - Named `HttpClient` `"WayraApi"` configured with `ApiBaseUri` and `RequestTimeout`.
   - Singleton `IAuthService` (`AuthService`), `IWayraApiClient` (`WayraApiClient`), and `MainViewModel`.
3. Creates `MainView` bound to `MainViewModel`, attaches it to either the `390x844` preview `Window` or `ISingleViewApplicationLifetime.MainView`.
4. Fires `mainViewModel.InitializeAsync()`, which calls `AuthService.RestoreAsync()` to load any saved session, proactively refresh if expiring within 30 seconds, and transition `MainViewModel.CurrentRootViewModel` to either `LoginViewModel` or `AppShellViewModel`.

---

## 3. Authentication & Token Rotation Flow

Wayra uses short-lived **JWT access tokens** (default 30 minutes, HMAC-SHA256) paired with single-use **opaque refresh tokens** (default 7 days, 256-bit random Base64Url).

```mermaid
sequenceDiagram
    participant UI as Mobile UI
    participant Auth as AuthService
    participant Client as WayraApiClient
    participant API as Wayra.API
    participant Store as FileWayraStore

    UI->>Auth: LoginAsync(email, password)
    Auth->>API: POST /api/v1/auth/login
    API->>API: LoginRateLimiter check (5/min per IP+email)
    API->>Store: FindByEmailAsync + PasswordHasher.Verify (PBKDF2)
    API->>Store: SaveAsync(SHA256(refreshToken), userId, expires)
    API-->>Auth: AuthSessionResponse (accessToken, refreshToken, user)
    Auth->>Auth: Persist to ISessionStore & raise SessionChanged
    Auth-->>UI: MainViewModel swaps root to AppShellViewModel

    Note over Client,API: Authenticated Read (GET)
    Client->>Auth: GetValidAccessTokenAsync()
    Client->>API: GET /api/v1/screens/trips (Bearer JWT)
    alt 401 Unauthorized (token expired)
        Client->>Auth: TryRefreshAccessTokenAsync(ownerId)
        Auth->>API: POST /api/v1/auth/refresh
        API->>Store: ConsumeAsync(SHA256(refreshToken)) [single-use]
        API->>Store: SaveAsync(SHA256(newRefreshToken))
        API-->>Auth: Rotated AuthSessionResponse
        Client->>API: Retry GET once with new Bearer JWT
    end
```

### Key Session Guarantees

- **Single-use refresh token rotation**: `ConsumeAsync` atomically removes the presented refresh token hash before issuing a new session. Reusing a consumed or expired refresh token returns `401 session_expired`.
- **Concurrent refresh deduplication**: `AuthService.TryRefreshAccessTokenAsync` guards refresh calls with a `SemaphoreSlim(1, 1)`. If multiple screen requests trigger refresh simultaneously, the first caller rotates the token and subsequent callers immediately reuse the fresh token if `ExpiresAtUtc > UtcNow + 30s`.
- **No automatic write replay**: For mutations (`POST`, `PUT`, `DELETE`), `WayraApiClient` calls `GetValidAccessTokenAsync` *before* sending, so expired tokens are refreshed proactively. If a write fails due to network timeout or returns `401`, it is **never** automatically replayed—preventing duplicate trips/events when the server might have committed an ambiguous request.
- **Session-switch isolation**: Every `WayraApiClient` request captures `ownerId = _auth.CurrentUserId` before sending and verifies `_auth.CurrentUserId == ownerId` before returning the payload. When signing out or switching accounts, `MainViewModel` creates a brand-new `AppShellViewModel` instance so zero state from the previous user can leak across screens.
- **Transient network errors do not sign the user out**: Only explicit `401 Unauthorized` responses (or mismatched user IDs) clear the local session and return the user to `LoginView`.

---

## 4. Core Domain Model & Business Invariants

All rules live in `Wayra.Domain` and are enforced on both the mobile client (for fast inline feedback) and the API server (as the authoritative security boundary).

### Trips (`Wayra.Domain.Models.Trip`)

| Field | Type | Rules / Semantics |
| --- | --- | --- |
| `Id` | `Guid` | Server-assigned unique identifier. |
| `OwnerId` | `Guid` | Derived strictly from verified JWT `sub` / `NameIdentifier` claim; never accepted from client payloads. |
| `Name` | `string` | Trimmed, required, `1..100` characters. |
| `Destination` | `string` | Trimmed, required, `1..100` characters. |
| `StartDate` / `EndDate` | `DateOnly` | Calendar dates without time zones; `EndDate >= StartDate`. |
| `Notes` | `string` | Trimmed, optional, `0..1000` characters. |
| `Budget` | `decimal` | Non-negative, `0..1,000,000,000`, at most 2 decimal places. |
| `Nights` (computed) | `int` | `EndDate.DayNumber - StartDate.DayNumber` (DST-safe; `0` for same-day trips). |
| `TotalDays` (computed) | `int` | `Nights + 1`. |

### Trip Events (`Wayra.Domain.Models.TripEvent`)

| Field | Type | Rules / Semantics |
| --- | --- | --- |
| `Id` | `Guid` | Server-assigned unique identifier. |
| `TripId` | `Guid` | Foreign key to parent `Trip`. Deleting a trip cascades to all its events. |
| `EventDate` | `DateOnly` | Local calendar date; must fall within `[trip.StartDate, trip.EndDate]`. |
| `StartMinute` | `int` | Local minutes since midnight (`0..1439`). |
| `EndMinute` | `int` | Local minutes since midnight (`1..1440`), strictly `EndMinute > StartMinute` (`1440` represents end-of-day midnight `12:00 AM`). |
| `Title` | `string` | Trimmed, required, `1..100` characters. |
| `Location` | `string` | Trimmed, optional, `0..200` characters. |
| `Notes` | `string` | Trimmed, optional, `0..1000` characters. |
| `Category` | `ExpenseCategory` | Itinerary events accept `Activity` or `Meal`. (`Travel` and `Lodging` exist in the enum and budget breakdown for upcoming milestones.) |
| `Cost` | `decimal` | Non-negative, `0..1,000,000,000`, at most 2 decimal places. |

### Out-of-Range Event Protection

Shrinking a trip's `StartDate` or `EndDate` when events exist outside the new range is blocked:
- **Client side**: `TripWorkspaceViewModel.SaveDetailsAsync` checks `_allEvents` before calling the API.
- **Server side**: `PUT /api/v1/trips/{tripId}` checks all stored events and returns `409 Conflict` (`events_out_of_range`) instead of silently deleting events.
- **Recovery**: If out-of-range events ever exist (e.g., from concurrent updates or external edits), `GET /api/v1/screens/trips/{tripId}/workspace` returns them in `OutOfRangeEvents`, and `TripWorkspaceViewModel` displays an interactive resolution banner so the user can move or edit them.

---

## 5. Backend-for-Frontend (BFF) Screen Pattern

Instead of making the mobile client stitch together multiple low-level REST calls per view, `Wayra.API` exposes dedicated screen endpoints under `/api/v1/screens/*`:

- **`/api/v1/screens/shell`**: User profile, total trip count, next upcoming trip card, and contextual notifications.
- **`/api/v1/screens/trips`**: Dynamic greeting plus sorted `TripCardDto` list (including computed `StatusBadge` — `Planning`, `Active`, or `Completed` — event counts, truncated notes preview, budget, and total spent).
- **`/api/v1/screens/trips/{tripId}/workspace`**: Full `TripDetailDto`, all sorted `TripEventDto` items, and any `OutOfRangeEvents`.
- **`/api/v1/screens/itinerary`**: Featured (next upcoming or first) trip and its events for the Schedule tab.
- **`/api/v1/screens/budget`**: All user trips with per-category spend aggregations (`Activity`, `Meal`, `Travel`, `Lodging` sorted highest-to-lowest spend) and a server-selected `DefaultTripId`.

Mutations live under `/api/v1/trips/*` and return the created/updated DTO so the client can update UI state immediately and refresh affected screen summaries.

---

## 6. Security Architecture

| Layer | Control | Implementation |
| --- | --- | --- |
| Password storage | PBKDF2-SHA256 | `PasswordHasher`: 100,000 iterations, 16-byte random salt, 32-byte derived key, `CryptographicOperations.FixedTimeEquals`. |
| Brute-force defense | Sliding-window rate limit | `LoginRateLimiter`: max 5 login attempts per minute per `(clientIp, normalizedEmail)` pair; returns `429 Too Many Requests`. |
| Token security | Signed JWT + hashed refresh tokens | HMAC-SHA256 access JWT (`ClockSkew = 10s`); refresh tokens stored only as SHA-256 hex digests (`JwtTokenService.HashRefreshToken`). |
| Authorization | Strict server-side ownership | Every protected endpoint extracts `userId` via `ClaimsPrincipalExtensions.GetRequiredUserId()`. Non-owned or missing trips return `404 trip_not_found` to prevent ID enumeration. |
| HTTP hardening | Response headers | `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Cache-Control: no-store`. |
| Secret hygiene | No secrets in client or logs | Mobile app holds only `ApiBaseUri` and user session tokens; passwords and tokens are never logged. |
| Database (Supabase) | PostgreSQL RLS + column grants | `supabase/migrations/` enforces owner-only RLS policies and column-level `INSERT`/`UPDATE` grants on `api.trips` and `api.trip_events`. |
