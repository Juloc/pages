-- Who made a state: a person on a page, a script with an access token, or an AI through the hub. Null for the states that are nobody's change
-- ('initial', 'outside') and for states made before this column; the list of the sites then says only the time.
alter table site_versions add column actor text check (actor in ('page', 'script', 'ai'));
