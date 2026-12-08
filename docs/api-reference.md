# Wayra API & Storage Reference

This document details every HTTP endpoint exposed by `Wayra.API`, its request/response payloads, validation rules, error codes, and the persistence layer behind the repositories.

---

## 1. Conventions & Common Headers

- **Base URL (local default)**: `http://localhost:5180`
- **API Prefix**: `/api/v1`
- **Serialization**: JSON (`camelCase` via ASP.NET Core / `JsonSerializerDefaults.Web`), `DateOnly` formatted as `YYYY-MM-DD`, enums serialized as strings (`"Activity"`, `"Meal"`, `"Travel"`, `"Lodging"`).
- **Authentication**: Protected endpoints require `Authorization: Bearer <accessToken>`.
- **Security Headers** (applied to all responses):
  - `X-Content-Type-Options: nosniff`
  - `X-Frame-Options: DENY`
  - `Referrer-Policy: no-referrer`
  - `Cache-Control: no-store`
- **OpenAPI**: Mapped automatically in `Development` via `app.MapOpenApi()` (`/openapi/v1.json`).
- **Standard Error Shape** (`ApiErrorResponse`):
  ```json
  {
    "code": "error_code",
    "message": "Human-readable message suitable for display."
  }
  ```

---

## 2. Health Endpoint

### `GET /api/v1/health`
Unauthenticated liveness check.

- **Response `200 OK`**:
  ```json
  { "ok": true, "service": "Wayra.API" }
  ```

---

## 3. Authentication Endpoints (`/api/v1/auth`)

### `POST /api/v1/auth/register`
Creates a new user account and immediately issues a session.

- **Auth**: None
- **Request (`RegisterRequest`)**:
  ```json
  { "email": "traveler@example.com", "password": "Password123" }
  ```
- **Validation**:
  - Email trimmed + lowercased, `1..254` chars, must match email regex.
  - Password `8..128` chars.
- **Responses**:
  - `201 Created` (`Location: /api/v1/users/{id}`) — `AuthSessionResponse`
  - `400 Bad Request` — `invalid_email` or `invalid_password`
  - `409 Conflict` — `account_exists`

### `POST /api/v1/auth/login`
Authenticates an existing account. Rate-limited to **5 attempts per minute per IP + normalized email**.

- **Auth**: None
- **Request (`LoginRequest`)**:
  ```json
  { "email": "dev@wayra.com", "password": "12345678" }
  ```
- **Responses**:
  - `200 OK` — `AuthSessionResponse`
  - `401 Unauthorized` — `invalid_credentials`
  - `429 Too Many Requests` — rate limit exceeded

### `POST /api/v1/auth/refresh`
Consumes a single-use refresh token and issues a rotated `AuthSessionResponse`.

- **Auth**: None (presents refresh token in body)
- **Request (`RefreshRequest`)**:
  ```json
  { "refreshToken": "<opaque-token>" }
  ```
- **Responses**:
  - `200 OK` — rotated `AuthSessionResponse`
  - `401 Unauthorized` — `session_expired` (missing, already consumed, revoked, or expired)

### `POST /api/v1/auth/logout`
Revokes all active refresh sessions for the authenticated user.

- **Auth**: Bearer JWT required
- **Responses**:
  - `200 OK` — `{ "ok": true }`
  - `401 Unauthorized`

### `AuthSessionResponse` Schema
```json
{
  "accessToken": "<jwt>",
  "refreshToken": "<opaque-base64url-token>",
  "expiresAtUtc": "2026-12-07T16:45:00Z",
  "user": {
    "id": "00000000-0000-0000-0000-000000000000",
    "email": "dev@wayra.com"
  }
}
```

---

## 4. Screen BFF Endpoints (`/api/v1/screens`)

All endpoints in this group require a valid Bearer JWT.

### `GET /api/v1/screens/shell`
Returns global shell metadata: user profile, total trip count, next upcoming trip (first trip with `EndDate >= today`, falling back to first trip), and contextual notifications.

- **Response `200 OK` (`AppShellScreenDto`)**:
  ```json
  {
    "user": { "id": "...", "email": "dev@wayra.com" },
    "tripCount": 2,
    "nextTrip": { /* TripCardDto or null */ },
    "notifications": [
      { "id": "upcoming-trip", "title": "Upcoming: ...", "body": "...", "badge": "Planning" },
      { "id": "wayra-workspace", "title": "Itinerary workspace ready", "body": "...", "badge": "Tip" }
    ]
  }
  ```

### `GET /api/v1/screens/trips`
Returns the user's trips ordered by `StartDate` ascending (then `Id`), with computed `statusBadge` (`Planning`, `Active`, or `Completed`), `nights`, `eventCount`, truncated `notesPreview` (max 80 chars), `budget`, and `totalSpent`.

- **Response `200 OK` (`TripsScreenDto`)**:
  ```json
  {
    "greeting": "2 trips on your horizon",
    "trips": [
      {
        "id": "...",
        "name": "Autumn in Kyoto",
        "destination": "Kyoto, Japan",
        "startDate": "2026-10-10",
        "endDate": "2026-10-15",
        "nights": 5,
        "eventCount": 4,
        "notesPreview": "Book JR Pass early...",
        "statusBadge": "Planning",
        "budget": 2500.00,
        "totalSpent": 320.50
      }
    ]
  }
  ```

### `GET /api/v1/screens/trips/{tripId}/workspace`
Returns full details and sorted events (`EventDate`, `StartMinute`, `Id`) for an owned trip, plus any `outOfRangeEvents` falling outside `[StartDate, EndDate]`.

- **Responses**:
  - `200 OK` — `TripWorkspaceScreenDto` (`trip`, `events`, `outOfRangeEvents`)
  - `404 Not Found` — `trip_not_found` (also returned if trip belongs to another user)

### `GET /api/v1/screens/itinerary`
Returns the featured trip (next trip with `EndDate >= today`, or first trip) and its sorted events.

- **Response `200 OK` (`ItineraryOverviewScreenDto`)**: `{ "featuredTrip": { /* TripDetailDto or null */ }, "events": [ /* TripEventDto[] */ ] }`

### `GET /api/v1/screens/budget`
Returns budget summaries for all owned trips. Each trip's `categories` array contains all four categories (`Activity`, `Meal`, `Travel`, `Lodging`) ordered by `totalCost` descending, then enum order.

- **Response `200 OK` (`BudgetOverviewScreenDto`)**:
  ```json
  {
    "plannedTripCount": 1,
    "defaultTripId": "...",
    "trips": [
      {
        "tripId": "...",
        "name": "Autumn in Kyoto",
        "destination": "Kyoto, Japan",
        "startDate": "2026-10-10",
        "endDate": "2026-10-15",
        "nights": 5,
        "budget": 2500.00,
        "totalSpent": 180.00,
        "categories": [
          { "category": "Activity", "totalCost": 120.00, "itemCount": 2 },
          { "category": "Meal", "totalCost": 60.00, "itemCount": 1 },
          { "category": "Travel", "totalCost": 0.00, "itemCount": 0 },
          { "category": "Lodging", "totalCost": 0.00, "itemCount": 0 }
        ]
      }
    ]
  }
  ```

---

## 5. Trip & Event Mutation Endpoints (`/api/v1/trips`)

All endpoints require a valid Bearer JWT and enforce ownership against the caller's verified `userId`.

| Method & Path | Request DTO | Success Response | Error Responses |
| --- | --- | --- | --- |
| `POST /api/v1/trips` | `CreateTripRequest` | `201 Created` (`TripDetailDto`) | `400` validation error |
| `PUT /api/v1/trips/{tripId}` | `UpdateTripRequest` | `200 OK` (`TripDetailDto`) | `400` validation, `404 trip_not_found`, `409 events_out_of_range` |
| `PUT /api/v1/trips/{tripId}/budget` | `UpdateTripBudgetRequest` | `200 OK` (`TripDetailDto`) | `400` validation, `404 trip_not_found` |
| `DELETE /api/v1/trips/{tripId}` | — | `200 OK` (`{ "ok": true }`) | `404 trip_not_found` (cascades to events) |
| `POST /api/v1/trips/{tripId}/events` | `UpsertTripEventRequest` | `201 Created` (`TripEventDto`) | `400` validation, `404 trip_not_found` |
| `PUT /api/v1/trips/{tripId}/events/{eventId}` | `UpsertTripEventRequest` | `200 OK` (`TripEventDto`) | `400` validation, `404 trip_not_found` / `event_not_found` |
| `DELETE /api/v1/trips/{tripId}/events/{eventId}` | — | `200 OK` (`{ "ok": true }`) | `404 trip_not_found` / `event_not_found` |

### Validation Error Codes (`WayraValidation`)

| Error Code | Condition |
| --- | --- |
| `invalid_email` | Empty, > 254 chars, or invalid email format |
| `invalid_password` | Length outside `8..128` characters |
| `invalid_name` | Trimmed trip name empty or > 100 chars |
| `invalid_destination` | Trimmed destination empty or > 100 chars |
| `invalid_dates` | `EndDate < StartDate` |
| `notes_too_long` | Trimmed notes > 1000 chars |
| `invalid_amount` | Unparseable money input string |
| `negative_amount` | Money amount < 0 |
| `amount_too_large` | Money amount > 1,000,000,000 |
| `too_many_decimals` | Money amount has > 2 decimal places |
| `invalid_title` | Trimmed event title empty or > 100 chars |
| `event_outside_trip_dates` | `EventDate < trip.StartDate` or `EventDate > trip.EndDate` |
| `invalid_time_range` | `StartMinute` not in `0..1439`, `EndMinute` not in `1..1440`, or `EndMinute <= StartMinute` |
| `location_too_long` | Trimmed location > 200 chars |
| `invalid_event_category` | Event category is not `Activity` or `Meal` |

---

## 6. Persistence Layer

### Repository Interfaces (`src/Wayra.API/Repositories/`)

- **`IUserRepository`**: `FindByEmailAsync`, `FindByIdAsync`, `CreateAsync`.
- **`IRefreshSessionRepository`**: `SaveAsync`, `ConsumeAsync`, `RevokeForUserAsync`.
- **`ITripRepository`**: Trip CRUD (`ListByOwnerAsync`, `GetOwnedAsync`, `CreateAsync`, `UpdateOwnedAsync`, `DeleteOwnedAsync`) and event CRUD/aggregations (`ListEventsAsync`, `ListEventsByTripIdsAsync`, `CountEventsByTripIdsAsync`, `GetEventAsync`, `CreateEventAsync`, `UpdateEventAsync`, `DeleteEventAsync`).

### Active Store: `FileWayraStore`

Registered as the default singleton in `Program.cs`. Thread-safe via `SemaphoreSlim(1, 1)` and persists all mutations immediately using **atomic temp-file + `File.Move(..., overwrite: true)`** writes so partial writes never corrupt JSON files.

On-disk layout under `Storage:DataDirectory` (default `src/Wayra.API/.local/wayra-data`):

```text
.local/wayra-data/
├── accounts.json              # All accounts (id, email, PBKDF2 passwordHash, tripsFile, createdAtUtc)
├── sessions.json              # Active unexpired refresh sessions (SHA-256 tokenHash, userId, expiresAtUtc)
├── dev-jwt.key                # Development-only 32-byte Base64 HMAC key (created if Jwt:SigningKey is unset)
└── trips/
    └── {accountId}.json       # Per-account file containing all owned trips and nested itinerary events
```

- When `Storage:SeedDefaultAccount` is `true` (default), startup ensures `dev@wayra.com` (password `12345678`) exists in `accounts.json` with its own `trips/{id}.json`. Passwords are never stored in plaintext.

### Alternative Store: `InMemoryWayraStore`

A lock-protected in-memory implementation of the same three interfaces, retained for lightweight scenarios and testing.

### Future Store: Supabase PostgreSQL (`supabase/migrations/`)

Four SQL migrations define the target relational schema in the dedicated `api` schema (with `public` revoked and RLS enabled):

1. `20261129033911_create_api_trips.sql` — Creates `api.trips` with `owner_id` defaulting to `auth.uid()`, length/date check constraints, index `(owner_id, start_date)`, and owner-only `SELECT`/`INSERT`/`DELETE` RLS policies and column-level grants.
2. `20261129141813_trip_workspace.sql` — Adds `UPDATE` grant/policy on `api.trips` and creates `api.trip_events` with foreign key `on delete cascade`, time/length check constraints, index `(trip_id, event_date, start_minute)`, and RLS policies verifying trip ownership and `event_date between t.start_date and t.end_date`.
3. `20261207011500_trip_budgeting.sql` — Adds `budget numeric(12,2)` to `api.trips` and `category` (`Activity`/`Meal`/`Travel`/`Lodging`) + `cost numeric(12,2)` to `api.trip_events`, with column-level `INSERT`/`UPDATE` grants.
4. `20261207015000_trip_name.sql` — Adds required `name text` (`1..100` trimmed chars) to `api.trips` with column-level `INSERT`/`UPDATE` grants.
