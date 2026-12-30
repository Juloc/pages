-- A deleted person's sites go with the person (on delete cascade). What the rows alone knew (the folder, the address at the proxy, the kept contents of
-- earlier states) is noted here in the same transaction, so it is cleared only after the delete has committed (SiteStore.ClearLeftoversAsync).
create table site_leftovers (
  site_id  uuid primary key,
  name     text not null,
  routed   boolean not null,
  contents bytea[] not null
);
create function pages_note_leftovers() returns trigger language plpgsql as $$
begin
  insert into site_leftovers (site_id, name, routed, contents)
  select s.id, s.name, s.route_state <> 'none' or s.route_want <> 'none',
         array(select distinct f.sha256 from site_version_files f join site_versions v on v.id = f.version_id where v.site_id = s.id)
  from sites s where s.user_id = old.id
  on conflict (site_id) do nothing;
  return old;
end $$;
create trigger pages_note_leftovers before delete on users for each row execute function pages_note_leftovers();
