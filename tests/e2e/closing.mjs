// Closing in the middle of typing, again and again: every letter the page took has to be in the file. node closing.mjs [rounds]
import fs from 'node:fs';
import path from 'node:path';
import { start } from './host.mjs';

const rounds = Number(process.argv[2] ?? 40);
const e = await start();
const { page } = e;
const cpu = await page.context().newCDPSession(page);
let taken = '';
page.on('console', message => { const text = message.text(); if (text.startsWith('TOOK ')) taken = text.slice(5); });
await e.ask('new business-card').then(address => page.goto(address));
await page.waitForSelector('#dt-ds:not(.is-loading)');
let failed = 0;
for (let round = 1; round <= rounds; round++) {
  const slow = [1, 1, 4, 8][round % 4], isTypingOn = round % 3 === 0, pause = Math.round(Math.random() * [40, 400, 1600][round % 3 === 0 ? 1 : round % 2 * 2]);
  await cpu.send('Emulation.setCPUThrottlingRate', { rate: slow });
  taken = '';
  if (!await page.locator('.dt-panel__body button:visible', { hasText: 'Überschrift' }).count()) await page.click('#dt-rail >> text=Text');
  await page.click('.dt-panel__body button >> nth=0');
  await page.evaluate(([mark, on]) => new Promise(resolve => setTimeout(() => {
    let text = mark;
    document.execCommand('insertText', false, mark);
    const took = () => { const field = document.activeElement; if (field && field.isContentEditable && field.innerText.includes(text)) console.log('TOOK ' + text); };
    took();
    if (on) setInterval(() => { if (document.execCommand('insertText', false, 'x')) { text += 'x'; took(); } }, 12);
    resolve();
  }, 300)), [`Runde${round}_`, isTypingOn]);
  await page.waitForTimeout(pause);
  e.tell('leave');
  let problem = '';
  try { await e.line(/LEAVE Left/, 15000); } catch (error) { problem = String(error).slice(0, 200); }
  await page.waitForTimeout(50);
  const [file] = fs.readdirSync(e.library).filter(name => name.endsWith('.dtx.json'));
  const saved = file ? fs.readFileSync(path.join(e.library, file), 'utf8') : '';
  if (!taken) problem ||= 'nothing was typed';
  else if (!saved.includes(taken)) problem ||= `lost: took ${taken.length} letters, the file has ${/Runde\d+_x*/g[Symbol.match](saved)?.pop()?.length ?? 0} of ${/Runde\d+_x*/g[Symbol.match](saved)?.pop()}`;
  if (problem) { failed++; console.log(`FAIL  round ${round} (cpu 1/${slow}, pause ${pause} ms, typing on: ${isTypingOn}): ${problem}`); }
  await cpu.send('Emulation.setCPUThrottlingRate', { rate: 1 });
  if (round < rounds) {
    // a fresh design now and then: a full one takes longer to draw than to save
    await page.goto(await e.ask(round % 8 === 0 && file ? (fs.rmSync(path.join(e.library, file)), 'new business-card') : 'open ' + (1 + Math.floor((round - 1) / 8))));
    await page.waitForSelector('#dt-ds:not(.is-loading)');
  }
}
await e.end();
console.log(failed ? `${failed} of ${rounds} failed` : `all ${rounds} good`);
process.exitCode = failed ? 1 : 0;
