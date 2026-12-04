// Process boards (OR-11): capacity board, planning board and order view for cutting / embroidery / washing / finishing.
// Process strips are derived from the sewing plan (sewing days shifted by the process offset); planners can move them to another
// resource of the same factory or shift them by days — saved as an override, "Reset to plan" removes it.
(() => {
    const C = JSON.parse(document.getElementById('pbCfg').textContent);
    const esc = LLFilter.esc, $ = id => document.getElementById(id);
    const rvt = document.querySelector('meta[name=rvt]').content;
    const D = s => new Date(s.slice(0, 10) + 'T00:00:00Z');
    const iso = d => d.toISOString().slice(0, 10);
    const add = (s, n) => { const d = D(s); d.setUTCDate(d.getUTCDate() + n); return iso(d); };
    const diff = (a, b) => Math.round((D(a) - D(b)) / 864e5);
    const fmt = s => s ? s.slice(8, 10) + '-' + s.slice(5, 7) + '-' + s.slice(0, 4) : '--';
    const num = n => Number(n).toLocaleString();
    const today = iso(new Date());
    const monday = s => add(s, -((D(s).getUTCDay() + 6) % 7));
    const firstOfMonth = s => s.slice(0, 8) + '01';
    const addM = (s, n) => { const d = D(firstOfMonth(s)); d.setUTCMonth(d.getUTCMonth() + n); return iso(d); };
    const PAL = ['#bfdbfe', '#fde68a', '#bbf7d0', '#fbcfe8', '#ddd6fe', '#fed7aa', '#a5f3fc', '#e9d5ff', '#fecaca', '#d9f99d', '#c7d2fe', '#99f6e4'];
    const pal = k => { let h = 0; for (const c of String(k)) h = (h * 31 + c.charCodeAt(0)) | 0; return PAL[Math.abs(h) % PAL.length]; };
    const HL = { under: ['Under loaded', '#a1a1aa', '#18181b'], uniform: ['Uniformly loaded', '#16a34a', '#fff'], over: ['Overloaded', '#f59e0b', '#18181b'], high: ['Highly overloaded', '#ef4444', '#fff'],
        none: ['No capacity', 'repeating-linear-gradient(135deg,#f4f4f5 0,#f4f4f5 6px,#fff 6px,#fff 12px)', '#71717a'] };
    const EMPTY = { fac: [], buyer: [], order: '' };
    const st = { tab: ['CAPACITY BOARD', 'PLANNING BOARD', 'ORDER VIEW'].includes(C.tab) ? C.tab : 'CAPACITY BOARD', proc: C.processes.some(p => p.name === C.process) ? C.process : '',
        view: 'Weekly', a: add(today, -7), wk: monday(today), labels: ['Order'], F: { ...EMPTY }, open: new Set(), page: 1, refreshedAt: new Date(), data: null };
    const def = () => C.processes.find(p => p.name === st.proc);
    const W = () => st.view === 'Weekly' ? 30 : 12, DAYS = () => st.view === 'Weekly' ? 56 : 150, STEP = () => st.view === 'Weekly' ? 14 : 30;

    function toast(msg, kind = 'ok') { const el = document.createElement('div'); el.className = 'alert shadow alert-' + (kind === 'ok' ? 'success' : 'danger'); el.textContent = msg; $('bd-toast').appendChild(el); setTimeout(() => el.remove(), 4000); }
    async function api(method, url, body) {
        const r = await fetch('/api/v1' + url, { method, headers: { 'Content-Type': 'application/json', RequestVerificationToken: rvt }, body: body === undefined ? undefined : JSON.stringify(body) });
        let d = null; try { d = await r.json(); } catch { }
        if (!r.ok) throw new Error(d?.message || 'Request failed'); return d;
    }
    const filterQs = () => { const q = new URLSearchParams(); if (st.F.fac.length) q.set('factoryIds', st.F.fac.join(',')); if (st.F.buyer.length) q.set('buyerIds', st.F.buyer.join(',')); if (st.F.order) q.set('order', st.F.order); return q; };

    // ---------- loading ----------
    async function load() {
        renderBar();
        if (st.tab !== 'ORDER VIEW' && !st.proc) { renderPick(); return; }
        $('pbBody').innerHTML = '<div class="empty">Loading…</div>';
        try {
            const q = filterQs();
            if (st.tab === 'ORDER VIEW') { q.set('from', st.a); q.set('days', DAYS()); q.set('page', st.page); st.data = await api('GET', '/process-boards/orders?' + q); renderOrders(); }
            else if (st.tab === 'PLANNING BOARD') { q.set('from', st.a); q.set('days', DAYS()); st.data = await api('GET', `/process-boards/${st.proc}?` + q); renderPlanning(); }
            else { const cols = capCols(); q.set('from', cols[0].from); q.set('days', diff(add(cols[cols.length - 1].from, cols[cols.length - 1].days), cols[0].from)); st.data = await api('GET', `/process-boards/${st.proc}?` + q); renderCapacity(cols); }
        } catch (e) { $('pbBody').innerHTML = `<div class="empty">Could not load the board (${esc(e.message)}).</div>`; }
    }

    function renderBar() {
        document.querySelectorAll('#pbTabs [data-tab]').forEach(a => a.classList.toggle('active', a.dataset.tab === st.tab));
        $('pbProc').innerHTML = '<option value="">Select Process</option>' + C.processes.map(p => `<option ${p.name === st.proc ? 'selected' : ''}>${esc(p.name)}</option>`).join('');
        const ov = st.tab === 'ORDER VIEW', pl = st.tab === 'PLANNING BOARD', d = def();
        $('pbProc').classList.toggle('d-none', ov);
        $('pbInfo').textContent = !ov && d ? `${d.perFactory} × ${d.resource.toLowerCase()} per factory · ${num(d.capacityPcs)} pcs/day each · runs ${Math.abs(d.offset)} day(s) ${d.offset < 0 ? 'before' : 'after'} sewing${d.productTypes ? ` · only ${d.productTypes.join(', ')}` : ''}` : '';
        $('pbStatus').classList.toggle('d-none', !pl || !d); $('pbRefresh').classList.toggle('d-none', !pl || !d);
        $('pbStatus').innerHTML = `Status: <b>Refresh complete</b> · ${st.refreshedAt.toLocaleString()}`;
        $('pbLblWrap').classList.toggle('d-none', !pl || !d); $('pbOrderQ').classList.toggle('d-none', !ov);
        $('pbFilter').classList.toggle('d-none', ov || !d);
        const nF = LLFilter.count(st.F, EMPTY);
        $('pbFilter').textContent = `⛛ Filter${nF ? ` (${nF})` : ''}`; $('pbFilter').className = `btn btn-sm ${nF ? 'btn-primary' : 'btn-outline-secondary'}${ov || !d ? ' d-none' : ''}`;
        $('pbClear').classList.toggle('d-none', !nF || ov);
        $('pbLblBtn').textContent = `Label: ${st.labels.join(', ') || 'Order'}`;
        $('pbLblMenu').innerHTML = ['Order', 'Buyer', 'Product Type'].map(x => `<label class="d-flex gap-2 align-items-center small"><input type="checkbox" class="form-check-input" value="${x}" ${st.labels.includes(x) ? 'checked' : ''}/> ${x}</label>`).join('');
        $('pbView').value = st.view; $('pbPager').innerHTML = ''; $('pbLegend').innerHTML = '';
    }
    function renderPick() {
        $('pbBody').innerHTML = `<div class="card-lite text-center py-5" style="border-style:dashed"><b>Select a process to load the board</b>
            <div class="d-flex gap-2 justify-content-center flex-wrap my-3">${C.processes.map(p => `<button class="btn btn-outline-primary" data-pick="${esc(p.name)}">${esc(p.name)}</button>`).join('')}</div>
            <div class="small text-muted mx-auto" style="max-width:520px">Process loads are derived from the sewing plan on the Line Level Board. Move a process strip (drag, or click it) to change its resource or dates.</div></div>`;
    }

    // ---------- shared timeline header ----------
    function header(leftHtml, w, days) {
        const dates = Array.from({ length: days }, (_, i) => add(st.a, i)); const months = [];
        dates.forEach(d => { const k = d.slice(0, 7), l = months[months.length - 1]; l && l.k === k ? l.n++ : months.push({ k, n: 1 }); });
        return `<div class="pb-corner">${leftHtml}</div>`
            + months.map(m => `<div class="pb-month" style="grid-column:span ${m.n}">${m.n * w > 50 ? new Date(m.k + '-01T00:00:00Z').toLocaleString('en', { month: 'short', year: 'numeric', timeZone: 'UTC' }) : ''}</div>`).join('')
            + dates.map(d => `<div class="pb-head${d === today ? ' today' : ''}" style="top:22px" title="${fmt(d)}">${st.view === 'Weekly' ? `${D(d).toLocaleString('en', { weekday: 'short', timeZone: 'UTC' }).slice(0, 2)}<br>${+d.slice(8)}` : (D(d).getUTCDay() === 1 || d === today ? +d.slice(8) : '')}</div>`).join('');
    }
    const navBtns = () => `<button class="btn btn-sm btn-outline-secondary" data-nav="-1" aria-label="Earlier">‹</button><button class="btn btn-sm btn-primary" data-nav="0">TODAY</button><button class="btn btn-sm btn-outline-secondary" data-nav="1" aria-label="Later">›</button>`;

    // ---------- planning board ----------
    const labelOf = it => st.labels.map(x => x === 'Order' ? it.orderKey : x === 'Buyer' ? it.buyer : it.productType).join(' · ') || it.orderKey;
    const colorOf = it => st.labels[0] === 'Buyer' ? pal(it.buyerId) : st.labels[0] === 'Product Type' ? pal(it.productType) : def().color;
    function renderPlanning() {
        const d = st.data, w = W(), n = d.days;
        let h = `<div class="bd-wrap" style="max-height:72vh"><div class="pb-grid" style="grid-template-columns:200px repeat(${n}, ${w}px)">` + header(navBtns(), w, n);
        for (const f of d.factories) {
            h += `<div class="pb-left pb-fac"><b>${esc(f.name)}</b></div><div class="pb-fac" style="grid-column:span ${n};border-bottom:1px solid var(--line)"></div>`;
            for (const r of f.resources) {
                const its = d.items.filter(i => i.factoryId === f.id && i.resourceNo === r.no).sort((x, y) => x.start.localeCompare(y.start)), lanes = [];
                its.forEach(i => { let k = lanes.findIndex(e => e < i.start.slice(0, 10)); if (k < 0) k = lanes.push(i.end.slice(0, 10)) - 1; else lanes[k] = i.end.slice(0, 10); i._lane = k; });
                const hgt = Math.max(46, lanes.length * 28 + 12);
                h += `<div class="pb-left" style="height:${hgt}px"><b class="small">${esc(r.name)}</b><div class="small text-muted" style="font-size:10px">${its.length} orders · ${num(d.capacityPcs)} pcs/day</div></div>
                    <div style="grid-column:span ${n};position:relative;display:grid;grid-template-columns:repeat(${n}, ${w}px);height:${hgt}px">`;
                for (let i = 0; i < n; i++) {
                    const dt = add(st.a, i), cp = f.capacity[i], ld = its.reduce((s, it) => s + (it.days.find(x => x.date.slice(0, 10) === dt)?.qty || 0), 0);
                    h += `<div class="pb-day${cp ? '' : ' off'}${dt === today ? ' today' : ''}${ld > cp && cp ? ' over' : ''}" data-drop="${f.id}|${r.no}|${dt}" title="${esc(r.name)} · ${fmt(dt)}\nLoad ${num(ld)} / ${num(cp)} pcs"></div>`;
                }
                for (const it of its) {
                    const x0 = diff(it.start, st.a) * w, wd = (diff(it.end, it.start) + 1) * w - 3; if (x0 + wd < 0 || x0 > n * w) continue;
                    const border = it.late ? '2px solid var(--bad, #ef4444)' : it.shift ? '2px solid #7c3aed' : '1.5px solid #94a3b8';
                    h += `<div class="pb-strip" draggable="${C.canEdit}" data-item="${esc(it.key)}" style="left:${Math.max(0, x0) + 1}px;width:${Math.max(18, wd + Math.min(0, x0))}px;top:${6 + it._lane * 28}px;background:${colorOf(it)};border:${border}"
                        title="${esc(`${it.orderKey}\n${it.buyer} · ${it.productType}\n${num(it.qty)} pcs · ${fmt(it.start)} → ${fmt(it.end)}\nDelivery ${fmt(it.delivery)}${it.late ? '\n⚠ after delivery date' : ''}${it.shift ? `\nMoved ${it.shift > 0 ? '+' : ''}${it.shift} days from plan` : ''}`)}">${it.late ? '⚠ ' : ''}${it.shift ? '↔ ' : ''}${esc(labelOf(it))} · ${num(it.qty)}</div>`;
                }
                h += '</div>';
            }
        }
        h += '</div></div>';
        if (!d.factories.length) h = '<div class="empty">No factories match the filter.</div>';
        $('pbBody').innerHTML = h;
        $('pbLegend').textContent = 'Drag a process strip to another day or resource of the same factory; click it to shift or reset. Red day = overloaded resource. Purple border = moved from plan; red border = finishes after delivery.';
    }

    // ---------- capacity board ----------
    function capCols() {
        return st.view === 'Weekly' ? Array.from({ length: 8 }, (_, i) => ({ from: add(st.wk, i * 7), days: 7, label: `Week of ${fmt(add(st.wk, i * 7)).slice(0, 5)}` }))
            : Array.from({ length: 6 }, (_, i) => { const f = addM(st.wk, i), d = D(f); const days = new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() + 1, 0)).getUTCDate(); return { from: f, days, label: d.toLocaleString('en', { month: 'short', year: 'numeric', timeZone: 'UTC' }) }; });
    }
    function loadOf(f, resNos, col) {
        const off = diff(col.from, st.data.from); let cap = 0, ld = 0; const to = add(col.from, col.days - 1);
        for (let i = 0; i < col.days; i++) cap += (f.capacity[off + i] || 0) * resNos.length;
        st.data.items.filter(i => i.factoryId === f.id && resNos.includes(i.resourceNo)).forEach(i => i.days.forEach(x => { const dt = x.date.slice(0, 10); if (dt >= col.from && dt <= to) ld += x.qty; }));
        return { cap, ld };
    }
    function capBox(f, resNos, col, lb) {
        const v = loadOf(f, resNos, col), cls = v.cap <= 0 ? 'none' : v.ld > v.cap * 1.1 ? 'high' : v.ld > v.cap ? 'over' : v.ld >= v.cap * 0.75 ? 'uniform' : 'under', [label, bg, fg] = HL[cls];
        return `<button class="hlb" style="background:${bg};color:${fg}" data-cell="${f.id}|${resNos.join(',')}|${col.from}|${col.days}" data-lb="${esc(lb)} · ${esc(col.label)}" title="${esc(lb)} · ${esc(col.label)}\n${label}\nCapacity ${num(v.cap)} pcs · Load ${num(v.ld)} pcs">${num(v.cap)} / ${num(v.ld)}<div class="u">${v.cap ? (v.ld / v.cap * 100).toFixed(1) : '0.0'} %</div></button>`;
    }
    function renderCapacity(cols) {
        const d = st.data;
        let h = `<div class="table-wrap"><table class="table table-sm align-middle mb-0 no-stack"><thead><tr><th style="width:220px"><div class="d-flex gap-1 no-print">${navBtns().replaceAll('data-nav', 'data-cnav')}</div></th>${cols.map(c => `<th>${esc(c.label)}</th>`).join('')}</tr></thead><tbody>`;
        for (const f of d.factories) {
            const all = f.resources.map(r => r.no);
            h += `<tr><td><b>${esc(f.name)}</b><div><button class="btn btn-link btn-sm p-0" data-tog="${f.id}">${st.open.has(f.id) ? 'Collapse ▲' : `Expand ▼ (${f.resources.length})`}</button></div></td>${cols.map(c => `<td>${capBox(f, all, c, f.name)}</td>`).join('')}</tr>`;
            if (st.open.has(f.id)) for (const r of f.resources) h += `<tr><td style="padding-left:24px">${esc(r.name)}</td>${cols.map(c => `<td>${capBox(f, [r.no], c, `${f.name} · ${r.name}`)}</td>`).join('')}</tr>`;
        }
        if (!d.factories.length) h += `<tr><td colspan="${cols.length + 1}" class="empty">No factories match the filter.</td></tr>`;
        $('pbBody').innerHTML = h + '</tbody></table></div>';
        $('pbLegend').innerHTML = Object.values(HL).map(([l, bg]) => `<span class="d-inline-flex gap-2 align-items-center"><span style="width:14px;height:12px;border-radius:3px;background:${bg};border:1px solid #d4d4d8;display:inline-block"></span>${l}</span>`).join('') + '<span>Cells: capacity / load in pieces · click for orders</span>';
    }

    // ---------- order view ----------
    function renderOrders() {
        const d = st.data, w = W(), n = d.days;
        const pages = Math.max(1, Math.ceil(d.total / d.pageSize));
        $('pbPager').innerHTML = `<button class="btn btn-sm btn-outline-secondary" data-pg="-1" ${d.page <= 1 ? 'disabled' : ''}>‹</button>Page ${d.page} / ${pages} · ${d.total} orders<button class="btn btn-sm btn-outline-secondary" data-pg="1" ${d.page >= pages ? 'disabled' : ''}>›</button>`;
        let h = `<div class="bd-wrap" style="max-height:72vh"><div class="pb-grid" style="grid-template-columns:220px repeat(${n}, ${w}px)">` + header(navBtns(), w, n);
        const ti = diff(today, st.a);
        for (const o of d.orders) {
            const rows = o.rows.filter(r => r.bars.length), hgt = rows.length * 14 + 10, dl = diff(o.delivery, st.a);
            h += `<div class="pb-left" style="height:${hgt}px;padding:2px 10px"><a class="small" href="/Orders/Details/${o.id}"><b>${esc(o.orderKey)}</b></a><div class="small text-muted" style="font-size:10px">${esc(o.buyer)} · del ${fmt(o.delivery)}</div></div>
                <div style="grid-column:span ${n};position:relative;height:${hgt}px;border-bottom:1px solid var(--line)">`
                + (dl >= 0 && dl < n ? `<div title="Delivery ${fmt(o.delivery)}" style="position:absolute;left:${dl * w + w / 2}px;top:0;bottom:0;border-left:2px solid #2563eb"></div>` : '')
                + (ti >= 0 && ti < n ? `<div style="position:absolute;left:${ti * w + w / 2}px;top:0;bottom:0;border-left:2px dotted var(--brand, #0f766e)"></div>` : '');
            rows.forEach((r, ri) => r.bars.forEach(b => {
                const x0 = diff(b.start, st.a) * w, wd = (diff(b.end, b.start) + 1) * w - 2; if (x0 + wd < 0 || x0 > n * w) return;
                h += `<div class="pb-bar" data-bar="${r.process === 'Sewing' ? 'sew' : 'proc'}" data-key="${esc(b.key)}" data-fac="${b.factoryId}" data-start="${b.start.slice(0, 10)}" data-strip="${b.stripId}"
                    title="${esc(`${r.process} · ${num(b.qty)} pcs · ${fmt(b.start)} → ${fmt(b.end)}`)}" style="left:${Math.max(0, x0)}px;width:${Math.max(6, wd + Math.min(0, x0))}px;top:${5 + ri * 14}px;background:${r.color};border:1px solid ${b.late ? 'var(--bad, #ef4444)' : '#94a3b8'}"></div>`;
            }));
            h += '</div>';
        }
        h += '</div></div>';
        if (!d.orders.length) h = '<div class="empty">No planned orders yet. Plan orders on the Line Level Board first.</div>';
        $('pbBody').innerHTML = h;
        const order = [...C.processes.filter(p => p.offset < 0).map(p => [p.name, p.color]), ['Sewing', C.sewingColor], ...C.processes.filter(p => p.offset > 0).map(p => [p.name, p.color])];
        $('pbLegend').innerHTML = order.map(([l, c]) => `<span class="d-inline-flex gap-2 align-items-center"><span style="width:18px;height:10px;border-radius:3px;background:${c};border:1px solid #94a3b8;display:inline-block"></span>${esc(l)}</span>`).join('')
            + '<span class="d-inline-flex gap-2 align-items-center"><span style="border-left:2px solid #2563eb;height:12px"></span>Delivery date</span><span>Click a bar: Sewing opens the Line Level Board; other processes open the process strip.</span>';
    }

    // ---------- process strip dialog ----------
    const modal = new bootstrap.Modal($('pbModal'));
    const findItem = key => (st.data.items || st.data.orders?.flatMap(o => o.rows.flatMap(r => r.bars)) || []).find(i => i.key === key);
    function itemDialog(it) {
        const p = C.processes.find(x => x.name === it.process), res = Array.from({ length: p.perFactory }, (_, k) => k + 1);
        $('pbmTitle').textContent = `${it.process} · ${it.orderKey}`;
        const kv = [['Buyer', it.buyer], ['Style · PO', ''], ['Product type', it.productType], ['Factory', (C.factories.find(f => f.id === it.factoryId) || {}).name || ''], ['Quantity', num(it.qty)],
            ['Process window', `${fmt(it.start)} → ${fmt(it.end)}`], ['Delivery', fmt(it.delivery)], ['Offset from sewing', `${it.offset} days`]].filter(([, v]) => v !== '');
        $('pbmBody').innerHTML = `<div class="row g-2 mb-2">${kv.map(([k, v]) => `<div class="col-6 col-md-3"><div class="small text-muted">${k}</div><b>${esc(v)}</b></div>`).join('')}</div>
            <div class="table-wrap mb-2"><table class="table table-sm mb-0 no-stack"><thead><tr><th>Date</th>${it.days.map(x => `<th>${fmt(x.date).slice(0, 5)}</th>`).join('')}</tr></thead><tbody><tr><td>Planned pcs</td>${it.days.map(x => `<td>${num(x.qty)}</td>`).join('')}</tr></tbody></table></div>
            <div class="d-flex flex-wrap gap-2 align-items-end">
                <label class="small">Shift (days, − = earlier)<input type="number" id="pbmShift" class="form-control form-control-sm" style="width:120px" value="${it.shift}" ${C.canEdit ? '' : 'disabled'}></label>
                <label class="small">Resource<select id="pbmRes" class="form-select form-select-sm" ${C.canEdit ? '' : 'disabled'}>${res.map(n => `<option value="${n}" ${n === it.resourceNo ? 'selected' : ''}>${esc(p.resource)} ${String(n).padStart(2, '0')}</option>`).join('')}</select></label>
                <span class="flex-grow-1"></span>
                <a class="btn btn-sm btn-outline-secondary" href="/Orders/Details/${it.orderId}">Order details</a>
                <a class="btn btn-sm btn-outline-secondary" href="/Board?factory=${it.factoryId}&date=${add(it.sewStart, -3)}&strip=${it.stripId}">Sewing strip on Line board</a>
            </div>`;
        $('pbmFoot').innerHTML = (C.canEdit ? '<button class="btn btn-sm btn-link me-auto" id="pbmReset">Reset to plan</button>' : '') + '<button class="btn btn-sm btn-outline-secondary" data-bs-dismiss="modal">Cancel</button>' + (C.canEdit ? '<button class="btn btn-sm btn-primary" id="pbmSave">Save</button>' : '');
        if (C.canEdit) {
            $('pbmReset').onclick = () => save(() => api('DELETE', `/process-boards/${it.process}/strips/${it.stripId}`));
            $('pbmSave').onclick = () => save(() => api('PUT', `/process-boards/${it.process}/strips/${it.stripId}`, { resourceNo: +$('pbmRes').value, shift: +$('pbmShift').value || 0 }));
        }
        modal.show();
    }
    async function save(fn) { try { const r = await fn(); toast(r.message); modal.hide(); load(); } catch (e) { toast(e.message, 'err'); } }
    function cellDialog(fid, resNos, from, days, lb) {
        const to = add(from, days - 1), f = st.data.factories.find(x => x.id === fid);
        const rows = st.data.items.filter(i => i.factoryId === fid && resNos.includes(i.resourceNo)).map(i => ({ i, q: i.days.filter(x => x.date.slice(0, 10) >= from && x.date.slice(0, 10) <= to).reduce((s, x) => s + x.qty, 0) })).filter(x => x.q > 0);
        $('pbmTitle').textContent = `${st.proc} · ${lb}`;
        $('pbmBody').innerHTML = rows.length ? `<div class="table-wrap" style="max-height:60vh"><table class="table table-sm align-middle mb-0 no-stack"><thead><tr>${['Order Id', 'Buyer', 'Product type', 'Resource', 'Pcs in period', 'Process window', 'Delivery', ''].map(x => `<th>${x}</th>`).join('')}</tr></thead><tbody>`
            + rows.map(({ i, q }) => `<tr><td><a href="/Orders/Details/${i.orderId}">${esc(i.orderKey)}</a></td><td>${esc(i.buyer)}</td><td>${esc(i.productType)}</td><td>${esc((f.resources.find(r => r.no === i.resourceNo) || {}).name)}</td><td>${num(q)}</td><td>${fmt(i.start)} → ${fmt(i.end)}</td><td>${fmt(i.delivery)}</td><td><button class="btn btn-sm btn-outline-secondary" data-edit="${esc(i.key)}">Edit</button></td></tr>`).join('') + '</tbody></table></div>'
            : '<div class="empty">No load in this period.</div>';
        $('pbmFoot').innerHTML = '<button class="btn btn-sm btn-outline-secondary" data-bs-dismiss="modal">Close</button>';
        modal.show();
    }
    $('pbmBody').addEventListener('click', e => { const b = e.target.closest('[data-edit]'); if (b) { modal.hide(); setTimeout(() => itemDialog(findItem(b.dataset.edit)), 300); } });

    // ---------- events ----------
    document.querySelectorAll('#pbTabs [data-tab]').forEach(a => a.onclick = e => { e.preventDefault(); st.tab = a.dataset.tab; st.page = 1; load(); });
    $('pbProc').onchange = e => { st.proc = e.target.value; st.open.clear(); load(); };
    $('pbView').onchange = e => { st.view = e.target.value; st.wk = st.view === 'Weekly' ? monday(today) : firstOfMonth(today); load(); };
    $('pbRefresh').onclick = async () => { st.refreshedAt = new Date(); await load(); toast('Board is up to date'); };
    let oq; $('pbOrderQ').oninput = e => { clearTimeout(oq); oq = setTimeout(() => { st.F.order = e.target.value.trim(); st.page = 1; load(); }, 300); };
    $('pbFilter').onclick = () => LLFilter.open({ value: st.F, empty: EMPTY, onApply: v => { st.F = v; load(); }, defs: [
        { k: 'fac', label: 'Factory', type: 'multi', options: C.factories.map(f => ({ value: f.id, label: f.name })) },
        { k: 'buyer', label: 'Buyer', type: 'multi', options: C.buyers.map(b => ({ value: b.id, label: b.name })) },
        { k: 'order', label: 'Order Id', type: 'text' }] });
    $('pbClear').onclick = () => { st.F = { ...EMPTY }; $('pbOrderQ').value = ''; load(); };
    $('pbLblMenu').addEventListener('change', () => { const on = [...$('pbLblMenu').querySelectorAll('input:checked')].map(i => i.value); st.labels = ['Order', 'Buyer', 'Product Type'].filter(x => on.includes(x)); if (st.tab === 'PLANNING BOARD') { renderBar(); renderPlanning(); } });
    $('pb').addEventListener('click', e => {
        const t = e.target, nav = t.closest('[data-nav]'), cnav = t.closest('[data-cnav]'), pick = t.closest('[data-pick]'), tog = t.closest('[data-tog]'), cell = t.closest('[data-cell]'), item = t.closest('.pb-strip'), bar = t.closest('[data-bar]'), pg = t.closest('[data-pg]');
        if (nav) { const k = +nav.dataset.nav; st.a = k === 0 ? add(today, -7) : add(st.a, k * STEP()); load(); }
        if (cnav) { const k = +cnav.dataset.cnav; st.wk = k === 0 ? (st.view === 'Weekly' ? monday(today) : firstOfMonth(today)) : st.view === 'Weekly' ? add(st.wk, 28 * k) : addM(st.wk, 3 * k); load(); }
        if (pick) { st.proc = pick.dataset.pick; load(); }
        if (tog) { st.open.has(tog.dataset.tog) ? st.open.delete(tog.dataset.tog) : st.open.add(tog.dataset.tog); renderCapacity(capCols()); }
        if (cell) { const [fid, res, from, days] = cell.dataset.cell.split('|'); cellDialog(fid, res.split(',').map(Number), from, +days, cell.dataset.lb); }
        if (item) itemDialog(findItem(item.dataset.item));
        if (bar) { if (bar.dataset.bar === 'sew') location.href = `/Board?factory=${bar.dataset.fac}&date=${add(bar.dataset.start, -3)}&strip=${bar.dataset.strip}`; else itemDialog(findItem(bar.dataset.key)); }
        if (pg) { st.page += +pg.dataset.pg; load(); }
    });
    // drag a process strip to another day / resource of the same factory
    let dragKey = null;
    $('pbBody').addEventListener('dragstart', e => { const s = e.target.closest?.('.pb-strip'); if (!s) return; dragKey = s.dataset.item; e.dataTransfer.setData('text/plain', 'proc:' + dragKey); });
    $('pbBody').addEventListener('dragover', e => { const c = e.target.closest?.('[data-drop]'); if (!c || !dragKey) return; e.preventDefault(); document.querySelectorAll('.pb-day.drop').forEach(x => x !== c && x.classList.remove('drop')); c.classList.add('drop'); });
    $('pbBody').addEventListener('drop', async e => {
        const c = e.target.closest?.('[data-drop]'); if (!c || !dragKey) return; e.preventDefault(); c.classList.remove('drop');
        const it = findItem(dragKey); dragKey = null; if (!it) return;
        const [fid, res, date] = c.dataset.drop.split('|');
        if (fid !== it.factoryId) return toast('Process strips can only move between resources of the same factory', 'err');
        try { const r = await api('PUT', `/process-boards/${it.process}/strips/${it.stripId}`, { resourceNo: +res, shift: it.shift + diff(date, it.start) }); toast(r.message); load(); } catch (err) { toast(err.message, 'err'); }
    });
    $('pbBody').addEventListener('dragend', () => { dragKey = null; document.querySelectorAll('.pb-day.drop').forEach(x => x.classList.remove('drop')); });
    load();
})();
