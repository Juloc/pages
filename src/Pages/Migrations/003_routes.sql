-- Milestone 3: the route at the proxy app is asked for automatically. route_want is what the owner wants (none: nothing, present: ask for it,
-- absent: it has to be removed); route_state, route_note (the reason code) and the times are what the proxy last said.
alter table sites drop constraint if exists sites_route_state_check;
alter table sites add constraint sites_route_state_check check (route_state in ('none', 'asked', 'active', 'refused', 'cert_pending', 'removing'));
alter table sites add column route_want text not null default 'none' check (route_want in ('none', 'present', 'absent'));
alter table sites add column route_since timestamptz;            -- the proxy's "since" of its last answer; null: not asked yet
alter table sites add column route_checked_at timestamptz;       -- when the proxy last confirmed the state
alter table sites add column route_cert_until timestamptz;       -- "not after" of the certificate, when there is one

-- Hosts that must be deleted at the proxy although no site holds them any more (a site was deleted or renamed). Removed when the proxy has accepted the delete.
create table route_removals (
  host        text primary key,
  since       timestamptz not null default now(),
  retry_after timestamptz                                       -- the proxy said "later" (daily limit): not before this time
);
