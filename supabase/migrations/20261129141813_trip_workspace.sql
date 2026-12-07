grant update (destination, start_date, end_date, notes) on api.trips to authenticated;
create policy trips_update_own on api.trips for update to authenticated
  using ((select auth.uid()) = owner_id) with check ((select auth.uid()) = owner_id);

create table api.trip_events (
  id uuid primary key default gen_random_uuid(),
  trip_id uuid not null references api.trips(id) on delete cascade,
  event_date date not null,
  start_minute integer not null check (start_minute between 0 and 1439),
  end_minute integer not null check (end_minute between 1 and 1440 and end_minute > start_minute),
  title text not null check (char_length(btrim(title)) between 1 and 100),
  location text not null default '' check (char_length(location) <= 200),
  notes text not null default '' check (char_length(notes) <= 1000)
);
create index trip_events_trip_date_idx on api.trip_events (trip_id, event_date, start_minute);
alter table api.trip_events enable row level security;
revoke all on api.trip_events from public, anon, authenticated;
grant select, delete on api.trip_events to authenticated;
grant insert (trip_id, event_date, start_minute, end_minute, title, location, notes) on api.trip_events to authenticated;
grant update (event_date, start_minute, end_minute, title, location, notes) on api.trip_events to authenticated;
create policy events_select_own on api.trip_events for select to authenticated
  using (exists (select 1 from api.trips t where t.id = trip_id and t.owner_id = (select auth.uid())));
create policy events_insert_own on api.trip_events for insert to authenticated
  with check (exists (select 1 from api.trips t where t.id = trip_id and t.owner_id = (select auth.uid())
    and event_date between t.start_date and t.end_date));
create policy events_update_own on api.trip_events for update to authenticated
  using (exists (select 1 from api.trips t where t.id = trip_id and t.owner_id = (select auth.uid())))
  with check (exists (select 1 from api.trips t where t.id = trip_id and t.owner_id = (select auth.uid())
    and event_date between t.start_date and t.end_date));
create policy events_delete_own on api.trip_events for delete to authenticated
  using (exists (select 1 from api.trips t where t.id = trip_id and t.owner_id = (select auth.uid())));
