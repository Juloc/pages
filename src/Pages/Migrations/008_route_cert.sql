-- How long a site's certificate has been pending: route_cert_since is set when the route turns into cert_pending (it counts only while route_state says so);
-- route_cert_told says that the owner has been told about this wait (once per wait, also after a restart).
alter table sites add column route_cert_since timestamptz;
alter table sites add column route_cert_told boolean not null default false;
