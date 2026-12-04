// Split order dialog (prototype "Split order"): one row per order, one column per factory, by percentage or by quantity.
// LLSplit.open({ orders, factories }, { dropFactory, returnUrl }) — posts to /Orders/SplitSave.
(() => {
    const esc = v => String(v ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
    const fmt = n => Number(n || 0).toLocaleString();
    let modal, el;

    function shell() {
        if (el) return;
        el = document.createElement('div');
        el.className = 'modal fade'; el.tabIndex = -1; el.setAttribute('aria-labelledby', 'splitTitle');
        el.innerHTML = `<div class="modal-dialog modal-xl modal-dialog-scrollable"><div class="modal-content">
            <div class="modal-header"><h6 class="modal-title" id="splitTitle">Split order</h6><button type="button" class="btn-close" data-bs-dismiss="modal" aria-label="Close"></button></div>
            <div class="modal-body" id="splitBody"></div>
            <div class="modal-footer"><button type="button" class="btn btn-outline-secondary" data-bs-dismiss="modal">Cancel</button><button type="button" class="btn btn-primary" id="splitSave">SAVE</button></div>
        </div></div>`;
        document.body.appendChild(el);
        modal = new bootstrap.Modal(el);
    }

    function open(data, opts = {}) {
        shell();
        const orders = data.orders, facsAll = data.factories, code = id => (facsAll.find(f => f.id === id) || {}).code || '?';
        // current allocation, without the factory being removed
        let facs = [], by = 'qty', errs = [];
        const vals = {};
        orders.forEach(o => { vals[o.id] = {}; o.splits.forEach(s => { if (s.f === opts.dropFactory) return; if (!facs.includes(s.f)) facs.push(s.f); vals[o.id][s.f] = s.qty; }); });
        const get = (o, f) => vals[o.id][f] ?? 0;
        const target = o => by === 'pct' ? 100 : o.orderQty;
        const total = o => Math.round(facs.reduce((a, f) => a + (Number(get(o, f)) || 0), 0) * 100) / 100;

        function switchBy(m) {
            if (m === by) return;
            orders.forEach(o => facs.forEach(f => { const x = Number(get(o, f)) || 0; vals[o.id][f] = m === 'pct' ? Math.round(x / o.orderQty * 1e4) / 100 : Math.round(o.orderQty * x / 100); }));
            by = m; render();
        }
        function render() {
            const free = facsAll.filter(f => !facs.includes(f.id)), multi = orders.length > 1;
            document.getElementById('splitBody').innerHTML = `
                <div class="d-flex justify-content-between align-items-start flex-wrap gap-3 mb-3">
                    <div class="small text-muted" style="max-width:330px">ⓘ If production has started then you are splitting the remaining order quantity, i.e. Order quantity − Planned quantity.</div>
                    <select class="form-select form-select-sm" style="width:220px" id="splitAdd" aria-label="Add Factory"><option value="">Add Factory</option>${free.map(f => `<option value="${f.id}">${esc(f.code)} – ${esc(f.name)}</option>`).join('')}</select>
                    <div class="d-flex flex-column gap-1">${[['pct', 'By Percentage'], ['qty', 'By Quantity']].map(([m, lb]) => `<label class="d-flex gap-2 align-items-center" style="cursor:pointer"><input type="radio" name="splitBy" value="${m}" ${by === m ? 'checked' : ''} />${lb}</label>`).join('')}</div>
                </div>
                <div class="table-wrap" style="max-height:none"><table class="table table-sm align-middle mb-0"><thead><tr>
                    ${multi ? '<th>Order</th>' : ''}<th>Product Type</th><th>Order Qty</th><th>Shippable Qty</th><th>Planned Qty</th>
                    ${facs.map(f => `<th class="text-nowrap" title="${esc((facsAll.find(x => x.id === f) || {}).name)}">${esc(code(f))}${by === 'pct' ? ' (%)' : ''}<button type="button" class="btn btn-sm btn-link p-0 ms-1 text-decoration-none" data-rm="${f}" aria-label="Remove ${esc(code(f))}">×</button></th>`).join('')}
                    <th>TOTAL</th></tr></thead><tbody>
                    ${orders.map(o => { const tt = total(o), ok = Math.abs(tt - target(o)) <= .01;
                        return `<tr>${multi ? `<td class="small">${esc(o.key)}</td>` : ''}<td>${esc(o.productType)}</td><td>${fmt(o.orderQty)}</td><td>${fmt(o.shippableQty)}</td><td>${fmt(o.planned)}</td>
                        ${facs.map(f => `<td><input type="number" min="0" step="${by === 'pct' ? '0.01' : '1'}" class="form-control form-control-sm" style="width:96px" data-o="${o.id}" data-f="${f}" value="${get(o, f)}" aria-label="${esc(code(f))} for ${esc(o.key)}" /></td>`).join('')}
                        <td class="fw-semibold ${ok ? '' : 'text-danger'}" data-total="${o.id}">${tt}${by === 'pct' ? '%' : ''} / ${fmt(target(o))}${by === 'pct' ? '%' : ''}</td></tr>`; }).join('')}
                </tbody></table></div>
                ${facs.length ? '' : '<div class="small text-muted mt-2">No factories yet — use Add Factory.</div>'}
                ${errs.length ? `<ul class="small text-danger mt-2 mb-0">${errs.map(x => `<li>${esc(x)}</li>`).join('')}</ul>` : ''}`;
        }
        const body = () => document.getElementById('splitBody');
        el.onchange = e => {
            if (e.target.id === 'splitAdd' && e.target.value) { const id = e.target.value; facs.push(id); orders.forEach(o => vals[o.id][id] = 0); render(); }
            if (e.target.name === 'splitBy') switchBy(e.target.value);
        };
        el.oninput = e => {
            const t = e.target; if (!t.dataset.o) return;
            vals[t.dataset.o][t.dataset.f] = t.value === '' ? '' : Number(t.value);
            const o = orders.find(x => x.id === t.dataset.o), tt = total(o), cell = body().querySelector(`[data-total="${o.id}"]`);
            cell.textContent = `${tt}${by === 'pct' ? '%' : ''} / ${fmt(target(o))}${by === 'pct' ? '%' : ''}`; cell.classList.toggle('text-danger', Math.abs(tt - target(o)) > .01);
        };
        el.onclick = e => { const b = e.target.closest('[data-rm]'); if (b) { facs = facs.filter(f => f !== b.dataset.rm); render(); } };
        document.getElementById('splitSave').onclick = () => {
            errs = [];
            orders.forEach(o => { const tt = total(o); if (Math.abs(tt - target(o)) > .01) errs.push(`${o.key}: total is ${tt}${by === 'pct' ? '%' : ''}, must be ${target(o)}${by === 'pct' ? '%' : ''}`); });
            if (!facs.length) errs.push('Add at least one factory');
            if (errs.length) { render(); return; }
            const f = document.createElement('form'); f.method = 'post'; f.action = '/Orders/SplitSave';
            const add = (n, v) => { const i = document.createElement('input'); i.type = 'hidden'; i.name = n; i.value = v; f.appendChild(i); };
            add('__RequestVerificationToken', document.querySelector('meta[name=rvt]').content);
            add('mode', by); add('returnUrl', opts.returnUrl || location.pathname + location.search);
            add('payload', JSON.stringify(orders.map(o => ({ orderId: o.id, splits: facs.map(fid => ({ factoryId: fid, value: Number(get(o, fid)) || 0 })) }))));
            document.body.appendChild(f); f.submit();
        };
        render(); modal.show();
    }
    window.LLSplit = { open };
})();
