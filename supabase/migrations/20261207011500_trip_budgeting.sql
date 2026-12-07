alter table api.trips
  add column budget numeric(12, 2) not null default 0
  check (budget >= 0 and budget <= 1000000000);

grant insert (budget) on table api.trips to authenticated;
grant update (budget) on table api.trips to authenticated;

alter table api.trip_events
  add column category text not null default 'Activity'
  check (category in ('Activity', 'Meal', 'Travel', 'Lodging')),
  add column cost numeric(12, 2) not null default 0
  check (cost >= 0 and cost <= 1000000000);

grant insert (category, cost) on api.trip_events to authenticated;
grant update (category, cost) on api.trip_events to authenticated;
