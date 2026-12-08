# Wayra Mobile App Guide (Avalonia 12)

This guide explains how the Avalonia mobile client (`src/Wayra.Mobile`) and its three platform hosts work—covering dependency injection, navigation, ViewModels, modals, styling, and platform differences.

---

## 1. Platform Heads & Application Lifetime

All UI, ViewModels, styles, and HTTP services live in the platform-neutral library **`src/Wayra.Mobile`** (`net11.0`, `Avalonia 12.2.1`, `AvaloniaUseCompiledBindingsByDefault=true`). Three thin host projects bootstrap `Wayra.Mobile.App`:

| Host Project | Target Framework | Lifetime | Purpose |
| --- | --- | --- | --- |
| `Wayra.Mobile.iOS` | `net11.0-ios` (iOS 14.0+, `com.wayra.mobile`) | `ISingleViewApplicationLifetime` via `AvaloniaAppDelegate<App>` | iOS Simulator & physical iPhone builds |
| `Wayra.Mobile.Android` | `net11.0-android` (API 24+, `com.wayra.mobile`) | `ISingleViewApplicationLifetime` via `AvaloniaMainActivity<App>` | Android Emulator & physical Android builds |
| `Wayra.Mobile.Preview` | `net11.0` | `IClassicDesktopStyleApplicationLifetime` (`390x844` window, min `340x640`) | Fast local iteration in Rider / CLI without mobile workloads |

All three hosts configure `.WithInterFont()` so typography renders consistently across platforms.

---

## 2. Service Layer & Dependency Injection

`ServiceCollectionExtensions.AddWayraMobile()` registers:

- **`WayraClientOptions`**: Reads `WAYRA_API_URL` (default `http://localhost:5180`), validates HTTP/HTTPS scheme (and optionally enforces HTTPS), and sets a 15-second HTTP timeout.
- **`ISessionStore`**:
  - Default: `LocalProtectedSessionStore` (stores `AuthSessionResponse` JSON in `{LocalApplicationData}/Wayra/session.json`, guarded by a `SemaphoreSlim`). *Production Android/iOS builds should register Android Keystore / iOS Keychain implementations.*
  - Test/ephemeral: `InMemorySessionStore`.
- **`IThemeController`**: `AvaloniaThemeController` reads and updates `Application.Current.RequestedThemeVariant` (`Light` / `Dark`).
- **`IAuthService` (`AuthService`)**: Manages `CurrentSession`, login, registration, logout, startup `RestoreAsync`, proactive token refresh (when expiring within 30s), concurrent refresh locking, and `SessionChanged` notifications.
- **`IWayraApiClient` (`WayraApiClient`)**: Strongly typed client for all `/api/v1/screens/*` and `/api/v1/trips/*` endpoints. Retries idempotent `GET` requests once after refreshing an expired token; **never** replays `POST`/`PUT`/`DELETE` mutations.
- **`MainViewModel`**: Top-level root ViewModel.

---

## 3. Navigation Architecture

Wayra uses explicit ViewModel-first navigation with compiled `DataTemplates` registered in `App.axaml` (AOT-safe, no reflection-based view locator).

```mermaid
flowchart TD
    Main["MainViewModel<br/>(Watches IAuthService.SessionChanged)"]
    Login["LoginViewModel<br/>(Sign In / Register)"]
    Shell["AppShellViewModel<br/>(Per-user instance)"]

    Main -->|"Signed out"| Login
    Main -->|"Signed in"| Shell

    subgraph Tabs["Bottom Capsule Dock Tabs"]
        T0["0: TripsViewModel"]
        T1["1: ItineraryOverviewViewModel (Schedule)"]
        T2["2: BudgetOverviewViewModel (Budget)"]
    end

    subgraph Aux["Header Auxiliary Pages"]
        Notif["NotificationsViewModel"]
        Acct["AccountViewModel (Settings)"]
    end

    subgraph Stack["Push Navigation Stack (_pushStack)"]
        AddTrip["AddTripViewModel"]
        Workspace["TripWorkspaceViewModel"]
        EvDetail["EventDetailViewModel"]
        EvEditor["EventEditorViewModel"]
    end

    subgraph Modals["Overlay Modal Layers"]
        Sheet["ActiveModalSheet<br/>(CalendarSheetViewModel)"]
        Dialog["ActiveDialogModal<br/>(TimePickerModalViewModel)"]
    end

    Shell --> Tabs
    Shell --> Aux
    Shell --> Stack
    Shell --> Modals
```

### How `AppShellViewModel` Coordinates State

- **User isolation**: `MainViewModel` tracks `_activeUserId`. Whenever the signed-in user changes or signs out, the previous `AppShellViewModel` is discarded and a fresh instance (or `LoginViewModel`) is assigned to `CurrentRootViewModel`.
- **Header & Bottom Bar**:
  - When `_pushStack` is non-empty, `CanGoBack = true`, `ShowBottomBar = false`, and `HeaderTitle` adapts to the top ViewModel (`"New trip"`, the trip's name, `"Event details"`, `"Add event"` / `"Edit event"`).
  - When an auxiliary page (`Notifications` or `Account`) is open, `CanGoBack = true` and `ShowBottomBar = false`.
  - On root tabs (`0: Trips`, `1: Schedule`, `2: Budget`), `ShowBottomBar = true` and `CanGoBack = false`.
- **Center Quick-Add (`+`) Action (`PrimaryQuickActionCommand`)**: Context-aware—if `TripWorkspaceViewModel` is at the top of `_pushStack`, it opens `EventEditorViewModel` for the selected day; otherwise it pushes `AddTripViewModel`.
- **Back Navigation Priority (`GoBackCommand`)**:
  1. Dismiss `ActiveDialogModal` (e.g. `TimePickerModalViewModel`) if open.
  2. Dismiss `ActiveModalSheet` (e.g. `CalendarSheetViewModel`) if open.
  3. Pop top ViewModel from `_pushStack` if non-empty.
  4. Exit `AuxiliaryPage` back to the active tab.

---

## 4. Screen & ViewModel Reference

### `LoginViewModel` (`LoginView.axaml`)
- Toggles between **Sign in** and **Create account** modes (`IsRegisterMode`).
- Validates credentials via `WayraValidation.ValidateCredentials` and enforces `Password == ConfirmPassword` in Register mode before sending any network request.
- Surfaces inline validation and API errors (e.g., `401 invalid_credentials`, `409 account_exists`, `429 rate_limited`).

### `TripsViewModel` (`TripsView.axaml`)
- Loads `GET /api/v1/screens/trips`.
- Displays greeting, hero totals (`N Nights`, `N Trips`), loading/error/empty states, and a list of `TripCardItemViewModel` cards cycling through four pastel accent variants (`Teal`, `Coral`, `Blue`, `Amber`) and status badges (`Planning`, `Active`, `Completed`).
- Supports inline two-step delete confirmation (`RequestDelete` -> `ConfirmDeleteAsync` / `CancelDelete`) that updates totals and refreshes shell summary on success.

### `AddTripViewModel` (`AddTripView.axaml`)
- Defaults travel dates to `Today .. Today + 3 days`.
- Tapping the date button opens `CalendarSheetViewModel` in `Range` mode.
- Parses optional budget via `WayraValidation.ParseMoneyInput` (accepting optional `$` and thousands separators) and validates via `WayraValidation.ValidateTrip`.
- On `POST /api/v1/trips` success, pops itself, immediately pushes `TripWorkspaceViewModel` for the new trip, and refreshes the trips tab and shell summary.

### `TripWorkspaceViewModel` (`TripWorkspaceView.axaml`)
- Loads `GET /api/v1/screens/trips/{tripId}/workspace` and preserves the user's selected day across reloads (`_preservedSelectedDate`).
- **Two tabs**:
  - **Itinerary tab (`0`)**:
    - Editable `<1>` day stepper (`PreviousDayCommand`, `NextDayCommand`, and directly typable `DayNumberText` clamped to `1..DayOptions.Count` on commit).
    - Day header formatted as `Day #, DayOfWeek` with `MMM d, yyyy` subheading and event count.
    - Out-of-range event banner when `OutOfRangeEvents.Count > 0`; tapping opens `EventEditorViewModel` pre-targeted to the trip's start date to resolve the first out-of-range event.
    - Chronological list of `DayEventFeedItemViewModel` cards showing AM/PM time range, duration, location, and category/cost badge (`Activity` or `Meal`).
  - **Details tab (`1`)**:
    - Edits `Name`, `Destination`, date range (via `CalendarSheetViewModel`), `Budget`, and `Notes`.
    - Pre-checks `_allEvents` to prevent shrinking dates past existing events, then calls `PUT /api/v1/trips/{tripId}`.
    - Inline delete confirmation calling `DELETE /api/v1/trips/{tripId}`.

### `EventDetailViewModel` (`EventDetailView.axaml`)
- Displays full event metadata (title, formatted date, AM/PM time range, duration, category badge, formatted USD cost, location with themed map container when present, and notes).
- `EditEventCommand` pushes `EventEditorViewModel` and updates the detail screen in place when saved.
- Two-step delete confirmation calling `DELETE /api/v1/trips/{tripId}/events/{eventId}`.

### `EventEditorViewModel` (`EventEditorView.axaml`)
- Dual-purpose **Add event** / **Edit event** form.
- Date button opens `CalendarSheetViewModel` in `SingleDate` mode bounded to `[trip.StartDate, trip.EndDate]`.
- Start and End time buttons open `TimePickerModalViewModel`:
  - Changing Start time automatically shifts End time by the previous duration (at least 30 minutes, capped at `1440`) if End would fall at or before Start.
- Category toggle (`Activity` / `Meal`) and optional currency cost input.
- Calls `POST /api/v1/trips/{tripId}/events` or `PUT /api/v1/trips/{tripId}/events/{eventId}`.

### `ItineraryOverviewViewModel` (`ItineraryOverviewView.axaml`)
- Loads `GET /api/v1/screens/itinerary` and displays the featured trip with up to 10 upcoming events, plus a button to jump directly into its `TripWorkspaceViewModel`.

### `BudgetOverviewViewModel` (`BudgetOverviewView.axaml`)
- Loads `GET /api/v1/screens/budget`, selects `_preferredTripId` (set whenever the user opens a trip workspace) or `screen.DefaultTripId`.
- **Interactive Multi-Segment Donut Chart**:
  - Uses four Avalonia `<Arc>` bindings (`Activity`, `Meal`, `Travel`, `Lodging`) starting at `-90°` (12 o'clock).
  - Full 360° capacity is `Math.Max(Budget, TotalSpent)`. Each non-zero category sweeps `(TotalCost / pieCapacity) * 360°`, with a 2° visual gap between adjacent arcs when sweep > 3.5°.
- **Inline Budget Editor**: `BeginEditBudget` -> `SaveBudgetAsync` (`PUT /api/v1/trips/{tripId}/budget`), updating the selected trip summary, remaining/over-budget indicator, and donut arcs immediately.
- **Category Breakdown**: Always lists all 4 categories sorted highest-to-lowest spend (`Travel` and `Lodging` show `"Coming soon"` when `$0.00`).

### `CalendarSheetViewModel` (`CalendarSheetView.axaml`)
- Supports `CalendarSelectionMode.Range` and `CalendarSelectionMode.SingleDate` with optional `_minDate` / `_maxDate` bounds.
- Renders a 6x7 (42-cell) Sunday-first calendar grid with dimmed adjacent-month/out-of-bounds cells, today ring, endpoint pills, and continuous range bands (`ShowFullRangeBand`, `ShowLeftHalfBand`, `ShowRightHalfBand`).
- Range mode includes quick-duration presets anchored at `StartDate` (or today): `Weekend` (2 nights), `5N` (5 nights), `1W` (7 nights), `2W` (14 nights), `SameDay` (0 nights), and `Custom`.

### `TimePickerModalViewModel` (`TimePickerModalView.axaml`)
- 12-hour `AM`/`PM` time picker with increment/decrement steppers (wrapping 1–12 and 00–59) and directly typable hour/minute fields.
- Uses `TimeFormatHelper.FromTwelveHour(..., allowEndOfDayMidnight: isEndTime)` so selecting `12:00 AM` as an end time maps to minute `1440` (end of day).

### `NotificationsViewModel` & `AccountViewModel`
- `NotificationsViewModel` renders server-supplied `NotificationItemDto` cards from `/api/v1/screens/shell`.
- `AccountViewModel` displays the signed-in email, total trip count, a Light/Dark theme switch bound to `IThemeController`, and `SignOutCommand`.

---

## 5. Styling, Theme System & Icons

- **`Styles/WayraTheme.axaml`**: Defines `ThemeDictionaries` for **Light** (default: warm off-white `#F6F4F0`, surface `#FCFBF9`, sand `#EEEAE3`, forest green `#5B8073`, terracotta orange `#C4846E`, plus pastel category colors Teal/Coral/Blue/Amber) and **Dark** (muted slate `#1B1E22`, surface `#23272C`, soft sage `#9AC2B3`, soft coral `#DFA592`).
- **`Styles/WayraIcons.axaml`**: Vector stroke path geometries (Lucide-style icons) used across navigation, cards, and budget categories.
- **`Styles/WayraControls.axaml`**: Touch-first button, input, pill, and card styles (`MinHeight >= 44` for mobile accessibility) built on `Avalonia.Themes.Fluent`.
