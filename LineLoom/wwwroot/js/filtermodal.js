// Board filter dialog (prototype "__FM"): categories on the left, values on the right; CLEAR ALL / Cancel / APPLY.
// defs: [{ k, label, type: 'text' | 'date' | 'multi' | 'tree', options?: [{ value, label, swatch?, border? }], tree?: [{ value, label, children? }] }]
// value / empty: { [k]: string | string[] } — a 'date' def uses k + 'From' / k + 'To'.
window.LLFilter = (() => {
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    let el = null, modal = null;
    function ensure() {
        if (el) return;
        el = document.createElement('div'); el.className = 'modal fade'; el.tabIndex = -1;
        el.innerHTML = `<div class="modal-dialog" style="max-width:760px"><div class="modal-content">
            <div class="modal-header"><h6 class="modal-title" data-title>Filter</h6><button type="button" class="btn-close" data-bs-dismiss="modal" aria-label="Close"></button></div>
            <div class="modal-body d-flex gap-3" style="min-height:340px"><div class="d-flex flex-column gap-1 pe-2" style="width:210px;border-right:1px solid var(--line)" data-cats></div>
                <div class="flex-grow-1 d-flex flex-column gap-2" style="max-height:400px;overflow-y:auto" data-pane></div></div>
            <div class="modal-footer d-flex justify-content-between"><button type="button" class="btn btn-link" data-clear>CLEAR ALL</button>
                <div class="d-flex gap-2"><button type="button" class="btn btn-outline-secondary" data-bs-dismiss="modal">Cancel</button><button type="button" class="btn btn-primary" data-apply>APPLY</button></div></div>
        </div></div>`;
        document.body.appendChild(el); modal = new bootstrap.Modal(el);
    }
    function open({ title = 'Filter', defs, value, empty, onApply }) {
        ensure();
        let v = JSON.parse(JSON.stringify(value)), cat = defs[0].k, q = '';
        const arr = k => v[k] || [];
        const cnt = d => d.type === 'text' ? (v[d.k] ? 1 : 0) : d.type === 'date' ? (v[d.k + 'From'] || v[d.k + 'To'] ? 1 : 0) : arr(d.k).length;
        const leaves = n => n.children && n.children.length ? n.children.flatMap(leaves) : [n.value];
        const tog = (k, vals, on) => { v[k] = on ? [...new Set([...arr(k), ...vals])] : arr(k).filter(x => !vals.includes(x)); };
        function node(n, depth) {
            const lv = leaves(n), on = lv.length > 0 && lv.every(x => arr(cat).includes(x)), some = !on && lv.some(x => arr(cat).includes(x));
            return `<div style="padding-left:${depth * 18}px"><label class="d-flex gap-2 align-items-center small" style="padding:3px 0;font-weight:${n.children && n.children.length ? 600 : 400}">
                <input type="checkbox" class="form-check-input" data-tree="${esc(JSON.stringify(lv))}" ${on ? 'checked' : ''} ${some ? 'data-ind="1"' : ''}/> ${esc(n.label)}</label>
                ${(n.children || []).map(c => node(c, depth + 1)).join('')}</div>`;
        }
        function render() {
            el.querySelector('[data-title]').textContent = title;
            el.querySelector('[data-cats]').innerHTML = defs.map(d => `<button type="button" class="btn btn-sm text-uppercase d-flex justify-content-between ${d.k === cat ? 'btn-primary' : 'btn-light'}" style="font-size:12px" data-cat="${d.k}">${esc(d.label)}${cnt(d) ? `<span class="pill pill-grey">${cnt(d)}</span>` : ''}</button>`).join('');
            const d = defs.find(x => x.k === cat); let h = `<b>${esc(d.label)}</b>`;
            if (d.type === 'text') h += `<input class="form-control" data-text placeholder="Search ${esc(d.label)}" value="${esc(v[d.k] || '')}">`;
            if (d.type === 'date') h += `<div class="d-flex gap-2"><label class="small">From<input type="date" class="form-control" data-date="${d.k}From" value="${esc(v[d.k + 'From'] || '')}"></label><label class="small">To<input type="date" class="form-control" data-date="${d.k}To" value="${esc(v[d.k + 'To'] || '')}"></label></div>`;
            if (d.type === 'tree') h += (d.tree || []).map(n => node(n, 0)).join('') || '<div class="small text-muted">No values</div>';
            if (d.type === 'multi') {
                const opts = (d.options || []).filter(o => String(o.label).toLowerCase().includes(q.toLowerCase()));
                h += `<input class="form-control form-control-sm" data-q placeholder="Search" value="${esc(q)}">
                    <label class="d-flex gap-2 align-items-center small"><input type="checkbox" class="form-check-input" data-all ${opts.length && opts.every(o => arr(cat).includes(o.value)) ? 'checked' : ''}/> Select all</label>`
                    + opts.map(o => `<label class="d-flex gap-2 align-items-center small"><input type="checkbox" class="form-check-input" data-opt="${esc(o.value)}" ${arr(cat).includes(o.value) ? 'checked' : ''}/>${o.swatch ? `<span style="width:12px;height:12px;border-radius:3px;display:inline-block;background:${o.swatch};border:${o.border ? `2px solid ${o.border}` : '1px solid #a1a1aa'}"></span>` : ''}${esc(o.label)}</label>`).join('')
                    + (opts.length ? '' : '<div class="small text-muted">No values</div>');
            }
            const pane = el.querySelector('[data-pane]'); pane.innerHTML = h;
            pane.querySelectorAll('[data-ind]').forEach(i => i.indeterminate = true);
            const qi = pane.querySelector('[data-q]'); if (qi) { qi.oninput = () => { q = qi.value; render(); const n = el.querySelector('[data-q]'); n.focus(); n.setSelectionRange(q.length, q.length); }; }
        }
        el.querySelector('[data-cats]').onclick = e => { const b = e.target.closest('[data-cat]'); if (b) { cat = b.dataset.cat; q = ''; render(); } };
        el.querySelector('[data-pane]').oninput = e => {
            const t = e.target;
            if (t.matches('[data-text]')) { v[cat] = t.value; el.querySelectorAll('[data-cat]').forEach(() => { }); }
            if (t.matches('[data-date]')) v[t.dataset.date] = t.value;
        };
        el.querySelector('[data-pane]').onchange = e => {
            const t = e.target, d = defs.find(x => x.k === cat);
            if (t.matches('[data-text],[data-date]')) { render(); return; }
            if (t.matches('[data-tree]')) tog(cat, JSON.parse(t.dataset.tree), t.checked);
            if (t.matches('[data-all]')) tog(cat, (d.options || []).filter(o => String(o.label).toLowerCase().includes(q.toLowerCase())).map(o => o.value), t.checked);
            if (t.matches('[data-opt]')) tog(cat, [t.dataset.opt], t.checked);
            render();
        };
        el.querySelector('[data-clear]').onclick = () => { v = JSON.parse(JSON.stringify(empty)); render(); };
        el.querySelector('[data-apply]').onclick = () => { modal.hide(); onApply(v); };
        render(); modal.show();
    }
    /// count of filter groups in use
    const count = (v, empty) => Object.keys(empty).filter(k => Array.isArray(empty[k]) ? (v[k] || []).length : !!v[k]).length;
    return { open, count, esc };
})();
