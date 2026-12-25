// Starts the service behind the editor (tests/EditorHost) with folders of its own, and a headless browser for it.
import { chromium } from 'playwright';
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const repository = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');

/** Playwright's own headless shell on Windows: the installed Edge and Chrome sign in at Windows when they start. */
function browserFile() {
  if (process.platform !== 'win32') return undefined;
  const root = path.join(process.env.LOCALAPPDATA, 'ms-playwright');
  const newest = fs.readdirSync(root).filter(name => name.startsWith('chromium_headless_shell-')).sort((a, b) => b.split('-')[1] - a.split('-')[1])[0];
  return path.join(root, newest, 'chrome-headless-shell-win64', 'chrome-headless-shell.exe');
}

export async function start({ mac = false, keep = null } = {}) {
  const folder = keep ?? fs.mkdtempSync(path.join(os.tmpdir(), 'matcan-e2e-'));
  const bin = path.join(repository, 'tests/EditorHost/bin', process.env.CONFIGURATION ?? 'Debug');
  const framework = fs.readdirSync(bin).find(name => name.startsWith('net10'));
  const library = path.join(folder, 'Designs');
  const host = spawn('dotnet', [path.join(bin, framework, 'EditorHost.dll'), path.join(folder, 'data'), library]);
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
  return {
    origin, times, page, browser, folder, library, problems, line, ask, tell: text => host.stdin.write(text + '\n'), output: () => output,
    async end() { await browser.close(); host.stdin.end(); await new Promise(resolve => host.exitCode === null ? host.once('exit', resolve) : resolve()); if (!keep) fs.rmSync(folder, { recursive: true, force: true }); },
  };
}
