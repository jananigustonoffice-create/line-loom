// Motion & icon layer: entrance animations, stitching thread on page banners, dashboard illustration,
// illustrated empty states, icons on buttons, click ripples and confetti on success. Pure decoration:
// nothing here changes what a page does. Respects "reduce motion".
(() => {
    const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
    const svg = (vb, inner, cls) => `<svg viewBox="${vb}" class="${cls || ''}" aria-hidden="true">${inner}</svg>`;

    // ------------------------------------------------------------ staggered entrance for cards, tiles and the first table rows
    if (!calm) {
        const blocks = document.querySelectorAll('main .stat, main .kpi-tile, main .card-lite, main .table-wrap, main .dash-panel, main .stat-grid > *, main .mg-card');
        // An animated element becomes its own stacking layer, which would trap a dialog inside it under the
        // page backdrop (the page looks frozen). So never animate anything holding a dialog, and drop the
        // classes as soon as the entrance has played.
        const settle = el => el.addEventListener('animationend', function done(e) {
            if (e.target !== el) return; el.classList.remove('anim-in', 'anim-row'); el.style.removeProperty('--i'); el.removeEventListener('animationend', done);
        });
        const ok = el => !el.closest('.modal, .offcanvas, .dropdown-menu') && !el.querySelector('.modal, .offcanvas, .dropdown-menu, [data-bs-toggle="dropdown"]');
        [...blocks].filter(ok).slice(0, 30).forEach((el, i) => { el.classList.add('anim-in'); el.style.setProperty('--i', Math.min(i, 12)); settle(el); });
        document.querySelectorAll('main .table-wrap tbody').forEach(tb => [...tb.rows].slice(0, 14).forEach((r, i) => { if (!ok(r)) return; r.classList.add('anim-row'); r.style.setProperty('--i', i); settle(r); }));
        // safety net: if a dialog opens while an entrance is still playing, stop it at once
        document.addEventListener('show.bs.modal', e => { let p = e.target.parentElement; while (p) { p.classList.remove('anim-in', 'anim-row'); p = p.parentElement; } });
    }

    // ------------------------------------------------------------ page banner: stitching thread, travelling needle, sparkles
    const hero = document.querySelector('.page-hero');
    if (hero) {
        hero.insertAdjacentHTML('beforeend',
            svg('0 0 1000 24', '<path d="M0 12 C 120 2, 240 22, 360 12 S 600 2, 720 12 S 900 22, 1000 10"/>', 'ph-thread').replace('<svg', '<svg preserveAspectRatio="none"')
            + svg('0 0 24 24', '<path d="M3 21 20 4" stroke="#fff" stroke-width="2" stroke-linecap="round"/><circle cx="19" cy="5" r="2.2" fill="none" stroke="#fff" stroke-width="1.6"/>', 'ph-needle'));
        for (let k = 0; k < 6; k++) {
            const s = document.createElement('span'); s.className = 'ph-spark';
            s.style.left = `${45 + Math.random() * 50}%`; s.style.top = `${15 + Math.random() * 60}%`; s.style.animationDelay = `${k * .6}s`; hero.appendChild(s);
        }
    }

    // ------------------------------------------------------------ illustrated empty states (spool of thread + fabric)
    const art = svg('0 0 132 96', `
        <ellipse cx="66" cy="88" rx="44" ry="5" fill="currentColor" opacity=".08"/>
        <path d="M14 70 q 26 -14 52 0 t 52 0 v 10 q -26 -14 -52 0 t -52 0 z" fill="var(--brand-soft, #eef)" stroke="var(--brand, #5b5bf0)" stroke-opacity=".35"/>
        <path class="thread" d="M84 40 C 104 52, 96 70, 70 74" fill="none" stroke="var(--brand, #5b5bf0)" stroke-width="1.6" stroke-linecap="round"/>
        <g class="spool"><rect x="44" y="18" width="40" height="8" rx="3" fill="var(--brand, #5b5bf0)" opacity=".85"/>
            <rect x="48" y="26" width="32" height="28" rx="4" fill="var(--brand-2, #a855f7)" opacity=".55"/>
            <path d="M48 32 h32 M48 38 h32 M48 44 h32 M48 50 h32" stroke="#fff" stroke-opacity=".6"/>
            <rect x="44" y="54" width="40" height="8" rx="3" fill="var(--brand, #5b5bf0)" opacity=".85"/></g>`, 'empty-art');
    const decorateEmpty = root => root.querySelectorAll?.('.empty:not(.has-art)').forEach(e => { e.classList.add('has-art'); e.insertAdjacentHTML('afterbegin', art); });
    decorateEmpty(document);

    // ------------------------------------------------------------ icons on buttons, matched by their label
    const P = {
        export: '<path d="M12 3v12M7 8l5-5 5 5"/><path d="M5 15v4a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-4"/>',
        download: '<path d="M12 3v12M7 10l5 5 5-5"/><path d="M5 19h14"/>',
        upload: '<path d="M12 21V9M7 14l5-5 5 5"/><path d="M5 5h14"/>',
        print: '<path d="M7 9V3h10v6"/><rect x="4" y="9" width="16" height="8" rx="2"/><path d="M7 14h10v7H7z"/>',
        save: '<path d="M5 3h11l3 3v15H5z"/><path d="M8 3v6h8M8 21v-7h8v7"/>',
        add: '<path d="M12 5v14M5 12h14"/>',
        edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/><path d="M14 6l4 4"/>',
        del: '<path d="M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13"/><path d="M10 11v6M14 11v6"/>',
        copy: '<rect x="8" y="8" width="12" height="12" rx="2"/><path d="M16 8V5a1 1 0 0 0-1-1H5a1 1 0 0 0-1 1v10a1 1 0 0 0 1 1h3"/>',
        filter: '<path d="M3 5h18l-7 8v6l-4 2v-8z"/>',
        search: '<circle cx="11" cy="11" r="7"/><path d="m20 20-3.5-3.5"/>',
        check: '<path d="m5 12 5 5 9-10"/>',
        refresh: '<path d="M20 11a8 8 0 1 0-2.3 5.7"/><path d="M20 4v7h-7"/>',
        link: '<path d="M14 4h6v6M20 4l-9 9"/><path d="M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5"/>',
        archive: '<rect x="3" y="4" width="18" height="5" rx="1"/><path d="M5 9v11h14V9M10 13h4"/>',
        restore: '<path d="M4 12a8 8 0 1 0 2.3-5.7"/><path d="M4 4v6h6"/>',
        send: '<path d="m4 12 16-8-6 16-3-7z"/>',
        play: '<path d="M7 5v14l12-7z"/>',
        assign: '<path d="M9 11l3 3 8-8"/><path d="M20 12v7a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1h11"/>',
        clear: '<path d="M6 6l12 12M18 6 6 18"/>',
        cal: '<rect x="3" y="5" width="18" height="16" rx="2"/><path d="M3 10h18M8 3v4M16 3v4"/>',
    };
    const rules = [
        [/^export/i, 'export'], [/^download/i, 'download'], [/^(upload|import|choose file|validate)/i, 'upload'], [/^print|export as pdf/i, 'print'],
        [/^save|^create template|^update$/i, 'save'], [/^\+?\s*(add|new|create)\b|^\+ /i, 'add'], [/^edit|^rename/i, 'edit'], [/^delete|^remove/i, 'del'],
        [/^copy/i, 'copy'], [/^(apply|ok)$|^apply /i, 'check'], [/^search$/i, 'search'], [/^(more )?filters?/i, 'filter'], [/^(refresh|sync|recalibrate)/i, 'refresh'],
        [/^open\b|board →|→$/i, 'link'], [/^archive/i, 'archive'], [/^restore|^re-open|^reset/i, 'restore'], [/^send/i, 'send'],
        [/^(start|mark as in progress)/i, 'play'], [/^(assign|mark as complete|complete$|allocate|bulk allocate)/i, 'assign'], [/^(clear|cancel)/i, 'clear'], [/holidays|hours \/ workforce/i, 'cal'],
    ];
    const addIcons = root => root.querySelectorAll?.('.btn:not([data-no-icon]):not(.btn-close):not(.dropdown-toggle)').forEach(b => {
        if (b.querySelector('svg, .bi-auto') || b.dataset.iconDone) return; b.dataset.iconDone = '1';
        const t = b.textContent.trim();
        if (!t || t.length > 34 || /^[^\w+]/.test(t.replace(/^\+/, 'x'))) return;   // icons-only / symbol buttons keep their symbol
        const hit = rules.find(([re]) => re.test(t)); if (!hit) return;
        b.insertAdjacentHTML('afterbegin', `<svg class="bi-auto" viewBox="0 0 24 24" aria-hidden="true">${P[hit[1]]}</svg>`);
        if (hit[1] === 'add') { const n = [...b.childNodes].find(x => x.nodeType === 3 && x.textContent.trim()); if (n) n.textContent = n.textContent.replace(/^\s*\+\s*/, ''); }
    });
    addIcons(document);
    // panels, dialogs and boards that draw later get the same treatment
    new MutationObserver(ms => ms.forEach(m => m.addedNodes.forEach(n => { if (n.nodeType === 1) { addIcons(n); decorateEmpty(n); } }))).observe(document.body, { childList: true, subtree: true });

    // ------------------------------------------------------------ shine layer on tiles
    document.querySelectorAll('.stat, .kpi-tile').forEach(t => { if (!t.querySelector('.shine')) t.insertAdjacentHTML('beforeend', '<span class="shine"></span>'); });

    if (calm) return;
    // ------------------------------------------------------------ ripple on click
    document.addEventListener('pointerdown', e => {
        const b = e.target.closest('.btn'); if (!b || b.disabled) return;
        const r = b.getBoundingClientRect(), d = Math.max(r.width, r.height), s = document.createElement('span');
        s.className = 'ripple'; s.style.width = s.style.height = d + 'px'; s.style.left = (e.clientX - r.left - d / 2) + 'px'; s.style.top = (e.clientY - r.top - d / 2) + 'px';
        b.appendChild(s); setTimeout(() => s.remove(), 650);
    });

    // ------------------------------------------------------------ confetti when a success message appears
    const colors = ['#6366f1', '#a855f7', '#ec4899', '#f59e0b', '#10b981', '#06b6d4'];
    const burst = el => {
        const r = el.getBoundingClientRect(), x = r.left + 24, y = r.top + r.height / 2;
        for (let k = 0; k < 22; k++) {
            const c = document.createElement('i'); c.className = 'confetti';
            c.style.left = x + 'px'; c.style.top = y + 'px'; c.style.background = colors[k % colors.length];
            c.style.setProperty('--dx', `${(Math.random() - .5) * 260}px`); c.style.setProperty('--dy', `${-60 - Math.random() * 160}px`); c.style.setProperty('--rot', `${Math.random() * 720 - 360}deg`);
            document.body.appendChild(c); setTimeout(() => c.remove(), 1200);
        }
    };
    const celebrate = root => (root.matches?.('.toasts .alert-success') ? [root] : [...(root.querySelectorAll?.('.toasts .alert-success') || [])]).forEach(a => {
        if (a.dataset.boom) return; a.dataset.boom = '1'; setTimeout(() => burst(a), 250);
    });
    celebrate(document);
    new MutationObserver(ms => ms.forEach(m => m.addedNodes.forEach(n => n.nodeType === 1 && celebrate(n)))).observe(document.body, { childList: true, subtree: true });
})();
