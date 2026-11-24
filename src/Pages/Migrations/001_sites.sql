-- A site: a name and a folder of files. The folder is <data>/sites/<id> (the id, not the name, so a rename moves nothing).
create table sites (
  id          uuid primary key,
  user_id     uuid not null references users (id) on delete cascade,   -- the owner: the only one who changes it
  name        text not null,                                             -- the label of the host name, lower case
  state       text not null default 'draft' check (state in ('draft', 'published')),
  external    boolean not null default false,                            -- "may load from other servers" (content policy)
  route_state text not null default 'none' check (route_state in ('none', 'asked', 'active', 'refused', 'cert_pending')),
  route_note  text,
  bytes       bigint not null default 0,
  files       int not null default 0,
  created_at  timestamptz not null default now(),
  updated_at  timestamptz not null default now()
);
create unique index sites_name_idx on sites (name);
create index sites_user_idx on sites (user_id, id desc);

-- The index of a site's folder, for the limits and the list. The folder holds the content, this table the facts about it.
create table site_files (
  site_id uuid not null references sites (id) on delete cascade,
  path    text not null,                 -- normalised, relative, '/' as separator
  bytes   bigint not null,
  type    text not null,                 -- content type from the fixed list
  sha256  bytea not null,
  primary key (site_id, path)
);
