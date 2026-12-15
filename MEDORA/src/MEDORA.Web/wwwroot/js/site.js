// MEDORA web — küçük, bağımlılıksız istemci betikleri (satır içi betik kullanılmaz; CSP 'self').
(function () {
  'use strict';
  document.documentElement.classList.add('js');

  // Mobil menü
  var t = document.querySelector('[data-nav-toggle]');
  if (t) t.addEventListener('click', function () {
    var nav = document.getElementById('mainnav');
    var open = nav.classList.toggle('open');
    t.setAttribute('aria-expanded', open ? 'true' : 'false');
  });

  // Seçim değişince formu gönder (bölüm seçimi)
  document.querySelectorAll('form[data-autosubmit] select').forEach(function (s) {
    s.addEventListener('change', function () { if (s.value) s.form.submit(); });
  });

  // ---------------- Canlı sohbet ----------------
  // Önce WebSocket (anlık iletim, kopunca artan bekleme ile yeniden bağlanma);
  // üst üste 3 bağlantı denemesi başarısız olursa kısa aralıklı yoklamaya (polling) düşülür.
  var root = document.querySelector('[data-chat-widget]');
  if (!root) {
    // Sohbet sayfasında değilsek ve pencere yoksa bağlantılar normal sayfaya gider.
    return;
  }
  var panel = root.querySelector('.chat-panel');
  var startBox = root.querySelector('[data-chat-start]');
  var convBox = root.querySelector('[data-chat-conv]');
  var log = root.querySelector('.chat-log');
  var startForm = root.querySelector('[data-chat-start-form]');
  var sendForm = root.querySelector('[data-chat-send-form]');
  var closeForm = root.querySelector('[data-chat-close-form]');
  var status = root.querySelector('[data-status]');
  var fab = root.querySelector('.chat-fab');
  var interval = parseInt(root.getAttribute('data-interval') || '4', 10) * 1000;
  var inline = root.classList.contains('chat-inline');
  var active = root.getAttribute('data-active') === '1';
  var last = 0, ws = null, fails = 0, polling = false, pollTimer = null, started = false, ended = false;

  log.querySelectorAll('[data-id]').forEach(function (m) { var id = parseInt(m.getAttribute('data-id'), 10); if (id > last) last = id; });

  function text(key) { return root.getAttribute('data-' + key) || ''; }
  function say(key) { if (status) status.textContent = text(key); }
  function showError(box, msg) {
    var e = box.querySelector('.chat-error'); if (!e) return;
    e.textContent = msg || ''; e.hidden = !msg;
  }
  function token(form) { var i = form.querySelector('input[name=__RequestVerificationToken]'); return i ? i.value : ''; }

  function add(m) {
    if (log.querySelector('[data-id="' + m.id + '"]')) return;
    var d = document.createElement('div');
    var mine = m.kind === 'Visitor';
    d.className = 'msg ' + (mine ? 'me' : 'them');
    d.setAttribute('data-id', m.id);
    d.textContent = m.text; // XSS'e karşı: metin olarak eklenir, HTML yorumlanmaz
    var s = document.createElement('small');
    s.textContent = (mine ? text('you') : (m.sender || text('team'))) + ' · ' + m.at;
    d.appendChild(s); log.appendChild(d); log.scrollTop = log.scrollHeight;
    if (m.id > last) last = m.id;
  }

  function showStart(closedNote) {
    active = false; stop();
    convBox.hidden = true; startBox.hidden = false;
    log.innerHTML = ''; last = 0;
    if (closedNote) showError(startBox, text('closed'));
    say('fallback');
  }

  function receive(data) {
    if (data.messages) data.messages.forEach(add);
    if (data.closed && !ended) { ended = true; showStart(true); }
  }

  function stop() {
    started = false; polling = false;
    if (pollTimer) { clearTimeout(pollTimer); pollTimer = null; }
    if (ws) { try { ws.onclose = null; ws.close(); } catch (e) { } ws = null; }
  }

  function poll() {
    if (!active) return;
    fetch('/canli-sohbet?handler=Messages&after=' + last, { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
      .then(function (r) { if (r.status === 404) { showStart(false); return null; } if (!r.ok) throw new Error(); return r.json(); })
      .then(function (data) { if (data) { receive(data); if (polling) say('fallback'); } })
      .catch(function () { say('offline'); })
      .finally(function () { if (polling && active) pollTimer = setTimeout(poll, interval); });
  }
  function fallback() { if (polling) return; polling = true; poll(); }
  function connect() {
    if (!active) return;
    if (!('WebSocket' in window)) { fallback(); return; }
    var opened = false;
    try { ws = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + root.getAttribute('data-ws') + '?after=' + last); }
    catch (e) { fallback(); return; }
    ws.onopen = function () { opened = true; fails = 0; say('live'); };
    ws.onmessage = function (e) { try { receive(JSON.parse(e.data)); } catch (x) { } };
    ws.onclose = function () {
      ws = null;
      if (!active || ended) return;
      if (!opened) fails++;
      if (fails >= 3) { fallback(); return; }
      say('reconnecting');
      setTimeout(connect, Math.min(1000 * Math.pow(2, fails), 15000));
    };
  }
  function begin() {
    if (started || !active) return;
    started = true; ended = false;
    poll(); // geçmiş mesajları yükle
    connect();
  }

  function open() {
    panel.hidden = false;
    if (fab) fab.setAttribute('aria-expanded', 'true');
    if (active) begin();
    var f = panel.querySelector(active ? 'input[name=Text]' : 'input[name=Name]'); if (f) setTimeout(function () { f.focus(); }, 50);
  }
  function close() { panel.hidden = true; if (fab) fab.setAttribute('aria-expanded', 'false'); }

  root.querySelectorAll('[data-chat-toggle]').forEach(function (b) {
    b.addEventListener('click', function () { if (panel.hidden) open(); else close(); });
  });
  document.querySelectorAll('[data-chat-open]').forEach(function (a) {
    a.addEventListener('click', function (e) { if (inline) return; e.preventDefault(); open(); });
  });

  function post(form, extra) {
    var body = new FormData(form);
    if (extra) Object.keys(extra).forEach(function (k) { body.append(k, extra[k]); });
    return fetch(form.getAttribute('action'), { method: 'POST', body: body, credentials: 'same-origin', headers: { 'Accept': 'application/json', 'X-CSRF-TOKEN': token(form) } })
      .then(function (r) { return r.json().catch(function () { return {}; }).then(function (j) { if (!r.ok) { var err = new Error(j.error || text('offline')); err.none = j.none; throw err; } return j; }); });
  }

  if (startForm) startForm.addEventListener('submit', function (e) {
    e.preventDefault();
    showError(startBox, '');
    var btn = startForm.querySelector('button[type=submit]'); btn.disabled = true;
    post(startForm).then(function (data) {
      active = true; ended = false;
      startBox.hidden = true; convBox.hidden = false;
      startForm.reset();
      (data.messages || []).forEach(add);
      begin();
      var f = sendForm.querySelector('input[name=Text]'); if (f) f.focus();
    }).catch(function (err) { showError(startBox, err.message); })
      .finally(function () { btn.disabled = false; });
  });

  if (sendForm) sendForm.addEventListener('submit', function (e) {
    e.preventDefault();
    var input = sendForm.querySelector('input[name=Text]');
    if (!input.value.trim()) return;
    showError(convBox, '');
    post(sendForm, { after: last }).then(function (data) { input.value = ''; (data.messages || []).forEach(add); })
      .catch(function (err) { if (err.none) showStart(false); else showError(convBox, err.message); });
  });

  if (closeForm) closeForm.addEventListener('submit', function (e) {
    e.preventDefault();
    post(closeForm).then(function () { showStart(false); }).catch(function () { showStart(false); });
  });

  if (inline && active) begin();
  log.scrollTop = log.scrollHeight;
})();
