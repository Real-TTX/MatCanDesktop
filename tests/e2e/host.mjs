// Starts the service behind the editor (tests/EditorHost) with folders of its own, and a headless browser for it.
import { chromium } from 'playwright';
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const repository = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');

/** Playwright's own headless shell on Windows: the installed Edge and Chrome sign in at Windows when they start. */
export function browserFile() {
  if (process.platform !== 'win32') return undefined;
  const root = path.join(process.env.LOCALAPPDATA, 'ms-playwright');
  const newest = fs.readdirSync(root).filter(name => name.startsWith('chromium_headless_shell-')).sort((a, b) => b.split('-')[1] - a.split('-')[1])[0];
  return path.join(root, newest, 'chrome-headless-shell-win64', 'chrome-headless-shell.exe');
}

export async function start({ mac = false, keep = null, language = 'de' } = {}) {
  const folder = keep ?? fs.mkdtempSync(path.join(os.tmpdir(), 'matcan-e2e-'));
  const bin = path.join(repository, 'tests/EditorHost/bin', process.env.CONFIGURATION ?? 'Debug');
  const framework = fs.readdirSync(bin).find(name => name.startsWith('net10'));
  const library = path.join(folder, 'Designs');
  const host = spawn('dotnet', [path.join(bin, framework, 'EditorHost.dll'), path.join(folder, 'data'), library], { env: { ...process.env, MATCAN_LANGUAGE: language } });
  let output = '', read = 0;
  host.stdout.on('data', data => { output += data; });
  host.stderr.on('data', data => { output += 'ERR ' + data; });

  /** The next line that fits, after those already waited for. */
  const line = async (pattern, patience = 15000) => {
    for (const begin = Date.now(); ;) {
      const found = pattern.exec(output.slice(read));
      if (found) { read += found.index + found[0].length; return found; }
      if (host.exitCode !== null || Date.now() - begin > patience) throw new Error(`No ${pattern} in: ${output.slice(read).slice(-600)}`);
      await new Promise(resolve => setTimeout(resolve, 25));
    }
  };
  /** What the page has told the title bar last, once it is as wanted. */
  const state = async (fits = () => true, patience = 15000) => {
    for (const begin = Date.now(); ;) {
      const last = output.slice(0, output.lastIndexOf('\n') + 1).split('\n').findLast(text => text.startsWith('STATE '));
      const now = last && JSON.parse(last.slice(6));
      if (now && fits(now)) return now;
      if (host.exitCode !== null || Date.now() - begin > patience) throw new Error(`Not ${fits}: ${last}`);
      await new Promise(resolve => setTimeout(resolve, 25));
    }
  };
  /** Presses the title bar: a button, or an entry of its menu by its icon: with its name, or its place in the page of an older server. */
  const press = async what => {
    if (what.startsWith('file:')) {
      const { File: menu } = await state(now => now.File.length > 0), at = menu.findIndex(entry => entry?.Icon === what.slice(5));
      what = `file:${menu[at]?.Id ?? at}`;
    }
    host.stdin.write(`press ${what}\n`);
  };
  const ask = async text => { host.stdin.write(text + '\n'); return (await line(/ENTER (\S+)/))[1]; };
  const origin = new URL((await line(/ENTER (\S+)/, 60000))[1]).origin;
  const times = (await line(/TIMES (.*)/))[1];

  const browser = await chromium.launch({ executablePath: browserFile() });
  const context = await browser.newContext({ viewport: { width: 1360, height: 860 }, userAgent: mac ? 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko)' : undefined });
  context.setDefaultTimeout(8000);
  const page = await context.newPage();
  const problems = [];
  page.on('console', message => { if (message.type() === 'error') problems.push(message.text() + ' ' + (message.location().url ?? '')); });
  page.on('pageerror', error => problems.push(error.message));
  page.on('response', response => { if (response.status() >= 400) problems.push(response.status() + ' ' + response.url()); });
  // The column at the left is drawn by the window: what the page has said about it last, and orders for it (docs/HOST.md of MatCan). The page of an older server has its own.
  let side = null, orders = 0;
  page.on('request', request => {
    if (new URL(request.url()).pathname !== '/app/side') return;
    const now = JSON.parse(request.postData());
    side = now.same ? { ...side, n: now.n } : now;
  });
  const sideIs = async fits => { for (const begin = Date.now(); !(side && fits(side)); await new Promise(resolve => setTimeout(resolve, 10))) if (Date.now() - begin > 10000) throw new Error(`Not ${fits}: ${JSON.stringify(side).slice(0, 400)}`); return side; };
  const order = async (what, more = {}) => {
    const n = ++orders;
    host.stdin.write('side ' + JSON.stringify({ n, do: what, ...more }).replace(/[^ -~]/g, letter => '\\u' + letter.charCodeAt(0).toString(16).padStart(4, '0')) + '\n');
    return sideIs(now => now.n === n);
  };
  const isWindows = () => page.evaluate(() => !!window.DtDesigner.side);
  const blocksOf = (now, kind) => (now.panel?.blocks ?? []).filter(block => block.kind === kind);
  const area = async id => {
    if (await isWindows()) {
      if (side?.current !== id || side.panel?.back) await order('area', { id });
      await sideIs(now => now.current === id && now.panel?.blocks);
    } else {
      const name = id === 'uploads' ? /^(Uploads|Bilder)$/ : /^Text$/;
      // A second press would close it.
      if (!await page.locator('#dt-panel-title:visible', { hasText: name }).count()) await page.click(`#dt-rail >> text=${name}`);
    }
  };
  /** Adds a heading; its field is open and takes what is typed. */
  const heading = async () => {
    await area('text');
    if (await isWindows()) { await order('press', { key: blocksOf(side, 'tiles')[0].key, item: 'text:heading' }); await page.waitForSelector('.dt-textedit'); }
    else await page.click('.dt-panel__body button >> nth=0');
  };
  /** Takes the picture the program's file window answers with, and puts it into the design. */
  const picture = async () => {
    await area('uploads');
    if (await isWindows()) {
      await order('press', { key: blocksOf(side, 'button').find(one => one.main).key });
      await line(/PICK True/);
      const [tiles] = blocksOf(await sideIs(now => blocksOf(now, 'tiles').some(one => one.look === 'media')), 'tiles');
      await order('press', { key: tiles.key, item: tiles.items[0].key });
    } else {
      await page.click('.dt-panel__body button >> nth=0');
      await line(/PICK True/);
      await page.click('.dt-panel__body img[src*="/media/"]');
    }
  };
  // Dialogs, menus and the bar of a print are drawn by the window, too: what the page has said about them last, and orders for them. The page of an older server has its own.
  let asked = null, print = null, answers = 0;
  page.on('request', request => {
    const at = new URL(request.url()).pathname;
    if (at === '/app/dialogs') { const now = JSON.parse(request.postData()); asked = now.same ? { ...asked, n: now.n } : now; }
    if (at === '/app/print-view') print = JSON.parse(request.postData());
  });
  const heard = async (fits, what) => { for (const begin = Date.now(); !fits(); await new Promise(resolve => setTimeout(resolve, 10))) if (Date.now() - begin > 20000) throw new Error(`${what}: ${JSON.stringify(asked).slice(0, 400)} ${JSON.stringify(print)}`); };
  const answer = async (what, more = {}, event = 'dialog') => {
    const n = ++answers;
    host.stdin.write(`${event} ` + JSON.stringify({ n, do: what, ...more }).replace(/[^ -~]/g, letter => '\\u' + letter.charCodeAt(0).toString(16).padStart(4, '0')) + '\n');
    await heard(() => (event === 'print' ? print : asked)?.n === n, `no answer to ${what}`);
  };
  /** The dialog that is open: press the button that is meant, fill in a field, close it. */
  const dialog = async () => {
    const isOwn = await page.evaluate(() => !window.DtDesigner.dialogs);
    if (isOwn) {
      await page.waitForSelector('dialog[open]');
      return {
        press: () => page.click('dialog[open] .mat-btn--primary'), close: () => page.keyboard.press('Escape'),
        choose: value => page.click(`dialog[open] [data-fmt="${value}"]`), gone: () => page.waitForSelector('dialog[open]', { state: 'detached' }),
      };
    }
    await heard(() => asked?.dialogs.length, 'no dialog');
    const { id } = asked.dialogs.at(-1), now = () => asked.dialogs.find(one => one.id === id);
    return {
      press: () => answer('press', { id, key: now().buttons.find(one => one.look === 'main').key }), close: () => answer('close', { id }),
      choose: value => answer('fill', { id, key: now().form.fields.find(one => one.options?.some(option => option.value === value)).key, value }), gone: () => heard(() => !now(), 'the dialog stays'),
    };
  };
  /** The view of a print once it is ready; press is its button. */
  const printed = async () => {
    await page.waitForSelector('#dt-run-print:not([disabled])', { timeout: 20000, state: 'attached' });
    if (await page.locator('#dt-run-print').isVisible()) return { press: () => page.click('#dt-run-print') };
    await heard(() => print?.state === 'ready' && !print.buttons[0].off, 'nothing to print');
    return { press: () => answer('press', { key: 'print' }, 'print') };
  };
  return {
    dialog, printed, answer, asked: () => asked, printView: () => print,
    area, heading, picture, side: () => side, order,
    origin, times, page, browser, folder, library, problems, line, ask, state, press, tell: text => host.stdin.write(text + '\n'), output: () => output,
    async end() { await browser.close(); host.stdin.end(); await new Promise(resolve => host.exitCode === null ? host.once('exit', resolve) : resolve()); if (!keep) fs.rmSync(folder, { recursive: true, force: true }); },
  };
}
