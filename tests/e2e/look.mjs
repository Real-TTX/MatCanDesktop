// A first look: opens a new business card and a template, prints what went wrong, takes pictures. node look.mjs <folder for the pictures>
import { start } from './host.mjs';
const to = process.argv[2];
const e = await start();
console.log(e.times);
const shot = name => e.page.screenshot({ path: `${to}/${name}.png` });
await e.page.goto(await e.ask('new business-card'));
await e.page.waitForSelector('#dt-ds:not(.is-loading)', { timeout: 20000 }).catch(() => console.log('still loading'));
await e.page.waitForTimeout(1500);
await shot('1-new');
await e.page.goto(await e.ask('template ' + (process.argv[3] ?? 'visitenkarte-1')).catch(async () => e.ask('new a4')));
await e.page.waitForTimeout(2500);
await shot('2-template');
console.log(e.output().replace(/key=\w+/g, 'key=…'));
console.log(e.problems.length ? 'PROBLEMS\n' + [...new Set(e.problems)].slice(0, 12).map(p => p.slice(0, 220)).join('\n') : 'no problems');
await e.end();
