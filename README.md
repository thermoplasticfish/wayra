# Wayra

Wayra is a modern all-in-one mobile travel-planning app built with **C# / .NET 11**, **Avalonia UI 12**, and **ASP.NET Core**.

## Architecture

Wayra uses a clean three-layer core with screen-focused API contracts (BFF):

- **`src/Wayra.Domain`**: Framework-independent models (`Trip`, `TripEvent`), validation rules (`WayraValidation`), and screen/API DTO contracts.
- **`src/Wayra.API`**: Versioned ASP.NET Core HTTP API (`/api/v1/auth/*`, `/api/v1/screens/*`, `/api/v1/trips/*`) with JWT Bearer authentication, refresh token rotation, and repository interfaces (`InMemoryWayraStore` initially, ready for Supabase PostgreSQL + Auth).
- **`src/Wayra.Mobile`**: Platform-neutral Avalonia 12 UI library with MVVM ViewModels (`CommunityToolkit.Mvvm`), typed HTTP API client, and a Shadcn-inspired Light/Dark theme (`Off-White`, `Sand`, `Forest Green`, `Standout Orange`).
- **`src/Wayra.Mobile.Preview`**: Phone-proportioned (`390x844`) runner for fast local development and UI testing in JetBrains Rider.
- **`src/Wayra.Mobile.iOS`** & **`src/Wayra.Mobile.Android`**: Mobile host heads (`net11.0-ios`, `net11.0-android`) grouped in `Wayra.Mobile.Devices.sln`.
- **`tests/`**: Unit and integration tests for `Wayra.Domain`, `Wayra.API`, and `Wayra.Mobile`.
- **`Old Code/`**: Legacy Flutter/Dart reference implementation preserved during migration.

## Getting Started in JetBrains Rider

1. Open `Wayra.sln` in JetBrains Rider.
2. Select the **`Wayra Full Stack`** compound run configuration (included in `.run/`) and press **Run**.
   - This starts `Wayra.API` on `http://localhost:5180` and launches `Wayra.Mobile.Preview` (`390x844`).
3. Create an account directly from the login screen to start adding trips and scheduling itinerary events.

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

- [Wayra Mobile Architecture & Design](docs/wayra-mobile-design.md)
- [Trip Workspace Behavior Reference](docs/trip-workspace.md)
- [Supabase Migration Notes](docs/supabase-migration.md)
- [Repository Rules](AGENTS.md)
