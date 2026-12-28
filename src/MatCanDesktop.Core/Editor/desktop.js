/* MatCan Desktop, inside the pages of the editor: what a browser would do by itself and an embedded one cannot (saving a file, choosing one, printing), and the line to the
   program (the state of the design up, "save and leave" down). It comes before the scripts of the editor and changes none of them. What the two say to each other is written down in MatCan:
   docs/HOST.md. The page of a server may be older than that; then its head is read from the page itself ("an older page" below). */
(function () {
  'use strict';

  var token = document.querySelector('meta[name="dt-csrf"]').content;
  var isMac = /Macintosh/.test(navigator.userAgent);
  // The designs of a server: its page says where it comes from (docs/APPS-API.md there).
  var isServer = !!document.documentElement.getAttribute('data-origin');
  var pdfForPrinter = null;
  // The program fills these in (PageService).
  var language = '{language}', locale = '{locale}';

  function words(german, english) { return language === 'de' ? german : english; }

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
    }).then(function (r) { if (!r.ok) { throw new Error('HTTP ' + r.status); } if (done) { done(); } }).catch(function () { toast(words('Die Datei konnte nicht gespeichert werden.', 'The file could not be saved.'), 'danger'); });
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

  // ------------------------------------------------------------------------------------------------ files in (the browser of macOS opens no file dialog by itself, that of Windows none for a press in the window)

  /** Files the program holds for the page: [{ id, name, type }]. */
  function fetched(files) {
    return Promise.all(files.map(function (f) {
      return fetch('/app/picked/' + f.id, { credentials: 'same-origin' }).then(function (r) { return r.blob(); }).then(function (blob) { return new File([blob], f.name, { type: f.type }); });
    }));
  }

  function pick(input) {
    sendJson('/app/pick', { accept: input.accept || '', multiple: input.multiple }).then(function (r) { return r.ok ? r.json() : []; }).then(fetched).then(function (files) {
      if (!files.length) { return; }
      var box = new DataTransfer();
      files.forEach(function (f) { box.items.add(f); });
      input.files = box.files;
      input.dispatchEvent(new Event('input', { bubbles: true }));
      input.dispatchEvent(new Event('change', { bubbles: true }));
    });
  }

  var click = HTMLInputElement.prototype.click;
  // the editor clicks fields that are in no document: nothing would hear of it. And a browser only opens its dialog for a press in the page, not for one in the window of the program.
  HTMLInputElement.prototype.click = function () {
    if (this.type === 'file') { pick(this); } else { click.call(this); }
  };

  if (isMac) {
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
  var last = '', isReporting = false, isLeaving = false;
  var described = null, handlers = {};

  window.DtHost = {
    version: 1, language: language, locale: locale, native: ['head', 'options', 'side', 'foot', 'dialogs', 'print'],
    send: function (name, value) {
      if (name === 'head') { described = value; report(); }
      else if (lines[name]) { describe(name, value); }
      else if (name === 'picture') { post('/app/picture?name=' + encodeURIComponent(value.name) + '&scale=' + (value.scale || 1) + '&mask=' + !!value.mask, value.blob, 'image/png'); }
    },
    on: function (name, handler) { handlers[name] = handler; },
    /** For the program: an order it runs as a press of a person (a colour from the screen needs one). */
    order: function (data, name) { if (handlers[name || 'option']) { handlers[name || 'option'](data); } }
  };

  function byId(id) { return document.getElementById(id); }

  /** An older page: the menu "Datei" as the title bar shows it. The credits of photos from a catalogue are left out: there is no catalogue without a server. */
  function fileMenu() {
    var D = window.DtDesigner;
    if (!D || !D.file || !D.app || !D.app.doc) { return []; }
    return D.file.menuItems().filter(function (i) { return isServer || !/^Bildnachweise/.test(i.label || ''); });
  }

  /** What the title bar of the program shows: the head of the page itself is hidden (desktop.css). A page that knows the contract describes it, an older one is looked at. */
  function head() {
    if (described) {
      return Object.assign({}, described, { file: described.file.map(function (i) { return i && { id: i.id, label: i.label, icon: i.icon, isDisabled: i.disabled, reason: i.reason }; }) });
    }
    if (!ds) { return { design: 0, name: document.title.replace(/ · MatCan$/, '') }; }
    var people = byId('dt-people'), stack = people && !people.hidden ? people.querySelector('button') : null;
    return {
      design: Number(ds.getAttribute('data-design-id')), name: (window.DtDesigner && window.DtDesigner.app && window.DtDesigner.app.name) || byId('dt-name').value,
      save: byId('dt-state').getAttribute('data-state'), canUndo: !byId('dt-undo').disabled, canRedo: !byId('dt-redo').disabled,
      file: fileMenu().map(function (i) { return i.type === 'separator' ? null : { label: i.label, icon: i.icon || null, isDisabled: !!i.disabled }; }),
      offers: isServer ? ['series', 'share', 'copy'].filter(function (id) { return byId('dt-' + id); }) : [],
      people: stack ? stack.title : null, editors: Number(people && people.getAttribute('data-present')) || 0
    };
  }

  /** One after the other: two on their way at once may arrive the other way round. */
  function report() {
    if (isReporting) { return; }
    var now = JSON.stringify(head());
    if (now === last) { return; }
    last = now;
    isReporting = true;
    post('/app/state', now, 'application/json').then(function () { isReporting = false; report(); }, function () { isReporting = false; last = ''; });
  }

  /** The row of options, the column, the foot, what is asked and the view of a print, in the same way. While somebody drags a slider the last one is enough; "the same as before" changes only the number of the one that waits. */
  var lines = { options: {}, side: {}, foot: {}, dialogs: {}, print: { to: 'print-view' } };
  function describe(name, value) {
    var line = lines[name];
    line.next = value.same && line.next ? Object.assign(line.next, { n: value.n }) : value;
    pass(name);
  }
  function pass(name) {
    var line = lines[name], value = line.next;
    if (line.isBusy || !value) { return; }
    var now = JSON.stringify(value);
    line.next = null;
    if (now === line.last) { return; }
    line.last = now;
    line.isBusy = true;
    post('/app/' + (line.to || name), now, 'application/json').then(function () { line.isBusy = false; pass(name); }, function () { line.isBusy = false; line.last = ''; if (!value.same && !line.next) { line.next = value; } });
  }

  var watch = new MutationObserver(report);
  watch.observe(document.querySelector('title'), { childList: true });
  if (ds) {
    ['dt-state', 'dt-undo', 'dt-redo', 'dt-people'].forEach(function (id) { if (byId(id)) { watch.observe(byId(id), { attributes: true, attributeFilter: ['data-state', 'disabled', 'hidden', 'data-count', 'data-present'] }); } });
    watch.observe(ds, { attributes: true, attributeFilter: ['class'] });   // "is-loading" goes when the design is there
  }
  report();

  /** An older page, or the view of a print: the title bar has been pressed. Like a press in the page it puts the words of an open text field into the document first. */
  function press(what) {
    var entry = /^file:(\d+)$/.exec(what);
    var button = entry ? byId('dt-file') : what === 'back' ? byId('dt-run-back') : what === 'people' ? document.querySelector('#dt-people button') : byId('dt-' + what);
    if (!button) { return; }
    button.dispatchEvent(new Event('pointerdown', { bubbles: true }));
    if (entry) { var item = fileMenu()[Number(entry[1])]; if (item && item.run && !item.disabled) { item.run(); } } else { button.click(); }
  }

  function touched() { sendJson('/app/touch', {}); }

  function rename(name) {
    var field = byId('dt-name');
    if (!field) { return; }
    field.value = name;
    field.dispatchEvent(new Event('change'));
  }

  /** Saves and leaves the page; nothing can be typed into it any more. What cannot be saved keeps the person here, with the editor's own words about it. */
  function leave() {
    var D = window.DtDesigner;
    if (isLeaving) { return; }
    if (!ds || !D || !D.save) { window.location.href = '/app/left'; return; }
    isLeaving = true;
    function stay() { ds.inert = isLeaving = false; sendJson('/app/stay', { save: byId('dt-state').getAttribute('data-state') }); }
    var saved = D.save.flush();
    ds.inert = true;
    saved.then(function (ok) { if (ok === false) { stay(); } else { D.save.leaveTo('/app/left'); } }, stay);
  }

  var line = new EventSource('/app/commands');
  line.addEventListener('leave', leave);
  line.addEventListener('press', function (ev) { (handlers.press || press)(ev.data); });
  line.addEventListener('watch', function () { document.addEventListener('pointerdown', touched, { capture: true, once: true }); });
  line.addEventListener('rename', function (ev) { (handlers.rename || rename)(ev.data); });
  line.addEventListener('files', function (ev) { fetched(JSON.parse(ev.data)).then(function (files) { if (handlers.files) { handlers.files(files); } }); });
  ['option', 'side', 'foot', 'dialog', 'print', 'picture'].forEach(function (name) { line.addEventListener(name, function (ev) { if (handlers[name]) { handlers[name](ev.data); } }); });
  line.addEventListener('theme', function (ev) {
    if (ev.data) { document.documentElement.setAttribute('data-theme', ev.data); } else { document.documentElement.removeAttribute('data-theme'); }
  });
  window.addEventListener('pagehide', function () { line.close(); });
})();
