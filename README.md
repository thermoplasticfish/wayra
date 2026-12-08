# Wayra

Wayra is a modern all-in-one mobile travel-planning app built with **C# / .NET 11**, **Avalonia UI 12**, and **ASP.NET Core**.

## Architecture

Wayra uses a clean three-layer core with screen-focused API contracts (BFF):

- **`src/Wayra.Domain`**: Framework-independent models (`Trip`, `TripEvent`), validation rules (`WayraValidation`), and screen/API DTO contracts.
- **`src/Wayra.API`**: Versioned ASP.NET Core HTTP API (`/api/v1/auth/*`, `/api/v1/screens/*`, `/api/v1/trips/*`) with JWT Bearer authentication, refresh token rotation, and repository interfaces (`FileWayraStore` saving accounts and per-account trip JSON files under `.local/wayra-data` with a default `dev@wayra.com` development account, ready for Supabase PostgreSQL + Auth).
- **`src/Wayra.Mobile`**: Platform-neutral Avalonia 12 UI library with MVVM ViewModels (`CommunityToolkit.Mvvm`), typed HTTP API client, and a Shadcn-inspired Light/Dark theme (`Off-White`, `Sand`, `Forest Green`, `Standout Orange`).
- **`src/Wayra.Mobile.Preview`**: Phone-proportioned (`390x844`) runner for fast local development and UI testing in JetBrains Rider.
- **`src/Wayra.Mobile.iOS`** & **`src/Wayra.Mobile.Android`**: Mobile host heads (`net11.0-ios`, `net11.0-android`) grouped in `Wayra.Mobile.Devices.sln`.
- **`tests/`**: Unit and integration tests for `Wayra.Domain`, `Wayra.API`, and `Wayra.Mobile`.

## CLI Build & Tests

```sh
dotnet restore Wayra.sln
dotnet build Wayra.sln
dotnet test Wayra.sln
```

## Mobile Device Targets (iOS & Android)

The iOS and Android heads live in `Wayra.Mobile.Devices.sln` so `Wayra.sln` builds cleanly even before mobile workloads are installed. When ready to build on simulators or physical devices:

```sh
dotnet workload install ios android
dotnet restore Wayra.Mobile.Devices.sln
dotnet build src/Wayra.Mobile.iOS/Wayra.Mobile.iOS.csproj -f net11.0-ios
dotnet build src/Wayra.Mobile.Android/Wayra.Mobile.Android.csproj -f net11.0-android
```

## Documentation

Full program documentation lives in [`docs/`](docs/README.md):

- [Documentation Index](docs/README.md) — Overview, system diagram, and repository map
- [Architecture & How Everything Works](docs/architecture-and-how-it-works.md) — End-to-end architecture, startup lifecycles, auth/token rotation, domain invariants, and security model
- [API & Storage Reference](docs/api-reference.md) — Complete `/api/v1` endpoint reference, DTOs, validation error codes, `FileWayraStore`, and Supabase SQL schema
- [Mobile App Guide](docs/mobile-app-guide.md) — Avalonia 12 client architecture, navigation shell, all screens/ViewModels, modals, theming, and platform hosts
- [Development, Configuration & Testing](docs/development-and-testing.md) — Local setup, configuration keys, Rider run profiles, device builds, and automated test suites
- [Software Architecture & Technical Design](docs/wayra-mobile-design.md) — Baseline architectural decision record
