# Wayra trip workspace (legacy implementation reference)

Development migration 20261129141813 adds owner-only trip updates and trip_events. Existing trips remain private. Events are stored as local calendar dates and minutes since midnight, not UTC instants. Overnight events must currently be split; time zones and all-day events are future work. Trip date edits check existing events in the UI; if a concurrent update leaves events outside the range, the itinerary exposes them for correction rather than deleting them. This is not a database-enforced cross-table date invariant.

The upload control is intentionally disabled and labeled coming soon. No upload, file retention, external AI calls or AI extraction are implemented. Next phase: select a screenshot/image or PDF, obtain consent, send to a server-side multimodal service, review validated candidate events and save only approved events. Never expose AI keys in Flutter.

Acceptance (not yet run):
- flutter pub get, flutter analyze, flutter test
- On iOS and Android, create a trip and verify it opens; return and reopen via a single tap; edit destination, dates, notes and reload.
- Confirm same-day trips, DST dates, long trips, scrolling, page navigation, narrow screens, and event overlap display.
- Double-tap a time cell, verify date/time prefill; add, edit, delete, refresh, restart and verify persistence.
- Test date shrink with existing events; verify none silently disappear.
- Verify failed requests do not report success; test expired sessions and return to login from event editor.
- Two disposable accounts: verify no cross-account select/insert/update/delete on events or trips; verify immutable IDs/ownership and cascading event deletion.
- The previous hosted acceptance script expects UPDATE denial; revise its expectations before running it against this migration.
- Confirm API schema exposure and device builds before merging. No Flutter SDK in the editing environment.
