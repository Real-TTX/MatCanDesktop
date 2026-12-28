// What only a design of a server asks, drawn by the window: sharing, who made the pictures, more fonts, where a copy goes. server.mjs calls it; with --record it writes what the page has said into
// tests/MatCanDesktop.Tests/Dialogs, where PageDialogTests draws it. What comes from providers is made up here: nothing goes out.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { repository } from './host.mjs';

const folder = path.join(repository, 'tests/MatCanDesktop.Tests/Dialogs');
const fonts = path.join(repository, 'external/MatCan/src/MatCan/wwwroot/fonts');
const FONTS = [['lora', 'Lora', 'DancingScript-Variable.ttf'], ['oswald', 'Oswald', 'BebasNeue-Regular.ttf'], ['caveat', 'Caveat', 'Caveat-Variable.ttf'], ['gone', 'Ohne Vorschau', null]];
const CREDITS = { items: [
  { key: 'a', name: 'hafen', title: 'Hafen am Morgen', author: 'Anna Muster', authorUrl: 'https://example.com/anna', catalogName: 'Demo', catalogUrl: 'https://example.com/', licence: { name: 'CC BY 4.0', url: 'https://example.com/by' }, sourceUrl: 'https://example.com/hafen' },
  { key: 'b', name: 'wald', title: 'Wald', author: null, catalogName: 'Demo', catalogUrl: null, licence: { name: 'CC0', url: null }, sourceUrl: null, attribution: 'Wald, Demo, CC0' }] };

/** Before the page is opened: it asks for the catalogues once. */
export async function provide(page) {
  await page.route(/\/api\/catalogs(\/|\?|$)/, route => {
    const at = new URL(route.request().url());
    if (at.pathname.endsWith('/import')) return route.fulfill({ json: { kind: 'font', family: 'Oswald', faces: 2, reused: false, spaceId: 1 } });
    if (at.pathname.includes('/thumb/')) return route.fulfill({ path: path.join(fonts, at.pathname.split('/').at(-1)), contentType: 'font/ttf' });
    if (at.pathname.endsWith('/collections')) return route.fulfill({ json: [{ id: 'sans', name: 'Serifenlos' }, { id: 'script', name: 'Handschrift' }] });
    if (!at.pathname.endsWith('/search')) return route.fulfill({ json: [{ id: 'demofonts', name: 'Demo', kinds: ['font'], caps: {}, hasPictures: false, notice: 'Schriften von Demo.', provider: { text: 'Mehr bei Demo', url: 'https://example.com/fonts' } }] });
    const q = at.searchParams.get('q').toLowerCase();
    return route.fulfill({ json: { page: 1, hasMore: false, items: FONTS.filter(([, title]) => title.toLowerCase().includes(q)).map(([id, title, file]) => ({ id, title, thumb: file && '/api/catalogs/thumb/' + file })) } });
  });
  await page.route(/\/api\/designs\/\d+\/credits/, route => route.fulfill({ json: CREDITS }));
}

export async function shared({ e, person, server, design, step, isRecording }) {
  const { page } = e;
  const top = () => e.asked().dialogs.at(-1);
  const block = key => top().blocks.find(one => one.key === key);
  const until = async (fits, what) => { for (const begin = Date.now(); ;) { if (e.asked() && fits(e.asked())) return top(); if (Date.now() - begin > 10000) throw new Error(`${what}: ${JSON.stringify(e.asked()).slice(0, 700)}`); await new Promise(resolve => setTimeout(resolve, 15)); } };
  const opened = title => until(now => now.dialogs.at(-1)?.title.startsWith(title), title);
  const closed = () => until(now => !now.dialogs.length, 'all are closed');
  const order = (what, more) => e.answer(what, { id: top().id, ...more });
  const keep = async (name, language = 'de') => {
    if (!isRecording) return;
    const text = JSON.stringify(e.asked()).replaceAll(server, 'https://matcan.example.com'), pictures = {};
    for (const [, tile] of text.matchAll(/"picture":("(?:[^"\\]|\\.)*")/g)) {
      e.tell('picture ' + tile.replace(/[^ -~]/g, letter => '\\u' + letter.charCodeAt(0).toString(16).padStart(4, '0')));
      const made = JSON.parse((await e.line(/PICTURE (.*)/))[1]);
      pictures[made.name] = { png: fs.readFileSync(made.file).toString('base64'), scale: made.scale, isMask: made.isMask };
    }
    fs.writeFileSync(path.join(folder, `${language}-${name}.json`), JSON.stringify({ dialogs: JSON.parse(text), pictures }) + '\n');
  };
  const post = (who, url, body) => who.evaluate(async ({ url, body }) => {
    const answer = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json', RequestVerificationToken: document.querySelector('meta[name=dt-csrf]').content }, body: JSON.stringify(body) });
    return { ok: answer.ok, status: answer.status, data: await answer.json().catch(() => null) };
  }, { url, body });
  const opens = async (work, address) => { await work(); assert.equal((await e.line(/OPEN (\S+)/))[1], address); };

  // Berta and Carl have an account there, and there is a team
  let berta;
  await step('others are there to share with', async () => {
    for (const [name, email] of [['Berta Beispiel', 'berta@example.com'], ['Carl Beispiel', 'carl@example.com']]) {
      await person.goto(server + '/Admin/Users?q=' + email);
      if (await person.locator('main table').getByText(email).count()) continue;
      await person.goto(server + '/Admin/Users/Edit');
      await person.fill('#Input_DisplayName', name);
      await person.fill('#Input_Email', email);
      await person.selectOption('#Input_Role', { label: 'Mitglied' });
      await person.fill('#Input_Password', 'Start12345');
      await Promise.all([person.waitForNavigation(), person.click('button[type=submit].mat-btn--primary')]);
    }
    await person.goto(server + '/');
    if (!(await (await person.request.get(server + '/api/spaces')).json()).some(space => space.name === 'Beispielteam')) assert.ok((await post(person, '/api/spaces', { name: 'Beispielteam' })).ok);
    berta = await (await e.browser.newContext()).newPage();
    await berta.goto(server + '/Account/Login');
    await berta.fill('#Input_Email', 'berta@example.com');
    await berta.fill('#Input_Password', 'Start12345');
    await Promise.all([berta.waitForNavigation(), berta.click('button[type=submit]')]);
    assert.ok((await post(berta, '/api/access-requests', { kind: 'design', id: Number(design), permission: 'edit', message: 'Ich würde gern die Farben anpassen.' })).ok);
  });

  await step('sharing is a window: people are found and chosen', async () => {
    await e.press('share');
    await opened('„');
    await until(now => now.dialogs.at(-1).blocks.length > 3, 'who has access');
    assert.equal(await page.evaluate(() => [...document.querySelectorAll('dialog[open] .mat-dialog__body')].filter(one => one.getClientRects().length).length), 0, 'the page hides its own');
    assert.equal(top().narrow, true);
    assert.deepEqual(block('owners').people.map(one => [one.title, one.text]), [['Anna Beispiel', 'Inhaber']]);
    await order('fill', { key: 'search', value: 'beispiel', moving: true });
    await until(() => block('found')?.people.length >= 3, 'the hits');
    await keep('share-search');
    const carl = block('found').people.find(one => one.title === 'Carl Beispiel');
    await order('press', { key: 'found', item: carl.key });
    assert.deepEqual([block('chosen').people.map(one => one.title), block('search').value, block('perm').value, block('share').off], [['Carl Beispiel'], '', 'view', false]);
    await order('fill', { key: 'search', value: 'beispielt', moving: true });
    await until(() => block('found')?.people.length === 1, 'the team');
    await order('press', { key: 'search', part: 'enter' });
    assert.deepEqual(block('chosen').people.map(one => one.title), ['Carl Beispiel', 'Beispielteam'], 'Enter takes the first');
    await order('press', { key: 'chosen', item: block('chosen').people[1].key, part: 'remove' });
    await order('fill', { key: 'perm', value: 'edit' });
    await order('fill', { key: 'message', item: 'text', value: 'Schau mal!', moving: false });
    assert.equal(block('message').form.values.text, 'Schau mal!');
    await keep('share-chosen');
    await order('press', { key: 'share' });
    await until(() => block('other')?.people.some(one => one.title === 'Carl Beispiel' && one.value === 'edit'), 'Carl can edit');
    assert.ok(!block('chosen') && !block('message'));
  });

  await step('a wish is granted, and what somebody may do is changed', async () => {
    const [wish] = block('asking').people;
    assert.deepEqual([wish.title, wish.note, wish.buttons.map(one => one.key)], ['Berta Beispiel', '„Ich würde gern die Farben anpassen.“', ['grant', 'decline']]);
    await keep('share-asking');
    await order('press', { key: 'asking', item: wish.key, part: 'grant' });
    await until(() => !block('asking') && block('other').people.length === 2, 'Berta can edit too');
    const key = block('other').people.find(one => one.title === 'Berta Beispiel').key;
    await order('fill', { key: 'other', item: key, value: 'view' });
    await until(() => block('other').people.find(one => one.key === key)?.value === 'view', 'she may only look');
  });

  await step('the link: for whom, until when, and the window copies it', async () => {
    assert.deepEqual([block('audience').value, block('audience').options.length, !!block('url')], ['none', 3, false]);
    await order('fill', { key: 'audience', value: 'signedin' });
    await until(() => block('url') && block('linkperm'), 'a link');
    assert.match(block('url').value, new RegExp(`^${server}/s/`), 'it leads to the server, not to the program');
    await order('fill', { key: 'expires', item: 'day', value: '2027-06-30' });
    await until(() => block('expires')?.form.values.day === '2027-06-30', 'its last day');
    await keep('share-link');
    await order('fill', { key: 'audience', value: 'public' });
    await until(() => block('download'), 'a public one');
    await order('fill', { key: 'download', item: 'on', value: true });
    await until(() => block('download').form.values.on === true, 'with a download');
    assert.equal(block('expires').form.values.day, '2027-06-30', 'the day stays');
    const before = block('url').value;
    await order('press', { key: 'linkdo', part: 'reset' });
    await opened('Link zurücksetzen');
    await order('press', { key: 'ok' });
    await until(now => now.dialogs.length === 1 && block('url').value !== before, 'another address');
    await order('fill', { key: 'expires', item: 'day', value: '2020-01-01' });
    await until(() => block('expired') || top().problem, 'a day that has gone');
    await order('fill', { key: 'audience', value: 'none' });
    await until(() => !block('url') && block('without'), 'no link');
    const key = block('other').people.find(one => one.title === 'Carl Beispiel').key;
    await order('press', { key: 'other', item: key, part: 'remove' });
    await until(() => block('other').people.length === 1, 'Carl has gone');
    await order('press', { key: 'done' });
    await closed();
  });

  await step('who made the pictures, with links', async () => {
    await page.evaluate(() => { window.DtDesigner.credits.open(); });
    await opened('Bildnachweise');
    const [first, second] = block('credits').people;
    assert.deepEqual([first.title, first.parts.map(one => one.link), second.parts.map(one => one.link)], ['Hafen am Morgen', ['author', 'catalog', 'licence', 'source'], [null, null]]);
    const copy = top().buttons.find(one => one.copy);
    assert.match(copy.copy, /Hafen am Morgen von Anna Muster auf Demo – https:\/\/example.com\/hafen https:\/\/example.com\/by\nWald, Demo, CC0/);
    await keep('credits');
    await opens(() => order('press', { key: 'credits', item: '0', part: 'licence' }), 'https://example.com/by');
    await order('press', { key: 'ok' });
    await closed();
  });

  await step('more fonts, each in its own letters', async () => {
    await page.evaluate(() => { window.DtDesigner.io.moreFonts(); });
    await opened('Weitere Schriften');
    await until(() => block('fonts')?.items.length === 4, 'the fonts');
    await order('fill', { key: 'sample', item: 'text', value: 'Fisch & Brot', moving: false });
    await until(() => block('fonts').items[0].picture.endsWith('|Fisch & Brot'), 'another sample');
    assert.equal(block('fonts').items[3].picture, null);
    await order('fill', { key: 'collection', value: 'script' });
    await until(() => block('collection').value === 'script' && block('fonts')?.items.length === 4, 'one kind of them');
    await order('press', { key: 'fonts', item: 'oswald' });
    await until(() => block('fonts').items[1].off && block('fonts').items[1].detail === 'Hinzugefügt', 'it is there');
    await keep('fonts');
    await order('fill', { key: 'search', value: 'gibtesnicht', moving: true });
    await until(now => !block('fonts') && now.dialogs[0].status, 'none');
    await opens(() => order('press', { key: 'notice', part: 'provider' }), 'https://example.com/fonts');
    await order('press', { key: 'done' });
    await closed();
  });

  await step('the name of a page is asked in a window', async () => {
    await page.evaluate(() => { window.DtDesigner.pages.renameDialog(0); });
    await opened('Seite umbenennen');
    const [field] = top().form.fields;
    assert.deepEqual([field.kind, top().buttons.map(one => one.key)], ['text', ['ok', 'cancel']]);
    await keep('prompt');
    await order('fill', { key: field.key, value: 'Vorderseite' });
    await order('press', { key: 'ok' });
    await closed();
    assert.equal(await page.evaluate(() => window.DtDesigner.app.doc.pages[0].name), 'Vorderseite');
    await page.evaluate(() => { window.DtDesigner.pages.renameDialog(0); });
    await opened('Seite umbenennen');
    await order('close');
    await closed();
    assert.equal(await page.evaluate(() => window.DtDesigner.app.doc.pages[0].name), 'Vorderseite');
  });

  await step('what the KI has seen and what it is told', async () => {
    await page.route(/\/api\/ai\/designs\/\d+\/agent\/prompt/, route => route.fulfill({ json: { text: 'Du gestaltest ein Design.\n\n## Regeln\n' + 'Eine Zeile mit einer Regel, die etwas länger ist als die anderen und deshalb umbricht.\n'.repeat(30) } }));
    await page.route(/\/api\/ai\/conversations\/\d+\/files\//, route => route.fulfill({ path: path.join(repository, 'tests/EditorHost/pick.png') }));
    await page.evaluate(() => { window.DtDesigner.ai.showInstruction(); });
    await opened('Anweisung an die KI');
    assert.match(block('text').text, /## Regeln\nEine Zeile/);
    await keep('instruction');
    await order('close');
    await closed();
    await page.evaluate(() => { window.DtDesigner.ai.openPicture('look.png'); });
    await opened('Das hat die KI gesehen');
    const [field] = top().form.fields;
    assert.deepEqual([field.kind, field.max > 400], ['picture', true]);
    e.tell('picture ' + JSON.stringify(top().form.values[field.key]));
    assert.ok(JSON.parse((await e.line(/PICTURE (.*)/))[1]).file);
    await order('close');
    await closed();
  });

  return {
    /** A design of somebody else: one may look at it and take a copy. */
    async copied(open) {
      await step('a copy of a design one may only look at', async () => {
        const made = (await post(berta, '/api/designs', { preset: 'business-card' })).data.id;
        const [{ userId }] = (await (await berta.request.get(server + '/api/share/search?q=Anna')).json()).filter(one => one.type === 'user' || one.userId).map(one => ({ userId: one.userId ?? one.id }));
        assert.ok((await post(berta, `/api/share/design/${made}`, { userId, permission: 'view' })).ok);
        const spaces = await (await person.request.get(server + '/api/spaces')).json(), own = spaces.find(space => space.kind === 'personal') ?? spaces[0];
        await person.goto(server + '/');
        const kunden = (await post(person, '/api/folders', { spaceId: own.id, parentId: null, name: 'Kunden' })).data?.id;
        if (kunden) await post(person, '/api/folders', { spaceId: own.id, parentId: kunden, name: 'Bäckerei Korn' });
        await open(made);
        await page.evaluate(() => { window.DtDesigner.share.copyDialog(); });
        await opened('Kopie erstellen');
        await until(now => now.dialogs[0].form?.fields.some(one => one.kind === 'pick'), 'the places');
        const place = top().form.fields.find(one => one.kind === 'pick');
        const inside = place.options.find(one => one.text === 'Bäckerei Korn');
        assert.equal(inside.detail, 'Kunden');
        await keep('copy');
        await order('fill', { key: place.key, value: inside.value });
        assert.equal(top().form.values[place.key], inside.value);
        await order('press', { key: 'new' });
        await opened('Neuer Ordner');
        await order('fill', { key: top().form.fields[0].key, value: 'Entwürfe' });
        await order('press', { key: 'ok' });
        await until(now => now.dialogs.length === 1 && now.dialogs[0].form.fields.some(one => one.options?.some(option => option.text === 'Entwürfe' && option.detail === 'Kunden / Bäckerei Korn')), 'a folder in it');
        await order('press', { key: 'cancel' });
        await closed();
      });
    },
  };
}
