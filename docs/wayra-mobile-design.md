# Wayra Mobile App — Software Architecture and Technical Design

**Product:** Wayra  
**Client:** Avalonia UI (`12.2.1`), C#/.NET (`net11.0`), Android and iOS (plus `Wayra.Mobile.Preview` 390x844 phone viewport runner for local Rider development)  
**Backend:** ASP.NET Core Web API (`Wayra.API`)  
**Data and identity:** Repository-backed auth and persistence (`FileWayraStore` plaintext JSON files per account locally; Supabase PostgreSQL + Auth next)  
**Repository:** Monorepo

## 1. Purpose and scope

Wayra is a mobile travel-planning application. This document sets the target architecture for the Avalonia mobile app and ASP.NET Core backend. It is the current architectural source of truth for the .NET implementation.

The baseline scope covers account sign-in/registration, trip listing and management, trip workspace/details, the itinerary schedule editor with event cost and category (`Activity` or `Meal`), trip budgeting (`BudgetOverviewView`) with an interactive multi-segment donut chart and category breakdown (`Activities`, `Meals`, `Travel`, and `Lodging`), plus Itinerary overview and Notifications. Preserve the existing user-visible behavior described in `docs/trip-workspace.md` unless a product decision changes it. Booking, dedicated travel/lodging expense items, collaborative editing, file uploads, and AI extraction are not part of the initial port.

Wayra targets Android and iOS phones. A lightweight `Wayra.Mobile.Preview` (`390x844`) host is included in `Wayra.sln` solely for fast local Rider iteration while mobile workloads are installed separately via `Wayra.Mobile.Devices.sln`.

## 2. Architecture decisions

1. **Use Avalonia 12 for the mobile UI.** `Wayra.Mobile` is a platform-neutral Avalonia UI class library designed for touch-first phone layouts and `ISingleViewApplicationLifetime`.
2. **Keep clean solution boundaries.** `Wayra.Domain`, `Wayra.API`, and `Wayra.Mobile` separate contracts/domain logic, server responsibilities, and mobile presentation. `Wayra.Mobile.Preview`, `Wayra.Mobile.iOS`, and `Wayra.Mobile.Android` are thin host heads referencing `Wayra.Mobile`.
3. **Use Screen-Focused API DTOs (BFF pattern).** `Wayra.API` exposes `/api/v1/screens/...` endpoints returning tailored screen payloads alongside `/api/v1/auth/...` and `/api/v1/trips/...` mutation endpoints. `Wayra.Mobile` owns AXAML views and MVVM ViewModels and communicates exclusively over HTTP/HTTPS—it never queries a database directly.
4. **Repository-backed auth and data access.** `Wayra.API` separates endpoint logic from persistence via `IUserRepository`, `IRefreshSessionRepository`, and `ITripRepository`. The baseline ships with a thread-safe `FileWayraStore` (persisting `accounts.json`, `sessions.json`, and a per-account saved-trips file `trips/{accountId}.json` under `.local/wayra-data`, plus a seeded default development account `dev@wayra.com`) + PBKDF2 password hashing + JWT Bearer auth and refresh-token rotation so accounts and trips persist across restarts out of the box in Rider, ready to swap in Supabase Auth + PostgreSQL repositories without changing `Wayra.Domain` or `Wayra.Mobile`.
5. **Use OLED Dark + Cool Light showcase themes.** Built directly on `Avalonia.Themes.Fluent` (`12.2.1`) with `ThemeDictionaries` for Dark (default: OLED `#090A0D`, Elevated `#14161B`, Electric Lime `#B4F14E`, Coral-Rose `#FB5678`, Teal `#2DD4BF`, Blue `#3B82F6`, Amber `#FBBF24`) and Light (Cool Ice-White `#F3F5FA`, Surface `#FFFFFF`, Royal Blue `#2563EB`, Emerald `#10B981`), optimized for touch targets (`MinHeight >= 44`) and AOT-safe compiled bindings.
6. **Use MVVM with CommunityToolkit.Mvvm.** Views contain layout (`x:DataType` compiled bindings + explicit `DataTemplates` in `App.axaml`), ViewModels contain presentation state and commands, and injected services perform API and session operations.

## 3. High-level structure

```text
Wayra.Mobile (Avalonia, Android/iOS + Preview host)
        | HTTP/HTTPS + Bearer JWT
        v
Wayra.API (ASP.NET Core, /api/v1/screens/*, /auth/*, /trips/*)
        | Repository interfaces (IUserRepository, IRefreshSessionRepository, ITripRepository)
        v
FileWayraStore (.local/wayra-data JSON)  --->  Supabase Auth + PostgreSQL RLS (Next Phase)

Wayra.Domain is referenced by Mobile and API and depends on neither.
```

Repository layout:

```text
Wayra/
├── Wayra.sln                    # Domain, API, Mobile, Preview, and Tests (builds in Rider without mobile workloads)
├── Wayra.Mobile.Devices.sln     # Domain, Mobile, iOS, and Android device heads
├── Directory.Build.props
├── .run/                        # Shared JetBrains Rider run configurations
├── src/
│   ├── Wayra.Domain/
│   ├── Wayra.API/
│   ├── Wayra.Mobile/
│   ├── Wayra.Mobile.Preview/
│   ├── Wayra.Mobile.iOS/
│   └── Wayra.Mobile.Android/
├── tests/
│   ├── Wayra.Domain.Tests/
│   ├── Wayra.API.Tests/
│   └── Wayra.Mobile.Tests/
├── supabase/migrations/
└── docs/
```

## 4. Project responsibilities

### Wayra.Domain

- Framework-independent `Trip` and `TripEvent` models, `WayraValidation` rules, and request/response/screen DTO contracts (`AuthContracts`, `ScreenContracts`, `TripMutationContracts`).
- Zero references to Avalonia, ASP.NET Core, Supabase SDKs, database clients, or device APIs.

### Wayra.API

- Versioned `/api/v1/` endpoints for authentication, screen BFF payloads, trip/event mutations, and server-proxied place search / map previews (`/api/v1/maps/*`).
- Validates Bearer JWTs and derives `userId` strictly from verified claims (`sub` / `NameIdentifier`). Never accepts an owner ID from client payloads.
- Enforces validation, rate limiting on login, ownership checks (`404` on missing/non-owned trips to prevent ID probing), and out-of-range event protection (`409 events_out_of_range`) on trip date edits.
- Never logs passwords, access tokens, or refresh tokens. Uses configured `Jwt:SigningKey` (local gitignored development key under `Storage:DataDirectory` in `Development` when unset so restarts preserve sessions; required in `Production`).
- Keeps `Maps:GoogleApiKey` strictly server-side (`Wayra.API`) with `System.Net.Http.HttpClient` logging set to `Warning` so API keys and query strings are never logged or exposed to mobile clients. When `Maps:GoogleApiKey` is configured, `HybridMapService` uses Google Places API (New) and Maps Static API; when unset or unavailable, it automatically falls back to OpenStreetMap (Photon + Nominatim + cached OSM tiles).

### Wayra.Mobile

- Avalonia AXAML views, Shadcn-inspired Light/Dark theme resources, ViewModels, and navigation state (`MainViewModel` -> `LoginViewModel` / `AppShellViewModel`).
- Typed `WayraApiClient` and `AuthService` behind `ISessionStore` (with `InMemorySessionStore` / `LocalProtectedSessionStore` placeholders ready for Android Keystore and iOS Keychain implementations).
- Clears all user-specific in-memory state and pops nested screens when signing out or when a session expires.
- Never automatically replays ambiguous failed writes (`POST`/`PUT`/`DELETE`); refreshes on idempotent reads only.

## 5. Authentication and data flow

1. `LoginViewModel` signs in or registers via `/api/v1/auth/login` or `/api/v1/auth/register`.
2. `AuthService` stores the `AuthSessionResponse` (access JWT, opaque refresh token, expiry, user profile) in `ISessionStore`.
3. `WayraApiClient` attaches `Authorization: Bearer <accessToken>` to protected requests.
4. For idempotent `GET` screen requests, if the access token is near expiry or returns `401`, `AuthService` attempts a single refresh via `/api/v1/auth/refresh` (rotating the refresh token). If refresh fails with `401`/revoked session, `AuthService` signs out locally and raises `SessionChanged` so the UI returns to `LoginView`.
5. For writes (`POST`/`PUT`/`DELETE`), `AuthService` refreshes an already-expired token *before* sending, and never automatically replays a write after a timeout or ambiguous network failure.

## 6. Mobile UI and navigation

- Touch-first consumer mobile layouts (`MinHeight >= 44` buttons/inputs), Lucide vector stroke icons (`WayraIcons.axaml`), safe-area-friendly padding, scrollable forms, and Light/Dark `ThemeVariant` switching.
- `AppShellViewModel` provides a minimalist top header bar (avatar/settings or back button, centered title, notifications), a floating capsule dock with a center quick-add `+` button (`Trips`, `Schedule`, `+`, `Budget`), auxiliary pages (`Notifications`, `Settings`), a push stack (`AddTripViewModel`, `TripWorkspaceViewModel`, `EventDetailViewModel`, `EventEditorViewModel`), a bottom-sheet modal layer (`CalendarSheetViewModel`) for preset/custom range and bounded single-date calendar selection, and a centered dialog modal layer (`TimePickerModalViewModel`) for 12-hour `AM`/`PM` time selection.
- `EventEditorViewModel` uses touch-friendly Start/End pickers that open the `Set time` modal (`Hour : Minute AM/PM` with directly typable hour/minute fields and `Cancel`/`Save`), an `Activity` / `Meal` category toggle, optional currency cost input, and a search-as-you-type Location field backed by `GET /api/v1/maps/autocomplete` (biased to the trip's `Destination`) that pins coordinates and optional Google `PlaceId` while continuing to allow custom free-text locations.
- `BudgetOverviewViewModel` renders a trip budget breakdown using a multi-segment `<Arc>` donut chart where the 360° ring represents the trip's total budget filled by category expenses (`Activities`, `Meals`, `Travel`, and `Lodging`), allows editing the trip budget inline via `PUT /api/v1/trips/{tripId}/budget`, and lists all four categories sorted from highest to lowest spend with matching color-coded vector icons.
- `TripWorkspaceViewModel` preserves the two-tab layout (`Itinerary` and `Details`), displays one selected trip day at a time via an editable `<1>` day stepper with left/right chevron arrows (greying out unavailable boundary arrows), formats the day header as `Day #, DayOfWeek` with the calendar date subheading underneath, and surfaces any out-of-range events for resolution. Tapping an event opens `EventDetailViewModel` with full event details, a live map preview container when a location is present (rendering a Google Static Map PNG when `Maps:GoogleApiKey` is configured or a Web Mercator-centered `3x3` OpenStreetMap tile grid via `/api/v1/maps/tiles/{z}/{x}/{y}`, with auto-geocoding for free-text locations), tap-to-open Google Maps Universal Link launch (`https://www.google.com/maps/search/?api=1&...` via `IMapLauncher` / `TopLevel.Launcher.LaunchUriAsync`, supported by Android `<queries>` HTTPS intent visibility in `AndroidManifest.xml` and iOS universal link handling), and `Edit`/`Delete` actions.

## 7. Data model and current behavior

- Trips require a user-defined `Name` (`1..100` chars) and `Destination` (`1..100` chars). Trip dates are calendar `DateOnly` values; `Nights = EndDate.DayNumber - StartDate.DayNumber` (DST-safe). Trips carry a non-negative `decimal Budget` (`0..1,000,000,000`, up to 2 decimal places) settable on creation, in trip details, or on the `Budget` tab.
- Itinerary event times are local `EventDate` (`DateOnly`) + `StartMinute` (`0..1439`) + `EndMinute` (`1..1440`, `EndMinute > StartMinute`), plus `ExpenseCategory` (`Activity` or `Meal` on itinerary events; `Travel` and `Lodging` reserved on the budget breakdown for upcoming milestones), non-negative `decimal Cost`, and optional map metadata (`LocationLatitude`, `LocationLongitude`, and `LocationPlaceId`).
- Shrinking trip dates while events exist outside the new range returns `409 events_out_of_range` instead of silently deleting events.

## 8. Verification and acceptance

- Run `dotnet restore`, `dotnet build`, and `dotnet test` on `Wayra.sln` covering Domain, API integration, and Mobile ViewModel/Auth tests.
- Install `.NET` `ios` and `android` workloads (`dotnet workload install ios android`) before building `Wayra.Mobile.Devices.sln` and verifying on iOS Simulator / Android Emulator.
- Record any skipped platform checks explicitly.
