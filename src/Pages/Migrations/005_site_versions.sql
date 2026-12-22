-- The states ("Stände") of a site: every change of its files saves one, so an overwrite or a delete loses nothing (docs/DECISIONS.md, 2026-12-22).
-- A state is the whole list path -> content hash after one change. The contents of files that were replaced or removed are kept on disk, one copy
-- per hash (<data>/sites-versions/<xx>/<sha256>); the table holds only the lists.
create table site_versions (
  id         uuid primary key,
  site_id    uuid not null references sites (id) on delete cascade,     -- a deleted site takes its states with it
  seq        bigint generated always as identity,                       -- the order of the states of a site (newest = highest)
  created_at timestamptz not null default now(),
  user_id    uuid not null references users (id) on delete cascade,     -- the person whose change it was
  via        text not null,                                             -- 'page', 'initial', 'outside' or the name of the tool
  added      int not null,
  changed    int not null,
  removed    int not null
);
create index site_versions_site_idx on site_versions (site_id, seq desc);

create table site_version_files (
  version_id uuid not null references site_versions (id) on delete cascade,
  path       text not null,
  sha256     bytea not null,
  bytes      bigint not null,
  primary key (version_id, path)
);
create index site_version_files_sha_idx on site_version_files (sha256);
