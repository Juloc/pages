/* Pages: small static sites, each a name and a folder of files. Texts through t() (I18N-01), the frame from shell(), pages from router(),
 * data through api(), forms with field(), dialogs from the kit. */
import { addMessages, t, fmtDate, hasKey } from '/base/i18n.js';
import { h, icon, api, shell, router, openDialog, openMenu, confirmDialog, toast, field, switchField, formValues, showErrors, clearErrors, emptyState, badge, notice, passwordField, submit, errorText, ApiError } from '/base/base.js';
import { start } from '/base/auth.js';
import { appearanceCard, securityCard, devicesCard, historyCard, installationCard, aboutCard } from '/base/account.js';
import { peopleCard } from '/base/people.js';
import { hubCard } from '/base/hub.js';
import de from '/i18n/de.js';
import en from '/i18n/en.js';

addMessages('de', de);
addMessages('en', en);
if ('serviceWorker' in navigator) navigator.serviceWorker.register('/sw.js').catch(() => { /* the app works without it */ });

start({ icon: 'globe', onSignedIn: run });

const MB = 1024 * 1024;
const LIMITS = { files: 2000, site: 200 * MB, file: 50 * MB };   // the same numbers as SiteLimits on the server, shown to the person

/* The states of a route at the proxy (chip colour) and the reasons it can give; every text is a key `sites.route.<state>`, `sites.route.line.<state>`,
 * `sites.route.reason.<code>` in de.js and en.js (a test reads both lists). Older names for "this name is not free" are the same text. */
const ROUTE_CHIP = { none: 'neutral', asked: 'accent', cert_pending: 'accent', active: 'ok', refused: 'danger', removing: 'neutral' };
const REASON_ALIAS = { host_taken: 'name_unavailable', name_taken: 'name_unavailable', name_reserved: 'name_unavailable' };
const reasonText = (code) => { const k = 'sites.route.reason.' + (REASON_ALIAS[code] || code); return hasKey(k) ? t(k) : t('sites.route.reason.unknown'); };
/** A taken-back site whose route is still being removed shows "being removed", whatever the last answer was. */
const shownState = (route, published) => (!published && route.want === 'absent' && route.state !== 'none' ? 'removing' : (route.state in ROUTE_CHIP ? route.state : 'none'));
const routePending = (route) => ['asked', 'cert_pending', 'removing'].includes(route.state) || route.want === 'absent';

function fmtBytes(n) {
  if (n < 1024) return n + ' B';
  if (n < MB) return (n / 1024).toFixed(n < 10240 ? 1 : 0) + ' KB';
  return (n / MB).toFixed(n < 10 * MB ? 1 : 0) + ' MB';
}

/** A file to the server as it is (the body is the file); api() only speaks JSON. */
async function putFile(siteId, path, body) {
  const url = `/api/sites/${siteId}/files/${path.split('/').map(encodeURIComponent).join('/')}`;
  let res;
  try { res = await fetch(url, { method: 'PUT', headers: { 'X-Base': '1' }, credentials: 'same-origin', body }); }
  catch { throw new ApiError(0, { error: 'network', message: 'The server cannot be reached.' }); }
  if (res.ok) return res.json();
  let data = null;
  try { data = await res.json(); } catch { /* no JSON */ }
  throw new ApiError(res.status, data || { error: res.status === 413 ? 'too_large' : 'failed' });
}

function run(me) {
  const frame = shell({
    app: { name: me.app.name, icon: 'globe' },
    nav: [
      { label: t('nav.sites'), icon: 'globe', href: '#/' },
      { label: t('shell.settings'), icon: 'sliders', href: '#/settings', foot: true },
    ],
    person: { name: me.user },
    menu: [{ label: t('shell.settings'), icon: 'sliders', href: '#/settings' }],
    // somebody who came through the central sign-in is sent on to its sign-out, which ends its own session and tells the other apps
    onSignOut: async () => { const r = await api('POST', '/api/auth/logout'); if (r && r.hubLogoutUrl) location.assign(r.hubLogoutUrl); else location.reload(); },
  });
  document.body.append(frame.el);
  const failed = (e) => toast(errorText(e), { kind: 'danger' });
  const pages = router({ '/': listPage, '/sites/:id': sitePage, '/settings': () => settingsPage(me) }, frame);

  /* ---------- the sites ---------- */
  async function listPage() {
    const sites = await api('GET', '/api/sites');
    const newSite = () => nameDialog({ title: t('sites.new'), label: t('sites.add'), value: '', run: (name) => api('POST', '/api/sites', { name }).then((s) => { toast(t('sites.added'), { kind: 'ok' }); pages.go('/sites/' + s.id); }) });
    const rows = sites.map((s) => h('li', null, h('a', { class: 'row', href: '#/sites/' + s.id },
      h('span', { class: 'row-lead' }, icon('globe')),
      h('span', { class: 'row-main' }, h('span', { class: 'row-title', text: s.name }), h('span', { class: 'row-sub', text: t('sites.summary', { files: s.files, size: fmtBytes(s.bytes) }) })),
      h('span', { class: 'row-end' }, s.state === 'published' ? badge(t('sites.published'), 'ok') : badge(t('sites.draft'), 'accent'), icon('right')))));
    return {
      title: t('sites.title'), sub: t('sites.sub'),
      actions: [h('button', { class: 'btn primary', type: 'button', onclick: newSite }, icon('plus'), t('sites.new'))],
      body: h('div', { class: 'page stack' }, sites.length
        ? h('ul', { class: 'list' }, rows)
        : emptyState({ icon: 'globe', title: t('sites.empty.title'), text: t('sites.empty.text'), action: { label: t('sites.new'), icon: 'plus', run: newSite } })),
    };
  }

  /** A dialog with one field for a site name; the server's answer (taken, refused, not valid) shows at the field. */
  function nameDialog({ title, label, value, run: save }) {
    const form = h('form', { class: 'form' }, field({ label: t('sites.field.name'), name: 'name', value, maxlength: 40, required: true, autocomplete: 'off', autocapitalize: 'none', spellcheck: 'false', hint: t('sites.field.nameHint') }));
    const go = async () => {
      clearErrors(form);
      try { await save(formValues(form).name); } catch (e) { if (!(e instanceof ApiError)) throw e; showErrors(form, e); return false; }
    };
    const dialog = openDialog({ title, body: form, actions: [{ label: t('common.cancel'), kind: 'ghost' }, { label, kind: 'primary', run: go }] });
    form.addEventListener('submit', (e) => { e.preventDefault(); dialog.el.querySelector('.dialog-foot .btn.primary').click(); });
  }

  /* ---------- one site and its files ---------- */
  async function sitePage({ id }) {
    const [site, files, firstRoute] = await Promise.all([api('GET', '/api/sites/' + encodeURIComponent(id)), api('GET', `/api/sites/${encodeURIComponent(id)}/files`), api('GET', `/api/sites/${encodeURIComponent(id)}/route`)]);
    const base = `/api/sites/${site.id}/files/`;
    const enc = (p) => p.split('/').map(encodeURIComponent).join('/');
    const refresh = () => pages.refresh();

    const remove = async () => {
      if (!await confirmDialog({ title: t('sites.deleteTitle'), text: t('sites.deleteText', { name: site.name }), confirmLabel: t('common.delete'), danger: true })) return;
      try { await api('DELETE', '/api/sites/' + site.id); toast(t('sites.deleted'), { kind: 'ok' }); pages.go('/'); } catch (e) { failed(e); }
    };
    const rename = () => nameDialog({ title: t('sites.rename'), label: t('common.save'), value: site.name, run: (name) => api('PATCH', '/api/sites/' + site.id, { name }).then(() => { toast(t('sites.renamed'), { kind: 'ok' }); refresh(); }) });

    // upload: one request per file, in turn; the folder keeps its structure without its own name at the front
    const picker = (directory) => {
      const input = h('input', { type: 'file', multiple: true, hidden: true });
      if (directory) input.setAttribute('webkitdirectory', '');
      input.addEventListener('change', async () => {
        const chosen = [...input.files];
        let done = 0;
        for (const f of chosen) {
          const path = directory && f.webkitRelativePath.includes('/') ? f.webkitRelativePath.split('/').slice(1).join('/') : f.name;
          if (path.split('/').some((s) => s.startsWith('.'))) continue;                 // dot-files are never part of a site
          try { await putFile(site.id, path, f); done++; } catch (e) { failed(e); break; }
        }
        if (done) toast(t('files.uploaded', { n: done }), { kind: 'ok' });
        refresh();
      });
      return input;
    };
    const filesInput = picker(false), folderInput = picker(true);

    const pathDialog = ({ title, label, value, run: save }) => {
      const form = h('form', { class: 'form' }, field({ label: t('files.field.path'), name: 'path', value, maxlength: 1024, required: true, autocomplete: 'off', autocapitalize: 'none', spellcheck: 'false', hint: t('files.field.pathHint') }));
      const go = async () => {
        clearErrors(form);
        try { await save(formValues(form).path); } catch (e) {
          if (!(e instanceof ApiError)) throw e;
          if (e.fields) showErrors(form, e); else { toast(errorText(e), { kind: 'danger' }); }
          return false;
        }
      };
      const dialog = openDialog({ title, body: form, actions: [{ label: t('common.cancel'), kind: 'ghost' }, { label, kind: 'primary', run: go }] });
      form.addEventListener('submit', (e) => { e.preventDefault(); dialog.el.querySelector('.dialog-foot .btn.primary').click(); });
    };
    const newFile = () => pathDialog({ title: t('files.new'), label: t('files.create'), value: '', run: async (path) => {
      try { await putFile(site.id, path, new Blob([])); } catch (e) { if (e instanceof ApiError && e.code === 'path_invalid') e.fields = { path: 'path_invalid' }; throw e; }
      refresh(); editFile({ path, bytes: 0, type: 'text/plain' });
    } });
    const moveFile = (f) => pathDialog({ title: t('files.rename'), label: t('common.save'), value: f.path, run: async (to) => {
      try { await api('POST', `/api/sites/${site.id}/move`, { from: f.path, to }); } catch (e) { if (e instanceof ApiError && e.code === 'path_invalid') e.fields = { path: 'path_invalid' }; throw e; }
      toast(t('files.renamed'), { kind: 'ok' }); refresh();
    } });
    const deleteFile = async (f) => {
      if (!await confirmDialog({ title: t('files.deleteTitle'), text: t('files.deleteText', { path: f.path }), confirmLabel: t('common.delete'), danger: true })) return;
      try { await api('DELETE', base + enc(f.path)); toast(t('files.deleted'), { kind: 'ok' }); refresh(); } catch (e) { failed(e); }
    };

    // a small text editor in a dialog; the file is read as a download, never shown as a page
    async function editFile(f) {
      let text = '';
      if (f.bytes > 0) {
        const res = await fetch(base + enc(f.path), { credentials: 'same-origin' });
        if (!res.ok) return toast(t('err.not_found'), { kind: 'danger' });
        text = await res.text();
      }
      const area = h('textarea', { class: 'textarea editor', rows: 18, spellcheck: 'false', 'aria-label': f.path, wrap: 'off' });
      area.value = text;
      openDialog({
        title: f.path, wide: true, body: area,
        actions: [{ label: t('common.cancel'), kind: 'ghost' }, { label: t('common.save'), kind: 'primary', run: async () => {
          try { await putFile(site.id, f.path, new Blob([area.value])); } catch (e) { failed(e); return false; }
          toast(t('files.saved'), { kind: 'ok' }); refresh();
        } }],
      });
    }

    const used = (n, max) => Math.min(100, Math.round((n / max) * 100));
    const fileRow = (f) => {
      const text = f.bytes <= 2 * MB && /^(text\/|application\/(json|xml|manifest\+json)|image\/svg)/.test(f.type);
      const more = h('button', { class: 'btn ghost icon-only', type: 'button', 'aria-label': t('files.actions'), 'aria-haspopup': 'menu', 'aria-expanded': 'false' }, icon('more'));
      more.addEventListener('click', () => openMenu(more, [
        text ? { label: t('common.edit'), icon: 'edit', run: () => editFile(f) } : null,
        { label: t('common.download'), icon: 'download', run: () => { const a = h('a', { href: base + enc(f.path), download: f.path.split('/').pop() }); document.body.append(a); a.click(); a.remove(); } },
        { label: t('files.rename'), icon: 'folder', run: () => moveFile(f) },
        '-',
        { label: t('common.delete'), icon: 'trash', danger: true, run: () => deleteFile(f) },
      ].filter(Boolean)));
      return h('li', null, h('div', { class: 'row' },
        h('span', { class: 'row-main' }, h('span', { class: 'row-title', text: f.path }), h('span', { class: 'row-sub', text: fmtBytes(f.bytes) })),
        h('span', { class: 'row-end' }, text ? h('button', { class: 'btn ghost icon-only', type: 'button', 'aria-label': t('common.edit'), onclick: () => editFile(f) }, icon('edit')) : null, more)));
    };

    /* ---------- publishing: the state, the host name, and what to do by hand until the proxy app does it ---------- */
    const setState = async (publish) => {
      try { await api('POST', `/api/sites/${site.id}/${publish ? 'publish' : 'unpublish'}`); toast(t(publish ? 'sites.nowPublished' : 'sites.nowDraft'), { kind: 'ok' }); refresh(); } catch (e) { failed(e); }
    };
    const preview = async () => {
      // the window is opened first, by the click, so that no pop-up blocker stops it; the address comes after
      const win = window.open('about:blank', '_blank');
      try { const r = await api('POST', `/api/sites/${site.id}/preview`); if (win) { win.opener = null; win.location.href = r.url; } else toast(t('sites.previewBlocked'), { kind: 'danger' }); }
      catch (e) { if (win) win.close(); failed(e); }
    };
    const published = site.state === 'published';
    let route = firstRoute;
    const routeUrl = `/api/sites/${encodeURIComponent(site.id)}/route`;
    const publishing = h('section', { class: 'card stack' });
    const ask = async () => {
      try { route = await api('POST', routeUrl + '/ask'); toast(t('sites.route.asking'), { kind: 'ok' }); render(); watch(); } catch (e) { failed(e); }
    };
    const check = async () => {
      try { await api('POST', routeUrl + '/check'); } catch (e) { failed(e); return; }
      setTimeout(async () => { try { route = await api('GET', routeUrl); render(); } catch { /* the next look tries again */ } }, 1500);
    };
    // the line about the proxy's trouble: the last state stays visible next to it
    const troubleLine = () => {
      if (route.trouble === 'busy') return t('sites.route.trouble.busy', { time: route.busyUntil ? fmtDate(route.busyUntil, { timeStyle: 'medium' }) : '' });
      if (route.trouble === 'key') return t('sites.route.trouble.key');
      if (route.trouble === 'unreachable') return route.lastGood ? t('sites.route.trouble.unreachable', { time: fmtDate(route.lastGood) }) : t('sites.route.trouble.unreachableNever');
      return null;
    };
    const routeLines = (state) => {
      const out = [];
      if (published && state === 'none' && !route.automatic) {
        out.push(h('div', { class: 'notice' }, icon('info'), h('div', null,
          h('p', { text: t('sites.byHand') }),
          route.host ? h('p', null, h('code', { text: route.sitesTarget ? t('sites.byHandTarget', { host: route.host, target: route.sitesTarget }) : t('sites.byHandRoute', { host: route.host, port: route.sitesPort }) })) : null,
          route.host && !route.sitesTarget ? h('p', { text: t('sites.byHandPortHint') }) : null)));
      } else if (route.automatic && published && state === 'none') {
        out.push(h('p', { class: 'muted', text: t('sites.route.askFirstText') }));
      } else if (route.automatic && state !== 'none') {
        out.push(h('p', { class: 'muted', text: t('sites.route.line.' + state) }));
        if (state === 'refused' || (state === 'asked' && route.reason)) out.push(notice(reasonText(route.reason), state === 'refused' ? 'danger' : 'info'));
        if (state === 'active' && route.certificateUntil) out.push(h('p', { class: 'muted', text: t('sites.route.certUntil', { date: fmtDate(route.certificateUntil, { dateStyle: 'medium' }) }) }));
      }
      if (route.automatic && route.trouble && troubleLine()) out.push(notice(troubleLine(), route.trouble === 'key' ? 'danger' : 'warn'));
      if (route.automatic && route.pollStopped && routePending(route)) out.push(h('p', { class: 'muted', text: t('sites.route.trouble.stopped') }));
      return out;
    };
    const render = () => {
      const state = shownState(route, published);
      const buttons = [
        published ? h('button', { class: 'btn outline', type: 'button', onclick: () => setState(false) }, t('sites.unpublish')) : h('button', { class: 'btn primary', type: 'button', onclick: () => setState(true) }, icon('check'), t('sites.publish')),
        route.previewAvailable ? h('button', { class: 'btn outline', type: 'button', onclick: preview }, icon('external'), t('sites.preview')) : null,
        route.automatic && published && state === 'refused' ? h('button', { class: 'btn outline', type: 'button', onclick: ask }, icon('refresh'), t('sites.route.ask')) : null,
        route.automatic && published && state === 'none' ? h('button', { class: 'btn outline', type: 'button', onclick: ask }, t('sites.route.askFirst')) : null,
        route.automatic && routePending(route) ? h('button', { class: 'btn ghost', type: 'button', onclick: check }, icon('refresh'), t('sites.route.check')) : null,
      ];
      publishing.replaceChildren(
        h('div', { class: 'cluster between' }, h('h2', { class: 'card-title', text: t('sites.publishing') }),
          h('span', { class: 'cluster' }, published ? badge(t('sites.published'), 'ok') : badge(t('sites.draft'), 'accent'), badge(t('sites.route.' + state), ROUTE_CHIP[state]))),
        h('p', { class: 'muted', text: published ? t('sites.publishedText') : t('sites.draftText') }),
        route.host ? h('dl', { class: 'facts' }, h('dt', { text: t('sites.host') }), h('dd', null, h('code', { text: route.host }))) : h('p', { class: 'muted', text: t('sites.noDomain') }),
        ...routeLines(state),
        h('div', { class: 'cluster' }, ...buttons.filter(Boolean)),
        route.previewAvailable ? null : h('p', { class: 'muted', text: t('sites.previewNone') }));
    };
    // while the proxy has not finished, look again every few seconds as long as this page is open (the job behind it polls on its own schedule)
    let watching = false;
    const watch = () => {
      if (watching || !route.automatic || !routePending(route)) return;
      watching = true;
      const tick = async () => {
        if (!publishing.isConnected) { watching = false; return; }
        try { route = await api('GET', routeUrl); render(); } catch { /* try again */ }
        if (routePending(route)) setTimeout(tick, 5000); else watching = false;
      };
      setTimeout(tick, 3000);
    };
    render();
    // opening the page of a site that waits asks once more, also after the job stopped looking
    if (route.automatic && routePending(route)) { api('POST', routeUrl + '/check').catch(() => { /* not important */ }); watch(); }
    const publishCard = () => publishing;

    const external = switchField({ label: t('sites.external'), hint: t('sites.externalHint'), name: 'external', checked: site.external,
      onchange: async (e) => { try { await api('PATCH', '/api/sites/' + site.id, { external: e.target.checked }); toast(t('common.saved'), { kind: 'ok' }); } catch (err) { e.target.checked = !e.target.checked; failed(err); } } });

    const fallback = switchField({ label: t('sites.fallback'), hint: t('sites.fallbackHint'), name: 'fallbackIndex', checked: site.fallbackIndex,
      onchange: async (e) => { try { await api('PATCH', '/api/sites/' + site.id, { fallbackIndex: e.target.checked }); toast(t('common.saved'), { kind: 'ok' }); } catch (err) { e.target.checked = !e.target.checked; failed(err); } } });

    return {
      title: site.name, back: '#/',
      actions: [
        h('button', { class: 'btn ghost icon-only', type: 'button', 'aria-label': t('sites.rename'), title: t('sites.rename'), onclick: rename }, icon('edit')),
        h('button', { class: 'btn ghost icon-only danger', type: 'button', 'aria-label': t('common.delete'), title: t('common.delete'), onclick: remove }, icon('trash')),
      ],
      body: h('div', { class: 'page stack' }, publishCard(),
        h('section', { class: 'card stack' },
          h('h2', { class: 'card-title', text: t('files.title') }),
          h('div', { class: 'cluster' },
            h('button', { class: 'btn primary', type: 'button', onclick: () => filesInput.click() }, icon('plus'), t('files.upload')),
            h('button', { class: 'btn outline', type: 'button', onclick: () => folderInput.click() }, icon('folder'), t('files.uploadFolder')),
            h('button', { class: 'btn outline', type: 'button', onclick: newFile }, icon('file'), t('files.new')),
            filesInput, folderInput),
          h('p', { class: 'muted', text: t('files.limits', { files: files.length, maxFiles: LIMITS.files, size: fmtBytes(site.bytes), maxSize: fmtBytes(LIMITS.site), maxFile: fmtBytes(LIMITS.file) }) }),
          h('progress', { class: 'meter', max: '100', value: String(used(site.bytes, LIMITS.site)), 'aria-label': t('files.usage') }),
          files.length ? h('ul', { class: 'list lines' }, files.map(fileRow)) : h('p', { class: 'muted', text: t('files.none') })),
        h('section', { class: 'card stack' }, h('h2', { class: 'card-title', text: t('sites.settings') }), external, fallback,
          h('dl', { class: 'facts' }, h('dt', { text: t('sites.created') }), h('dd', { text: fmtDate(site.createdAt) }), h('dt', { text: t('sites.updated') }), h('dd', { text: fmtDate(site.updatedAt) })))),
    };
  }

  /* ---------- the app's own settings of the installation: the domain and the preview host ---------- */
  function pagesCard() {
    const form = h('form', { class: 'form' },
      field({ label: t('settings.domain'), name: 'domain', maxlength: 200, autocomplete: 'off', autocapitalize: 'none', spellcheck: 'false', hint: t('settings.domainHint') }),
      field({ label: t('settings.sitesTarget'), name: 'sitesTarget', maxlength: 200, autocomplete: 'off', autocapitalize: 'none', spellcheck: 'false', hint: t('settings.sitesTargetHint') }),
      field({ label: t('settings.previewHost'), name: 'previewHost', maxlength: 200, autocomplete: 'off', autocapitalize: 'none', spellcheck: 'false', hint: t('settings.previewHostHint') }),
      h('div', { class: 'cluster' }, h('button', { class: 'btn primary', type: 'submit' }, t('common.save'))));
    api('GET', '/api/pages-settings').then((r) => { form.elements.domain.value = r.domain || ''; form.elements.previewHost.value = r.previewHost || ''; form.elements.sitesTarget.value = r.sitesTarget || ''; }).catch(failed);
    form.addEventListener('submit', async (e) => {
      e.preventDefault(); clearErrors(form);
      const v = formValues(form);
      try { await api('PUT', '/api/pages-settings', { domain: v.domain, previewHost: v.previewHost, sitesTarget: v.sitesTarget }); toast(t('common.saved'), { kind: 'ok' }); }
      catch (err) { if (err instanceof ApiError && err.fields) showErrors(form, err); else failed(err); }
    });
    return h('section', { class: 'card stack' }, h('h2', { class: 'card-title', text: t('settings.sites') }), form);
  }

  /* ---------- the proxy app: where the routes are asked for (address, key, on or off, a test) ---------- */
  function proxyCard() {
    const url = field({ label: t('settings.proxy.url'), name: 'url', type: 'url', hint: t('settings.proxy.urlHint'), placeholder: 'http://', maxlength: 200, autocomplete: 'off', autocapitalize: 'none', spellcheck: 'false' });
    const key = passwordField({ label: t('settings.proxy.key'), name: 'key', hint: t('settings.proxy.keyHint'), autocomplete: 'off' });
    const enabled = switchField({ label: t('settings.proxy.enabled'), hint: t('settings.proxy.enabledHint'), name: 'enabled' });
    enabled.classList.remove('reverse');
    const result = h('div', { 'aria-live': 'polite' });
    let state = { keySet: false, url: null };
    const testButton = h('button', { class: 'btn outline', type: 'button', text: t('settings.proxy.test') });
    const form = submit(h('form', { class: 'form' }, url, key, enabled, result,
      h('div', { class: 'form-actions' }, testButton, h('button', { class: 'btn primary', type: 'submit', text: t('common.save') }))),
    async (v) => {
      try { await api('PUT', '/api/pages-proxy', { url: v.url, key: v.key || undefined, enabled: !!form.elements.enabled.checked }); }
      catch (e) { if (e instanceof ApiError && e.fields) throw e; if (e instanceof ApiError) { toast(errorText(e), { kind: 'danger' }); return; } throw e; }
      form.elements.key.value = '';
      toast(t('settings.proxy.saved'), { kind: 'ok' });
      await load();
    });
    const show = (s) => {
      state = s;
      form.elements.url.value = s.url || '';
      form.elements.enabled.checked = s.enabled;
      form.elements.key.placeholder = s.keySet ? '••••••••' : '';
      const hint = key.querySelector('.field-hint');
      if (hint) hint.textContent = s.keySet ? t('settings.proxy.keyKept', { id: s.keyId || '' }) : t('settings.proxy.keyHint');
      result.replaceChildren(...(s.trouble ? [notice(t('settings.proxy.trouble.' + s.trouble), 'warn')] : []));
    };
    const load = () => api('GET', '/api/pages-proxy').then(show).catch((e) => result.replaceChildren(notice(errorText(e), 'danger')));
    testButton.addEventListener('click', async () => {
      result.replaceChildren();
      if (!state.url || !state.keySet) { result.replaceChildren(notice(t('settings.proxy.testSaveFirst'), 'danger')); return; }
      testButton.disabled = true;
      try { const r = await api('POST', '/api/pages-proxy/test'); result.replaceChildren(notice(t('settings.proxy.testOk', { label: r.label, used: r.used, max: r.max }), 'ok')); }
      catch (e) { result.replaceChildren(notice(errorText(e), 'danger')); }
      finally { testButton.disabled = false; }
    });
    load();
    return h('section', { class: 'card stack' }, h('h2', { class: 'card-title', text: t('settings.proxy.title') }), h('p', { class: 'muted', text: t('settings.proxy.intro') }), form);
  }

  /* ---------- settings: the cards of the base, with the app's own in between ---------- */
  function settingsPage(me) {
    return {
      title: t('settings.title'),
      body: h('div', { class: 'page narrow stack l' }, appearanceCard(), me.roles.includes('admin') ? pagesCard() : null, me.roles.includes('admin') ? proxyCard() : null, securityCard(me), devicesCard(), historyCard(),
        me.roles.includes('admin') ? peopleCard(me) : null, me.roles.includes('admin') ? hubCard(me) : null,
        me.roles.includes('admin') ? installationCard() : null, aboutCard(me)),
    };
  }
}
