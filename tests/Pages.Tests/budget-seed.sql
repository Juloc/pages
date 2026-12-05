-- Rows for the page budget test (PageBudgetTests): run once, before the pages are asked, with the id of the test person as $1.
-- Made-up data only (SEC-06). Every list of the app has 10 000 rows here, so a page that asks in a loop or draws everything is red.
insert into sites (id, user_id, name, state, bytes, files, created_at)
select gen_random_uuid(), $1, 'site-' || g, case when g % 2 = 0 then 'published' else 'draft' end, 1000 + g, 3, now() - g * interval '1 minute'
from generate_series(1, 10000) g;
