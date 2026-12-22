-- Rows for the page budget test (PageBudgetTests): run once, before the pages are asked, with the id of the test person as $1.
-- Made-up data only (SEC-06). Every list of the app has 10 000 rows here, so a page that asks in a loop or draws everything is red.
-- The last 300 lie in the bin, so the list of deleted sites draws its cap. (One statement: a seed with a parameter takes no second one.)
with made as (
insert into sites (id, user_id, name, state, bytes, files, created_at, deleted_at)
select gen_random_uuid(), $1, 'site-' || g, case when g % 2 = 0 then 'published' else 'draft' end, 1000 + g, 3, now() - g * interval '1 minute', case when g > 10000 then now() - g * interval '1 second' end
from generate_series(1, 10300) g
returning id)
insert into site_versions (id, site_id, user_id, via, added, changed, removed, actor) select gen_random_uuid(), id, $1, 'page', 0, 1, 0, 'page' from made;
