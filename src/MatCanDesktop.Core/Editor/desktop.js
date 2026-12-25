/* MatCan Desktop, inside the pages of the editor: what a browser would do by itself and an embedded one cannot (saving a file, choosing one, printing), and the line to the
   program (the state of the design up, "save and leave" down). It comes before the scripts of the editor and changes none of them. */
(function () {
  'use strict';

  var token = document.querySelector('meta[name="dt-csrf"]').content;
  var isMac = /Macintosh/.test(navigator.userAgent);
  // The designs of a server: its page says where it comes from (docs/APPS-API.md there).
  var isServer = !!document.documentElement.getAttribute('data-origin');
  var pdfForPrinter = null;

  function post(path, body, type) {
    return fetch(path, { method: 'POST', body: body, headers: Object.assign({ RequestVerificationToken: token }, type ? { 'Content-Type': type } : {}), credentials: 'same-origin' });
  }
  function sendJson(path, value) { return post(path, JSON.stringify(value), 'application/json'); }
  function toast(text, tone) { if (window.DtDesigner && window.DtDesigner.toast) { window.DtDesigner.toast(text, tone); } }

  // ------------------------------------------------------------------------------------------------ files out

  // The page may not load what it has made itself (the rules of the server), so what it makes is remembered here until it gives it back.
  var made = new Map(), make = URL.createObjectURL, forget = URL.revokeObjectURL;
  URL.createObjectURL = function (blob) { var url = make.call(URL, blob); made.set(url, blob); return url; };
  URL.revokeObjectURL = function (url) { made.delete(url); forget.call(URL, url); };

  function saveBlob(url, name) {
    var forPrinter = pdfForPrinter && /\.pdf$/i.test(name);
    var done = forPrinter ? pdfForPrinter : null;
    if (forPrinter) { pdfForPrinter = null; }
    // taken at once: the page forgets the address a few seconds later
    var blob = made.get(url);
    if (!blob) { return; }
    Promise.resolve().then(function () {
      return post((forPrinter ? '/app/print' : '/app/save') + '?name=' + encodeURIComponent(name), blob, 'application/octet-stream');
    }).then(function (r) { if (!r.ok) { throw new Error('HTTP ' + r.status); } if (done) { done(); } }).catch(function () { toast('Die Datei konnte nicht gespeichert werden.', 'danger'); });
  }

  document.addEventListener('click', function (ev) {
    var a = ev.target.closest ? ev.target.closest('a[href]') : null;
    if (!a) { return; }
    var isBeside = a.target === '_blank';
    a.removeAttribute('target');
    if (/^https?:$/.test(a.protocol) && (a.origin !== window.location.origin || (isBeside && isServer))) {
      ev.preventDefault();
      sendJson('/app/open', { address: a.href });
      return;
    }
    if (!a.hasAttribute('download') || a.getAttribute('href') === '#') { return; }
    ev.preventDefault();
    if (a.protocol === 'blob:') { saveBlob(a.href, a.download || 'MatCan'); return; }
    var exported = /^\/Designs\/Edit\/(\d+)$/.exec(a.pathname);
    if (exported) { sendJson('/app/export', { design: Number(exported[1]) }); }
  }, true);

  // ------------------------------------------------------------------------------------------------ files in (the browser of macOS opens no file dialog by itself)

  function pick(input) {
    sendJson('/app/pick', { accept: input.accept || '', multiple: input.multiple }).then(function (r) { return r.ok ? r.json() : []; }).then(function (files) {
      return Promise.all(files.map(function (f) {
        return fetch('/app/picked/' + f.id, { credentials: 'same-origin' }).then(function (r) { return r.blob(); }).then(function (blob) { return new File([blob], f.name, { type: f.type }); });
      }));
    }).then(function (files) {
      if (!files.length) { return; }
      var box = new DataTransfer();
      files.forEach(function (f) { box.items.add(f); });
      input.files = box.files;
      input.dispatchEvent(new Event('input', { bubbles: true }));
      input.dispatchEvent(new Event('change', { bubbles: true }));
    });
  }

  if (isMac) {
    var click = HTMLInputElement.prototype.click;
    // the editor clicks fields that are in no document: nothing would hear of it
    HTMLInputElement.prototype.click = function () { if (this.type === 'file') { pick(this); } else { click.call(this); } };
    document.addEventListener('click', function (ev) {
      var label = ev.target.closest ? ev.target.closest('label') : null;
      var input = ev.target.type === 'file' ? ev.target : label && label.control && label.control.type === 'file' ? label.control : null;
      if (input && !input.disabled) { ev.preventDefault(); pick(input); }
    }, true);

    // It does not print by itself either: the page makes the PDF it can make anyway, and the program gives that to the printer.
    window.print = function () {
      var button = document.getElementById('dt-run-pdf');
      if (!button) { return; }
      pdfForPrinter = function () { };
      button.click();
    };
  }

  // ------------------------------------------------------------------------------------------------ the line to the program

  var ds = document.getElementById('dt-ds');
  var last = '';

  function report() {
    if (!ds) { return; }
    var state = document.getElementById('dt-state');
    var now = JSON.stringify({ design: Number(ds.getAttribute('data-design-id')), state: state.getAttribute('data-state') });
    if (now === last) { return; }
    last = now;
    post('/app/state', now, 'application/json').catch(function () { last = ''; });
  }

  if (ds) {
    new MutationObserver(report).observe(document.getElementById('dt-state'), { attributes: true, attributeFilter: ['data-state'] });
    report();
  }

  /** Saves and leaves the page. What cannot be saved keeps the person here, with the editor's own words about it. */
  function leave() {
    var D = window.DtDesigner;
    if (!ds || !D || !D.save) { window.location.href = '/app/left'; return; }
    D.save.flush().then(function (ok) {
      if (ok === false) { sendJson('/app/stay', {}); return; }
      D.save.leaveTo('/app/left');
    }, function () { sendJson('/app/stay', {}); });
  }

  var line = new EventSource('/app/commands');
  line.addEventListener('leave', leave);
  line.addEventListener('theme', function (ev) {
    if (ev.data) { document.documentElement.setAttribute('data-theme', ev.data); } else { document.documentElement.removeAttribute('data-theme'); }
  });
  window.addEventListener('pagehide', function () { line.close(); });

  // The credits of photos from a catalogue: there is no catalogue without a server.
  if (!isServer) { window.addEventListener('DOMContentLoaded', function () {
    var D = window.DtDesigner;
    if (!D || !D.menu || D.credits) { return; }
    var open = D.menu.open;
    D.menu.open = function (items, options) { return open.call(D.menu, items.filter(function (i) { return !/^Bildnachweise/.test(i.label || ''); }), options); };
  }); }
})();
