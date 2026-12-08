# Wayra Documentation

Welcome to the documentation for **Wayra**, a mobile travel-planning application built with **C# / .NET 11**, **Avalonia UI 12**, and **ASP.NET Core**.

## Documentation Index

| Document | Audience | What It Covers |
| --- | --- | --- |
| [Architecture & How Everything Works](architecture-and-how-it-works.md) | All engineers | End-to-end system architecture, project boundaries, startup lifecycles, authentication & token rotation, domain invariants, and security model. |
| [API & Storage Reference](api-reference.md) | Backend & client engineers | Complete `/api/v1` endpoint catalog, DTO contracts, validation & error codes, `FileWayraStore` / `InMemoryWayraStore` persistence, and PostgreSQL/Supabase schema migrations. |
| [Mobile App Guide](mobile-app-guide.md) | Mobile / UI engineers | Avalonia 12 app structure, DI & HTTP client behavior, navigation shell & modal layers, every screen and ViewModel, theming, and iOS/Android hosts. |
| [Development, Configuration & Testing](development-and-testing.md) | Contributors | Prerequisites, local full-stack setup, configuration keys, Rider run profiles, mobile device builds, and unit/integration test suites. |
| [Software Architecture & Technical Design](wayra-mobile-design.md) | Architects | Baseline architectural decision record and scope boundaries. |
| [Trip Workspace Reference](trip-workspace.md) | Product / QA | Historical behavior reference for trip workspace and itinerary editing. |
| [Supabase Migration Notes](supabase-migration.md) | DevOps / Backend | Supabase Data API configuration, RLS rollout notes, and hosted acceptance checklist. |

## High-Level System Overview

```mermaid
flowchart TB
    subgraph Heads["Client Host Heads"]
        iOS["Wayra.Mobile.iOS<br/>(net11.0-ios)"]
        Android["Wayra.Mobile.Android<br/>(net11.0-android)"]
        Preview["Wayra.Mobile.Preview<br/>(390x844 local runner)"]
    end

    Mobile["Wayra.Mobile<br/>Avalonia 12 Views, MVVM ViewModels,<br/>AuthService, WayraApiClient, ISessionStore"]
    Domain["Wayra.Domain<br/>Models, Validation, API & Screen Contracts<br/>(Zero framework dependencies)"]
    API["Wayra.API<br/>ASP.NET Core Minimal API (/api/v1/*)<br/>JWT Auth, Rate Limiter, BFF Screens, Mutations"]
    Store["Persistence Layer<br/>FileWayraStore (active) / InMemoryWayraStore<br/>Future: Supabase PostgreSQL + Auth"]

    iOS --> Mobile
    Android --> Mobile
    Preview --> Mobile
    Mobile -->|"HTTP/HTTPS + Bearer JWT"| API
    Mobile -.->|"References"| Domain
    API -.->|"References"| Domain
    API -->|"IUserRepository<br/>IRefreshSessionRepository<br/>ITripRepository"| Store
```

## Repository Map

```text
Wayra/
├── Wayra.sln                        # Core solution: Domain, API, Mobile, Preview, Tests
├── Wayra.Mobile.Devices.sln         # Device heads: Domain, Mobile, iOS, Android
├── Directory.Build.props            # Shared Nullable, ImplicitUsings, LangVersion=latest
├── .run/                            # Shared JetBrains Rider run configurations
├── src/
│   ├── Wayra.Domain/                # Models, Validation, Contracts (DTOs)
│   ├── Wayra.API/                   # ASP.NET Core Web API, Security, Repositories
│   ├── Wayra.Mobile/                # Platform-neutral Avalonia 12 UI library
│   ├── Wayra.Mobile.Preview/        # 390x844 phone-proportioned desktop preview host
│   ├── Wayra.Mobile.iOS/            # iOS host head (iOS 14+)
│   └── Wayra.Mobile.Android/        # Android host head (API 24+)
├── tests/
│   ├── Wayra.Domain.Tests/          # Domain model & validation unit tests
│   ├── Wayra.API.Tests/             # Full HTTP + persistence integration tests
│   └── Wayra.Mobile.Tests/          # Auth, API client, ViewModel, and calendar tests
├── supabase/
│   └── migrations/                  # PostgreSQL schema & RLS migrations (api.trips, api.trip_events)
└── docs/                            # Project documentation (this folder)
```
