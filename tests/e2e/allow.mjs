// Runs a program that wants to connect to a MatCan server and plays the person at the browser: node allow.mjs <server> <program> [arguments]
// The program says "ALLOW <page>". The server has the account server.mjs makes.
import { chromium } from 'playwright';
import { spawn } from 'node:child_process';
import { browserFile } from './host.mjs';

const [server, program, ...rest] = process.argv.slice(2);
const running = spawn(program, rest);
let output = '';
running.stderr.on('data', data => process.stderr.write(data));
running.stdout.on('data', data => {
  process.stdout.write(data);
  output += data;
  const [, page] = /ALLOW (\S+)\r?\n/.exec(output) ?? [];
  if (!page) return;
  output = '';
  allow(page).catch(error => { console.error(String(error)); running.kill(); });
});
running.on('exit', code => { process.exitCode = code ?? 1; });

async function allow(address) {
  const browser = await chromium.launch({ executablePath: browserFile() });
  const page = await browser.newPage();
  await page.goto(server + '/Account/Login');
  await page.fill('#Input_Email', 'admin@example.com');
  await page.fill('#Input_Password', 'Start12345');
  await Promise.all([page.waitForNavigation(), page.click('button[type=submit]')]);
  await page.goto(address);
  await page.click('button[value=allow]');
  await page.waitForLoadState();
  await browser.close();
}
