alter table api.trips
  add column name text not null default 'Untitled Trip'
  check (char_length(btrim(name)) between 1 and 100);

alter table api.trips
  alter column name drop default;

grant insert (name) on table api.trips to authenticated;
grant update (name) on table api.trips to authenticated;
