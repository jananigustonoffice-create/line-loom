// G-10 AI planning copilot: floating button, suggested questions, text + voice input. Read-only: /api/v1/copilot/*
(() => {
    const fab = document.getElementById('copilotFab'), panel = document.getElementById('copilot');
    if (!fab) return;
    const body = document.getElementById('copilotBody'), q = document.getElementById('copilotQ'), rvt = document.querySelector('meta[name=rvt]').content;
    let loaded = false;
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

    const add = (question, answer) => {
        const d = document.createElement('div');
        d.innerHTML = `<div class="fw-semibold">${esc(question)}</div><div class="copilot-answer small">${esc(answer.text).replace(/\n/g, '<br>')}${answer.table ? renderTable(answer.table) : ''}</div>`;
        body.appendChild(d); body.scrollTop = body.scrollHeight;
    };
    const renderTable = t => `<table class="table table-sm mt-2 mb-0"><thead><tr>${t.columns.map(c => `<th>${esc(c)}</th>`).join('')}</tr></thead><tbody>${t.rows.map(r => `<tr>${r.map(c => `<td>${esc(c)}</td>`).join('')}</tr>`).join('')}</tbody></table>`;

    async function ask(text) {
        text = (text || '').trim(); if (!text) return;
        body.querySelectorAll('.suggest').forEach(b => b.remove()); q.value = '';
        try {
            const res = await fetch('/api/v1/copilot/ask', { method: 'POST', headers: { 'Content-Type': 'application/json', RequestVerificationToken: rvt }, body: JSON.stringify({ question: text }) });
            add(text, res.ok ? await res.json() : { text: 'Sorry, I could not answer that right now.' });
        } catch { add(text, { text: 'Sorry, I could not reach the server.' }); }
    }
    async function open() {
        panel.classList.remove('d-none');
        if (loaded) return; loaded = true;
        try {
            const s = await (await fetch('/api/v1/copilot/suggestions')).json();
            body.innerHTML = s.map(x => `<button class="btn btn-outline-secondary text-start suggest">${esc(x)} →</button>`).join('');
            body.querySelectorAll('.suggest').forEach(b => b.onclick = () => ask(b.textContent.replace(/ →$/, '')));
        } catch { /* no suggestions */ }
    }
    fab.onclick = () => panel.classList.contains('d-none') ? open() : panel.classList.add('d-none');
    document.getElementById('copilotClose').onclick = () => panel.classList.add('d-none');
    document.getElementById('copilotForm').onsubmit = e => { e.preventDefault(); ask(q.value); };

    // voice input (Web Speech API, where the browser supports it)
    const mic = document.getElementById('copilotMic'), SR = window.SpeechRecognition || window.webkitSpeechRecognition;
    if (!SR) mic.classList.add('d-none');
    else mic.onclick = () => { const r = new SR(); r.lang = 'en-US'; r.onresult = e => { q.value = e.results[0][0].transcript; ask(q.value); }; r.onerror = () => { }; mic.classList.add('btn-danger'); r.onend = () => mic.classList.remove('btn-danger'); r.start(); };
})();
