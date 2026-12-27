// The row of options between the real page and the real service: what the page describes arrives, orders come back, pictures are made. The window itself is not here (tests/MatCanDesktop.Tests/OptionRowTests.cs).
//   node options.mjs [--record]
// --record writes what the page has said into tests/MatCanDesktop.Tests/Rows, where those tests draw it: run it again when the row of the editor has changed.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { repository, start } from './host.mjs';

const isRecording = process.argv.includes('--record');
const rows = path.join(repository, 'tests/MatCanDesktop.Tests/Rows');
let checks = 0;
/** The console of Windows has letters of its own. */
const ascii = text => text.replace(/[^ -~]/g, letter => '\\u' + letter.charCodeAt(0).toString(16).padStart(4, '0'));
const equal = (a, b, what) => { checks++; assert.deepEqual(a, b, what); };
const ok = (value, what) => { checks++; assert.ok(value, what); };

async function run(language) {
  const e = await start({ language });
  const { page } = e;
  const german = language === 'de';
  const say = (de, en) => german ? de : en;
  let said = null, n = 0;
  const pictures = {};
  page.on('request', request => {
    const url = new URL(request.url());
    if (url.pathname === '/app/options') said = JSON.parse(request.postData());
  });
  const until = async (fits, what) => {
    for (const begin = Date.now(); !(said && fits(said));) {
      if (Date.now() - begin > 8000) throw new Error(`${what}: ${JSON.stringify(said).slice(0, 600)}`);
      await new Promise(resolve => setTimeout(resolve, 15));
    }
    return said;
  };
  /** As the window says it, over the service. */
  const order = async (what, more = {}) => { n++; e.tell('option ' + ascii(JSON.stringify({ n, do: what, ...more }))); return until(now => now.n === n, `no answer to ${what} ${JSON.stringify(more)}`); };
  const picture = async name => {
    if (!pictures[name]) {
      e.tell('picture ' + name);
      const made = JSON.parse((await e.line(/PICTURE (.*)/))[1]);
      equal(made.name, name);
      pictures[name] = { png: fs.readFileSync(made.file).toString('base64'), scale: made.scale, isMask: made.isMask };
    }
    return pictures[name];
  };
  const all = now => [...now.row, ...now.rest].filter(Boolean);
  const find = (now, key) => { const found = all(now).find(control => control.key === key); ok(found, `${key} is missing: ${all(now).map(control => control.key)}`); return found; };
  try {
    await page.goto(await e.ask('new a4-portrait'));
    await page.waitForSelector('#dt-ds:not(.is-loading)');
    ok((await until(now => now.kind === 'page', 'the page')).row.length > 2, 'the page has a row');
    equal(await page.evaluate(() => document.getElementById('dt-ctx').getClientRects().length), 0, 'the page hides its own');

    const kinds = await page.evaluate(async () => {
      const D = window.DtDesigner, app = D.app;
      const ids = {};
      const all = await (await fetch('/api/assets')).json();
      const list = Array.isArray(all) ? all : Object.values(all).find(Array.isArray);
      app.addAssets(list);
      const two = list.slice(0, 2).map(one => ({ asset: one.key }));
      for (const [name, kind, extra] of [['text', 'text', { text: 'Garten' }], ['shape', 'star'], ['line', 'line'], ['image', 'image', { source: { asset: list[0].key } }], ['strip', 'strip', { items: [...two, null] }], ['icon', 'icon', { icon: 'star' }], ['qr', 'qr'], ['barcode', 'ean13']]) { app.addElement(kind, extra); ids[name] = app.sel[0]; }
      ids.multi = [ids.text, ids.shape];
      return ids;
    });
    const store = {};
    for (const [name, id] of [['page', null], ...Object.entries(kinds)]) {
      await page.evaluate(i => window.DtDesigner.app.select(i ? [].concat(i) : []), id);
      const row = await until(now => now.kind === name && !now.form && !now.menu, name);
      const kept = { row, opened: {} };
      for (const control of all(row).filter(one => one.opens && !one.off && !one.hidden)) {
        const now = await order('press', { key: control.key, x: 200, width: 60 });
        if (!now.form && !now.menu) { await page.evaluate(() => window.DtDesigner.popover.close()); continue; }   // the page draws it itself
        kept.opened[control.key] = now;
        await order('close', { id: (now.form ?? now.menu).id });
      }
      ok(Object.keys(kept.opened).length > 0, `${name}: nothing opens`);
      const wanted = JSON.stringify(kept).matchAll(/"picture":"([^"]+)"/g);
      kept.pictures = {};
      for (const one of new Set([...wanted].map(match => match[1]).filter(one => !one.startsWith('font:')).slice(0, 12))) kept.pictures[one] = await picture(one);
      store[name] = kept;
    }

    await page.evaluate(i => window.DtDesigner.app.select([i]), kinds.image);
    await until(now => now.kind === 'image', 'image');
    await order('press', { key: say('Zuschneiden', 'Crop') });
    const crop = await until(now => now.mode, 'cropping');
    ok(crop.row.some(one => one?.kind === 'slider') && crop.row.some(one => one?.main), 'cropping has a row of its own');
    store.crop = { row: crop, opened: {}, pictures: {} };
    await order('press', { key: crop.row.find(one => one?.main).key });

    // a word at the canvas follows what is done in the window
    await page.evaluate(i => window.DtDesigner.app.select([i]), kinds.text);
    let now = await until(one => one.kind === 'text', 'text');
    const text = () => page.evaluate(i => { const x = window.DtDesigner.app.element(i); return { size: x.fontSize, weight: x.fontWeight, colour: x.color, family: x.fontFamily, shadow: !!x.shadow }; }, kinds.text);
    const before = await text();
    now = await order('press', { key: say('Fett', 'Bold') });
    ok((await text()).weight >= 600 && find(now, say('Fett', 'Bold')).on === 'true', 'bold');
    now = await order('fill', { key: say('Schriftgröße', 'Font size'), value: 31, moving: false });
    equal([(await text()).size, find(now, say('Schriftgröße', 'Font size')).value], [31, 31]);
    now = await order('press', { key: say('Textfarbe', 'Text colour'), x: 300, width: 40 });
    ok(now.form.fields.length === 1 && now.form.fields[0].kind === 'paint' && now.form.fields[0].sets.length > 0, 'the colours');
    for (const value of ['#112233', '#223344', '#8a1c5b']) await order('fill', { form: now.form.id, key: now.form.fields[0].key, value, moving: value !== '#8a1c5b' });
    equal((await text()).colour, '#8a1c5b');
    await order('close', { id: now.form.id });
    now = await order('press', { key: say('Schrift', 'Font') });
    const family = now.form.fields[0].options.find(one => one.value !== before.family && one.picture);
    const letters = await picture(family.picture);
    ok(letters.isMask && letters.scale === 2 && Buffer.from(letters.png, 'base64').subarray(1, 4).toString() === 'PNG', 'a font in its own letters');
    await order('fill', { form: now.form.id, key: now.form.fields[0].key, value: family.value });
    equal((await text()).family, family.value);
    // an order for something that has gone does nothing, and the next one works
    await order('fill', { form: 'p99999', key: 'x', value: 1 });
    await order('press', { key: 'gibt es nicht' });
    now = await order('press', { key: say('Unterstrichen', 'Underlined') });
    ok(find(now, say('Unterstrichen', 'Underlined')).on === 'true', 'it goes on');
    equal(e.problems, []);

    if (isRecording) {
      fs.mkdirSync(rows, { recursive: true });
      const names = german ? Object.keys(store) : ['text'];
      for (const name of names) {
        const kept = store[name];
        if (kept.opened[say('Schrift', 'Font')]) { const list = kept.opened[say('Schrift', 'Font')].form.fields[0]; list.options = list.options.slice(0, 24); for (const one of list.options.slice(0, 10)) if (one.picture) kept.pictures[one.picture] = await picture(one.picture); kept.pictures['font:' + before.family] = await picture('font:' + before.family); }
        fs.writeFileSync(path.join(rows, `${language}-${name}.json`), JSON.stringify(kept, null, 1) + '\n');
      }
    }
  } catch (error) { console.log(`FAIL ${language} ${error.stack.slice(0, 900)}`); process.exitCode = 1; for (const problem of new Set(e.problems)) console.log('problem ' + problem); }
  finally { await e.end(); }
}

await Promise.all([run('de'), run('en')]);
if (!process.exitCode) console.log(`all good, ${checks} checks`);
