// The editor with the designs of a server, end to end: a real MatCan, connected as a person does it, and the window of the program in between.
// node server.mjs <address of a MatCan with an empty database>, or one this script has set up before.
import assert from 'node:assert/strict';
import path from 'node:path';
import fs from 'node:fs';
import { execSync } from 'node:child_process';
import { start } from './host.mjs';

const server = (process.argv[2] ?? 'http://localhost:3043').replace(/\/$/, '');
const account = { email: 'admin@example.com', password: 'Start12345' };
const shots = process.env.SHOTS;
const e = await start();
const { page } = e;
let failed = 0;
async function step(name, work) {
  const begin = Date.now();
  try { await work(); console.log(`ok    ${name} (${Date.now() - begin} ms)`); }
  catch (error) { failed++; console.log(`FAIL  ${name}: ${String(error.stack ?? error).slice(0, 400)}`); await page.screenshot({ path: path.join(shots ?? e.folder, `server-fail-${failed}.png`) }).catch(() => { }); }
}
const shot = async (of, name) => { if (shots) await of.screenshot({ path: path.join(shots, name + '.png') }); };
const loaded = () => page.waitForSelector('#dt-ds:not(.is-loading)', { timeout: 20000 });
const saved = async () => { await page.evaluate(() => window.DtDesigner.save.flush()); await page.waitForSelector('#dt-state[data-state="saved"]', { state: 'attached' }); };
/** A new text; the panel is opened first when it is not there (a second click would close it). */
const type = async text => {
  if (!await page.locator('.dt-panel__body button:visible', { hasText: 'Überschrift' }).count()) await page.click('#dt-rail >> text=Text');
  await page.click('.dt-panel__body button >> nth=0');
  await page.keyboard.type(text);
};
const list = async scope => { e.tell('server-list ' + scope); return JSON.parse((await e.line(/LIST (.*)/))[1]); };

try {
  // the person's own browser
  const person = await (await e.browser.newContext({ viewport: { width: 1280, height: 860 } })).newPage();
  person.setDefaultTimeout(10000);
  await step('the person signs in at the server', async () => {
    await person.goto(server + '/Account/Setup');
    if (/Setup/.test(person.url())) {
      await person.fill('#Input_DisplayName', 'Anna Beispiel');
      await person.fill('#Input_Email', account.email);
      await person.fill('#Input_Password', account.password);
      await person.fill('#Input_PasswordRepeat', account.password);
    } else {
      await person.goto(server + '/Account/Login');
      await person.fill('#Input_Email', account.email);
      await person.fill('#Input_Password', account.password);
    }
    await Promise.all([person.waitForNavigation(), person.click('button[type=submit]')]);
    assert.doesNotMatch(new URL(person.url()).pathname, /^\/Account/);
  });

  let code, link;
  await step('the program is allowed in the browser', async () => {
    e.tell('connect ' + server);
    [, code, link] = await e.line(/CODE (\S+) (\S+)/);
    await person.goto(link);
    assert.match(await person.textContent('main'), new RegExp(code));
    await shot(person, 'server-1-allow');
    await person.click('button[value=allow]');
    await e.line(/CONNECTED \S+ Anna Beispiel/, 20000);
    await person.goto(server + '/Account/Devices');
    await shot(person, 'server-2-devices');
    await person.goto(server + '/Account/Security');
    await person.locator('text=Verbundene Programme').scrollIntoViewIfNeeded();
    await shot(person, 'server-3-security');
  });

  let design;
  e.tell('server-new business-card');
  design = (await e.line(/DESIGN (\d+)/))[1];
  const address = (await e.line(/ENTER (\S+)/))[1];
  const proxy = new URL(address).origin;
  assert.notEqual(proxy, e.origin);
  await page.goto(address);
  await step('the editor of the server opens', async () => {
    await loaded();
    assert.equal(new URL(page.url()).origin, proxy);
    const now = await e.state(now => String(now.Design) === design);
    assert.ok(now.Offers.includes('share'), 'sharing is there');
    assert.ok(!await page.isVisible('.dt-top'), 'its head is the title bar of the program');
    assert.deepEqual(await page.evaluate(() => [document.documentElement.dataset.density, document.documentElement.dataset.look ?? null]), ['compact', null]);
    assert.equal(await page.evaluate(() => navigator.serviceWorker?.getRegistrations().then(all => all.length) ?? 0), 0);
    await shot(page, 'server-4-editor');
  });

  await step('the page sees no key and no cookie', async () => {
    assert.equal(await page.evaluate(() => document.cookie), '');
    const names = (await page.context().cookies()).map(cookie => cookie.name).sort();
    assert.ok(names.every(name => name.startsWith('matcan-')), names.join());
  });

  await step('a text arrives at the server', async () => {
    await type('Hallo Server „Öko“');
    await page.keyboard.press('Escape');
    await saved();
    await person.goto(`${server}/Designs/${design}/Designer`);
    await person.waitForSelector('#dt-ds:not(.is-loading)');
    assert.match(await person.evaluate(() => JSON.stringify(window.DtDesigner.app?.doc ?? window.DtDesigner.state?.doc ?? '')) || await (await person.request.get(`${server}/api/designs/${design}`)).text(), /Hallo Server „Öko“/);
    await person.goto('about:blank');
  });

  await step('a picture is uploaded and shown', async () => {
    await page.click('#dt-rail >> text=/^(Uploads|Bilder)$/');
    const [chooser] = await Promise.all([page.waitForEvent('filechooser'), page.click('.dt-panel__body button >> nth=0')]);
    await chooser.setFiles(path.join(import.meta.dirname, '../EditorHost/pick.png'));
    await page.waitForSelector('.dt-panel__body img[src*="/media/"]');
    await page.click('.dt-panel__body img[src*="/media/"]');
    await saved();
  });

  await step('a shared link leads to the server, not to the program', async () => {
    await e.press('share');
    await page.waitForSelector('dialog[open]');
    await shot(page, 'server-5-share');
    const made = await page.evaluate(() => document.documentElement.getAttribute('data-origin'));
    assert.equal(made, server);
    await page.keyboard.press('Escape');
  });

  await step('a PDF goes to the program', async () => {
    await e.press('download');
    await page.waitForSelector('dialog[open]');
    await shot(page, 'server-6-download');
    await page.click('dialog[open] .mat-btn--primary');
    const [, size] = await e.line(/SAVE (\d+) .*\.(pdf|png|zip)/i, 30000);
    assert.ok(Number(size) > 500);
    await page.keyboard.press('Escape');
  });

  await step('the design as a file', async () => {
    await page.evaluate(id => { const a = document.createElement('a'); a.href = `/Designs/Edit/${id}?handler=Export`; a.setAttribute('download', ''); document.body.appendChild(a); a.click(); a.remove(); }, design);
    const [, , name] = await e.line(/SAVE (\d+) (.*\.dtx\.json)/);
    assert.match(fs.readFileSync(path.join(e.folder, 'data', 'saved', name), 'utf8'), /Hallo Server/);
  });

  await step('a link beside the editor opens at the server', async () => {
    await page.evaluate(() => { const a = document.createElement('a'); a.href = '/Brand'; a.target = '_blank'; document.body.appendChild(a); a.click(); a.remove(); });
    assert.equal((await e.line(/OPEN (\S+)/))[1], server + '/Brand');
    assert.match(page.url(), /Designer$/);
  });

  await step('light and dark follow the program', async () => {
    e.tell('theme dark');
    await page.waitForFunction(() => document.documentElement.getAttribute('data-theme') === 'dark');
    await page.reload();
    await loaded();
    assert.equal(await page.getAttribute('html', 'data-theme'), 'dark');
    e.tell('theme system');
  });

  await step('a session that has ended comes back by itself', async () => {
    // what the server does after a day; END_SESSIONS is a command that does it now
    if (!process.env.END_SESSIONS) return console.log('      left out: no END_SESSIONS');
    console.log('      ' + execSync(process.env.END_SESSIONS).toString().trim());
    await page.waitForTimeout(16000);   // the server remembers for 15 seconds that a session is good
    await type('Danach');
    await page.keyboard.press('Escape');
    await saved();
  });

  await step('without a connection the program hears why the page stays', async () => {
    await page.evaluate(() => Object.defineProperty(navigator, 'onLine', { get: () => false, configurable: true }));
    await type('Ohne Netz');
    e.tell('leave');
    await e.line(/STAY offline/);
    assert.equal(await page.evaluate(() => document.getElementById('dt-ds').inert), false);
    await page.evaluate(() => { delete navigator.onLine; });
  });

  await step('leaving saves first', async () => {
    await type('Zuletzt');
    e.tell('leave');
    await e.line(/LEAVE Left/, 20000);
    const item = (await list('space')).Items.find(found => String(found.Id) === design);
    assert.ok(item.Picture, 'the list has a preview');
  });

  await step('the way back and the pages that are no editor', async () => {
    e.tell('server-open ' + design);
    await page.goto((await e.line(/ENTER (\S+)/))[1]);
    await loaded();
    e.tell('leave');
    await e.line(/LEAVE Left/);
    e.tell('server-open ' + design);
    await page.goto((await e.line(/ENTER (\S+)/))[1]);
    await loaded();
    await page.evaluate(id => { window.location.href = `/Designs/Edit/${id}?tab=history`; }, design);
    assert.equal((await e.line(/OPEN (\S+)/))[1], `${server}/Designs/Edit/${design}?tab=history`);
    await e.line(/LEAVE Left/);
  });

  await step('a template begins a design on the server', async () => {
    e.tell('server-template gartenparty-wimpel');
    const made = (await e.line(/DESIGN (\d+)/))[1];
    await page.goto((await e.line(/ENTER (\S+)/))[1]);
    await loaded();
    await shot(page, 'server-7-template');
    e.tell('leave');
    await e.line(/LEAVE Left/, 20000);
  });

  await step('a design that is gone is said by the program', async () => {
    e.tell('server-open 999999');
    await page.goto((await e.line(/ENTER (\S+)/))[1]);
    await e.line(/LOSE Dieses Design gibt es auf dem Server nicht mehr/);
  });

  await step('disconnected at the server: the open page says so and loses nothing', async () => {
    e.tell('server-open ' + design);
    await page.goto((await e.line(/ENTER (\S+)/))[1]);
    await loaded();
    await person.goto(server + '/Account/Devices');
    // every one: an earlier run that broke off has left its own
    for (const buttons = person.locator('main table button'); await buttons.count();) {
      await buttons.first().click();
      const sure = person.locator('dialog[open] .mat-btn--danger, dialog[open] .mat-btn--primary');
      if (await sure.waitFor({ timeout: 1000 }).then(() => true, () => false)) await sure.click();
      await person.waitForLoadState('networkidle');
    }
    e.tell('server-list space');
    await e.line(/REFUSED (.*)/);
    await type('Nicht verloren');
    await page.keyboard.press('Escape');
    await page.waitForFunction(id => (localStorage.getItem('dt-draft-' + id) ?? '').includes('Nicht verloren'), design, { timeout: 8000 });
    await page.waitForTimeout(1500);
    await shot(page, 'server-8-disconnected');
  });
} finally {
  const unexpected = e.problems.filter(problem => !/401|404|ERR_|Failed to load/.test(problem));
  if (unexpected.length) { failed++; console.log('FAIL  the page complained:\n  ' + unexpected.slice(0, 8).join('\n  ')); }
  if (failed) console.log(e.output().slice(-1500));
  await e.end();
}
console.log(failed ? `${failed} failed` : 'all good');
process.exitCode = failed ? 1 : 0;
