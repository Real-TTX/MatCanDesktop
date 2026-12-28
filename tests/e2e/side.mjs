// The column at the left between the real page and the real service: what the page describes arrives, orders come back, tiles are dragged onto the design, files go to the pictures. The window itself is not
// here (tests/MatCanDesktop.Tests/SideColumnTests.cs).
//   node side.mjs [--record]
// --record writes what the page has said into tests/MatCanDesktop.Tests/Sides, where those tests draw it: run it again when an area of the editor has changed.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { repository, start } from './host.mjs';

const isRecording = process.argv.includes('--record');
const sides = path.join(repository, 'tests/MatCanDesktop.Tests/Sides');
let checks = 0;
const ascii = text => text.replace(/[^ -~]/g, letter => '\\u' + letter.charCodeAt(0).toString(16).padStart(4, '0'));
const equal = (a, b, what) => { checks++; assert.deepEqual(a, b, what); };
const ok = (value, what) => { checks++; assert.ok(value, what); };

async function run(language) {
  const e = await start({ language });
  const { page } = e;
  const german = language === 'de';
  const say = (de, en) => german ? de : en;
  let said = null, n = 0, full = 0;
  page.on('request', request => {
    if (new URL(request.url()).pathname !== '/app/side') return;
    const now = JSON.parse(request.postData());
    if (now.same) said = { ...said, n: now.n };
    else { said = now; full++; }
  });
  const until = async (fits, what) => {
    for (const begin = Date.now(); !(said && fits(said));) {
      if (Date.now() - begin > 8000) throw new Error(`${what}: ${said?.current} ${JSON.stringify(said?.panel?.blocks?.map(one => [one.key, one.items?.length, one.more]) ?? said?.panel).slice(0, 700)}`);
      await new Promise(resolve => setTimeout(resolve, 10));
    }
    return said;
  };
  const order = async (what, more = {}) => { n++; e.tell('side ' + ascii(JSON.stringify({ n, do: what, ...more }))); return until(now => now.n === n, `no answer to ${what} ${JSON.stringify(more)}`); };
  const pictures = {};
  const picture = async name => {
    if (!pictures[name]) {
      e.tell('picture ' + ascii(JSON.stringify(name)));
      const made = JSON.parse((await e.line(/PICTURE (.*)/))[1]);
      equal(made.name, name);
      pictures[name] = { png: fs.readFileSync(made.file).toString('base64'), scale: made.scale, isMask: made.isMask };
    }
    return pictures[name];
  };
  const blocks = kind => (said.panel?.blocks ?? []).filter(block => block.kind === kind);
  const block = (kind, key) => { const found = blocks(kind).find(one => key === undefined || one.key === key || one.title === key || one.text === key); ok(found, `no ${kind} ${key ?? ''} in ${(said.panel?.blocks ?? []).map(one => one.key)}`); return found; };
  const elements = () => page.evaluate(() => window.DtDesigner.app.page().elements.map(one => ({ id: one.id, type: one.type, x: one.x, y: one.y, w: one.w, h: one.h, text: one.text, asset: one.source?.asset, icon: one.icon })));
  const open = async id => { if (said.current !== id || said.panel?.back) await order('area', { id }); return until(now => now.current === id && now.panel, id); };
  const store = {};
  /** What an area says, with the pictures of what stands at its top. */
  const keep = async (name, most = 40) => {
    const kept = { side: said, pictures: {} };
    const wanted = blocks('tiles').flatMap(grid => grid.items.slice(0, 12).flatMap(item => [item.picture, ...(item.variants ?? []).slice(0, 4).map(one => one.picture)])).filter(Boolean);
    for (const one of [...new Set(wanted)].slice(0, most)) kept.pictures[one] = await picture(one);
    store[name] = kept;
  };
  try {
    // As the window is: beside the column there is little room, and it is no tablet for that.
    await page.setViewportSize({ width: 816, height: 700 });
    // A list, as only a server has one.
    await page.route(/\/api\/datalists$/, route => route.fulfill({ json: [{ id: 7, name: say('Sorten', 'Kinds'), rowCount: 2 }] }));
    await page.route(/\/api\/datalists\/7\/rows$/, route => route.fulfill({ json: { id: 7, name: 'x', columns: [], assets: {}, rows: [{ id: 1, values: { Name: 'Apfel' }, copies: 1, isActive: true }, { id: 2, values: { Name: 'Birne' }, copies: 2, isActive: true }] } }));
    await page.goto(await e.ask('new a4-portrait'));
    await page.waitForSelector('#dt-ds:not(.is-loading)');
    await until(now => now.panel?.blocks?.some(one => one.kind === 'tiles'), 'the first area');
    equal(said.current, 'templates', 'an empty design begins with the templates');
    equal(await page.evaluate(() => ['dt-rail', 'dt-panel'].map(id => document.getElementById(id).getClientRects().length)), [0, 0], 'the page hides its own');
    equal(await page.evaluate(() => { const at = document.getElementById('dt-viewport').getBoundingClientRect(); return [at.left, at.width]; }), [0, 816], 'the design has all of the page');
    ok(said.areas.filter(area => !area.hidden).length === 7 && said.areas.every(area => area.label && area.icon), 'the areas');

    // ---- templates
    let grid = block('tiles');
    ok(grid.look === 'template' && grid.turns && grid.items.length > 20 && grid.items[0].picture.startsWith('media:'), 'templates');
    ok(blocks('list').length === 2 && blocks('list').every(list => list.pair && list.options.length > 3), 'their filters');
    await keep('templates', 8);
    const turned = grid.items.find(item => item.variants?.length > 1);
    await order('turn', { key: grid.key, item: turned.key, part: turned.variants[1].key });
    const after = block('tiles').items.find(item => item.key === turned.key);
    ok(after.current === 1 && after.picture === turned.variants[1].picture && after.detail === turned.variants[1].title, 'a template shows its second variant');
    await order('fill', { key: 'search', value: say('Geburtstag', 'birthday') });
    await until(now => now.panel.blocks.some(one => one.kind === 'tiles' && one.items[0].key !== grid.items[0].key) || now.panel.blocks.some(one => one.kind === 'hint'), 'a search');
    ok(said.panel.place !== store.templates.side.panel.place, 'it begins at the top again');
    await order('fill', { key: 'search', value: '' });
    await until(now => now.panel.blocks.find(one => one.kind === 'tiles')?.items.length === grid.items.length, 'all of them again');

    // ---- elements
    await open('elements');
    await until(() => blocks('tiles').some(one => one.key === 'tiles:flags'), 'the elements');
    await keep('elements', german ? 60 : 90);
    ok(Object.values(store.elements.pictures).every(one => Buffer.from(one.png, 'base64').subarray(1, 4).toString() === 'PNG' && one.scale === 2), 'their pictures');
    ok(store.elements.pictures['icon:star'].isMask && !store.elements.pictures['kind:rect'].isMask, 'an icon is a shape');
    let there = await elements();
    await order('press', { key: 'tiles:shapes', item: 'kind:rect' });
    let now = await elements();
    equal(now.length, there.length + 1, 'a press adds it');
    // a motif in another colour
    const motif = block('tiles', 'tiles:motifs').items.find(item => item.variants?.length > 1);
    ok(motif.variants.every(one => one.colours.length === 1 || one.colours.length === 4), 'the colours of its dots');
    await order('press', { key: 'tiles:motifs', item: motif.key, part: motif.variants[1].key });
    equal((await elements()).at(-1).asset, motif.variants[1].key);
    equal(block('tiles', 'tiles:motifs').items.find(item => item.key === motif.key).current, 1, 'and it stays that colour');

    // ---- dragged out of the window
    const viewport = await page.evaluate(() => { const at = document.getElementById('dt-sheet').getBoundingClientRect(); return { x: at.left, y: at.top, w: at.width, h: at.height }; });
    const at = { x: Math.round(viewport.x + viewport.w * 0.3), y: Math.round(viewport.y + viewport.h * 0.7) };
    const drag = (more, phase, x, y) => order('drag', { ...more, phase, x, y });
    const circle = { key: 'tiles:shapes', item: 'kind:ellipse' };
    there = await elements();
    const wasFull = full;
    await drag(circle, 'start', -120, 300);
    equal(await page.locator('.dt-dragghost').count(), 1, 'it hangs on the pointer');
    for (let step = 1; step <= 8; step++) await drag(circle, 'move', -120 + (at.x + 120) * step / 8, 300 + (at.y - 300) * step / 8);
    equal(full, wasFull, 'the column is not described again on the way');
    const ghost = await page.locator('.dt-dragghost').boundingBox();
    ok(Math.abs(ghost.x + ghost.width / 2 - at.x) < 1.5 && Math.abs(ghost.y + ghost.height / 2 - at.y) < 1.5, `at the pointer ${JSON.stringify(ghost)} ${JSON.stringify(at)}`);
    await drag(circle, 'end', at.x, at.y);
    now = await elements();
    equal([now.length, now.at(-1).type, await page.locator('.dt-dragghost').count()], [there.length + 1, 'shape', 0], 'and is dropped');
    const placed = await page.evaluate(() => { const app = window.DtDesigner.app, one = app.page().elements.at(-1), sheet = document.getElementById('dt-sheet').getBoundingClientRect(); return { x: sheet.left + (one.x + one.w / 2) * app.scale(), y: sheet.top + (one.y + one.h / 2) * app.scale() }; });
    ok(Math.abs(placed.x - at.x) < 12 && Math.abs(placed.y - at.y) < 12, `where the pointer was ${JSON.stringify(placed)} ${JSON.stringify(at)}`);
    for (const last of ['cancel', 'outside', 'escape']) {
      await drag(circle, 'start', -50, 100);
      await drag(circle, 'move', at.x, at.y);
      if (last === 'escape') { await page.keyboard.press('Escape'); equal(await page.locator('.dt-dragghost').count(), 0, 'Escape lets it go'); }
      await (last === 'outside' ? drag(circle, 'end', -50, 100) : last === 'cancel' ? order('drag', { ...circle, phase: 'cancel' }) : drag(circle, 'end', at.x, at.y));
      equal([(await elements()).length, await page.locator('.dt-dragghost').count()], [now.length, 0], `nothing is left of it: ${last}`);
    }
    // a variant that was dragged out of the flyout
    const other = { key: 'tiles:motifs', item: motif.key, part: motif.variants[0].key };
    await drag(other, 'start', -120, 300);
    await drag(other, 'end', at.x, at.y);
    equal((await elements()).at(-1).asset, motif.variants[0].key);

    // ---- a whole section, page by page
    await order('press', { key: block('heading', 'Icons').key });
    await until(() => blocks('back').length === 1 && blocks('tiles').length === 1, 'the icons');
    const icons = block('tiles').items.length;
    ok(block('tiles').look === 'icon' && icons > 20, 'the icons one uses most');
    await keep('icons', 60);
    await order('fill', { key: 'search', value: say('Käse', 'cheese') });
    await until(() => blocks('tiles').some(one => one.look === 'icon' && one.items.length < icons), 'found');
    await order('fill', { key: 'search', value: '' });
    await until(() => blocks('heading').length > 5, 'all sections again');
    await order('press', { key: block('heading', say('Grafiken', 'Graphics')).key });
    await until(() => blocks('back').length === 1 && blocks('tiles')[0]?.more, 'the graphics');
    const first = block('tiles').items.length;
    ok(first < 60, `not all at once: ${first}`);
    await keep('motifs', 10);
    await order('more', { key: block('tiles').key });
    await until(() => blocks('tiles')[0].items.length > first, 'more of them');
    await order('press', { key: block('back').key });
    await until(() => blocks('heading').length > 5, 'back');

    // ---- text
    await open('text');
    await until(() => blocks('tiles').length > 2, 'the texts');
    await keep('text', 16);
    ok(Object.entries(store.text.pictures).some(([name, one]) => name.startsWith('line:') && one.isMask) && Object.keys(store.text.pictures).some(name => name.startsWith('combo:')), 'lines in their letters, and combinations');
    there = await elements();
    await order('press', { key: block('tiles').key, item: 'text:heading' });
    ok((await elements()).length === there.length + 1, 'a heading');
    await page.keyboard.press('Escape');
    const combo = blocks('tiles').find(one => one.look === 'combo');
    await drag({ key: combo.key, item: combo.items[0].key }, 'start', -100, 200);
    await drag({ key: combo.key, item: combo.items[0].key }, 'move', at.x, at.y);
    ok((await page.locator('.dt-dragghost svg').count()) > 0, 'its picture is drawn when it is needed');
    there = await elements();
    await drag({ key: combo.key, item: combo.items[0].key }, 'end', at.x, at.y);
    ok((await elements()).length > there.length, 'and it is dropped');
    const chips = block('chips');
    await order('fill', { key: chips.key, value: chips.options[1].value });
    equal(block('chips').value, chips.options[1].value, 'one occasion');
    await open('brand');
    await keep('brand');

    // ---- pictures, from files
    await open('uploads');
    const files = [path.join(repository, 'tests/EditorHost/pick.png')].filter(fs.existsSync);
    ok(files.length === 1, 'a picture to drop');
    ok(!block('drop').off, 'files can be dropped');
    e.tell('drop ' + files.join('|'));
    await until(() => blocks('tiles').some(one => one.look === 'media'), 'the picture is there');
    await keep('uploads');
    const file = block('tiles').items[0];
    there = await elements();
    await order('press', { key: block('tiles').key, item: file.key });
    ok((await elements()).length === there.length + 1 && (await elements()).at(-1).type === 'image', 'and in the design');
    // on the page itself they are dropped as ever; the window asks for more with the button of the area
    await order('press', { key: blocks('button').find(one => one.main).key });
    await e.line(/PICK True image/);

    // ---- the pages above an area are forms
    const text = await page.evaluate(() => { const D = window.DtDesigner, id = D.app.page().elements.find(one => one.type === 'text').id; D.app.select([id]); return id; });
    for (const id of ['position', 'effects', 'adjust']) {
      if (id === 'adjust') await page.evaluate(() => { const D = window.DtDesigner; D.app.select([D.app.page().elements.find(one => one.type === 'image' && one.source?.asset).id]); });
      await page.evaluate(one => window.DtDesigner.panels.open(one), id);
      await until(one => one.panel?.id === id && one.panel.form, id);
      ok(said.panel.back && said.panel.form.fields.length > 2, `${id} is a form: ${said.panel.form.fields.length}`);
      equal(await page.evaluate(() => document.getElementById('dt-panel').getClientRects().length), 0, 'in the column, not in the page');
      store[id] = { side: said, pictures: {} };
      for (const name of new Set([...JSON.stringify(said).matchAll(/"picture":"([^"]+)"/g)].map(match => match[1]))) store[id].pictures[name] = await picture(name);
    }
    const slider = said.panel.form.fields.find(field => field.kind === 'slider');
    for (const [value, moving] of [[slider.min + slider.step, true], [slider.min + slider.step * 4, true], [slider.min + slider.step * 6, false]]) await order('fill', { form: 'adjust', key: slider.key, value, moving });
    await until(one => Math.abs(one.panel.form.values[slider.key] - (slider.min + slider.step * 6)) < slider.step / 2, 'the slider stays there');
    await page.evaluate(id => window.DtDesigner.app.select([id]), text);
    await page.evaluate(() => window.DtDesigner.panels.open('effects'));
    await until(one => one.panel?.id === 'effects', 'the effects');
    await order('back');
    ok(!said.panel?.back, 'back to the area');

    // ---- the layers
    const made = await page.evaluate(() => {
      const { app } = window.DtDesigner;
      app.page().elements.map(one => one.id).forEach(id => { app.select([id]); app.deleteSelection(); });
      const ids = ['rect', 'ellipse', 'text', 'line'].map(kind => { app.addElement(kind); return app.page().elements.at(-1).id; });
      app.select(ids.slice(0, 2));
      app.group();
      const all = { rect: ids[0], ellipse: ids[1], text: ids[2], line: ids[3], group: app.sel[0] };
      app.select([all.text]);
      return all;
    });
    const tree = () => page.evaluate(() => { const of = list => list.map(one => one.id + (one.children ? '(' + of(one.children) + ')' : '')).join(' '); return of(window.DtDesigner.app.page().elements); });
    const layers = () => block('layers').rows;
    await open('layers');
    await until(() => blocks('layers')[0]?.rows.length === 5, 'the layers');
    equal(layers().map(row => row.id), [made.line, made.text, made.group, made.ellipse, made.rect], 'the front one first');
    await order('press', { key: 'layers', item: made.line, part: 'eye' });
    await order('press', { key: 'layers', item: made.rect, part: 'lock' });
    ok(layers()[0].hidden && layers()[4].locked && layers()[1].selected, 'hidden, locked and chosen');
    await keep('layers');
    await order('fill', { key: 'layers', item: made.text, value: say('Überschrift', 'Headline – big') });
    equal(layers()[1].title, say('Überschrift', 'Headline – big'));
    await order('move', { key: 'layers', item: made.line, to: made.group, where: 'into' });
    equal(await tree(), `${made.group}(${made.rect} ${made.ellipse} ${made.line}) ${made.text}`, 'into the group');
    await order('press', { key: 'layers', item: made.group, part: 'fold' });
    equal(layers().length, 2, 'the group is closed');
    await order('area', { id: 'layers' });
    ok(said.panel === null && said.current === null, 'a second press closes it');

    // ---- the fields
    await open('data');
    await order('press', { key: blocks('heading').find(one => one.action).key });
    await until(() => blocks('form').some(one => one.first), 'the form of a field');
    const form = block('form');
    await order('fill', { key: form.key, item: form.form.fields[0].key, value: '1 x', moving: true });
    await order('press', { key: form.key, part: 'enter' });
    await until(() => blocks('form')[0]?.wrong, 'a key that is none');
    await keep('newfield');
    await order('fill', { key: form.key, item: form.form.fields[0].key, value: 'Name', moving: true });
    await order('press', { key: form.key, part: 'enter' });
    await until(() => blocks('card').length === 1, 'the field is there');
    await page.evaluate(() => { const { app } = window.DtDesigner; app.addField({ key: 'Preis', label: 'Preis', type: 'price', sample: '2.99' }); app.addField({ key: 'Hinweis', label: 'Hinweis', type: 'multiline', sample: 'Frisch vom Feld\nJeden Tag' }); app.addField({ key: 'Bild', label: 'Bild', type: 'image', sample: '' }); });
    await until(() => blocks('card').length === 4, 'four fields');
    await order('press', { key: blocks('card')[1].key });
    await page.evaluate(() => { const { app } = window.DtDesigner; app.addElement('text', { text: '{{Fehlt}}' }); });
    await until(() => blocks('alert').length === 1 && blocks('card').some(one => one.open), 'a card is open, a field is missing');
    await keep('data');
    const sample = blocks('card')[0].blocks.find(one => one.kind === 'form');
    await order('fill', { key: sample.key, item: sample.form.fields[0].key, value: 'Käse', moving: false });
    equal(await page.evaluate(() => window.DtDesigner.app.doc.fields[0].sample), 'Käse', 'a sample');
    await order('press', { key: block('alert').key, part: '0' });
    await until(() => !blocks('alert').length && blocks('card').length === 5, 'the missing field is made');
    if (blocks('list')[0]?.options.length > 1) {
      await order('fill', { key: blocks('list')[0].key, value: blocks('list')[0].options[1].value });
      await until(() => blocks('step').length === 1, 'the rows of the list');
      await keep('preview');
      await order('press', { key: 'step', part: 'on' });
      await until(() => blocks('step')[0].on.off || blocks('step')[0].text.includes('2'), 'the second row');
    } else throw new Error('no list: ' + JSON.stringify(blocks('list')));
    await open('elements');
    await order('close');
    equal(said.panel, null, 'closed');
    await open('elements');

    // ---- while the page asks something nothing here can be used
    await page.evaluate(() => { const one = document.createElement('dialog'); one.id = 'probe'; document.body.appendChild(one); one.showModal(); });
    await until(one => one.off, 'a question');
    await page.evaluate(() => document.getElementById('probe').remove());
    await until(one => !one.off, 'answered');
    // an order for something that has gone does nothing, and the next one works
    for (const wrong of [['press', { key: 'gibt es nicht' }], ['press', { key: 'tiles:shapes', item: 'weg' }], ['drag', { key: 'x', item: 'y', phase: 'start', x: 1, y: 1 }], ['drag', { phase: 'end', x: 1, y: 1 }], ['fill', { form: 'weg', key: 'x', value: 1 }], ['neu', {}]]) await order(...wrong);
    equal(e.problems, []);
    // the word that leads to the brand leaves the design
    await open('text');
    const word = blocks('hint').find(one => one.parts.some(part => part.link));
    n++;
    e.tell('side ' + ascii(JSON.stringify({ n, do: 'press', key: word.key, part: word.parts.find(part => part.link).link })));
    await e.line(/LEAVE Brand/);

    if (isRecording) {
      fs.mkdirSync(sides, { recursive: true });
      for (const name of german ? Object.keys(store) : ['elements', 'uploads']) fs.writeFileSync(path.join(sides, `${language}-${name}.json`), JSON.stringify(store[name]) + '\n');
    }
  } catch (error) { console.log(`FAIL ${language} ${error.stack.slice(0, 1200)}`); process.exitCode = 1; for (const problem of new Set(e.problems)) console.log('problem ' + problem); }
  finally { await e.end(); }
}

await Promise.all([run('de'), run('en')]);
if (!process.exitCode) console.log(`all good, ${checks} checks`);
