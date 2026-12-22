-- the bin of the sites (DeleteSite): a site with archived_at is off the net and found by nothing; after 30 days it is deleted for good.
-- A name is taken only by a site that is not in the bin.
alter table sites add column archived_at timestamptz;
create index sites_bin_idx on sites (archived_at) where archived_at is not null;
drop index sites_name_idx;
create unique index sites_name_idx on sites (name) where archived_at is null;
