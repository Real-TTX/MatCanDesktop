# A native surface around the design

Plan of 27 December 2026. **Steps 1 and 2 are built** (branch `feature/native-surface`, not released); the next one begins on the word of the owner.

The program draws everything around the design itself, as MatPixel Desktop does (its `docs/SURFACE.md` has what we learned there). The design stays the page in the browser of the system: one engine draws it on screen, on paper and at a server. The editor in a browser keeps its own surface.

## Who draws what

What belongs to the design and moves with it stays in the page: selection, handles, guides, the text field, the small bar at the element, cropping, the pins of comments, and short messages that go by themselves.

| Part (`native` in the configuration) | Program | Today in the editor |
| --- | --- | --- |
| `head` | Title bar with Datei, undo, name, saving, export, print | native (`EditorBar`), described by `designer.native.js` |
| `options` | The row above the design: font, size, colours, border …, and the pages Position, Effekte, Anpassen | native (`OptionRow`), described by `designer.options.js` |
| `side` | The left column: Vorlagen, Elemente, Text, Bilder, Marke, Ebenen, Daten | `designer.panels.js`, `designer.panel-*.js` |
| `foot` | Pages, zoom, snapping | `designer.pages.js` |
| `dialogs` | Size, new design, export, choosing a picture, conflict, keys, questions, the context menu, the print view | `designer.file.js`, `-menu`, `-save`, `-shortcuts`, `dt-media.js`, `output.js` |

The measures stay: title bar 68 px, options 48 px, areas 84 px and column 340 px at the left, pages 89 px.

## What was counted

State of the editor: 54ff8bb. Local designs, window of 1360 × 860.

| | |
| --- | --- |
| Kinds of selection with a row of their own | 11: page, text, image, strip, shape, line, icon, QR code, barcode, group, several |
| Controls in the row | page 6, text 18, image 8, shape 7, line 5, icon 6, QR code 8 |
| Areas of the column | 7 for a design here; at a server also KI, Kommentare, Fotos |
| In the column | 690 templates, 406 motifs, 1,874 icons, 35 combinations of fonts, 33 fonts |
| Dialogs of a design here | 10 |
| German texts in these scripts | about 1,380; all have an English one since step 1 |

## What is different from MatPixel

1. **The surface is no data yet.** MatPixel had tables of its commands and options; MatCan makes its buttons in code. The row is halfway there: every control comes from `ctx.button`, `ctx.popoverButton` or `ctx.colourButton`, and every field from `D.ui.*` (13 builders). These helpers describe what they make, so a control is still written once. The menus (`D.menu`) are data already.
2. **A text is open while somebody uses the row.** Marked words get bold or a colour, and the field must not close.
3. **Things are dragged from the column into the design.**
4. **The page was German only.** The description comes in the language of the program: the German text is the key, one file has the English one, and a test finds a text without it. The names of templates stay as they are.
5. **For designs of a server the page is the one of that server.** It says which parts it can hand over. An older server hands over none: then its editor looks as it does today, only the head is native.

## Checked before

A copy of the program with a field in its title bar, the template "Konzert Retro" (17 elements), WebView2 and WKWebView.

| Question | Answer |
| --- | --- |
| Does an open text stay open when a field of the window takes the keys? | Yes, on both systems: the page loses the focus, its field stays the active element |
| Do marked words take italic and a colour meanwhile? | Yes, on both, and only the marked ones |
| Do the keys come back into the same place? | Yes, on both, after `Browser.TakeFocus()`: what is typed replaces the marked words |
| There and back without work | median 0.8 ms (PC), 0.9 ms (Mac mini) |
| Opacity, size, colour until the page has drawn it | median 18 ms, 95 % below 20 ms (PC). Not measured on the Mac: its screen was locked, and the page draws nothing then |
| A small picture of a page | 20 to 33 ms in two of six, 0.4 to 1 s in the others (PC, on a desktop nobody sees): never waited for, sent half a second after the last change as today |

**Not checked:** dragging a tile out of the window's column over the page. The systems give a pressed pointer to the view where it began, so the window can tell the page where it is and the page draws the ghost. This is tried first in step 3, with a real pointer on both systems. If it fails, the column uses the drag and drop of the system.

## The parts of MatPixel

About 3,000 lines of MatPixel Desktop know nothing of pictures: the form and its fields, the row of options, the colour picker, the list of layers, fields and sliders, the menu bar of a Mac, orders with numbers. They go into MatDesktop (repository MatDesign) and come from there into both programs, so nothing is written or repaired twice. MatPixel Desktop takes them with its next release. This is the beginning of step 2: nothing uses them before.

New are: gradients, the list of fonts in their own letters, tiles in large numbers with search, dragging tiles, the strip of pages, tables of fields.

Small pictures: those of motifs, flags, seals and icons are made when the program is built, like the previews of the templates today; those of own pictures once, then they lie in `.matcan`.

## Words

| Editor | Program |
| --- | --- |
| Uploads | Bilder |
| Dateien hochladen | Bilder hinzufügen |
| Zum Hochladen loslassen | Zum Einfügen loslassen |
| Schrift hochladen | Schrift hinzufügen |
| Herunterladen | Exportieren |

They lie in MatCan (`js/dt-text.program.js`), beside the texts they replace: one that changes there is seen at once. They are right in the parts that are not native yet, too. For designs of a server they are the same.

## Steps

After each one the whole program works and could be released. `main` only on the word of the owner.

1. **Words, language, line** (built). The contract in `docs/HOST.md` of MatCan, every text of the editor in German and English, the words above, the head on the new line, the keys with ⌘ from `work/mac-keys`. Still German: the names of templates and motifs, and messages of the validator and of a server.
2. **The row of options.** First the parts of MatPixel go into MatDesktop; then the row with Position, Effekte, Anpassen, colours and gradients, fonts, cropping (built, see below).
3. **The column, first half:** dragging, then Elemente, Text, Bilder, Vorlagen, Marke. A picture dropped on the start page begins a design with it.
4. **The column, second half, and the foot:** Ebenen, Daten, pages, zoom.
5. **Dialogs**, the context menu and the print view.
6. **Designs of a server, and the end:** sharing, credits of pictures; both systems side by side, pictures of README and store. The server gets the new MatCan before.

**KI, Kommentare and Fotos stay a page** in the place of the column: they exist only at a server, they are conversations and results that change all the time, and the assistant alone has 1,200 lines. Their entries in the areas are native. They can follow later without changing anything else.

## The row of options, as it is built

- **The page still builds its toolbar, hidden, and reads the description from it** (`designer.options.js` in MatCan). A control is written once, and a new one is in the window without a change here.
- `OptionRow` decides what stands where: what has no room goes into "Mehr", what opens hangs on the button that was pressed. `OptionParts` draws the controls, `MatFormView` of MatDesktop the flyouts. A control keeps its button as long as it is the same, a flyout as long as its form has the same id.
- **Every order has a number** (`MatOrders`): what the page says about something older is not shown, so a slider never jumps back. While something moves, one value is on its way.
- **The keys.** A press on the row keeps them in the window until the page has answered, because a flyout may follow. Then, or when it is closed, they go back to the design. What opens without a press ("Hintergrundfarbe …" in the menu of the page) fetches them (`IBrowser.GiveFocus`).
- **Pictures** (fonts in their own letters, effects, a strip) are made by the page when the window asks, once for each name.
- **Still drawn by the page:** the icons of "Icon ersetzen", below the button of the window; and every dialog.
- **Position, Effekte and Anpassen are flyouts at their button for now.** In step 3 they move into the native column, where they were before.
- **A colour from the screen** exists on Windows only: WKWebView has none. There the order is run as the press of a person (`IBrowser.Press`).
- An older server describes no row: then its page keeps its own, and the one of the window stays away.

## Tests

- In MatCan: a page that hides each part, and one without the list that looks the same as before. Every control of the row is in the description; every text has an English one.
- `tests/e2e/options.mjs`: the real page with the real service, German and English. With `--record` it writes what the page says into `tests/MatCanDesktop.Tests/Rows`: run it when the row of the editor has changed.
- Headless (`OptionRowTests`, with those files): every control sends the right order; pictures of every part, light and dark, German and English.
- `RealWindow` in the CI on both systems: an open text while the window has the keys, a tile dragged with a real pointer, menus above the page.
