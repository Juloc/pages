-- Rows for the walkthrough (base/tools/walkthrough.sh): run once in its throwaway database, after the test account exists.
-- Made-up data only (SEC-06): example.com and invented names. Every list is walked with rows in it: a published site with an active route, a refused one, a waiting one,
-- drafts, one name that is long enough to wrap on a phone, one site near its limits (the meters), one with more files than a page of the table shows (the pager).
insert into instance_settings (key, value) values ('pages.domain', '"example.com"'), ('pages.previewHost', '"preview.example.com"')
on conflict (key) do update set value = excluded.value;

insert into sites (id, user_id, name, state, external, fallback_index, route_state, route_want, route_note, route_since, route_checked_at, route_cert_until, bytes, files, created_at, updated_at)
select s.id::uuid, u.id, s.name, s.state, s.external, s.fallback, s.route_state, s.want, s.note, now() - interval '2 days', now() - interval '5 minutes', s.cert, s.bytes, s.files, now() - s.age, now() - s.age / 2
from (values
  ('00000000-0000-7000-8000-0000000b0001', 'blog',                                'published', false, false, 'active',       'present', null::text,        now() + interval '60 days', 48213::bigint,        5,    interval '40 days'),
  ('00000000-0000-7000-8000-0000000b0002', 'shop-for-everything-and-more-today',  'published', true,  true,  'refused',      'present', 'not_in_grant',    null::timestamptz,          2048::bigint,         3,    interval '30 days'),
  ('00000000-0000-7000-8000-0000000b0003', 'recipes',                             'published', false, false, 'asked',        'present', null,              null,                       9120::bigint,         4,    interval '5 days'),
  ('00000000-0000-7000-8000-0000000b0004', 'old-draft',                           'draft',     false, false, 'none',         'none',    null,              null,                       1024::bigint,         1,    interval '90 days'),
  ('00000000-0000-7000-8000-0000000b0005', 'photo-album',                         'published', false, false, 'cert_pending', 'present', null,              null,                       198000000::bigint,    1950, interval '20 days'),
  ('00000000-0000-7000-8000-0000000b0006', 'many-files',                          'draft',     false, false, 'none',         'none',    null,              null,                       1200000::bigint,      95,   interval '3 days')
) as s(id, name, state, external, fallback, route_state, want, note, cert, bytes, files, age), (select id from users order by created_at limit 1) as u;

insert into site_files (site_id, path, bytes, type, sha256)
select '00000000-0000-7000-8000-0000000b0001'::uuid, f.path, f.bytes, f.type, decode(md5(f.path) || md5(f.path), 'hex')
from (values ('index.html', 2210, 'text/html; charset=utf-8'), ('css/site.css', 3400, 'text/css; charset=utf-8'), ('js/app.js', 8100, 'text/javascript; charset=utf-8'),
             ('img/logo.png', 30500, 'image/png'), ('about/a-rather-long-name-for-a-page-that-has-to-wrap-on-a-phone/index.html', 3, 'text/html; charset=utf-8')) as f(path, bytes, type);

insert into site_files (site_id, path, bytes, type, sha256)
select '00000000-0000-7000-8000-0000000b0006'::uuid, case when n = 1 then 'index.html' else 'img/photo-' || lpad(n::text, 3, '0') || '.jpg' end, 12000 + n,
       case when n = 1 then 'text/html; charset=utf-8' else 'image/jpeg' end, decode(md5(n::text) || md5(n::text), 'hex')
from generate_series(1, 95) n;

-- one site with its own page for unknown addresses (the tab "address" says so)
insert into site_files (site_id, path, bytes, type, sha256)
values ('00000000-0000-7000-8000-0000000b0002', '404.html', 900, 'text/html; charset=utf-8', decode(md5('404') || md5('404'), 'hex'));

-- states of blog (newest = highest seq): the first one, one change on the page, one replace by a script; the newest is what the site is now
insert into site_versions (id, site_id, created_at, user_id, via, added, changed, removed)
select v.id::uuid, '00000000-0000-7000-8000-0000000b0001'::uuid, now() - v.age, u.id, v.via, v.added, v.changed, v.removed
from (values
  ('00000000-0000-7000-8000-0000000c0001', interval '8 days', 'initial', 4, 0, 0),
  ('00000000-0000-7000-8000-0000000c0002', interval '2 hours', 'replace_site_files', 2, 2, 1),
  ('00000000-0000-7000-8000-0000000c0003', interval '4 minutes', 'page', 0, 1, 0)
) as v(id, age, via, added, changed, removed), (select id from users order by created_at limit 1) as u;

insert into site_version_files (version_id, path, sha256, bytes)
select '00000000-0000-7000-8000-0000000c0001'::uuid, f.path, decode(md5('old' || f.path) || md5('old' || f.path), 'hex'), 100
from (values ('index.html'), ('css/site.css'), ('old/news.html'), ('img/logo.png')) as f(path);
insert into site_version_files (version_id, path, sha256, bytes)
select v.id::uuid, f.path, f.sha256, f.bytes
from (values ('00000000-0000-7000-8000-0000000c0002'), ('00000000-0000-7000-8000-0000000c0003')) as v(id), site_files f
where f.site_id = '00000000-0000-7000-8000-0000000b0001';

-- the newest state of two more sites: a script and an AI (the tiles of the list say who changed last)
insert into site_versions (id, site_id, created_at, user_id, via, added, changed, removed, actor)
select v.id::uuid, v.site::uuid, now() - v.age, u.id, v.via, 0, 1, 0, v.actor
from (values
  ('00000000-0000-7000-8000-0000000c0004', '00000000-0000-7000-8000-0000000b0003', interval '3 hours', 'write_site_file', 'ai'),
  ('00000000-0000-7000-8000-0000000c0005', '00000000-0000-7000-8000-0000000b0005', interval '2 days', 'replace_site_files', 'script')
) as v(id, site, age, via, actor), (select id from users order by created_at limit 1) as u;

-- a deleted site that can still be restored (the list of sites then has its quiet link)
insert into sites (id, user_id, name, state, external, fallback_index, route_state, route_want, bytes, files, created_at, updated_at, deleted_at)
select '00000000-0000-7000-8000-0000000b0007'::uuid, u.id, 'summer-party', 'draft', false, false, 'none', 'none', 1024, 1, now() - interval '50 days', now() - interval '9 days', now() - interval '9 days'
from (select id from users order by created_at limit 1) as u;
