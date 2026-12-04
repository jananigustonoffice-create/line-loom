/* Management dashboard charts. Reads the JSON in #bdData and draws into #bdCmd. No libraries. */
(() => {
    const src = document.getElementById('bdData'), root = document.getElementById('bdCmd');
    if (!src || !root) return;
    const d = JSON.parse(src.textContent);
    const esc = s => String(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
    const K = v => { const a = Math.abs(v); return a >= 1e6 ? +(v / 1e6).toFixed(2) + 'M' : a >= 1e4 ? +(v / 1e3).toFixed(0) + 'K' : a >= 1e3 ? +(v / 1e3).toFixed(1) + 'K' : String(Math.round(v)); };
    const full = v => Math.round(v).toLocaleString('en-US');
    const nice = v => { if (v <= 0) return 1; const p = Math.pow(10, Math.floor(Math.log10(v))); return [1, 2, 2.5, 5, 10].map(m => m * p).find(x => x >= v); };
    const card = (cls, title, question, body) => `<section class="cm-card ${cls}"><header><h6>${title}</h6><p>${question}</p></header>${body}</section>`;
    const legend = items => `<div class="cm-legend">${items.map(([c, t, line]) => `<span><i class="${line ? 'line' : ''}" style="--c:${c}"></i>${t}</span>`).join('')}</div>`;
    const empty = t => `<div class="cm-empty">${t}</div>`;

    // ---- 1. capacity outlook: confirmed work + expected (forecast, not yet ordered) against capacity
    function capacity() {
        const m = d.months, cap = d.capacity;
        if (!m.length) return empty('No months to show.');
        const W = 960, H = 300, L = 52, T = 22, B = 28, ph = H - T - B;
        const max = nice(Math.max(cap * 1.15, ...m.map(x => x.firm + x.expected + x.pastDue)));
        const y = v => T + ph - ph * v / max, step = (W - L - 8) / m.length, bw = Math.min(74, step * 0.5);
        let s = `<svg viewBox="0 0 ${W} ${H}" role="img" aria-label="Sewing load against capacity by month">`;
        for (let i = 0; i <= 4; i++) { const v = max * i / 4; s += `<line class="grid" x1="${L}" x2="${W}" y1="${y(v)}" y2="${y(v)}"/><text class="axis" x="${L - 8}" y="${y(v) + 4}" text-anchor="end">${K(v)}</text>`; }
        m.forEach((x, i) => {
            const cx = L + step * i + step / 2; let base = 0;
            const tip = `${x.label}: past due ${full(x.pastDue)} · confirmed ${full(x.firm)} · expected ${full(x.expected)} · capacity ${full(cap)} minutes`;
            for (const [v, c] of [[x.pastDue, '#fb7185'], [x.firm, '#6366f1'], [x.expected, 'url(#cmHatch)']]) {
                if (v <= 0) continue;
                s += `<rect class="bar" x="${cx - bw / 2}" y="${y(base + v)}" width="${bw}" height="${Math.max(1, y(base) - y(base + v) - 2)}" rx="4" fill="${c}"><title>${esc(tip)}</title></rect>`;
                base += v;
            }
            if (base > 0) s += `<text class="val" x="${cx}" y="${y(base) - 6}" text-anchor="middle">${K(base)}</text>`;
            s += `<text class="axis" x="${cx}" y="${H - 8}" text-anchor="middle">${esc(x.label)}</text>`;
        });
        if (cap > 0) s += `<line class="cap" x1="${L}" x2="${W}" y1="${y(cap)}" y2="${y(cap)}"/><text class="captext" x="${W - 4}" y="${y(cap) - 6}" text-anchor="end">Capacity ${K(cap)} / month</text>`;
        s += `<defs><pattern id="cmHatch" width="7" height="7" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><rect width="7" height="7" fill="#c7d2fe"/><rect width="3" height="7" fill="#818cf8"/></pattern></defs></svg>`;
        const spare = cap > 0 ? `<div class="cm-spare" style="--n:${m.length}">${m.map(x => {
            const free = cap - x.pastDue - x.firm - x.expected, over = free < 0;
            return `<div class="${over ? 'over' : free < cap * 0.1 ? 'full' : 'free'}"><span>${esc(x.label)}</span><b>${over ? '−' : '+'}${K(Math.abs(free))}</b><em>${over ? '⚠ Over capacity' : free < cap * 0.1 ? '! Nearly full' : '✓ Can accept'}</em></div>`;
        }).join('')}</div>` : empty('No sewing output in the last 3 months, so capacity cannot be worked out.');
        return legend([['#fb7185', 'Past due'], ['#6366f1', 'Confirmed orders'], ['#a5b4fc', 'Expected from forecast'], ['#f59e0b', 'Capacity', true]]) + s + spare;
    }

    // ---- line chart (shared by intake/output and on-time)
    function lines(labels, series, opt = {}) {
        const W = 460, H = 210, L = 40, T = 14, B = 24, R = 14, ph = H - T - B;
        const all = series.flatMap(s => s.values).filter(v => v != null);
        if (!all.length) return empty(opt.none || 'No data yet.');
        const max = opt.max || nice(Math.max(...all) * 1.1);
        const x = i => L + (W - L - R) * (labels.length === 1 ? 0.5 : i / (labels.length - 1)), y = v => T + ph - ph * v / max;
        let s = `<svg viewBox="0 0 ${W} ${H}" role="img" aria-label="${esc(opt.label || 'Trend')}">`;
        for (let i = 0; i <= 4; i++) { const v = max * i / 4; s += `<line class="grid" x1="${L}" x2="${W - R}" y1="${y(v)}" y2="${y(v)}"/><text class="axis" x="${L - 6}" y="${y(v) + 4}" text-anchor="end">${K(v)}</text>`; }
        labels.forEach((t, i) => s += `<text class="axis" x="${x(i)}" y="${H - 6}" text-anchor="middle">${esc(t)}</text>`);
        if (opt.target) s += `<line class="cap" x1="${L}" x2="${W - R}" y1="${y(opt.target)}" y2="${y(opt.target)}"/>`;
        series.forEach(sr => {
            const pts = sr.values.map((v, i) => v == null ? null : [x(i), y(v), v, i]).filter(Boolean);
            if (!pts.length) return;
            const path = pts.map((p, i) => (i ? 'L' : 'M') + p[0] + ' ' + p[1]).join(' ');
            if (sr.area) s += `<path d="${path} L ${pts[pts.length - 1][0]} ${y(0)} L ${pts[0][0]} ${y(0)} Z" fill="${sr.color}" opacity=".12"/>`;
            s += `<path d="${path}" fill="none" stroke="${sr.color}" stroke-width="2.5" stroke-linejoin="round"/>`;
            pts.forEach(p => s += `<circle cx="${p[0]}" cy="${p[1]}" r="4.5" fill="${sr.color}" class="dot"><title>${esc(labels[p[3]])} · ${esc(sr.name)}: ${full(p[2])}${opt.unit || ''}</title></circle>`);
        });
        return s + '</svg>';
    }

    // ---- donut
    function donut() {
        const total = d.status.reduce((a, b) => a + b.pcs, 0);
        if (!total) return empty('Nothing open.');
        let off = 25, s = '<div class="cm-donut"><svg viewBox="0 0 42 42" role="img" aria-label="Open pieces by status">';
        d.status.filter(x => x.pcs > 0).forEach(x => {
            const len = 100 * x.pcs / total;
            s += `<circle cx="21" cy="21" r="15.915" fill="none" stroke="${x.color}" stroke-width="5.5" stroke-dasharray="${Math.max(0, len - 0.6)} ${100 - Math.max(0, len - 0.6)}" stroke-dashoffset="${off}"><title>${esc(x.name)}: ${full(x.pcs)} pcs</title></circle>`;
            off = (off - len + 100) % 100;
        });
        s += `<text x="21" y="21.5" text-anchor="middle" class="n">${K(total)}</text><text x="21" y="25.5" text-anchor="middle" class="t">open pcs</text></svg><ul>`;
        s += d.status.map(x => `<li><i style="background:${x.color}"></i><span>${esc(x.name)}</span><b>${K(x.pcs)}</b><small>${Math.round(100 * x.pcs / total)}%</small></li>`).join('');
        return s + '</ul></div>';
    }

    // ---- factory x month heat map (share of the factory's monthly output)
    function heat() {
        if (!d.factories.length) return empty('Nothing left to sew.');
        const level = (v, r) => !v ? 'zero' : !r ? 'zero' : v / r > 1.1 ? 'over' : v / r > 0.9 ? 'full' : v / r > 0.6 ? 'ok' : 'free';
        const cell = (v, r, tip) => `<td class="${level(v, r)}" title="${esc(tip)}: ${full(v)} minutes">${!v ? '·' : r ? Math.round(100 * v / r) + '%' : K(v)}</td>`;
        return `<div class="cm-scroll"><table class="cm-heat"><thead><tr><th>Factory</th><th>Output / mo</th><th>Past due</th>${d.months.map(m => `<th>${esc(m.label)}</th>`).join('')}</tr></thead><tbody>${d.factories.map(f =>
            `<tr><th>${esc(f.name)}</th><td class="rate">${f.rate ? K(f.rate) : '–'}</td><td class="${f.past ? 'over' : 'zero'}">${f.past ? K(f.past) : '·'}</td>${f.cells.map((v, i) => cell(v, f.rate, f.name + ', ' + d.months[i].label)).join('')}</tr>`).join('')}</tbody></table></div>
            <div class="cm-key"><span class="free">Spare ≤60%</span><span class="ok">61–90%</span><span class="full">Full 91–110%</span><span class="over">Over / past due</span></div>`;
    }

    // ---- horizontal bars: category demand against recent output
    function categories() {
        const c = d.categories;
        if (!c.length) return empty('Load a buyer forecast to see category demand.');
        const max = Math.max(1, ...c.map(x => Math.max(x.demand, x.output)));
        return legend([['#8b5cf6', 'Forecast demand / month'], ['#14b8a6', 'Recent output / month']]) + c.map(x =>
            `<div class="cm-cat" title="${esc(x.name)}: demand ${full(x.demand)} · output ${full(x.output)} minutes per month"><span>${esc(x.name)}</span>
             <div><i style="width:${100 * x.demand / max}%;background:#8b5cf6"></i><i style="width:${100 * x.output / max}%;background:#14b8a6"></i></div>
             <b class="${x.demand > x.output * 1.1 ? 'up' : ''}">${x.demand > x.output * 1.1 ? '▲ ' : ''}${K(x.demand)}</b></div>`).join('');
    }

    const done = d.trend.slice(0, -1), t = done.map(x => x.label);   // the running month would look like a collapse
    root.innerHTML =
        card('wide', 'Capacity outlook — next 6 months (sewing minutes)', 'Can we accept more orders, and in which month?', capacity()) +
        card('half', 'Where are the open pieces?', 'How much is at risk right now?', donut()) +
        card('half', 'Factory pressure', 'Which factory is overloaded, and when?', heat()) +
        card('third', 'Order intake vs sewing output (pcs)', 'Is the order book growing or shrinking?', legend([['#f59e0b', 'Received'], ['#14b8a6', 'Sewn']]) +
            lines(t, [{ name: 'Received', color: '#f59e0b', values: done.map(x => x.received), area: true }, { name: 'Sewn', color: '#14b8a6', values: done.map(x => x.sewn) }], { label: 'Pieces received and sewn' })) +
        card('third', 'On-time delivery %', 'Are we keeping our promise to the buyer?', legend([['#6366f1', 'Shipped on time'], ['#f59e0b', '95% line', true]]) +
            lines(t, [{ name: 'On time', color: '#6366f1', values: done.map(x => x.onTime), area: true }], { max: 100, target: 95, unit: '%', label: 'On-time delivery', none: 'No shipments with a ship date in these months.' })) +
        card('third', 'Category demand vs output', 'Where do we need to ramp up?', categories());
})();
