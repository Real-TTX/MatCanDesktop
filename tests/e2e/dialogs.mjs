// What the editor asks, between the real page and the real service: its dialogs, the browser of the pictures, the menu at the pointer, the view of a print. The windows themselves are not here
// (tests/MatCanDesktop.Tests/PageDialogTests).
//   node dialogs.mjs [--record]
// --record writes what the page has said into tests/MatCanDesktop.Tests/Dialogs, where those tests draw it.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { repository, start } from './host.mjs';

const isRecording = process.argv.includes('--record');
const folder = path.join(repository, 'tests/MatCanDesktop.Tests/Dialogs');
let checks = 0;
const equal = (a, b, what) => { checks++; assert.deepEqual(a, b, what); };
const ok = (value, what) => { checks++; assert.ok(value, what); };
const ascii = text => text.replace(/[^ -~]/g, letter => '\\u' + letter.charCodeAt(0).toString(16).padStart(4, '0'));

async function run(language) {
  const e = await start({ language });
  const { page } = e;
  const say = (de, en) => language === 'de' ? de : en;
  let said = null, print = null, n = 0;
  page.on('request', request => {
    const at = new URL(request.url()).pathname;
    if (at === '/app/dialogs') { const now = JSON.parse(request.postData()); said = now.same ? { ...said, n: now.n } : now; }
    if (at === '/app/print-view') print = JSON.parse(request.postData());
  });
  const until = async (fits, what) => { for (const begin = Date.now(); !(said && fits(said)); await new Promise(resolve => setTimeout(resolve, 10))) if (Date.now() - begin > 8000) throw new Error(`${what}: ${JSON.stringify(said).slice(0, 900)}`); return said; };
  const order = async (what, more = {}) => { n++; e.tell('dialog ' + ascii(JSON.stringify({ n, do: what, ...more }))); return until(now => now.n === n, `no answer to ${what} ${JSON.stringify(more)}`); };
  const top = () => said.dialogs.at(-1);
  const opened = async (title, what) => { await until(now => now.dialogs.at(-1)?.title === title, what ?? title); return top(); };
  const closed = what => until(now => !now.dialogs.length, `${what} is closed`);
  const press = (key, more) => order('press', { id: top().id, key, ...more });
  const fill = (key, value, moving = false) => order('fill', { id: top().id, key, value, moving });
  const field = key => top().form.fields.find(one => one.key === key);
  const isShown = key => !(top().form.hidden ?? []).includes(key);
  const store = {};
  const keep = async (name, what = said) => {
    const text = JSON.stringify(what), pictures = {};
    for (const [, tile, sheet] of text.matchAll(/"picture":("(?:[^"\\]|\\.)*")|(?<=:)("sheet:\d+")/g)) {
      const picture = JSON.parse(tile ?? sheet);
      if (pictures[picture]) continue;
      e.tell('picture ' + ascii(JSON.stringify(picture)));
      const made = JSON.parse((await e.line(/PICTURE (.*)/))[1]);
      equal(made.name, picture);
      pictures[picture] = { png: fs.readFileSync(made.file).toString('base64'), scale: made.scale, isMask: made.isMask };
      ok(pictures[picture].png.length > 100, `a picture of ${picture}`);
    }
    store[name] = { ...(what === print ? { print } : { dialogs: what }), pictures };
  };
  const doc = work => page.evaluate(work);
  try {
    await page.setViewportSize({ width: 816, height: 700 });
    await page.goto(await e.ask('new a4-landscape'));
    await page.waitForSelector('#dt-ds:not(.is-loading)');
    await until(now => !now.dialogs.length && !now.menu, 'nothing is asked');

    // ---- a new design: the list of formats is one that is searched
    await e.press('file:file-plus');
    await opened(say('Neues Design', 'New design'));
    equal(await doc(() => [...document.querySelectorAll('dialog[open]')].map(one => one.querySelector('form, .mat-dialog__body')?.getClientRects().length ?? 0)), [0], 'the page hides its own');
    const formats = field('Format') ?? top().form.fields.find(one => one.kind === 'pick');
    ok(formats.options.length > 30 && formats.options.every(one => one.text && one.detail && one.icon) && new Set(formats.options.map(one => one.group)).size > 3, 'the formats with their sizes, in groups');
    equal(top().buttons.map(one => [one.key, one.look, one.text]), [['ok', 'main', say('Design erstellen', 'Create the design')], ['cancel', null, say('Abbrechen', 'Cancel')]]);
    await fill(formats.key, 'instagram-post');
    equal([top().form.values[say('Breite', 'Width')], top().form.values[say('Höhe', 'Height')], top().form.values[say('Einheit', 'Unit')]], [1080, 1080, 'px'], 'its size stands in the fields');
    await keep('new');
    await order('close', { id: top().id });
    await closed('the new design');

    // ---- another size, and one nobody can have
    await doc(() => { const { app } = window.DtDesigner; app.addElement('rect', { x: 60, y: 60, w: 150, h: 90, fill: '#1fb3d6' }); app.select([]); });
    await e.press('file:scaling');
    await opened(say('Größe ändern', 'Change size'));
    await fill(say('Breite', 'Width'), 200);
    await keep('size');
    await fill(say('Breite', 'Width'), 99999);
    await press('ok');
    await until(now => now.dialogs[0]?.problem, 'why it cannot be');
    if (language === 'de') await keep('problem');
    await fill(say('Breite', 'Width'), 200);
    ok(!top().problem, 'and it goes when something is done about it');
    await press('ok');
    await closed('the size');
    equal(await doc(() => window.DtDesigner.app.doc.width), 200);

    // ---- all shortcuts
    await e.press('file:keyboard');
    await opened(say('Tastenkürzel', 'Keyboard shortcuts'));
    const keys = top().form.fields.find(one => one.kind === 'keys');
    ok(keys.groups.length > 5 && keys.groups.every(one => one.text && one.rows.every(row => row.text && row.keys)), 'in groups');
    await keep('keys');
    await press('ok');
    await closed('the shortcuts');

    // ---- a file of it
    await e.press('download');
    await opened(say('Exportieren', 'Export'));
    const type = top().form.fields[0];
    equal([type.kind, type.options.map(one => one.value)], ['choice', ['png', 'jpeg', 'pdf', 'svg']]);
    await fill(type.key, 'png');
    ok(isShown('pixels') && /\d+ × \d+ px/.test(top().form.values.pixels), 'how large it gets');
    await keep('export');
    await press('go');
    equal((await e.line(/SAVE (\S.*)/))[1].includes('.png'), true, 'a file is written');
    await closed('the export');

    // ---- the browser of the pictures: what is brought along, what is uploaded, what is dropped
    await doc(() => { const { app } = window.DtDesigner; app.addElement('image', { x: 20, y: 20, w: 60, h: 40 }); });
    await doc(() => { window.DtDesigner.cmd.replaceImage(); });
    await until(now => now.dialogs.at(-1)?.head, 'the pictures');
    const head = key => top().head.find(one => one.key === key), block = kind => top().blocks.find(one => one.kind === kind);
    ok(top().drops && head('tab').options.length >= 5 && head('search').kind === 'search' && head('upload').text, 'tabs, a search and a button');
    ok(![...head('tab').options, head('upload')].some(one => /upload|hochladen/i.test(one.text)), 'in the words of the program');
    const flags = head('tab').options.find(one => /Flag/.test(one.text)).value;
    await fill('tab', flags);
    await until(() => block('tiles')?.items.length > 20 && !block('tiles').busy, 'the flags');
    await keep('pictures');
    await fill('search', say('schweiz', 'schweiz'), true);
    await until(() => block('tiles')?.items.length < 5, 'one of them');
    await fill('search', 'gibtesnicht');
    await until(() => !block('tiles') && top().status, 'and none');
    await keep('nothing');
    await fill('search', '');
    e.tell('drop ' + path.join(repository, 'README.md'));
    await until(now => now.dialogs[0]?.problem, 'no picture');
    await fill('tab', flags);
    await until(() => block('tiles')?.items.length > 20 && !block('tiles').busy, 'the flags again');
    const flag = block('tiles').items[3].key;
    await press('tiles', { item: flag });
    await closed('the pictures');
    ok(JSON.stringify(await doc(() => window.DtDesigner.app.doc.pages[0].elements.at(-1).source)).includes(flag), 'it is in the design');

    // ---- the menu at the pointer
    const at = await doc(() => { const box = document.querySelector('#dt-page [data-el-id]').getBoundingClientRect(); return [box.left + box.width / 2, box.top + box.height / 2]; });
    await page.mouse.click(...at, { button: 'right' });
    await until(now => now.menu, 'a menu');
    equal([Math.abs(said.menu.x - at[0]) < 2, Math.abs(said.menu.y - at[1]) < 2], [true, true], 'where the pointer is');
    equal(await page.locator('.dt-menu:visible').count(), 0, 'and none of the page');
    ok(said.menu.items.some(one => one?.shortcut) && said.menu.items.some(one => one?.items?.length) && said.menu.items.filter(Boolean).every(one => one.label), 'with keys and menus below it');
    await keep('menu');
    const copies = said.menu.items.findIndex(one => /^(Duplizieren|Duplicate)/.test(one?.label ?? ''));
    const count = () => doc(() => window.DtDesigner.app.doc.pages[0].elements.length);
    const before = await count();
    await order('choose', { id: said.menu.id, at: [copies] });
    equal([await count(), said.menu], [before + 1, null], 'a copy, and the menu is gone');
    await page.mouse.click(5, 5, { button: 'right' });
    if (said.menu || await until(now => now.menu, 'beside the page').catch(() => null)) await order('close', { id: said.menu.id });
    equal(said.menu, null);

    // ---- a question, and one above another
    const answer = doc(() => window.MatUi.confirm('Wirklich?', { ok: 'Löschen', danger: true, title: 'Feld löschen?' }));
    await opened('Feld löschen?');
    equal(top().buttons.map(one => one.look), ['danger', null]);
    if (language === 'de') await keep('danger');
    await press('ok');
    equal(await answer, true);
    const other = doc(() => window.MatUi.confirm('Wirklich?', { title: 'Noch eine' }));
    await opened('Noch eine');
    await order('close', { id: top().id });
    equal(await other, false, 'its cross says no');
    await closed('all questions');

    // ---- a template as large as there is room
    if (e.side()?.current !== 'templates') await e.order('area', { id: 'templates' });
    const tiles = now => now.panel?.blocks?.find(one => one.kind === 'tiles');
    for (const begin = Date.now(); !tiles(e.side())?.items.length && Date.now() - begin < 8000;) await page.waitForTimeout(20);
    await e.order('press', { key: tiles(e.side()).key, item: tiles(e.side()).items[0].key });
    await until(now => now.dialogs.at(-1)?.form?.fields.some(one => one.kind === 'picture'), 'the template');
    equal(top().buttons.map(one => [one.key, one.look]), [['add', 'main'], ['replace', null], ['cancel', null]]);
    await keep('template');
    await order('close', { id: top().id });
    await closed('the template');

    // ---- somebody else has saved
    await doc(() => window.DtDesigner.save.flush());
    await doc(async () => {
      const now = await (await fetch('/api/designs/1')).json();
      now.document.pages[0].elements.pop();
      await fetch('/api/designs/1', { method: 'POST', body: JSON.stringify({ revision: now.revision, document: now.document }), headers: { 'Content-Type': 'application/json', RequestVerificationToken: document.querySelector('meta[name=dt-csrf]').content } });
      window.DtDesigner.app.addElement('rect', { x: 30, y: 30, w: 20, h: 20 });
    });
    await opened(say('Das Design wurde inzwischen geändert', 'The design has been changed in the meantime'), 'the conflict');
    equal(top().buttons.map(one => one.key), ['copy', 'reload', 'cancel']);
    await keep('conflict');
    const gone = page.waitForNavigation();
    n++;
    e.tell('dialog ' + JSON.stringify({ n, do: 'press', id: top().id, key: 'reload' }));
    await gone;
    await page.waitForSelector('#dt-ds:not(.is-loading)');
    await until(now => !now.dialogs.length, 'as it is on the disk');

    // ---- the view of a print
    await doc(() => window.DtDesigner.save.flush());
    await e.press('print');
    await page.waitForURL(/Outputs\/Run/);
    const printed = async (fits, what) => { for (const begin = Date.now(); !(print && fits(print)); await new Promise(resolve => setTimeout(resolve, 10))) if (Date.now() - begin > 8000) throw new Error(`${what}: ${JSON.stringify(print)}`); };
    await printed(now => now.state === 'ready', 'the sheets');
    equal(await doc(() => document.querySelector('.dt-run__bar').getClientRects().length), 0, 'the page hides its bar');
    equal(print.buttons.map(one => one.key), ['print', 'pdf']);
    ok(print.meta && !print.error && print.progress === null, 'what it is');
    await keep('print', print);
    e.tell('print ' + JSON.stringify({ n: 1, do: 'press', key: 'pdf' }));
    ok((await e.line(/SAVE (\S.*)/))[1].includes('.pdf'), 'a PDF');
    await printed(now => now.n === 1, 'it was heard');
    ok(/DIALOGS \d+ /.test(e.output()) && /PRINTVIEW 1 ready/.test(e.output()), 'the service has read both');
    equal([...new Set(e.problems)].filter(one => !/resize|409/.test(one)), [], 'nothing else went wrong');
    if (isRecording) {
      fs.mkdirSync(folder, { recursive: true });
      for (const [name, one] of Object.entries(store)) if (language === 'de' || ['export', 'print', 'pictures'].includes(name)) fs.writeFileSync(path.join(folder, `${language}-${name}.json`), JSON.stringify(one) + '\n');
    }
  } catch (error) { console.log(`FAIL ${language} ${error.stack.slice(0, 1800)}`); process.exitCode = 1; for (const problem of new Set(e.problems)) console.log('problem ' + problem); }
  finally { await e.end(); }
}

await Promise.all([run('de'), run('en')]);
if (!process.exitCode) console.log(`all good, ${checks} checks`);
