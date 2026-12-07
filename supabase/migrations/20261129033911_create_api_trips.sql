create schema api;
revoke all on schema api from public, anon, authenticated;
grant usage on schema api to authenticated;

create table api.trips (
  id uuid primary key default gen_random_uuid(),
  owner_id uuid not null default auth.uid() references auth.users(id) on delete cascade,
  destination text not null check (char_length(btrim(destination)) between 1 and 100),
  start_date date not null,
  end_date date not null check (end_date >= start_date),
  notes text not null default '' check (char_length(notes) <= 1000)
);
create index trips_owner_start_idx on api.trips (owner_id, start_date);

alter table api.trips enable row level security;
revoke all on table api.trips from public, anon, authenticated;
grant select, delete on table api.trips to authenticated;
grant insert (destination, start_date, end_date, notes) on api.trips to authenticated;

create policy trips_select_own on api.trips for select to authenticated
  using ((select auth.uid()) = owner_id);
create policy trips_insert_own on api.trips for insert to authenticated
  with check ((select auth.uid()) = owner_id);
create policy trips_delete_own on api.trips for delete to authenticated
  using ((select auth.uid()) = owner_id);
