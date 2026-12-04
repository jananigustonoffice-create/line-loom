// Line Level Board (PB-01 … PB-12). Vanilla JS over the JSON API: /api/v1/boards/line-level, /strips, /lines, /opls …
(() => {
    const root = document.getElementById('board');
    const canEdit = root.dataset.canEdit === 'true';
    const rvt = document.querySelector('meta[name=rvt]').content;

    // ---------- helpers ----------
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const D = s => new Date(s.slice(0, 10) + 'T00:00:00Z');
    const iso = d => d.toISOString().slice(0, 10);
    const add = (s, n) => { const d = D(s); d.setUTCDate(d.getUTCDate() + n); return iso(d); };
    const diff = (a, b) => Math.round((D(a) - D(b)) / 864e5);
    const fmt = s => s ? s.slice(8, 10) + '-' + s.slice(5, 7) + '-' + s.slice(0, 4) : '--';
    const wd = s => ['Su', 'Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa'][D(s).getUTCDay()];
    const num = n => Number(n).toLocaleString();
    const $ = id => document.getElementById(id);
    // one stable colour per buyer so a customer's orders are easy to spot across lines
    const HUES = [239, 262, 199, 172, 142, 330, 24, 350, 280, 210, 48, 160];
    const hueOf = name => { let h = 0; for (const c of String(name || '')) h = (h * 31 + c.charCodeAt(0)) >>> 0; return HUES[h % HUES.length]; };
    const buyerBg = h => `background:linear-gradient(135deg,hsl(${h} 82% 62%),hsl(${(h + 32) % 360} 76% 50%));box-shadow:0 3px 10px hsl(${h} 70% 48% / .42),inset 0 1px 0 rgba(255,255,255,.28)`;

    class ApiError extends Error { constructor(status, body) { super(body?.message || 'Request failed'); this.status = status; this.body = body; } }
    async function api(method, url, body) {
        const res = await fetch('/api/v1' + url, {
            method, headers: { 'Content-Type': 'application/json', RequestVerificationToken: rvt },
            body: body === undefined ? undefined : JSON.stringify(body),
        });
        let data = null; try { data = await res.json(); } catch { /* no body */ }
        if (!res.ok) throw new ApiError(res.status, data);
        return data;
    }

    // G-07: toasts
    function toast(msg, kind = 'ok') {
        const el = document.createElement('div'); el.className = 'alert shadow alert-' + (kind === 'ok' ? 'success' : kind === 'warn' ? 'warning' : 'danger');
        el.textContent = msg; $('bd-toast').appendChild(el); setTimeout(() => el.remove(), kind === 'ok' ? 3500 : 7000);
    }

    const LBL = ['Order', 'Buyer', 'Product Type', 'Type of Order', 'Delivery Month'];
    const FEMPTY = { org: [], order: '', buyer: [], style: [], otype: [], po: [], delFrom: '', delTo: '', tna: [], issue: [] };
    const VIEWS = { Daily: { days: 35, W: 48, step: 7, back: 7 }, Weekly: { days: 63, W: 30, step: 14, back: 7 }, Monthly: { days: 120, W: 14, step: 30, back: 14 } };
    const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    const qs = new URLSearchParams(location.search);
    const state = {
        factoryIds: qs.get('factory') ? qs.get('factory').split(',') : JSON.parse(localStorage.getItem('ll.board.fac') || '[]'),
        from: qs.get('date') || null, view: localStorage.getItem('ll.board.view') || 'Weekly', W: 30, page: 1, pageSize: +(localStorage.getItem('ll.board.ps') || 50),
        data: null, versions: {}, search: '', selected: qs.get('strip'), focus: qs.get('strip'), panel: localStorage.getItem('ll.board.panel') !== '0', tab: 'TNA_COMPLETED', orders: [], olQ: '',
        curves: [], busy: false, F: JSON.parse(JSON.stringify(FEMPTY)), labels: JSON.parse(localStorage.getItem('ll.board.lbl') || '["Order"]'),
    };
    if (!VIEWS[state.view]) state.view = 'Weekly';
    state.W = VIEWS[state.view].W;
    const lineIdsOf = () => state.F.org.filter(v => /^[0-9a-f-]{36}$/i.test(v));

    // ---------- loading ----------
    async function load() {
        const q = new URLSearchParams({ days: VIEWS[state.view].days, page: state.page, pageSize: state.pageSize });
        if (state.from) q.set('from', state.from);
        if (state.factoryIds.length) q.set('factoryIds', state.factoryIds.join(','));
        if (lineIdsOf().length) q.set('lineIds', lineIdsOf().join(','));
        try {
            state.data = await api('GET', '/boards/line-level?' + q);
        } catch (e) { $('bd-wrap').innerHTML = `<div class="empty">Could not load the board (${esc(e.message)}).</div>`; return; }
        state.from = state.data.from.slice(0, 10);
        state.versions = {}; state.data.lines.forEach(l => state.versions[l.id] = l.version);
        render(); loadOrders();
        if (state.focus) { const el = document.querySelector(`[data-strip="${state.focus}"]`); el?.scrollIntoView({ block: 'center', inline: 'center' }); state.focus = null; }
    }
    async function loadOrders() {
        if (!state.panel) return;
        const q = new URLSearchParams({ tab: state.tab }); if (state.factoryIds.length) q.set('factoryIds', state.factoryIds.join(','));
        try { state.orders = await api('GET', '/boards/line-level/order-list?' + q); } catch { state.orders = []; }
        renderOrders();
    }

    // ---------- strip look: issue colour, TnA border, symbols, label ----------
    const issueOf = k => state.data.issues.find(i => i.key === k) || { bg: '#f4f4f5', label: k };
    const tnaOf = k => state.data.tnaIssues.find(i => i.key === k) || { color: '#94a3b8', label: k };
    const labelOf = s => state.labels.map(x => x === 'Order' ? s.orderKey : x === 'Buyer' ? s.buyer : x === 'Product Type' ? s.productType : x === 'Type of Order' ? s.type
        : `${MONTHS[+s.delivery.slice(5, 7) - 1]}-${s.delivery.slice(2, 4)}`).join(' · ') || s.orderKey;
    const passes = s => {
        const F = state.F, d = s.delivery.slice(0, 10);
        return (!F.order || s.orderKey.toLowerCase().includes(F.order.toLowerCase())) && (!F.buyer.length || F.buyer.includes(s.buyerId)) && (!F.style.length || F.style.includes(s.style))
            && (!F.otype.length || F.otype.includes(s.type)) && (!F.po.length || F.po.includes(s.po)) && (!F.delFrom || d >= F.delFrom) && (!F.delTo || d <= F.delTo)
            && (!F.tna.length || F.tna.includes(s.tna)) && (!F.issue.length || F.issue.includes(s.issue));
    };
    const sym = (s, c, t) => `<b title="${t}" style="color:${c};margin-right:3px">${s}</b>`;

    // ---------- render ----------
    function render() {
        const d = state.data, W = state.W, n = d.days, from = state.from, T = d.today.slice(0, 10);
        const months = []; // month header spans
        for (let i = 0; i < n; i++) { const m = add(from, i).slice(0, 7); if (!months.length || months[months.length - 1].m !== m) months.push({ m, c: 0 }); months[months.length - 1].c++; }
        let h = `<div class="bd" style="--w:${W}px;--n:${n}">`;
        h += `<div class="bd-row bd-head"><div class="bd-left bd-corner no-print"><button class="btn btn-sm btn-primary w-100 mb-1" data-nav="today">TODAY</button>
            <div class="d-flex justify-content-between gap-1"><button class="btn btn-sm btn-outline-secondary" data-nav="prev" aria-label="Earlier">‹</button><button class="btn btn-sm btn-outline-secondary" data-nav="zout" aria-label="Zoom out" title="Zoom out">−</button><button class="btn btn-sm btn-outline-secondary" data-nav="zin" aria-label="Zoom in" title="Zoom in">+</button><button class="btn btn-sm btn-outline-secondary" data-nav="next" aria-label="Later">›</button></div></div>
            <div class="bd-cells">${months.map(m => `<div class="bd-month" style="width:${m.c * W}px">${m.c * W > 50 ? new Date(m.m + '-01T00:00:00Z').toLocaleString('en', { month: 'short', year: 'numeric', timeZone: 'UTC' }) : ''}</div>`).join('')}</div></div>`;
        h += `<div class="bd-row bd-head"><div class="bd-left"></div><div class="bd-cells">${Array.from({ length: n }, (_, i) => { const day = add(from, i), sun = D(day).getUTCDay() === 0; return `<div class="bd-day${day === T ? ' today' : sun ? ' sun' : ''}" style="width:${W}px" title="${fmt(day)}">${W >= 22 ? wd(day) + '<br>' + (+day.slice(8)) : (D(day).getUTCDay() === 1 || day === T ? +day.slice(8) : '')}</div>`; }).join('')}</div></div>`;
        let fac = null;
        for (const l of d.lines) {
            if (l.factoryId !== fac) {
                fac = l.factoryId; const fl = d.factoryLoad[fac] || [];
                h += `<div class="bd-row bd-fac"><div class="bd-left"><a href="/Factories/Shift/${fac}" title="Factory shift & calendar"><b>${esc(l.factoryName)}</b></a><div class="small text-muted" style="font-size:10px">Machine capacity · load %</div></div>
                    <div class="bd-cells">${fl.map((x, i) => { const p = x.pct; const bg = p == null ? 'transparent' : p > 110 ? '#fecaca' : p > 100 ? '#fed7aa' : p >= 70 ? '#bbf7d0' : p > 0 ? '#e5e7eb' : 'transparent';
                        return `<div class="bd-load" style="width:${W}px;background:${bg}" title="${esc(l.factoryName)} · ${fmt(add(from, i))}\nCapacity ${Math.round(x.cap / 60)} h · Load ${Math.round(x.load / 60)} h${p != null ? ` · ${p}%` : ''}">${p != null && W >= 26 ? p + '%' : ''}</div>`; }).join('')}</div></div>`;
            }
            h += `<div class="bd-row"><div class="bd-left bd-line-left"><b class="bd-n" title="Number of strips">${l.stripCount}</b>
                <div class="flex-grow-1 text-center" style="min-width:0"><div class="small text-muted text-truncate" style="font-size:10px">${esc(l.factoryName)} · ${esc(l.floor)}</div><button class="btn btn-link btn-sm p-0" data-cal="${l.id}" title="Add / update working hours & workforce"><u>${esc(l.name)}</u></button></div>
                <b class="bd-ops" title="Number of operators">${l.defaultOperators}</b></div>`;
            h += `<div class="bd-cells bd-line" data-line="${l.id}" style="width:${n * W}px">`;
            l.working.forEach((w, i) => { if (!w) h += `<i class="off" style="left:${i * W}px;width:${W}px"></i>`; });
            l.cal.forEach((c, i) => {
                if (!c) return;
                if (c.hrs && l.working[i]) h += `<i class="cal-${c.hrs}" style="left:${i * W}px;width:${W}px" title="${c.hrs === 'ot' ? 'Overtime' : 'Reduced working time'}: ${+c.hours} h"></i>`;
                if (c.dot) h += `<i class="cal-dot ${c.dot}" style="left:${i * W + 2}px" title="${c.dot === 'zero' ? 'Operator count invalid (0)' : c.dot === 'inc' ? 'Operator count increased' : 'Operator count decreased'}: ${c.operators}"></i>`;
            });
            const ti = diff(T, from); if (ti >= 0 && ti < n) h += `<i class="tdy" style="left:${ti * W}px;width:${W}px"></i>`;
            for (const s of l.strips) {
                if (!passes(s)) continue;
                const left = diff(s.start.slice(0, 10), from) * W, width = (diff(s.end.slice(0, 10), s.start.slice(0, 10)) + 1) * W - 3;
                if (left + width < 0 || left > n * W) continue;
                const iss = issueOf(s.issue), tb = tnaOf(s.tna);
                const hit = state.search && $('searchPanel').classList.contains('d-none') && `${s.orderKey} ${s.style} ${s.po} ${s.buyer}`.toLowerCase().includes(state.search.toLowerCase());
                const cls = ['strip', 'iss', state.selected === s.id ? 'sel' : '', hit ? 'hit' : ''].join(' ');
                const tip = `${s.orderKey}\n${s.buyer} · ${s.style} · PO ${s.po}\n${num(s.qty)} pcs · ${fmt(s.start)} → ${fmt(s.end)}\nDelivery ${fmt(s.delivery)}\n${iss.label}${s.late ? ` — misses delivery by ${s.late} days` : ''}`
                    + `${s.tna !== 'none' ? `\nTnA: ${tb.label}` : ''}${s.beforePcd ? `\nPlanned before PCD (${fmt(s.pcd)})` : ''}${s.lc ? '\nLearning curve applied' : ''}${s.oplClosed ? '\nOPL closed' : ''}${s.note ? `\nNote: ${s.note}` : ''}`;
                const syms = (s.lc ? sym('↗', '#db2777', 'Learning curve applied') : '') + (s.oplClosed ? sym('⚑', '#16a34a', 'OPL closed') : '')
                    + (s.beforePcd ? '<span title="Planned before PCD" class="pcd-mark">!</span>' : '') + (s.progress ? sym(s.progress === 'done' ? '✓' : '◔', s.progress === 'done' ? '#16a34a' : '#b45309', 'Production progress') : '')
                    + (s.note ? sym('✎', '#334155', 'Note') : '');
                h += `<div class="${cls}" id="strip-${s.id}" data-strip="${s.id}" draggable="${canEdit && !s.inProduction}" style="left:${Math.max(0, left)}px;width:${Math.max(18, width + Math.min(0, left))}px;background:${iss.bg};color:${iss.fg || 'var(--ink, #18181b)'};border:${s.tna === 'none' ? 1.5 : 2.5}px solid ${tb.color}" title="${esc(tip)}">${syms}${esc(labelOf(s))} · ${num(s.qty)}</div>`;
            }
            h += `</div></div>`;
        }
        if (!d.lines.length) h += `<div class="empty">No lines to show. Add lines to a factory under Group Home → Factories.</div>`;
        $('bd-wrap').innerHTML = h + '</div>';
        const t = x => x ? new Date(/Z|[+-]\d\d:\d\d$/.test(x) ? x : x + 'Z').toLocaleString() : '--';   // server times are UTC
        $('bd-info').textContent = `Status: Refresh complete · Refresh time: ${t(d.lastSync)} · Recalibrated on actuals: ${t(d.lastRecalibrated)}${canEdit ? ' · Drag orders from the list onto a line; drag strips to move them; click a strip for actions.' : ' · View only.'}`;
        $('syncTime').textContent = t(d.lastSync); $('recalTime').textContent = t(d.lastRecalibrated);
        const pages = Math.max(1, Math.ceil(d.total / d.pageSize));
        $('pgTxt').textContent = `Page ${d.page} / ${pages}`; $('pgLines').textContent = ` · ${d.total} lines`; $('pgSize').value = d.pageSize;
        $('pgPrev').disabled = d.page <= 1; $('pgNext').disabled = d.page >= pages;
        const nF = LLFilter.count(state.F, FEMPTY);
        $('filterBtn').textContent = `⛛ Filter${nF ? ` (${nF})` : ''}`; $('filterBtn').className = `btn btn-sm ${nF ? 'btn-primary' : 'btn-outline-secondary'}`; $('filterClear').classList.toggle('d-none', !nF);
        $('lblBtn').textContent = `Label: ${state.labels.length === 1 ? state.labels[0] : state.labels.length + ' fields'}`;
        $('lblMenu').innerHTML = LBL.map(x => `<label class="d-flex gap-2 align-items-center small"><input type="checkbox" class="form-check-input" value="${x}" ${state.labels.includes(x) ? 'checked' : ''}/> ${x}</label>`).join('');
        $('legendPop').innerHTML = `<b>Order issue — strip colour</b>${d.issues.map(i => `<div class="d-flex gap-2 align-items-center small"><span class="lg-sw" style="background:${i.bg}"></span>${esc(i.label)}</div>`).join('')}
            <b>TnA issue — strip border</b>${d.tnaIssues.filter(i => i.key !== 'none').map(i => `<div class="d-flex gap-2 align-items-center small"><span class="lg-sw" style="border:2px solid ${i.color};background:#fff"></span>${esc(i.label)}</div>`).join('')}
            <b>Operational symbols</b>${[['↗', '#db2777', 'Learning curve applied'], ['⚑', '#16a34a', 'OPL closed'], ['!', '#9333ea', 'Planned before PCD'], ['◔', '#b45309', 'Production progress < 100%'], ['✓', '#16a34a', 'Production progress = 100%'], ['✎', '#334155', 'Note added']].map(([s, c, t]) => `<div class="d-flex gap-2 align-items-center small"><b style="color:${c};width:16px;text-align:center">${s}</b>${t}</div>`).join('')}
            <b>Line calendar</b>${[['#10b981', 'Operator count increased'], ['#f59e0b', 'Operator count decreased'], ['#ef4444', 'Operator count invalid (0)']].map(([c, t]) => `<div class="d-flex gap-2 align-items-center small"><span style="width:10px;height:10px;border-radius:5px;background:${c};margin:0 3px"></span>${t}</div>`).join('')}
            <div class="d-flex gap-2 align-items-center small"><span class="lg-sw cal-reduced"></span>Reduced working time</div><div class="d-flex gap-2 align-items-center small"><span class="lg-sw cal-ot"></span>Overtime</div><div class="d-flex gap-2 align-items-center small"><span class="lg-sw off-sw"></span>Non-working day</div>
            <div class="small text-muted">Factory row % = daily load ÷ capacity at default efficiency. Delayed = finishes after delivery − ${d.buffer} days.</div>`;
        $('bd-legendline').innerHTML = d.issues.map(i => `<span class="pill" style="background:${i.bg};color:${i.fg || 'var(--ink, #18181b)'}">${esc(i.label)}</span>`).join('') + '<span>Hatched = non-working day · Click a strip for actions · Shortcuts on a selected strip: O T N L M E P Z D · Esc closes the menu</span>';
        renderFactories(); $('bd-panel').classList.toggle('d-none', !state.panel);
    }

    function renderOrders() {
        const el = $('olList'), q = state.olQ.toLowerCase();
        const list = state.orders.filter(o => !q || `${o.orderKey} ${o.style} ${o.po}`.toLowerCase().includes(q));
        $('panelBtn').textContent = `Order list (${state.orders.length})`;
        el.innerHTML = list.map(o => `<div class="ol-item" draggable="${canEdit}" data-opl="${o.id}" style="--oc:hsl(${hueOf(o.buyer)} 80% 55%)">
            <div class="small d-flex justify-content-between"><b>${esc(o.orderKey)}</b><a class="small" href="/Orders/Details/${o.orderId}">details</a></div><div class="small text-muted">${esc(o.buyer)} · ${esc(o.factoryName)} · SMV ${+o.smv}</div>
            <div class="small">To plan: <b>${num(o.remaining)}</b> pcs · delivery ${fmt(o.deliveryDate)}</div></div>`).join('') || '<div class="small text-muted">Nothing left to plan here.</div>';
    }

    function renderFactories() {
        const f = state.data.factories;
        $('facBtn').textContent = !state.factoryIds.length ? '🏭 All factories' : `🏭 ${state.factoryIds.length} factor${state.factoryIds.length > 1 ? 'ies' : 'y'}`;
        $('facBtn').classList.toggle('btn-primary', !!state.factoryIds.length);
        $('facMenu').innerHTML = `<input class="form-control form-control-sm mb-1" id="facQ" placeholder="Search">` + f.map(x => `<label class="d-block small" data-fn="${esc(x.name.toLowerCase())}"><input type="checkbox" value="${x.id}" ${state.factoryIds.includes(x.id) ? 'checked' : ''}/> ${esc(x.name)}</label>`).join('')
            + `<div class="d-flex justify-content-between mt-2"><button class="btn btn-sm btn-link" id="facAll">All</button><button class="btn btn-sm btn-primary" id="facApply">Apply</button></div>`;
        $('facQ').oninput = e => $('facMenu').querySelectorAll('[data-fn]').forEach(x => x.classList.toggle('d-none', !x.dataset.fn.includes(e.target.value.toLowerCase())));
        $('facAll').onclick = () => $('facMenu').querySelectorAll('input[type=checkbox]').forEach(i => i.checked = false);
        $('facApply').onclick = () => { state.factoryIds = [...$('facMenu').querySelectorAll('input[type=checkbox]:checked')].map(i => i.value); localStorage.setItem('ll.board.fac', JSON.stringify(state.factoryIds)); state.page = 1; load(); };
    }

    // ---------- finding things ----------
    const findStrip = id => { for (const l of state.data.lines) { const s = l.strips.find(x => x.id === id); if (s) return { s, l }; } return null; };
    const lineById = id => state.data.lines.find(l => l.id === id);

    // ---------- running actions ----------
    async function run(fn, okMsg) {
        if (state.busy) return; state.busy = true;
        try {
            const r = await fn();
            toast(okMsg || r?.message || 'Done');
            (r?.warnings || []).filter(w => w.code === 'MISSES_DELIVERY').forEach(w => toast(`⚠ ${w.orderKey || 'A strip'} misses delivery by ${w.days} day(s)`, 'warn'));
            await load(); return r;
        } catch (e) {
            if (e.status === 409) { toast('Someone changed this line. The board was refreshed — please try again.', 'err'); await load(); }
            else toast(e.message || 'Something went wrong', 'err');
        } finally { state.busy = false; }
    }
    const V = () => state.versions;

    // ---------- drag & drop (PB-05) with live preview ----------
    let drag = null, ghost = null, previewTimer = null, lastKey = '';
    const dateAt = (cells, x) => add(state.from, Math.max(0, Math.min(state.data.days - 1, Math.floor((x - cells.getBoundingClientRect().left) / state.W))));
    const clearGhost = () => { ghost?.remove(); ghost = null; lastKey = ''; };

    root.addEventListener('dragstart', e => {
        const strip = e.target.closest?.('.strip'), item = e.target.closest?.('.ol-item');
        if (strip) drag = { kind: 'strip', id: strip.dataset.strip }; else if (item) drag = { kind: 'opl', id: item.dataset.opl }; else return;
        e.dataTransfer.setData('text/plain', drag.kind + ':' + drag.id); e.dataTransfer.effectAllowed = 'move'; hideMenu();
    });
    root.addEventListener('dragend', () => { drag = null; clearGhost(); });
    root.addEventListener('dragover', e => {
        const cells = e.target.closest?.('.bd-line'); if (!cells || !drag) return; e.preventDefault();
        overCells(cells, e.clientX);
    });
    function overCells(cells, clientX) {
        const date = dateAt(cells, clientX), lineId = cells.dataset.line, key = `${lineId}|${date}`;
        if (key === lastKey) return; lastKey = key; clearTimeout(previewTimer);
        previewTimer = setTimeout(async () => {
            try {
                const p = await api('POST', '/strips/preview', drag.kind === 'opl' ? { oplId: drag.id, lineId, startDate: date } : { stripId: drag.id, lineId, startDate: date });
                if (key !== lastKey) return;
                ghost?.remove(); ghost = document.createElement('div'); ghost.className = 'ghost' + (p.lateByDays ? ' late' : '');
                const left = diff(p.start.slice(0, 10), state.from) * state.W, width = (diff(p.end.slice(0, 10), p.start.slice(0, 10)) + 1) * state.W - 3;
                ghost.style.left = Math.max(0, left) + 'px'; ghost.style.width = Math.max(18, width) + 'px';
                ghost.textContent = `${fmt(p.start)} → ${fmt(p.end)} · ${p.days} working days${p.lateByDays ? ` · ⚠ misses delivery by ${p.lateByDays} d` : ''}`;
                cells.appendChild(ghost);
            } catch (err) { clearGhost(); }
        }, 120);
    }
    root.addEventListener('drop', e => {
        const cells = e.target.closest?.('.bd-line'); if (!cells || !drag) return; e.preventDefault();
        dropOn(cells, e.clientX);
    });
    function dropOn(cells, clientX) {
        const date = dateAt(cells, clientX), lineId = cells.dataset.line, d = drag; clearGhost(); drag = null; if (!d) return;
        if (d.kind === 'opl') run(() => api('POST', '/strips', { oplId: d.id, lineId, startDate: date, versions: V() }));
        else run(() => api('PATCH', '/strips/' + d.id, { lineId, startDate: date, versions: V() }));
    }

    // Touch / pen dragging: HTML5 drag-and-drop does not fire on touch screens, so pointer events drive the same preview + drop logic.
    let tp = null, noClick = false;
    root.addEventListener('pointerdown', e => {
        if (e.pointerType === 'mouse' || !canEdit) return;
        const strip = e.target.closest?.('.strip'), item = e.target.closest?.('.ol-item'), el = strip || item; if (!el) return;
        if (strip && strip.getAttribute('draggable') !== 'true') return;
        tp = { el, kind: strip ? 'strip' : 'opl', id: strip ? strip.dataset.strip : item.dataset.opl, x: e.clientX, y: e.clientY, pid: e.pointerId, active: false, fl: null };
    });
    const underFinger = (x, y) => document.elementFromPoint(x, y)?.closest?.('.bd-line');
    document.addEventListener('pointermove', e => {
        if (!tp || e.pointerId !== tp.pid) return;
        if (!tp.active) {
            if (Math.hypot(e.clientX - tp.x, e.clientY - tp.y) < 10) return;
            tp.active = true; drag = { kind: tp.kind, id: tp.id }; hideMenu();
            tp.fl = document.createElement('div'); tp.fl.className = 'touch-float'; tp.fl.textContent = (tp.el.textContent || '').trim().slice(0, 40); document.body.appendChild(tp.fl);
        }
        e.preventDefault();
        tp.fl.style.left = e.clientX + 'px'; tp.fl.style.top = e.clientY + 'px';
        const cells = underFinger(e.clientX, e.clientY); if (cells) overCells(cells, e.clientX); else clearGhost();
        const w = $('bd-wrap').getBoundingClientRect();   // scroll the board while the finger is near its edge
        if (e.clientX > w.right - 48) $('bd-wrap').scrollLeft += 16; else if (e.clientX < w.left + 130) $('bd-wrap').scrollLeft -= 16;
        if (e.clientY > w.bottom - 48) $('bd-wrap').scrollTop += 14; else if (e.clientY < w.top + 48) $('bd-wrap').scrollTop -= 14;
    }, { passive: false });
    const endTouch = (e, cancelled) => {
        if (!tp || e.pointerId !== tp.pid) return; const t = tp; tp = null;
        if (!t.active) return;
        t.fl?.remove(); noClick = true; setTimeout(() => { noClick = false; }, 60);
        const cells = cancelled ? null : underFinger(e.clientX, e.clientY);
        if (cells) dropOn(cells, e.clientX); else { drag = null; clearGhost(); }
    };
    document.addEventListener('pointerup', e => endTouch(e, false));
    document.addEventListener('pointercancel', e => endTouch(e, true));
    root.addEventListener('click', e => { if (noClick) { e.stopPropagation(); e.preventDefault(); } }, true);

    // ---------- strip menu (PB-07) ----------
    function hideMenu() { $('bd-menu').classList.add('d-none'); }
    root.addEventListener('click', e => {
        const cal = e.target.closest?.('[data-cal]'); if (cal) { hideMenu(); return calendarDialog(cal.dataset.cal); }
        const el = e.target.closest?.('.strip');
        if (!el) { hideMenu(); return; }
        state.selected = el.dataset.strip; document.querySelectorAll('.strip.sel').forEach(x => x.classList.remove('sel')); el.classList.add('sel');
        const f = findStrip(state.selected); if (!f) return;
        const items = [['numbers', 'Show planning numbers'], ['split', 'Split strip'], ['shift', 'Shift orders'], ['unload', 'Unload strip'], ['merge', 'Merge strips'], ['pull', 'Pull strips'], ['jit', 'JIT a strip'],
            ['order', 'Move to order details [O]'], ['tna', 'Move to TnA [T]'], ['note', 'Add a note [N]'], ['lc', 'Apply learning curve [L]'], ['progress', 'Show order status / progress'], ['material', 'Material in-house progress [M]'],
            ['eff-order', 'Edit order efficiency [E]'], ['eff-line', 'Edit product line efficiency [P]'], ['eff-over', 'Edit over-riding efficiency [Z]'], ['opl', 'Show OPL details [D]'], ['close', 'Close OPL'], ['cal', 'Add / update working hours & workforce']]
            .filter(([k]) => canEdit || ['numbers', 'order', 'tna', 'progress', 'material', 'opl'].includes(k));
        const m = $('bd-menu'); m.innerHTML = `<div class="h">Take actions</div>` + items.map(([k, l]) => `<button data-act="${k}">${l}</button>`).join('');
        m.style.left = Math.min(e.clientX, innerWidth - 270) + 'px'; m.style.top = Math.min(e.clientY, innerHeight - 440) + 'px'; m.classList.remove('d-none');
        e.stopPropagation();
    });
    $('bd-menu').addEventListener('click', e => { const b = e.target.closest('button[data-act]'); if (!b) return; hideMenu(); act(b.dataset.act, state.selected); });
    document.addEventListener('keydown', e => {
        if (!state.selected || /INPUT|SELECT|TEXTAREA/.test(e.target.tagName) || document.querySelector('.modal.show') || e.ctrlKey || e.metaKey || e.altKey) return;
        const map = { o: 'order', t: 'tna', n: 'note', l: 'lc', m: 'material', e: 'eff-order', p: 'eff-line', z: 'eff-over', d: 'opl' };
        const k = map[e.key.toLowerCase()]; if (k && (canEdit || ['order', 'tna', 'material', 'opl'].includes(k))) { e.preventDefault(); act(k, state.selected); }
    });

    // ---------- dialogs ----------
    const modal = new bootstrap.Modal($('dlg'));
    function dialog(title, bodyHtml, buttons = [], width) {
        $('dlgTitle').textContent = title; $('dlgBody').innerHTML = bodyHtml; document.querySelector('#dlg .modal-dialog').style.maxWidth = (width || 500) + 'px';
        const foot = $('dlgFoot'); foot.innerHTML = '';
        for (const b of [{ label: 'Close', cls: 'btn-outline-secondary' }, ...buttons]) {
            const el = document.createElement('button'); el.className = 'btn btn-sm ' + (b.cls || 'btn-primary'); el.textContent = b.label;
            el.onclick = async () => { if (b.onClick) { const ok = await b.onClick(); if (ok === false) return; } modal.hide(); }; foot.appendChild(el);
        }
        modal.show();
    }
    const field = (label, inner) => `<label class="d-block mb-2"><span class="small text-muted d-block">${label}</span>${inner}</label>`;
    const val = id => $('dlgBody').querySelector('#' + id);
    const kv = rows => `<div class="row g-2">${rows.map(([k, v]) => `<div class="col-6"><div class="small text-muted">${k}</div><b>${esc(v ?? '—')}</b></div>`).join('')}</div>`;
    const oplRows = o => [['Type of order', o.typeOfOrder], ['Buyer', o.buyer], ['PO', o.po], ['Style', o.style], ['OPL quantity', num(o.qty)], ['User OPL Id', o.userOplId], ['Product type', o.productType], ['SMV', o.smv], ['Delivery date', fmt(o.delivery)], ['Destination', o.destination], ['Factory', o.factory], ['Status', o.status]];

    async function act(kind, stripId) {
        const f = findStrip(stripId); if (!f) return; const { s, l } = f;
        const title = `${s.orderKey} · ${num(s.qty)} pcs`;
        try {
            switch (kind) {
                case 'order': return location.href = '/Orders/Details/' + s.orderId;
                case 'tna': return location.href = '/Orders/Details/' + s.orderId + '#tna';
                case 'numbers': {
                    const n = await api('GET', `/strips/${s.id}/planned-numbers`);
                    return dialog('Planned numbers — ' + title, `<div class="table-wrap" style="max-height:50vh"><table class="table table-sm mb-0"><thead><tr><th>Date</th><th class="text-end">Planned qty</th><th class="text-end">Efficiency %</th><th class="text-end">Actual</th></tr></thead><tbody>${n.days.map(d => `<tr><td>${fmt(d.date)}</td><td class="text-end">${num(d.qty)}</td><td class="text-end">${+d.eff}</td><td class="text-end">${d.actual ?? ''}</td></tr>`).join('') || '<tr><td colspan="4" class="empty">No days</td></tr>'}</tbody></table></div>`, [], 640);
                }
                case 'opl': { const o = await api('GET', `/opls/${s.oplId}/details`); return dialog('OPL details', kv(oplRows(o))); }
                case 'progress': {
                    const p = await api('GET', `/opls/${s.oplId}/progress`);
                    return dialog('Order progress', kv(oplRows(p.opl).slice(0, 8)) + `<table class="table table-sm mt-3 mb-0"><thead><tr><th>Department</th><th class="text-end">Quantity</th><th class="text-end">Actual</th><th class="text-end">Planned to date</th></tr></thead><tbody><tr><td>${p.department}</td><td class="text-end">${num(p.opl.qty)}</td><td class="text-end">${num(p.produced)}</td><td class="text-end">${num(p.plannedToDate)}</td></tr></tbody></table>`, [], 620);
                }
                case 'material': {
                    const m = await api('GET', `/orders/${s.orderId}/materials`);
                    return dialog('Material in-house progress', `<table class="table table-sm mb-0"><thead><tr><th>Article</th><th>Code</th><th class="text-end">Required</th><th>BOM UoM</th><th class="text-end">In-house</th><th class="text-end">%</th><th>Supplier</th></tr></thead><tbody>${m.map(x => `<tr><td>${esc(x.articleName)}</td><td>${esc(x.articleCode)}</td><td class="text-end">${num(x.requiredQty)}</td><td>${esc(x.bomUom)}</td><td class="text-end">${num(x.inhouseQty)}</td><td class="text-end">${x.pct}</td><td>${esc(x.supplier)}</td></tr>`).join('') || '<tr><td colspan="7" class="empty">No material data yet — it arrives with the ERP/BOM integration.</td></tr>'}</tbody></table>`, [], 760);
                }
                case 'split': {
                    const same = state.data.lines.filter(x => x.factoryId === l.factoryId && x.id !== l.id);
                    return dialog('Split strip', `<div class="small text-muted mb-2">This strip has ${num(s.qty)} pcs.</div>${field('Quantity for the first part', `<input id="q" type="number" min="1" max="${s.qty - 1}" class="form-control form-control-sm">`)}${field('Move the second part to', `<select id="t" class="form-select form-select-sm"><option value="">Same line (after the first part)</option>${same.map(x => `<option value="${x.id}">${esc(x.name)}</option>`).join('')}</select>`)}`,
                        [{ label: 'Split', onClick: () => { const q = +val('q').value, t = val('t').value || null; if (!q || q < 1 || q >= s.qty) { toast(`First part must be between 1 and ${s.qty - 1}`, 'err'); return false; } run(() => api('POST', `/strips/${s.id}/split`, { firstQty: q, targetLineId: t, versions: V() })); } }]);
                }
                case 'shift': return dialog('Shift orders', `<div class="small text-muted mb-2">Shifts this strip and every later strip on the line.</div>${field('Days', '<input id="d" type="number" min="1" max="365" class="form-control form-control-sm" value="1">')}${field('Direction', '<select id="r" class="form-select form-select-sm"><option value="fwd">Forward (later)</option><option value="back">Back (earlier)</option></select>')}`,
                    [{ label: 'Shift', onClick: () => { const d = +val('d').value; if (!d) { toast('Enter a number of days', 'err'); return false; } run(() => api('POST', `/strips/${s.id}/shift`, { days: d, direction: val('r').value, versions: V() })); } }]);
                case 'unload': return dialog('Unload strip', `<div class="small text-muted mb-2">Unloaded quantity goes back to the order list.</div>${field('Quantity to unload (empty = the whole strip)', `<input id="q" type="number" min="1" max="${s.qty}" class="form-control form-control-sm">`)}`,
                    [{ label: 'Unload', cls: 'btn-danger', onClick: () => { const q = val('q').value ? +val('q').value : null; run(() => api('POST', `/strips/${s.id}/unload`, { qty: q, versions: V() })); } }]);
                case 'merge': if (confirm('Merge this strip with the other strips of the same order on this line?')) run(() => api('POST', '/strips/merge', { stripIds: [s.id], versions: V() })); return;
                case 'pull': if (confirm(`Close the gaps on ${l.name}? Later strips move up to start right after the previous one.`)) run(() => api('POST', `/lines/${l.id}/pull`, { versions: V() })); return;
                case 'jit': if (confirm('Re-schedule this strip to finish just in time for delivery?')) run(() => api('POST', `/strips/${s.id}/jit`, { versions: V() })); return;
                case 'note': return dialog('Add a note', field('Note', `<textarea id="n" class="form-control form-control-sm" rows="3" maxlength="1000">${esc(s.note)}</textarea>`), [{ label: 'Save', onClick: () => { run(() => api('PATCH', `/strips/${s.id}/note`, { note: val('n').value, versions: V() })); } }]);
                case 'lc': {
                    if (!state.curves.length) state.curves = await api('GET', '/learning-curves');
                    return dialog('Apply learning curve', `<div class="small text-muted mb-2">Day numbers count from the strip's first working day. Takes effect from tomorrow.</div>${field('Curve', `<select id="c" class="form-select form-select-sm"><option value="">None</option>${state.curves.map(c => `<option value="${c.id}" ${s.learningCurveId === c.id ? 'selected' : ''}>${esc(c.name)} (${c.days.join(', ')})</option>`).join('')}</select>`)}`,
                        [{ label: 'Apply', onClick: () => { run(() => api('POST', `/strips/${s.id}/learning-curve`, { learningCurveId: val('c').value || null, versions: V() })); } }]);
                }
                case 'eff-order': return effDialog('Order efficiency', s, 'order', 'Applies to the whole order (OPL) or just this strip. Takes effect from tomorrow.');
                case 'eff-over': return effDialog('Over-riding factor', s, 'override', 'Highest priority in the efficiency order. Takes effect from tomorrow.');
                case 'eff-line': {
                    return dialog('Product line efficiency', `<div class="small text-muted mb-2">${esc(l.name)} for this product type. Takes effect from tomorrow.</div>${field('Efficiency %', '<input id="v" type="number" min="1" max="150" step="0.1" class="form-control form-control-sm">')}`,
                        [{ label: 'Reset to factory default', cls: 'btn-outline-danger', onClick: () => { run(() => api('PUT', `/lines/${l.id}/product-efficiency/${s.productTypeId}`, { kind: 'line', value: null, versions: V() }), 'Reset'); } },
                         { label: 'Save', onClick: () => { const v = +val('v').value; if (!v) { toast('Enter an efficiency %', 'err'); return false; } run(() => api('PUT', `/lines/${l.id}/product-efficiency/${s.productTypeId}`, { kind: 'line', value: v, versions: V() }), 'Saved'); } }]);
                }
                case 'close': return dialog('Close OPL?', `<p>This order planning line stops being planned. Its unplanned quantity is reported as short.</p>`, [{ label: 'Close OPL', cls: 'btn-danger', onClick: () => { run(async () => { const r = await api('POST', `/opls/${s.oplId}/close`); return { message: `OPL closed${r.shortQty ? ` — ${num(r.shortQty)} pcs reported short` : ''}.` }; }); } }]);
                case 'cal': return calendarDialog(l.id);
            }
        } catch (e) { toast(e.message, 'err'); }
    }

    function effDialog(title, s, kind, help) {
        const cur = kind === 'order' ? s.efficiencyOverride : s.overridingFactor;
        dialog(title, `<div class="small text-muted mb-2">${help}</div>${field('Scope', '<select id="sc" class="form-select form-select-sm"><option value="strip">This strip only</option><option value="opl">Whole order (all its strips)</option></select>')}${field('Efficiency %', `<input id="v" type="number" min="1" max="150" step="0.1" class="form-control form-control-sm" placeholder="${cur ?? ''}">`)}`,
            [{ label: 'Reset', cls: 'btn-outline-danger', onClick: () => send(null) }, { label: 'Save', onClick: () => { const v = +val('v').value; if (!v) { toast('Enter an efficiency %', 'err'); return false; } send(v); } }]);
        function send(v) { const url = val('sc').value === 'opl' ? `/opls/${s.oplId}/efficiency` : `/strips/${s.id}/efficiency`; run(() => api('PATCH', url, { kind, value: v, versions: V() })); }
    }

    // PB-09: working hours & workforce for a date range
    async function calendarDialog(lineId) {
        const l = lineById(lineId), T = state.data.today.slice(0, 10), from = add(T, 1), to = add(T, 14);
        let rows = []; try { rows = await api('GET', `/lines/${lineId}/calendar?from=${from}&to=${to}`); } catch (e) { return toast(e.message, 'err'); }
        const view = rows.map(r => `<tr class="${r.isWorking ? '' : 'text-muted'}"><td>${wd(r.date)} ${fmt(r.date).slice(0, 5)}</td><td>${+r.hours}</td><td>${r.operators}</td><td>${r.isHoliday ? 'Holiday' : r.isWorking ? '' : 'Off'}${r.isOverride ? ' ✎' : ''}</td></tr>`).join('');
        dialog(`${l.name} — hours & workforce`, `<div class="small text-muted mb-2">Changes apply from tomorrow and re-flow the strips; past days are history.</div>
            <div class="row g-2">${[['cf', 'From', 'date', from], ['ct', 'To', 'date', add(T, 7)]].map(([id, lb, t, v]) => `<div class="col-6">${field(lb, `<input id="${id}" type="${t}" min="${from}" value="${v}" class="form-control form-control-sm">`)}</div>`).join('')}
            ${[['ch', 'Hours (0–24)', '0.5'], ['co', 'Operators', '1'], ['cq', 'Quality inspectors', '1'], ['ci', 'Ironmen', '1'], ['cp', 'Helpers', '1']].map(([id, lb, st]) => `<div class="col-6">${field(lb, `<input id="${id}" type="number" min="0" step="${st}" class="form-control form-control-sm" placeholder="unchanged">`)}</div>`).join('')}</div>
            <label class="d-block small"><input type="checkbox" id="cnw"> Include non-working days</label><label class="d-block small"><input type="checkbox" id="chol"> Include holidays</label>
            <label class="d-block small"><input type="checkbox" id="crh"> Reset hours to the weekly default</label><label class="d-block small"><input type="checkbox" id="cro"> Reset operators to the line default</label><label class="d-block small text-danger"><input type="checkbox" id="cra"> Remove all overrides in this range</label>
            <div class="small text-muted mt-3">Next 14 days (hours · operators)</div><div class="table-wrap" style="max-height:200px"><table class="table table-sm mb-0"><tbody>${view}</tbody></table></div>`,
            canEdit ? [{ label: 'Apply', onClick: () => {
                const n = id => val(id).value === '' ? null : +val(id).value;
                const body = { from: val('cf').value, to: val('ct').value, hours: n('ch'), operators: n('co'), qualityInspectors: n('cq'), ironmen: n('ci'), helpers: n('cp'), includeNonWorking: val('cnw').checked, includeHolidays: val('chol').checked,
                    resetHours: val('crh').checked, resetOperators: val('cro').checked, resetAll: val('cra').checked, versions: V() };
                run(() => api('PUT', `/lines/${lineId}/calendar`, body));
            } }] : [], 560);
    }

    // ---------- toolbar ----------
    root.addEventListener('click', e => {
        const b = e.target.closest('[data-nav]'); if (!b) return; e.stopPropagation();
        const v = VIEWS[state.view];
        if (b.dataset.nav === 'today') { state.from = add(state.data.today.slice(0, 10), -v.back); load(); }
        if (b.dataset.nav === 'prev') { state.from = add(state.from, -v.step); load(); }
        if (b.dataset.nav === 'next') { state.from = add(state.from, v.step); load(); }
        if (b.dataset.nav === 'zin') { state.W = Math.min(90, state.W + 6); render(); }
        if (b.dataset.nav === 'zout') { state.W = Math.max(8, state.W - 6); render(); }
    }, true);
    $('tlView').value = state.view;
    $('tlView').onchange = e => { state.view = e.target.value; state.W = VIEWS[state.view].W; localStorage.setItem('ll.board.view', state.view); load(); };
    $('pgSize').value = state.pageSize;
    $('pgSize').onchange = e => { state.pageSize = +e.target.value; localStorage.setItem('ll.board.ps', state.pageSize); state.page = 1; load(); };
    $('pgPrev').onclick = () => { state.page--; load(); }; $('pgNext').onclick = () => { state.page++; load(); };
    $('lblMenu').addEventListener('change', () => {
        const on = [...$('lblMenu').querySelectorAll('input:checked')].map(i => i.value);
        state.labels = LBL.filter(x => on.includes(x)); localStorage.setItem('ll.board.lbl', JSON.stringify(state.labels)); render();
    });
    $('legendBtn').onclick = e => { e.stopPropagation(); $('legendPop').classList.toggle('d-none'); };
    document.addEventListener('click', e => { if (!e.target.closest('#legendPop')) $('legendPop').classList.add('d-none'); });

    // filter dialog: org hierarchy (factory › floor › line), order attributes, delivery, TnA / order issues
    const uniq = a => [...new Set(a.filter(x => x != null && x !== ''))].sort();
    $('filterBtn').onclick = () => {
        const st = state.data.lines.flatMap(l => l.strips);
        const buyers = [...new Map(st.map(s => [s.buyerId, s.buyer])).entries()].sort((a, b) => a[1].localeCompare(b[1])).map(([value, label]) => ({ value, label }));
        LLFilter.open({
            value: state.F, empty: FEMPTY, onApply: v => { const linesChanged = JSON.stringify(v.org) !== JSON.stringify(state.F.org); state.F = v; if (linesChanged) { state.page = 1; load(); } else render(); },
            defs: [
                { k: 'org', label: 'Org hierarchy', type: 'tree', tree: state.data.org },
                { k: 'order', label: 'Order Id', type: 'text' },
                { k: 'buyer', label: 'Buyer', type: 'multi', options: buyers },
                { k: 'style', label: 'Style', type: 'multi', options: uniq(st.map(s => s.style)).map(x => ({ value: x, label: x })) },
                { k: 'otype', label: 'Type of order', type: 'multi', options: uniq(st.map(s => s.type)).map(x => ({ value: x, label: x })) },
                { k: 'po', label: 'PO', type: 'multi', options: uniq(st.map(s => s.po)).map(x => ({ value: x, label: x })) },
                { k: 'del', label: 'Delivery date', type: 'date' },
                { k: 'tna', label: 'TnA issues', type: 'multi', options: state.data.tnaIssues.map(i => ({ value: i.key, label: i.label, swatch: '#fff', border: i.color })) },
                { k: 'issue', label: 'Order issues', type: 'multi', options: state.data.issues.map(i => ({ value: i.key, label: i.label, swatch: i.bg })) },
            ],
        });
    };
    $('filterClear').onclick = () => { const reload = state.F.org.length > 0; state.F = JSON.parse(JSON.stringify(FEMPTY)); if (reload) load(); else render(); };

    $('exportBtn').onclick = () => {
        const q = new URLSearchParams(), F = state.F;
        if (state.factoryIds.length) q.set('factoryIds', state.factoryIds.join(','));
        if (lineIdsOf().length) q.set('lineIds', lineIdsOf().join(','));
        if (F.order) q.set('order', F.order); if (F.delFrom) q.set('delFrom', F.delFrom); if (F.delTo) q.set('delTo', F.delTo);
        for (const k of ['buyer', 'style', 'otype', 'po', 'tna', 'issue']) F[k].forEach(v => q.append(k, v));
        location.href = '/api/v1/boards/line-level/export?' + q;
    };

    // search: across the whole plan, jump to the strip
    let st;
    const searchOn = on => { $('searchPanel').classList.toggle('d-none', !on); $('searchBtn').className = `btn btn-sm ${on ? 'btn-primary' : 'btn-outline-secondary'}`; };
    $('searchBtn').onclick = () => { searchOn($('searchPanel').classList.contains('d-none')); $('search').focus(); };
    $('sClose').onclick = () => { $('search').value = ''; state.search = ''; $('sResults').innerHTML = ''; $('sCount').textContent = ''; searchOn(false); render(); };
    const doSearch = () => {
        clearTimeout(st); st = setTimeout(async () => {
            state.search = $('search').value.trim();
            if (!state.search) { $('sResults').innerHTML = ''; $('sCount').textContent = ''; return; }
            const r = await api('GET', `/boards/line-level/search?field=${$('sField').value}&q=${encodeURIComponent(state.search)}`).catch(() => []);
            $('sCount').textContent = `${r.length} results`;
            $('sResults').innerHTML = r.map(x => `<button class="btn btn-sm btn-light text-start" data-go="${x.id}" data-fac="${x.factoryId}" data-start="${x.start}"><b>${esc(x.orderKey)}</b> · ${esc(x.factoryName)} ${esc(x.lineName)} · ${num(x.qty)} pcs · ${fmt(x.start)} → ${fmt(x.end)}</button>`).join('');
        }, 250);
    };
    $('search').oninput = doSearch; $('sField').onchange = doSearch;
    $('sResults').onclick = e => {
        const b = e.target.closest('[data-go]'); if (!b) return;
        if (state.factoryIds.length && !state.factoryIds.includes(b.dataset.fac)) state.factoryIds = [...state.factoryIds, b.dataset.fac];
        state.from = add(b.dataset.start.slice(0, 10), -3); state.selected = state.focus = b.dataset.go; state.page = 1; load();
    };

    $('panelBtn').onclick = () => { state.panel = !state.panel; localStorage.setItem('ll.board.panel', state.panel ? '1' : '0'); $('bd-panel').classList.toggle('d-none', !state.panel); if (state.panel) loadOrders(); };
    $('panelClose').onclick = () => $('panelBtn').click();
    $('olQ').oninput = e => { state.olQ = e.target.value; renderOrders(); };
    document.querySelectorAll('#olTabs [data-tab]').forEach(a => a.onclick = e => { e.preventDefault(); state.tab = a.dataset.tab; document.querySelectorAll('#olTabs .nav-link').forEach(x => x.classList.toggle('active', x === a)); loadOrders(); });
    $('tasksBtn').onclick = async () => {
        const t = await api('GET', '/tasks').catch(() => []);
        dialog('Task manager', `<div class="table-wrap" style="max-height:55vh"><table class="table table-sm mb-0"><thead><tr><th>Task</th><th>Action</th><th>Started</th><th>Completed</th><th>Status</th></tr></thead><tbody>${t.map(x => `<tr><td>${esc(x.name)}</td><td>${esc(x.action)}</td><td>${x.started ? new Date(x.started).toLocaleString() : ''}</td><td>${x.completed ? new Date(x.completed).toLocaleString() : '--'}</td><td><span class="chip">${esc(x.status)}</span></td></tr>`).join('') || '<tr><td colspan="5" class="empty">No tasks yet.</td></tr>'}</tbody></table></div>`, [], 820);
    };
    $('syncBtn').onclick = () => {
        if (!canEdit) return toast('You do not have permission to sync the board.', 'err');
        run(() => api('POST', '/boards/sync'));
    };
    $('recalBtn').onclick = () => {
        if (!canEdit) return toast('You do not have permission to recalibrate.', 'err');
        if (confirm('Recalibrate on actuals? Past planned output is replaced by produced quantities and the remaining quantity is re-planned from today.')) run(async () => {
            const r = await api('POST', '/boards/recalibrate'); return { message: r.message };
        });
    };
    document.addEventListener('click', e => { if (!e.target.closest('#bd-menu') && !e.target.closest('.strip')) hideMenu(); });
    document.addEventListener('keydown', e => { if (e.key === 'Escape') hideMenu(); });
    if (!canEdit) { $('recalBtn').classList.add('disabled'); $('syncBtn').classList.add('disabled'); }
    load();
})();
