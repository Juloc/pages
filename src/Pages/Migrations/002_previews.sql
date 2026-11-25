-- The preview of a draft (milestone 2c): a link token is used once and turns into a short session token; both live ten minutes.
-- Only the hash of a token is kept, so a copy of the database shows no working link.
create table previews (
  token_hash bytea primary key,
  site_id    uuid not null references sites (id) on delete cascade,
  kind       text not null check (kind in ('link', 'session')),
  expires_at timestamptz not null
);
create index previews_expires_idx on previews (expires_at);
