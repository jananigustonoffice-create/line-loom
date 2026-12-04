// G-02: collapse the sidebar to an icon rail; state is remembered.
(function () {
    const sb = document.getElementById('sidebar');
    const btn = document.getElementById('toggleNav');
    if (!sb || !btn) return;
    // Wide screens: collapse to an icon rail (remembered). Tablets and phones: slide-in drawer with a dimmed overlay.
    const mq = window.matchMedia('(max-width: 991.98px)');
    const overlay = document.createElement('div'); overlay.className = 'nav-overlay'; document.body.appendChild(overlay);
    const closeDrawer = () => { sb.classList.remove('open'); overlay.classList.remove('show'); document.body.classList.remove('nav-open'); };
    if (!mq.matches && localStorage.getItem('ll.nav') === 'collapsed') sb.classList.add('collapsed');
    btn.addEventListener('click', () => {
        if (mq.matches) { const open = sb.classList.toggle('open'); overlay.classList.toggle('show', open); document.body.classList.toggle('nav-open', open); return; }
        sb.classList.toggle('collapsed');
        localStorage.setItem('ll.nav', sb.classList.contains('collapsed') ? 'collapsed' : 'open');
    });
    overlay.addEventListener('click', closeDrawer);
    sb.addEventListener('click', e => { if (e.target.closest('a')) closeDrawer(); });
    document.addEventListener('keydown', e => { if (e.key === 'Escape') closeDrawer(); });
    mq.addEventListener('change', () => { closeDrawer(); if (!mq.matches) sb.classList.toggle('collapsed', localStorage.getItem('ll.nav') === 'collapsed'); });
    // G-07: toasts fade out
    setTimeout(() => document.querySelectorAll('.toasts .alert').forEach(a => a.remove()), 6000);
    // G-06: confirm destructive / plan-changing actions, stating what will change
    document.addEventListener('submit', e => {
        const msg = e.target.getAttribute('data-confirm') || (e.submitter && e.submitter.getAttribute('data-confirm'));
        if (msg && !confirm(msg)) e.preventDefault();
    });
    // G-05: bulk actions stay disabled until at least one row is ticked
    const refreshBulk = () => {
        const n = document.querySelectorAll('input.row-check:checked').length;
        document.querySelectorAll('[data-bulk]').forEach(b => b.disabled = n === 0);
    };
    document.addEventListener('change', e => {
        if (e.target.matches('input.row-check')) refreshBulk();
        if (e.target.matches('input.check-all')) { document.querySelectorAll('input.row-check').forEach(c => c.checked = e.target.checked); refreshBulk(); }
    });
    refreshBulk();
})();

// Colour theme switcher (remembered per browser)
(function () {
    const box = document.getElementById('themes'); if (!box) return;
    const cur = localStorage.getItem('ll.theme') || 'aurora';
    const mark = t => box.querySelectorAll('button').forEach(b => b.classList.toggle('on', b.dataset.t === t));
    mark(cur);
    box.addEventListener('click', e => { const b = e.target.closest('button[data-t]'); if (!b) return; document.documentElement.dataset.theme = b.dataset.t; localStorage.setItem('ll.theme', b.dataset.t); mark(b.dataset.t); });
})();

// Light / dark mode (remembered per browser)
(function () {
    const btn = document.getElementById('modeBtn'); if (!btn) return;
    btn.addEventListener('click', () => { const m = document.documentElement.dataset.mode === 'dark' ? 'light' : 'dark'; document.documentElement.dataset.mode = m; localStorage.setItem('ll.mode', m); });
})();

// Animated counters on stat tiles and KPI tiles
(function () {
    if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    document.querySelectorAll('.stat .v, .kpi-row .fs-4, .kt-value').forEach(el => {
        const m = el.textContent.trim().match(/^(-?[\d,]*\.?\d+)(.*)$/); if (!m) return;
        const target = parseFloat(m[1].replace(/,/g, '')), dec = (m[1].split('.')[1] || '').length, suf = m[2];
        const fmt = v => v.toLocaleString('en-US', { minimumFractionDigits: dec, maximumFractionDigits: dec }) + suf;
        const t0 = performance.now(), dur = 850; el.textContent = fmt(0);
        const tick = now => { const p = Math.min(1, (now - t0) / dur), e = 1 - Math.pow(1 - p, 3); el.textContent = fmt(target * e); if (p < 1) requestAnimationFrame(tick); else el.textContent = fmt(target); };
        requestAnimationFrame(tick);
    });
})();

// Colour-coded status pills: a table cell that is exactly a known status word becomes a pill
(function () {
    const map = { Active: 'ok', Done: 'ok', Complete: 'ok', Approved: 'ok', Succeeded: 'ok', Open: 'ok', Confirmed: 'info', InProgress: 'info', Running: 'info', Upcoming: 'info',
        Pending: 'warn', Draft: 'warn', Today: 'warn', Slight: 'warn', NotStarted: 'grey', Closed: 'grey', Archived: 'grey', Queued: 'grey',
        Shipped: 'violet', Projection: 'violet', Rejected: 'bad', Failed: 'bad', Overdue: 'bad', Major: 'bad' };
    document.querySelectorAll('table td').forEach(td => {
        if (td.children.length) return;
        const t = td.textContent.trim(), k = map[t]; if (!k) return;
        const span = document.createElement('span'); span.className = 'pill pill-' + k; span.textContent = t.replace(/([a-z])([A-Z])/g, '$1 $2'); td.textContent = ''; td.appendChild(span);
    });
})();

// Responsive tables: copy each column heading onto its cells so the row can turn into a labelled card on phones
(function () {
    const label = table => {
        if (table.classList.contains('rt') || table.closest('.no-stack')) return;
        const heads = [...table.querySelectorAll('thead th')].map(th => th.textContent.trim());
        if (!heads.length) return;
        table.querySelectorAll('tbody tr').forEach(tr => [...tr.children].forEach((td, i) => { if (td.tagName === 'TD' && !td.hasAttribute('colspan')) td.setAttribute('data-label', heads[i] ?? ''); }));
        table.classList.add('rt');
    };
    document.querySelectorAll('table.table').forEach(label);
    new MutationObserver(ms => ms.forEach(m => m.addedNodes.forEach(n => { if (n.nodeType === 1) { if (n.matches?.('table.table')) label(n); n.querySelectorAll?.('table.table').forEach(label); } }))).observe(document.body, { childList: true, subtree: true });
})();

// TnA step panel: Save is enabled once something changed; a later expected date needs a delay reason.
(function () {
    const check = form => {
        const exp = form.querySelector('[name=expected]:not([type=hidden])'), rsn = form.querySelector('select[name=delayReason]'), notes = form.querySelector('[name=notes]');
        const late = exp && !exp.disabled && exp.value && exp.value > exp.dataset.target && rsn && !rsn.value;
        form.querySelector('[data-req]')?.classList.toggle('d-none', !late);
        const changed = [exp, rsn, notes].some(el => el && !el.disabled && el.value !== (el.dataset.orig ?? ''));
        form.querySelector('[data-save]').disabled = !!late || !changed;
    };
    const init = root => root.querySelectorAll?.('form.sp-save').forEach(f => {
        if (f.dataset.ready) return; f.dataset.ready = '1';
        f.querySelectorAll('input,select').forEach(el => el.dataset.orig = el.value);
        f.addEventListener('input', () => check(f)); f.addEventListener('change', () => check(f));
    });
    init(document);
    new MutationObserver(ms => ms.forEach(m => m.addedNodes.forEach(n => n.nodeType === 1 && init(n)))).observe(document.body, { childList: true, subtree: true });
})();

// "⧉" copy buttons: data-copy="text"
document.addEventListener('click', e => {
    const b = e.target.closest('[data-copy]'); if (!b) return;
    e.preventDefault(); e.stopPropagation();
    navigator.clipboard?.writeText(b.dataset.copy).catch(() => { });
    const t = b.textContent; b.textContent = '✓'; setTimeout(() => b.textContent = t, 900);
});

// ✎ in an order's TnA table: load that step's panel underneath the row (returns to this page after saving).
document.addEventListener('click', async e => {
    const b = e.target.closest('[data-edit-step]'); if (!b) return;
    const row = document.querySelector(`[data-edit-row="${b.dataset.editStep}"]`); if (!row) return;
    if (!row.classList.contains('d-none')) { row.classList.add('d-none'); return; }
    const body = row.querySelector('[data-edit-body]');
    body.innerHTML = '<div class="small text-muted p-2">Loading…</div>'; row.classList.remove('d-none');
    const ret = location.pathname + location.search;
    const r = await fetch(`/Tna/StepPanel/${b.dataset.editStep}?ret=${encodeURIComponent(ret)}`);
    body.innerHTML = r.ok ? await r.text() : '<div class="text-danger small p-2">Could not load the step.</div>';
});

// "Move to TnA [T]" on the boards opens Order Details at #tna: scroll there and flash the section
(function () {
    if (location.hash !== '#tna') return;
    const el = document.getElementById('tna'); if (!el) return;
    el.scrollIntoView({ behavior: 'smooth', block: 'start' });
    el.style.outline = '2px solid var(--brand, #0f766e)'; el.style.outlineOffset = '4px';
    setTimeout(() => { el.style.outline = ''; }, 2000);
})();
