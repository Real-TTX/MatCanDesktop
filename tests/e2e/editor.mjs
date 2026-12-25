// The editor without a server, end to end: what is done in the page has to arrive in the files. node editor.mjs [mac]
// "mac" pretends to be the browser of a Mac, where the program chooses the files and prints.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import zlib from 'node:zlib';
import { start, repository } from './host.mjs';

const mac = process.argv.includes('mac');
const e = await start({ mac });
const { page } = e;
let failed = 0;
async function step(name, work) {
  const begin = Date.now();
  try { await work(); console.log(`ok    ${name} (${Date.now() - begin} ms)`); }
  catch (error) { failed++; console.log(`FAIL  ${name}: ${String(error.stack ?? error).slice(0, 500)}`); await page.screenshot({ path: path.join(process.env.SHOTS ?? e.folder, `fail-${failed}.png`) }).catch(() => { }); }
}
const design = name => JSON.parse(fs.readFileSync(path.join(e.library, name + '.dtx.json'), 'utf8'));
const files = () => fs.readdirSync(e.library, { recursive: true }).filter(name => name.endsWith('.dtx.json') && !name.startsWith('.matcan')).sort();
const loaded = () => page.waitForSelector('#dt-ds:not(.is-loading)', { timeout: 20000 });
const saved = async () => { await page.evaluate(() => window.DtDesigner.save.flush()); await page.waitForSelector('#dt-state[data-state="saved"]'); };
const png = (() => {
  const chunk = (type, data) => { const body = Buffer.concat([Buffer.from(type), data]), all = Buffer.alloc(body.length + 8); all.writeUInt32BE(data.length); body.copy(all, 4); all.writeUInt32BE(zlib.crc32(body), body.length + 4); return all; };
  const head = Buffer.alloc(13); head.writeUInt32BE(40, 0); head.writeUInt32BE(30, 4); head[8] = 8; head[9] = 2;
  return Buffer.concat([Buffer.from('89504e470d0a1a0a', 'hex'), chunk('IHDR', head), chunk('IDAT', zlib.deflateSync(Buffer.alloc(30 * 121, 0x55))), chunk('IEND', Buffer.alloc(0))]);
})();

try {
  await step('nobody without the key', async () => {
    const other = await e.browser.newContext();
    for (const address of ['/', '/api/formats', '/api/designs/1', '/app/enter?key=0&to=/']) assert.equal((await other.request.get(e.origin + address)).status(), 403);
    await other.close();
  });

  await page.goto(await e.ask('new business-card'));
  await loaded();
  await step('a new design is no file before the first change', async () => { assert.deepEqual(files(), []); });

  await step('a text arrives in the file', async () => {
    await page.click('#dt-rail >> text=Text');
    await page.click('.dt-panel__body button >> nth=0');
    await page.keyboard.type('Hallo Öko „Käse“');
    await page.keyboard.press('Escape');
    await saved();
    const file = design('Unbenannt – Visitenkarte');
    assert.equal(file.format, 'matcan-design');
    assert.match(JSON.stringify(file.document), /Hallo Öko „Käse“/);
    assert.match(fs.readFileSync(path.join(e.library, 'Unbenannt – Visitenkarte.dtx.json'), 'utf8'), /Öko „Käse“/, 'the file can be read by a person');
  });

  await step('the preview of the list is made', async () => {
    const preview = path.join(e.library, '.matcan', 'vorschau', 'Unbenannt – Visitenkarte.png');
    for (let i = 0; i < 400 && !fs.existsSync(preview); i++) await page.waitForTimeout(25);
    assert.ok(fs.statSync(preview).size > 200);
  });

  await step('a new name renames the file, a taken one is refused', async () => {
    await page.fill('#dt-name', 'Hof: Karte/1');
    await page.press('#dt-name', 'Enter');
    await page.waitForFunction(() => document.getElementById('dt-name').value === 'Hof- Karte-1');
    assert.deepEqual(files(), ['Hof- Karte-1.dtx.json']);
    assert.ok(fs.existsSync(path.join(e.library, '.matcan', 'vorschau', 'Hof- Karte-1.png')));
  });

  await step('an uploaded picture lies in "Bilder" and is found again', async () => {
    await page.click('#dt-rail >> text=Uploads');
    if (mac) { await page.click('.dt-panel__body button >> nth=0'); await e.line(/PICK True/); }
    else {
      const [chooser] = await Promise.all([page.waitForEvent('filechooser'), page.click('.dt-panel__body button >> nth=0')]);
      await chooser.setFiles({ name: 'Mein Bild.png', mimeType: 'image/png', buffer: png });
    }
    await page.waitForSelector('.dt-panel__body img[src*="/media/mein-bild"]');
    assert.ok(fs.existsSync(path.join(e.library, 'Bilder', 'Mein Bild.png')));
    await page.click('.dt-panel__body img[src*="/media/mein-bild"]');
    await saved();
    assert.match(JSON.stringify(design('Hof- Karte-1').document), /mein-bild/);
  });

  await step('a file put into the folder by hand is there too', async () => {
    fs.mkdirSync(path.join(e.library, 'Bilder', 'Logos'), { recursive: true });
    fs.writeFileSync(path.join(e.library, 'Bilder', 'Logos', 'Hof.svg'), '<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><script>alert(1)</script><rect width="10" height="10" fill="#123456"/></svg>');
    await page.waitForTimeout(3100);
    const found = await page.evaluate(async () => { const list = await (await fetch('/api/assets?q=hof&category=logos')).json(); return { list, svg: await (await fetch(list[0].url)).text() }; });
    assert.equal(found.list[0].key, 'hof');
    assert.doesNotMatch(found.svg, /script/);
  });

  await step('a font of one\'s own', async () => {
    const font = fs.readdirSync(path.join(repository, 'external/MatCan/src/MatCan/wwwroot/fonts')).find(name => name.endsWith('.ttf') || name.endsWith('.woff2'));
    const bytes = [...fs.readFileSync(path.join(repository, 'external/MatCan/src/MatCan/wwwroot/fonts', font))];
    // The same bytes are one MatCan ships: they are recognised instead of being kept twice.
    const answer = await page.evaluate(async ([bytes, name]) => {
      const form = new FormData(); form.append('files', new File([new Uint8Array(bytes)], name)); form.append('files', new File(['kein Font'], 'kaputt.ttf'));
      const r = await fetch('/api/fonts/upload', { method: 'POST', body: form, headers: { RequestVerificationToken: document.querySelector('meta[name=dt-csrf]').content } });
      return { status: r.status, body: await r.json() };
    }, [bytes, font]);
    assert.equal(answer.status, 200);
    assert.equal(answer.body.uploaded.length, 1);
    assert.match(answer.body.errors[0].error, /keine Schriftdatei/);
    assert.equal(fs.existsSync(path.join(e.library, 'Schriften')), false);
  });

  await step('another computer saved meanwhile: nothing is overwritten', async () => {
    const file = path.join(e.library, 'Hof- Karte-1.dtx.json');
    const before = fs.readFileSync(file, 'utf8');
    const answer = await page.evaluate(async () => {
      const now = await (await fetch('/api/designs/1')).json();
      const post = body => fetch('/api/designs/1', { method: 'POST', body: JSON.stringify(body), headers: { 'Content-Type': 'application/json', RequestVerificationToken: document.querySelector('meta[name=dt-csrf]').content } });
      const r = await post({ revision: now.revision - 1, document: now.document });
      return { status: r.status, body: await r.json(), revision: now.revision };
    });
    assert.equal(answer.status, 409);
    assert.equal(answer.body.revision, answer.revision);
    assert.equal(fs.readFileSync(file, 'utf8'), before);
  });

  await step('a page of another site cannot write', async () => {
    const answer = await page.context().request.post(e.origin + '/api/designs/1/rename', { data: { name: 'x' }, headers: { Origin: 'https://example.com' } });
    assert.equal(answer.status(), 403);
  });

  await step('a download goes through the program', async () => {
    await page.click('#dt-download');
    await page.click('[data-fmt="pdf"]');
    await page.click('.dt-downloaddlg button:has-text("Herunterladen")');
    const [, size, name] = await e.line(/SAVE (\d+) (.*\.pdf)/, 30000);
    assert.ok(Number(size) > 1000);
    assert.equal(name.trim(), 'Hof- Karte-1.pdf');
    assert.equal(fs.readFileSync(path.join(e.folder, 'data', 'saved', name.trim())).subarray(0, 5).toString(), '%PDF-');
  });

  await step('the export has the picture in it', async () => {
    await page.waitForSelector('.dt-downloaddlg', { state: 'detached' });
    await page.click('#dt-file');
    await page.click('text=Exportieren (.dtx.json)');
    const [, , name] = await e.line(/SAVE (\d+) (.*\.dtx\.json)/);
    const out = JSON.parse(fs.readFileSync(path.join(e.folder, 'data', 'saved', name.trim()), 'utf8'));
    assert.deepEqual(out.assets.map(asset => asset.key), ['mein-bild']);
  });

  await step('the menu offers no credits of photos', async () => {
    await page.click('#dt-file');
    assert.equal(await page.locator('text=Bildnachweise').count(), 0);
    await page.keyboard.press('Escape');
  });

  await step('printing', async () => {
    await page.click('#dt-print');
    await page.waitForSelector('#dt-run-print:not([disabled])', { timeout: 20000 });
    assert.equal(await page.locator('.dt-opage').count(), 1);
    if (mac) {
      await page.click('#dt-run-print');
      const [, size] = await e.line(/PRINT (\d+) .*\.pdf/, 30000);
      assert.ok(Number(size) > 1000);
    } else {
      await page.evaluate(() => { window.print = () => { document.title = 'printed'; }; });
      await page.click('#dt-run-print');
      assert.equal(await page.title(), 'printed');
    }
    await page.click('#dt-run-back');
    await loaded();
  });

  await step('leaving saves what was typed last', async () => {
    await page.click('#dt-rail >> text=Text');
    await page.click('.dt-panel__body button >> nth=0');
    await page.keyboard.type('Zuletzt');
    e.tell('leave');
    await e.line(/ASKED True/);
    await e.line(/LEAVE Left/, 10000);
    assert.match(JSON.stringify(design('Hof- Karte-1').document), /Zuletzt/);
  });

  await step('the ways out of the editor', async () => {
    for (const [click, exit] of [['Eigenschaften', /LEAVE Details 1/], ['Verlauf', /LEAVE Versions 1/]]) {
      await page.goto(await e.ask('open 1'));
      await loaded();
      await page.click('#dt-file');
      await page.click(`[role="menuitem"]:has-text("${click}")`);
      await e.line(exit);
    }
    await page.goto(await e.ask('open 1'));
    await loaded();
    await page.click('#dt-back');
    await e.line(/LEAVE Start/);
  });

  await step('a copy of the design', async () => {
    await page.goto(await e.ask('open 1'));
    await loaded();
    await page.click('#dt-file');
    await page.click('[role="menuitem"]:has-text("Kopie erstellen")');
    await page.waitForURL(url => !url.pathname.startsWith('/Designs/1/') && url.pathname.endsWith('/Designer'));
    await loaded();
    assert.deepEqual(files(), ['Hof- Karte-1 (Kopie).dtx.json', 'Hof- Karte-1.dtx.json']);
  });

  await step('a template with its variants', async () => {
    await page.goto(await e.ask('template gartenparty-wimpel'));
    await loaded();
    await saved();
    assert.equal(files().length, 3);
  });

  await step('the dark look of the program', async () => {
    e.tell('theme dark');
    await page.waitForSelector('html[data-theme="dark"]');
    e.tell('theme system');
    await page.waitForSelector('html:not([data-theme])');
  });

  // Refused on purpose above.
  const problems = [...new Set(e.problems)].filter(problem => !/ (409|403) |status of (409|403)|^(409|403) /.test(problem));
  await step('nothing went wrong in the page', async () => { assert.deepEqual(problems.slice(0, 10), []); });
} finally { if (process.argv.includes('verbose')) console.log(e.output().replace(/key=\w+/g, 'key=…')); await e.end(); }
console.log(failed ? `${failed} failed` : 'all good');
process.exit(failed ? 1 : 0);
