// The editor in English: every area, every kind of selection with its row, menus and dialogs. Whatever is still German is reported. node english.mjs
// Names that belong to somebody or to a design (templates, motifs, fonts, pictures, the words in a design) stay as they are and are left out.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { start } from './host.mjs';

const e = await start({ language: 'en' });
const { page } = e;
const german = new Map();
let places = 0;

/** Every text, title and name for screen readers that is on the page now. */
async function look(place) {
  places++;
  const found = await page.evaluate(() => {
    const names = '.dt-page, .dt-textedit, svg, script, style, .dt-font, .dt-fontpop__list, .dt-fontlist, .dt-motif, .dt-motifpop__title, .dt-tpl, .dt-tplcard, .dt-tplgrid, .dt-asset, .dt-icontile, .dt-media__tile, .dt-combo, .dt-textcombo, .dt-pages, option[data-name]';
    const out = [];
    const all = document.querySelectorAll('body *');
    for (const el of all) {
      if (el.closest(names) || el.closest('.dt-top')) continue;
      for (const name of ['title', 'aria-label', 'placeholder']) if (el.getAttribute(name)) out.push([el.getAttribute(name), el.className]);
      for (const node of el.childNodes) if (node.nodeType === 3 && node.data.trim()) out.push([node.data.trim(), el.className]);
    }
    return out;
  });
  // What the window draws: every text that stands in what the page says about its dialogs, its menu and its print.
  const isWord = key => ['title', 'label', 'text', 'detail', 'placeholder', 'group', 'reason', 'shortcut', 'keys', 'status', 'problem', 'meta'].includes(key);
  const walk = (value, key) => { if (typeof value === 'string') { if (isWord(key)) found.push([value, 'window']); } else if (value) for (const [name, one] of Object.entries(value)) walk(one, Array.isArray(value) ? key : name); };
  walk(e.asked()); walk(e.printView());
  for (const [text, where] of found) {
    if (/[äöüßÄÖÜ„]|\b(und|oder|der|die|das|den|dem|nicht|mit|für|ein|eine|einen|kein|keine|ist|sind|wird|auf|aus|von|zum|zur|wählen|hinzufügen|entfernen|ändern|Seiten?|Farben?|Schrift|Bild|Bilder|Rand|Ebenen?|Vorlagen?|Größe|Datei|Auswahl|Alle|Suchen|Abbrechen|Löschen|Zurück|Ecken|Schatten|Deckkraft|Drehung|Breite|Marke|Daten|Elemente)\b/.test(text) && !german.has(text)) german.set(text, `${place} (${where})`);
  }
}
const closeAll = async () => { for (let i = 0; i < 3; i++) await page.keyboard.press('Escape'); await page.evaluate(() => { window.DtDesigner.popover?.close?.(); window.DtDesigner.menu?.close?.(); document.querySelectorAll('dialog[open]').forEach(d => d.close()); }); };

try {
  await page.goto(await e.ask('new business-card'));
  await page.waitForSelector('#dt-ds:not(.is-loading)');
  assert.equal(await page.evaluate(() => document.documentElement.lang), 'en');
  const head = await e.state(now => now.File.length > 0);
  assert.deepEqual(head.File.filter(Boolean).map(entry => entry.Label), ['New design …', 'Make a copy', 'Change size …', 'Export …', 'Print', 'Pass on as a file …', 'Properties', 'History', 'Keyboard shortcuts']);
  assert.equal(await page.evaluate(() => DtText.point + DtText.locale), '.en-GB');

  // the areas of the column, and everything of "Elements"
  for (const area of await page.$$eval('#dt-rail button', list => list.map((b, i) => i))) {
    await page.evaluate(i => document.querySelectorAll('#dt-rail button')[i].click(), area);
    await page.waitForTimeout(250);
    await look('area ' + await page.textContent('#dt-panel-title'));
  }
  assert.deepEqual(await page.$$eval('#dt-rail button', list => list.map(b => b.textContent.trim().split(' ')[0])), ['Templates', 'Elements', 'Text', 'Pictures', 'Brand', 'Layers', 'Data']);

  // every kind of element with its row; every button of it that opens something, and the pages behind it
  const kinds = await page.evaluate(() => {
    const D = window.DtDesigner, app = D.app, W = app.doc.width;
    const make = { text: { type: 'text', text: 'Hello' }, shape: { type: 'shape', shape: 'rect' }, line: { type: 'line' }, icon: { type: 'icon', icon: 'star' }, qr: { type: 'qr', value: 'https://example.com' }, barcode: { type: 'barcode', format: 'code128', value: 'ABC' }, image: { type: 'image' }, strip: { type: 'imageStrip' } };
    const all = window.DtEngine.normalize(Object.assign({}, app.doc, { pages: [Object.assign({}, app.doc.pages[0], { elements: Object.keys(make).map((kind, i) => Object.assign({ id: 'k-' + kind, x: 2 + i * W / 10, y: 5, w: W / 10, h: 12 }, make[kind])) })] }));
    app.edit(doc => { doc.pages[0].elements.push(...all.pages[0].elements); }, { structure: true });
    return ['page', ...Object.keys(make).filter(kind => app.doc.pages[0].elements.some(el => el.id === 'k-' + kind)), 'several'];
  });
  assert.ok(kinds.length >= 9, 'kinds: ' + kinds);
  for (const kind of kinds) {
    const select = () => page.evaluate(k => { const app = window.DtDesigner.app; app.select(k === 'page' ? [] : k === 'several' ? ['k-shape', 'k-icon'] : ['k-' + k]); }, kind);
    await select();
    await page.waitForTimeout(120);
    await look('row of ' + kind);
    const count = await page.$$eval('#dt-ctx button', list => list.length);
    for (let i = 0; i < count; i++) {
      const isOpener = await page.evaluate(at => { const b = document.querySelectorAll('#dt-ctx button')[at]; if (!b || b.disabled || !(b.getAttribute('aria-haspopup') || b.querySelector('.dt-tb__chevron') || /Effect|Position|Adjust|More/.test(b.textContent + b.title))) return false; b.click(); return true; }, i);
      if (!isOpener) continue;
      await page.waitForTimeout(60);
      await look(`row of ${kind}, button ${i}`);
      await closeAll();
      await select();
    }
    await page.evaluate(() => { const D = window.DtDesigner, app = D.app, node = app.sel.length ? app.single() || app.selected?.()[0] : null; D.menu.open(node ? D.contextItems(node, { x: 5, y: 5 }) : D.pageMenuItems({ x: 5, y: 5 }), { x: 300, y: 200 }); });
    await look('context menu of ' + kind);
    await closeAll();
  }

  // the dialogs
  for (const entry of ['file-plus', 'scaling', 'download', 'keyboard']) {
    await e.press('file:' + entry);
    await e.dialog();
    await page.waitForTimeout(150);
    await look('dialog ' + entry);
    if (process.env.SHOTS) await page.screenshot({ path: path.join(process.env.SHOTS, `english-${entry}.png`) });
    await closeAll();
  }
  if (process.env.SHOTS) for (const [i, name] of ['templates', 'elements', 'text', 'pictures'].entries()) { await page.evaluate(at => { const b = document.querySelectorAll('#dt-rail button')[at]; if (b.getAttribute('aria-pressed') !== 'true') b.click(); }, i); await page.waitForTimeout(500); await page.screenshot({ path: path.join(process.env.SHOTS, `english-${name}.png`) }); }

  // what the service says
  const answer = await page.evaluate(() => window.DtDesigner.request('POST', '/api/designs/1/rename', { name: ' ' }));
  assert.equal(answer.data.error, 'Please enter the name.');

  await e.press('print');
  await e.printed();
  await look('print');
} catch (error) { console.log('FAIL ' + error.stack.slice(0, 800)); process.exitCode = 1; if (process.env.SHOTS) await page.screenshot({ path: path.join(process.env.SHOTS, 'english-fail.png') }); }
finally {
  for (const [text, place] of german) console.log(`${place}: ${text}`);
  for (const problem of [...new Set(e.problems)].filter(problem => !/400/.test(problem))) { console.log('problem ' + problem); process.exitCode = 1; }
  if (german.size) process.exitCode = 1;
  console.log(process.exitCode ? `${german.size} German texts in ${places} places` : `all good, ${places} places`);
  await e.end();
}
