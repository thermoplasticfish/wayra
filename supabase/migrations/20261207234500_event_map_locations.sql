alter table api.trip_events
  add column location_latitude double precision,
  add column location_longitude double precision,
  add column location_place_id text check (location_place_id is null or char_length(location_place_id) <= 200),
  add constraint trip_events_coordinates_pair_check check (
    (location_latitude is null and location_longitude is null) or
    (location_latitude between -90 and 90 and location_longitude between -180 and 180)
  );

grant insert (location_latitude, location_longitude, location_place_id) on api.trip_events to authenticated;
grant update (location_latitude, location_longitude, location_place_id) on api.trip_events to authenticated;
