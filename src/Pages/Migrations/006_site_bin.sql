-- the bin of the sites (DeleteSite): a site with deleted_at is off the net and found by nothing; after 30 days it is deleted for good.
-- A name is taken only by a site that is not in the bin.
alter table sites add column deleted_at timestamptz;
create index sites_bin_idx on sites (deleted_at) where deleted_at is not null;
drop index sites_name_idx;
create unique index sites_name_idx on sites (name) where deleted_at is null;
