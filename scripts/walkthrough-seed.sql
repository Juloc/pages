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
