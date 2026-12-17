// Everyday-use helpers on every page: quick search (Ctrl+K), keyboard shortcuts (?), loading feedback,
// tidy filters with removable chips, clickable table rows and closable toasts.
(() => {
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const navEl = document.getElementById('navData');
    if (!navEl) return;   // signed-out pages
    const pages = JSON.parse(navEl.textContent);
    const typing = el => el && (/INPUT|SELECT|TEXTAREA/.test(el.tagName) || el.isContentEditable);
    const anyModal = () => document.querySelector('.modal.show, .qs-back.show');

    // ------------------------------------------------------------ loading bar + busy buttons
    const bar = document.getElementById('navProgress');
    let barTimer;
    const startBar = () => { bar.classList.remove('done'); void bar.offsetWidth; bar.classList.add('run'); clearTimeout(barTimer); barTimer = setTimeout(stopBar, 12000); };
    const stopBar = () => { bar.classList.add('done'); setTimeout(() => bar.classList.remove('run', 'done'), 350); };
    const fileLike = url => /export|download|\.xlsx|\.csv|\/api\//i.test(url);
    document.addEventListener('click', e => {
        const a = e.target.closest('a[href]'); if (!a || e.defaultPrevented || e.ctrlKey || e.metaKey || e.shiftKey || e.button !== 0) return;
        const href = a.getAttribute('href');
        if (!href || href.startsWith('#') || href.startsWith('javascript') || a.target === '_blank' || a.hasAttribute('download') || a.dataset.bsToggle || fileLike(href)) return;
        if (a.origin !== location.origin) return;
        startBar();
    });
    window.addEventListener('submit', e => {
        setTimeout(() => {   // after the other submit handlers (confirm dialogs) have had their say
            if (e.defaultPrevented) return;
            const f = e.target, b = e.submitter;
            if (f.target === '_blank' || fileLike(f.action || '')) return;
            startBar();
            if (b && b.tagName === 'BUTTON' && !b.classList.contains('no-busy')) { b.classList.add('is-busy'); b.disabled = true; setTimeout(() => { b.classList.remove('is-busy'); b.disabled = false; }, 10000); }
        }, 0);
    });
    window.addEventListener('pageshow', () => { stopBar(); document.querySelectorAll('.is-busy').forEach(b => { b.classList.remove('is-busy'); b.disabled = false; }); });

    // ------------------------------------------------------------ toasts: icon, close button, auto-hide progress
    document.querySelectorAll('.toasts .alert').forEach(a => {
        a.classList.add('toast-x');
        const x = document.createElement('button'); x.type = 'button'; x.className = 'toast-close'; x.setAttribute('aria-label', 'Close'); x.textContent = '✕';
        x.onclick = () => a.remove(); a.appendChild(x);
    });

    // ------------------------------------------------------------ quick search (Ctrl+K)
    const back = document.createElement('div'); back.className = 'qs-back'; back.setAttribute('role', 'dialog'); back.setAttribute('aria-label', 'Quick search');
    back.innerHTML = `<div class="qs-box"><div class="qs-in"><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="11" cy="11" r="7"/><path d="m20 20-3.5-3.5"/></svg>
        <input id="qsInput" placeholder="Search pages, orders, styles, POs, templates, factories…" autocomplete="off" aria-label="Search"><kbd>Esc</kbd></div>
        <div class="qs-list" id="qsList" role="listbox"></div>
        <div class="qs-foot"><span><kbd>↑</kbd><kbd>↓</kbd> move</span><span><kbd>Enter</kbd> open</span><span><kbd>?</kbd> shortcuts</span></div></div>`;
    document.body.appendChild(back);
    const input = back.querySelector('#qsInput'), list = back.querySelector('#qsList');
    let items = [], sel = 0, timer, seq = 0;
    const recent = () => JSON.parse(localStorage.getItem('ll.recent') || '[]');
    // remember visited pages (by title) for the empty-query list
    (() => {
        const t = document.title.replace(/ - SewPlan Pro$/, '').trim(); if (!t || /sign in/i.test(t)) return;
        const r = recent().filter(x => x.title !== t);   // one entry per page; the latest visit (with its filters) wins
        r.unshift({ title: t, url: location.pathname + location.search }); localStorage.setItem('ll.recent', JSON.stringify(r.slice(0, 6)));
    })();
    const icon = k => ({ Page: '▦', Recent: '↺', Order: '▤', 'TnA template': '☰', Factory: '⌂' }[k] || '•');
    function draw() {
        if (!items.length) { list.innerHTML = `<div class="qs-empty">${input.value.trim().length < 2 ? 'Type to search…' : 'No matches. Try an order id, style, PO or buyer.'}</div>`; return; }
        let last = '';
        list.innerHTML = items.map((it, i) => {
            const head = it.kind !== last ? `<div class="qs-group">${esc(it.kind === 'Page' ? 'Pages' : it.kind === 'Recent' ? 'Recently visited' : it.kind + 's')}</div>` : ''; last = it.kind;
            return head + `<a class="qs-item${i === sel ? ' on' : ''}" href="${esc(it.url)}" data-i="${i}" role="option"><span class="qs-ic">${icon(it.kind)}</span><span class="qs-t"><b>${esc(it.title)}</b><small>${esc(it.sub || '')}</small></span><span class="qs-go">↵</span></a>`;
        }).join('');
        list.querySelector('.qs-item.on')?.scrollIntoView({ block: 'nearest' });
    }
    function search() {
        const q = input.value.trim().toLowerCase();
        const pg = pages.filter(p => !q || p.label.toLowerCase().includes(q) || p.section.toLowerCase().includes(q) || p.sub.toLowerCase().includes(q))
            .slice(0, q ? 6 : 0).map(p => ({ kind: 'Page', title: p.label, sub: p.section + (p.sub ? ' · ' + p.sub : ''), url: p.href }));
        const secOf = u => (pages.find(p => u.split('?')[0].toLowerCase().startsWith(p.href.toLowerCase()) && p.href !== '/') || {}).section || '';
        items = q ? pg : recent().filter(r => r.url !== location.pathname + location.search).slice(0, 5)
            .map(r => ({ kind: 'Recent', title: r.title, sub: [secOf(r.url), r.url.includes('?') ? 'with your last filters' : ''].filter(Boolean).join(' · '), url: r.url }))
            .concat(pages.slice(0, 6).map(p => ({ kind: 'Page', title: p.label, sub: p.section, url: p.href })));
        sel = 0; draw();
        clearTimeout(timer);
        if (q.length < 2) return;
        const my = ++seq;
        timer = setTimeout(async () => {
            try {
                const r = await fetch('/api/v1/search?q=' + encodeURIComponent(input.value.trim())); if (!r.ok || my !== seq) return;
                items = pg.concat(await r.json()); sel = Math.min(sel, items.length - 1); draw();
            } catch { /* offline: keep page results */ }
        }, 220);
    }
    const openQs = () => { back.classList.add('show'); input.value = ''; input.focus(); search(); };
    const closeQs = () => back.classList.remove('show');
    document.getElementById('qsOpen')?.addEventListener('click', openQs);
    input.addEventListener('input', search);
    input.addEventListener('keydown', e => {
        if (e.key === 'ArrowDown') { sel = Math.min(items.length - 1, sel + 1); draw(); e.preventDefault(); }
        else if (e.key === 'ArrowUp') { sel = Math.max(0, sel - 1); draw(); e.preventDefault(); }
        else if (e.key === 'Enter' && items[sel]) { startBar(); location.href = items[sel].url; }
        else if (e.key === 'Escape') closeQs();
    });
    list.addEventListener('mousemove', e => { const a = e.target.closest('[data-i]'); if (a && +a.dataset.i !== sel) { sel = +a.dataset.i; list.querySelectorAll('.qs-item').forEach((x, i) => x.classList.toggle('on', i === sel)); } });
    back.addEventListener('click', e => { if (e.target === back) closeQs(); });

    // ------------------------------------------------------------ keyboard shortcuts (?)
    const goKeys = [['d', 'Planner Dashboard', '/Dashboards/Planner'], ['m', 'Management Dashboard', '/Dashboards/Management'], ['o', 'Orders', '/Orders'], ['b', 'Line Level Board', '/Board'],
        ['h', 'High Level Board', '/Board/High'], ['p', 'Process Boards', '/ProcessBoards'], ['u', 'TnA Updates', '/Tna/Updates'], ['t', 'TnA Board', '/Tna/Board'], ['r', 'Reports', '/Reports']];
    const kb = document.createElement('div'); kb.className = 'qs-back'; kb.setAttribute('role', 'dialog'); kb.setAttribute('aria-label', 'Keyboard shortcuts');
    kb.innerHTML = `<div class="qs-box kb-box"><div class="d-flex justify-content-between align-items-center mb-2"><b>Keyboard shortcuts</b><button type="button" class="btn btn-sm btn-link" data-kb-close aria-label="Close">✕</button></div>
        <div class="kb-grid"><div><div class="kb-h">Anywhere</div>
            <div class="kb-row"><span><kbd>Ctrl</kbd> <kbd>K</kbd></span>Quick search</div><div class="kb-row"><span><kbd>/</kbd></span>Focus this page's search box</div>
            <div class="kb-row"><span><kbd>?</kbd></span>This help</div><div class="kb-row"><span><kbd>Esc</kbd></span>Close dialogs and menus</div>
            <div class="kb-h mt-2">Line Level Board · selected strip</div><div class="kb-row"><span><kbd>O</kbd> <kbd>T</kbd> <kbd>N</kbd> <kbd>L</kbd> <kbd>M</kbd></span>Order · TnA · note · curve · material</div>
            <div class="kb-row"><span><kbd>E</kbd> <kbd>P</kbd> <kbd>Z</kbd> <kbd>D</kbd></span>Efficiencies · OPL details</div></div>
        <div><div class="kb-h">Go to — press <kbd>G</kbd> then</div>${goKeys.map(([k, l]) => `<div class="kb-row"><span><kbd>${k.toUpperCase()}</kbd></span>${l}</div>`).join('')}</div></div></div>`;
    document.body.appendChild(kb);
    const openKb = () => kb.classList.add('show'), closeKb = () => kb.classList.remove('show');
    kb.addEventListener('click', e => { if (e.target === kb || e.target.closest('[data-kb-close]')) closeKb(); });
    document.getElementById('kbOpen')?.addEventListener('click', openKb);
    let gPending = 0;
    document.addEventListener('keydown', e => {
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); back.classList.contains('show') ? closeQs() : openQs(); return; }
        if (e.key === 'Escape') { closeQs(); closeKb(); return; }
        if (typing(e.target) || e.ctrlKey || e.metaKey || e.altKey || anyModal()) return;
        if (e.key === '?') { e.preventDefault(); openKb(); return; }
        if (e.key === '/') {
            const f = [...document.querySelectorAll('main input[type=search], main input[placeholder*="earch"], main input[name=q], main input[name=Q]')].find(x => x.offsetParent);
            if (f) { e.preventDefault(); f.focus(); f.select?.(); } return;
        }
        // single letters belong to the Line Level Board when a strip is selected
        if (document.getElementById('board') && document.querySelector('.strip.sel') && 'otnlmepzd'.includes(e.key.toLowerCase()) && !gPending) return;
        if (e.key.toLowerCase() === 'g') { gPending = Date.now(); return; }
        if (gPending && Date.now() - gPending < 1200) {
            const hit = goKeys.find(([k]) => k === e.key.toLowerCase()); gPending = 0;
            if (hit) { startBar(); location.href = hit[2]; }
        } else gPending = 0;
    });

    // ------------------------------------------------------------ auto-apply filters: <form method="get" data-autosubmit>
    // dropdowns / dates / ticks apply as soon as they change; text boxes after a short pause (or Enter).
    // After the reload the cursor goes back into the box the user was typing in.
    document.querySelectorAll('main form[data-autosubmit]').forEach(form => {
        const key = 'll.autofocus.' + location.pathname;
        let timer = 0;
        const go = (delay, field) => {
            clearTimeout(timer);
            timer = setTimeout(() => {
                if (field && field.matches('input[type=text], input[type=search], input:not([type])')) {
                    sessionStorage.setItem(key, JSON.stringify({ name: field.name, pos: field.selectionStart ?? field.value.length }));
                }
                form.classList.add('is-applying');
                form.requestSubmit ? form.requestSubmit() : form.submit();
            }, delay);
        };
        form.addEventListener('change', e => {
            const f = e.target;
            if (!f.name || f.closest('[data-no-autosubmit]')) return;
            if (f.matches('input[type=text], input[type=search], input:not([type])')) return;   // handled on input
            if (f.type === 'date' && f.value && f.value < '2000') { clearTimeout(timer); return; }   // year still being typed
            go(350);
        });
        form.addEventListener('input', e => {
            const f = e.target;
            if (!f.name || !f.matches('input[type=text], input[type=search], input:not([type])')) return;
            go(700, f);
        });
        form.addEventListener('submit', () => clearTimeout(timer));
        try {
            const saved = JSON.parse(sessionStorage.getItem(key) || 'null');
            sessionStorage.removeItem(key);
            const box = saved && form.querySelector(`[name="${CSS.escape(saved.name)}"]`);
            if (box) { box.focus(); const p = Math.min(saved.pos, box.value.length); box.setSelectionRange?.(p, p); }
        } catch { }
    });

    // ------------------------------------------------------------ tidy filters: fold long filter rows, show active ones as chips
    document.querySelectorAll('main form[method=get], main form[method=GET]').forEach(form => {
        const fields = [...form.querySelectorAll('input:not([type=hidden]):not([type=submit]):not([type=button]), select')].filter(f => f.name && !f.closest('.modal'));
        if (fields.length < 6) return;
        const labelOf = f => {
            if (f.tagName === 'SELECT' && f.options.length && f.options[0].value === '') return f.options[0].text;
            return f.getAttribute('aria-label') || f.placeholder || f.title || f.closest('label')?.childNodes[0]?.textContent?.trim() || f.name;
        };
        // data-flt-default="x": the field sitting on its default value is not an active filter (no chip)
        const valueOf = f => f.dataset.fltDefault !== undefined && f.value === f.dataset.fltDefault ? ''
            : f.type === 'checkbox' ? (f.checked ? 'Yes' : '') : f.tagName === 'SELECT' ? (f.value ? f.selectedOptions[0]?.text : '') : f.value;
        const active = fields.filter(f => valueOf(f));
        // fold: keep the first two fields and the buttons visible; the rest go into a collapsible drawer
        const keep = new Set(fields.slice(0, 2));
        const drawer = document.createElement('div'); drawer.className = 'flt-drawer';
        [...form.children].forEach(ch => {
            const fs = ch.matches('input,select') ? [ch] : [...ch.querySelectorAll('input,select')];
            if (fs.length && fs.every(f => fields.includes(f)) && !fs.some(f => keep.has(f))) drawer.appendChild(ch);
        });
        if (!drawer.children.length) return;
        const toggle = document.createElement('button'); toggle.type = 'button'; toggle.className = 'btn btn-sm flt-toggle';
        const hiddenActive = active.filter(f => drawer.contains(f)).length;
        toggle.innerHTML = `<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 5h18l-7 8v6l-4 2v-8z"/></svg> More filters${hiddenActive ? ` <span class="flt-n">${hiddenActive}</span>` : ''}`;
        toggle.setAttribute('aria-expanded', 'false');
        const firstBtn = form.querySelector('button:not([type=button]), input[type=submit]');
        form.insertBefore(toggle, firstBtn || null);
        form.insertBefore(drawer, firstBtn ? firstBtn : null);
        drawer.hidden = true;
        const open = localStorage.getItem('ll.flt.' + location.pathname) === '1';
        const setOpen = o => { drawer.hidden = !o; toggle.classList.toggle('on', o); toggle.setAttribute('aria-expanded', String(o)); localStorage.setItem('ll.flt.' + location.pathname, o ? '1' : '0'); };
        setOpen(open);
        toggle.addEventListener('click', () => setOpen(drawer.hidden));
        if (!active.length) return;
        const chips = document.createElement('div'); chips.className = 'flt-chips';
        chips.innerHTML = `<span class="small text-muted">Filtered by</span>` + active.map((f, i) => `<button type="button" class="flt-chip" data-i="${i}" title="Remove this filter"><span>${esc(labelOf(f))}:</span> <b>${esc(valueOf(f))}</b> ✕</button>`).join('')
            + (active.length > 1 ? `<button type="button" class="flt-chip clear" data-all>Clear all</button>` : '');
        form.after(chips);
        chips.addEventListener('click', e => {
            const c = e.target.closest('.flt-chip'); if (!c) return;
            (c.hasAttribute('data-all') ? active : [active[+c.dataset.i]]).forEach(f => { if (f.type === 'checkbox') f.checked = false; else f.value = ''; });
            form.querySelectorAll('input[name=page]').forEach(p => p.value = '1');
            startBar(); form.requestSubmit ? form.requestSubmit() : form.submit();
        });
    });

    // ------------------------------------------------------------ clickable rows: a row with one link and no controls opens it
    document.querySelectorAll('main table tbody tr').forEach(tr => {
        if (tr.querySelector('input, select, button, textarea, form') || tr.closest('[data-order-steps]') || tr.closest('[data-no-rowlink]')) return;
        const links = [...new Set([...tr.querySelectorAll('a[href]')].map(a => a.getAttribute('href')))].filter(h => h && !h.startsWith('#'));
        if (links.length !== 1) return;
        tr.classList.add('row-link');
        tr.addEventListener('click', e => {
            if (e.target.closest('a') || getSelection().toString()) return;
            if (e.ctrlKey || e.metaKey) window.open(links[0], '_blank'); else { startBar(); location.href = links[0]; }
        });
    });
})();
