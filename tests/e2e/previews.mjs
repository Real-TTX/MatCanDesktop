// Draws what the templates look like, once, for src/MatCanDesktop.Core/Storage/previews.zip: the program shows hundreds of them and would need minutes to draw them itself.
// Run it after every update of external/MatCan (a test says when it is due): dotnet build tests/EditorHost && node tests/e2e/previews.mjs
import fs from 'node:fs';
import path from 'node:path';
import { createHash } from 'node:crypto';
import zlib from 'node:zlib';
import { start, repository } from './host.mjs';

const templates = path.join(repository, 'external/MatCan/src/MatCan/Demo/templates');
const e = await start();
const list = await (async () => {
  await e.page.goto(await e.ask('new business-card'));
  await e.page.waitForSelector('#dt-ds:not(.is-loading)');
  return e.page.evaluate(async () => (await (await fetch('/api/templates')).json()).map(t => t.id));
})();
const slugs = fs.readdirSync(templates).filter(name => name.endsWith('.json')).map(name => name.slice(0, -5)).sort((a, b) => a < b ? -1 : 1);
const first = 1_000_000_000;
if (list.length !== slugs.length) throw new Error(`${list.length} templates, ${slugs.length} files`);

const pictures = new Map();
const context = e.page.context(), address = e.page.url();
let next = 0;
async function draw(page) {
  while (next < slugs.length) {
    const at = next++;
    const bytes = await page.evaluate(async id => {
      const D = window.DtDesigner, app = D.app, engine = window.DtEngine;
      const doc = engine.normalize((await (await fetch('/api/designs/' + id)).json()).document);
      const area = engine.previewArea(doc, 'front');
      const w = (area && area.width) || doc.width, h = (area && area.height) || doc.height;
      const png = await engine.rasterize(doc, engine.sampleValues(doc), { page: 0, preview: 'front', maxWidth: Math.round(720 * Math.min(1, w / h)), assetUrl: app.assetUrl, fonts: app.fonts, icon: D.icons.body });
      const image = await createImageBitmap(png);
      const canvas = document.createElement('canvas');
      canvas.width = Math.round(image.width / 2); canvas.height = Math.round(image.height / 2);
      const pen = canvas.getContext('2d');
      pen.fillStyle = '#fff'; pen.fillRect(0, 0, canvas.width, canvas.height);
      pen.imageSmoothingQuality = 'high'; pen.drawImage(image, 0, 0, canvas.width, canvas.height);
      const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/webp', 0.8));
      const reader = new FileReader();
      return new Promise(resolve => { reader.onload = () => resolve(reader.result.split(',')[1]); reader.readAsDataURL(blob); });
    }, first + at);
    pictures.set(slugs[at], Buffer.from(bytes, 'base64'));
  }
}
await Promise.all([0, 1, 2, 3].map(async number => {
  const page = number ? await context.newPage() : e.page;
  if (number) { await page.goto(address); await page.waitForSelector('#dt-ds:not(.is-loading)'); }
  await draw(page);
}));
if (e.problems.length) console.log([...new Set(e.problems)].slice(0, 5).join('\n'));
await e.end();

/** An archive without compression: a picture is compressed already. */
function archive(files) {
  const parts = [], directory = [];
  let offset = 0;
  for (const [name, content] of files) {
    const title = Buffer.from(name), head = Buffer.alloc(30), entry = Buffer.alloc(46), sum = zlib.crc32(content);
    head.writeUInt32LE(0x04034b50, 0); head.writeUInt16LE(20, 4); head.writeUInt16LE(0x21, 12); head.writeUInt32LE(sum, 14); head.writeUInt32LE(content.length, 18); head.writeUInt32LE(content.length, 22); head.writeUInt16LE(title.length, 26);
    entry.writeUInt32LE(0x02014b50, 0); entry.writeUInt16LE(20, 4); entry.writeUInt16LE(20, 6); entry.writeUInt16LE(0x21, 14); entry.writeUInt32LE(sum, 16); entry.writeUInt32LE(content.length, 20); entry.writeUInt32LE(content.length, 24); entry.writeUInt16LE(title.length, 28); entry.writeUInt32LE(offset, 42);
    parts.push(head, title, content); directory.push(entry, title);
    offset += head.length + title.length + content.length;
  }
  const list = Buffer.concat(directory), end = Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50, 0); end.writeUInt16LE(files.length, 8); end.writeUInt16LE(files.length, 10); end.writeUInt32LE(list.length, 12); end.writeUInt32LE(offset, 16);
  return Buffer.concat([...parts, list, end]);
}
const drawn = Object.fromEntries(slugs.map(slug => [slug, createHash('sha256').update(fs.readFileSync(path.join(templates, slug + '.json'), 'utf8').replaceAll('\r\n', '\n')).digest('hex').slice(0, 16)]));
const out = archive([['drawn.json', Buffer.from(JSON.stringify(drawn))], ...slugs.map(slug => [slug + '.webp', pictures.get(slug)])]);
fs.writeFileSync(path.join(repository, 'src/MatCanDesktop.Core/Storage/previews.zip'), out);
console.log(`${slugs.length} previews, ${(out.length / 1048576).toFixed(1)} MB`);
