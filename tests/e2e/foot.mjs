// What lies below the design, between the real page and the real service: the pages, their pictures and menus, the zoom. The window itself is not here (tests/MatCanDesktop.Tests/PageFootTests.cs).
//   node foot.mjs [--record]
// --record writes what the page has said into tests/MatCanDesktop.Tests/Feet, where those tests draw it.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { repository, start } from './host.mjs';

const isRecording = process.argv.includes('--record');
const feet = path.join(repository, 'tests/MatCanDesktop.Tests/Feet');
let checks = 0;
const equal = (a, b, what) => { checks++; assert.deepEqual(a, b, what); };
const ok = (value, what) => { checks++; assert.ok(value, what); };

async function run(language) {
  const e = await start({ language });
  const { page } = e;
  let said = null, n = 0;
  page.on('request', request => { if (new URL(request.url()).pathname === '/app/foot') said = JSON.parse(request.postData()); });
  const until = async (fits, what) => { for (const begin = Date.now(); !(said && fits(said)); await new Promise(resolve => setTimeout(resolve, 10))) if (Date.now() - begin > 8000) throw new Error(`${what}: ${JSON.stringify(said).slice(0, 600)}`); return said; };
  const order = async (what, more = {}) => { n++; e.tell('foot ' + JSON.stringify({ n, do: what, ...more })); return until(now => now.n === n, `no answer to ${what}`); };
  const picture = async name => { e.tell('picture ' + JSON.stringify(name)); const made = JSON.parse((await e.line(/PICTURE (.*)/))[1]); equal(made.name, name); return { png: fs.readFileSync(made.file).toString('base64'), scale: made.scale, isMask: made.isMask }; };
  const store = {};
  const keep = async name => { store[name] = { foot: said, pictures: {} }; for (const one of store[name].foot.pages) store[name].pictures[one.picture] = await picture(one.picture); };
  try {
    await page.setViewportSize({ width: 816, height: 700 });
    await page.goto(await e.ask('new a4-landscape'));
    await page.waitForSelector('#dt-ds:not(.is-loading)');
    await until(now => now.pages.length === 1, 'the foot');
    equal(await page.evaluate(() => document.getElementById('dt-bottom').getClientRects().length), 0, 'the page hides its own');
    equal(await page.evaluate(() => { const at = document.getElementById('dt-viewport').getBoundingClientRect(); return [at.top, at.bottom]; }), [0, 700], 'the design has all of the page');
    ok(!said.moves && said.zoom.fits && said.snaps && !said.folded, 'one page, as large as there is room');
    ok(Object.values(said.words).every(Boolean) && Object.keys(said.words).length === 8, 'its words');

    // ---- pages
    await order('add');
    await order('add');
    const ids = said.pages.map(one => one.id);
    equal([ids.length, said.current, said.count], [3, ids[2], '3 / 3']);
    await page.evaluate(() => { const { app } = window.DtDesigner; ['#e11d48', '#2563eb', '#16a34a'].forEach((fill, at) => { app.setPage(at); app.addElement('rect', { x: 20, y: 20, w: 120 + at * 40, h: 90, fill }); }); app.setPage(1); });
    await until(now => now.current === ids[1], 'the second page');
    // The pictures get their new names a moment after the change.
    await page.waitForTimeout(700);
    await keep('pages');
    const before = said.pages.map(one => one.picture);
    await order('move', { id: ids[0], to: 2 });
    equal(said.pages.map(one => one.id), [ids[1], ids[2], ids[0]], 'the first one goes to the end');
    await order('page', { id: ids[0] });
    equal([said.current, said.count], [ids[0], '3 / 3']);
    ok(before.includes(said.pages[2].picture), 'its picture is still the same');

    // ---- menus
    await order('menu', { id: ids[1] });
    ok(said.menu.page === ids[1] && said.menu.items.filter(Boolean).every(one => one.label), 'the menu of a page');
    if (language === 'de') store.menu = { foot: said, pictures: store.pages.pictures };
    await order('choose', { id: said.menu.id, at: [0] });
    equal([said.pages.length, said.menu], [4, null], 'a copy of it');
    await order('menu');
    ok(said.menu.page === null && said.menu.items.length > 5, 'the steps of the zoom');
    const at = said.menu.items.findIndex(one => /^200/.test(one?.label));
    await order('choose', { id: said.menu.id, at: [at] });
    await until(now => now.zoom.value === 200, 'twice as large');
    ok(!said.zoom.fits);

    // ---- zoom, snapping, fold
    await order('zoom', { value: 50 });
    await until(now => now.zoom.value === 50, 'half as large');
    await order('step', { by: 1 });
    await until(now => now.zoom.value > 50, 'one step');
    await order('fit');
    await until(now => now.zoom.fits, 'as large as there is room');
    await order('snap');
    await until(now => !now.snaps, 'no snapping');
    await order('snap');
    await order('fold');
    await until(now => now.folded, 'folded');
    await order('fold');
    await until(now => !now.folded, 'and open');
    equal(e.problems, []);

    const out = e.output().split('\n').filter(line => line.startsWith('FOOT ')).at(-1);
    ok(out?.includes(' 4 '), `the service has read it: ${out}`);
    if (isRecording) {
      fs.mkdirSync(feet, { recursive: true });
      for (const name of language === 'de' ? Object.keys(store) : ['pages']) fs.writeFileSync(path.join(feet, `${language}-${name}.json`), JSON.stringify(store[name]) + '\n');
    }
  } catch (error) { console.log(`FAIL ${language} ${error.stack.slice(0, 1200)}`); process.exitCode = 1; for (const problem of new Set(e.problems)) console.log('problem ' + problem); }
  finally { await e.end(); }
}

await Promise.all([run('de'), run('en')]);
if (!process.exitCode) console.log(`all good, ${checks} checks`);
