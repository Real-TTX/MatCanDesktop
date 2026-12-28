# A native surface around the design

Plan of 27 December 2026. **All steps are built** (version 0.2).

The program draws everything around the design itself, as MatPixel Desktop does (its `docs/SURFACE.md` has what we learned there). The design stays the page in the browser of the system: one engine draws it on screen, on paper and at a server. The editor in a browser keeps its own surface.

## Who draws what

What belongs to the design and moves with it stays in the page: selection, handles, guides, the text field, the small bar at the element, cropping, the pins of comments, and short messages that go by themselves.

| Part (`native` in the configuration) | Program | Today in the editor |
| --- | --- | --- |
| `head` | Title bar with Datei, undo, name, saving, export, print | native (`EditorBar`), described by `designer.native.js` |
| `options` | The row above the design: font, size, colours, border …, and the pages Position, Effekte, Anpassen | native (`OptionRow`), described by `designer.options.js` |
| `side` | The left column: Vorlagen, Elemente, Text, Bilder, Marke, Ebenen, Daten | native (`SideColumn`), described by `designer.side.js`; KI, Kommentare and Fotos of a server stay a page |
| `foot` | Pages, zoom, snapping | native (`PageFoot`), described by `designer.foot.js` |
| `dialogs` | Size, new design, export, choosing a picture, sharing, credits, fonts, conflict, keys, questions, the context menu, the print view | native (`PageDialog`, `PageDialogs`), described by `designer.dialogs.js`; the bar of a print (`print`) is `PrintBar`, described by `output.native.js` |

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

Dragging a tile out of the window's column over the page was tried first in step 3: on both systems the view where the pointer was pressed gets every move until it is let go, also over the page. So the window tells the page where the pointer is, and the page draws what hangs on it.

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

After each one the whole program works and could be released.

1. **Words, language, line** (built). The contract in `docs/HOST.md` of MatCan, every text of the editor in German and English, the words above, the head on the new line, the keys with ⌘ from `work/mac-keys`. Still German: the names of templates and motifs, and messages of the validator and of a server.
2. **The row of options.** First the parts of MatPixel go into MatDesktop; then the row with Position, Effekte, Anpassen, colours and gradients, fonts, cropping (built, see below).
3. **The column, first half:** dragging, then Elemente, Text, Bilder, Vorlagen, Marke. A picture dropped on the start page begins a design with it (built, see below).
4. **The column, second half, and the foot:** Ebenen, Daten, pages, zoom (built, see below).
5. **Dialogs**, the context menu and the print view (built, see below).
6. **Designs of a server, and the end:** sharing, credits of pictures, more fonts; both systems side by side, pictures of README and store (built, see below). The server gets the new MatCan before.

**KI, Kommentare and Fotos stay a page** in the place of the column: they exist only at a server, they are conversations and results that change all the time, and the assistant alone has 1,200 lines. Their entries in the areas are native. They can follow later without changing anything else.

## The row of options, as it is built

- **The page still builds its toolbar, hidden, and reads the description from it** (`designer.options.js` in MatCan). A control is written once, and a new one is in the window without a change here.
- `OptionRow` decides what stands where: what has no room goes into "Mehr", what opens hangs on the button that was pressed. `OptionParts` draws the controls, `MatFormView` of MatDesktop the flyouts. A control keeps its button as long as it is the same, a flyout as long as its form has the same id.
- **Every order has a number** (`MatOrders`): what the page says about something older is not shown, so a slider never jumps back. While something moves, one value is on its way.
- **The keys.** A press on the row keeps them in the window until the page has answered, because a flyout may follow. Then, or when it is closed, they go back to the design. What opens without a press ("Hintergrundfarbe …" in the menu of the page) fetches them (`IBrowser.GiveFocus`).
- **Pictures** (fonts in their own letters, effects, a strip) are made by the page when the window asks, once for each name.
- **Still drawn by the page:** the icons of "Icon ersetzen", below the button of the window.
- **Position, Effekte and Anpassen open in the column** (step 3), where they are in a browser too.
- **A colour from the screen** exists on Windows only: WKWebView has none. There the order is run as the press of a person (`IBrowser.Press`).
- An older server describes no row: then its page keeps its own, and the one of the window stays away.

## The column, as it is built

- **As with the row, the page still builds it, hidden, and reads the description from it** (`designer.side.js` in MatCan). A panel made of the usual parts is in the window without a change here.
- `SideColumn` has the areas, the head, the keys and dragging; `SideParts` draws the blocks (search, chips, headings, tiles …) and `TileGrid` the tiles. What has the same key stays the same control, so a field keeps its text and a grid its place.
- **Tiles ask for their pictures when they come into view**, the page makes them, and what was asked for last comes first. `MatPictures` holds 96 MB and forgets what nobody has looked at for the longest time.
- **Dragging:** the window draws what hangs on the pointer as long as it is over the column, the page as soon as it is over the design. Escape lets it go.
- **Choosing files** always opens the window of the program: a browser opens its own only after a press in the page.
- **A picture dropped on the start page** begins a design in its size (at most 2,000 px), a drawing (SVG) stands in the middle of a square. The document is the one MatCan makes for "In neuem Design verwenden". One picture at a time.
- **Still drawn by the page,** in the place of the column: KI, Kommentare, Fotos.
- **The layers are one block** (`LayerList`): only the rows in view are there, so hundreds of them cost nothing. A press chooses, a pull puts a layer above, below or into another one, a double click or F2 names it. The page alone changes the tree; the window says what is wanted.
- **A field of the design is a card** with a form inside (`MatFormView`, as in the flyouts). A sample changes the design with every letter and is one step of undo; a key only counts when somebody leaves the field.
- An older server describes no column: then its page keeps its own.
- **Not tried:** a mouse in a hand. The checks send the events of the system to a real window, on both systems.

## The foot, as it is built

- `PageFoot` has the zoom, the snapping and the menus, `PageStrip` the pages. The page describes both (`designer.foot.js` in MatCan) and hides its own foot.
- **A picture of a page has a new name as soon as the page looks different.** The old one stays until the new one is there, and only one is on its way for each page: dragging something never waits for a picture. Pages that are not in view ask for none.
- **The slider follows the hand**, whatever the page says meanwhile (`MatOrders`, as in the row).
- When the view of a print opens, the row, the column and the foot go away with the design.
- An older server describes no foot: then its page keeps its own.

## The dialogs, as they are built

- **Every dialog of the page is a window** (`PageDialog`) over the one of the program; `PageDialogs` keeps the stack of them and the menu at the pointer. The page still builds its dialog, hidden, and `designer.dialogs.js` in MatCan reads the description from it.
- What is asked is a form (`MatFormView`), the browser of the pictures is made of the blocks of the column (`SideParts`, `TileGrid`). So a new dialog out of the usual parts is in the window without a change here.
- **The page answers, the window waits:** a button is an order, and the window closes when the page says that its dialog has gone. Escape and the cross say no, once. What goes wrong meanwhile stands in the dialog, not behind it.
- A question that loses something has "Abbrechen" as the button of Enter.
- **Windows for files** belong to the dialog that is open. One for saving waits until the dialog has gone: it would go with it.
- Files are dropped into the browser of the pictures or pasted with Ctrl+V / ⌘V.
- **The menu at the pointer** is a menu of the window where the page was pressed; a press in the page closes it.
- **The view of a print** has `PrintBar` in the place of the row: what is printed, how far it is, what is wrong with it, "PDF exportieren" and "Drucken". The sheets stay the page.
- **What is read from top to bottom** (`narrow`: sharing, credits, fonts, what the KI is told) is made of the same blocks. `PeopleList` draws who has access, one row each, or small ones for who is chosen; a person has the same key as long as the choice at the end of the row is the same one.
- **The window copies** a link or a text itself (`SideParts.ToCopy`): the page has not the keys while a window lies above it, and a browser copies only after a press in the page.
- The last day of a link is a `MatDateField`, the field `date` of a form.
- These exist only at a server, so `tests/e2e/shared.mjs` looks at them with a real one (`server.mjs`), and what comes from providers is made up there.
- An older server describes no dialogs: then its page keeps its own, and its bar above a print.

## Tests

- In MatCan: a page that hides each part, and one without the list that looks the same as before. Every control of the row is in the description; every text has an English one.
- `tests/e2e/server.mjs`: a real MatCan with an empty database, from allowing the program to sharing. `--record` writes what sharing, credits and fonts say into `tests/MatCanDesktop.Tests/Dialogs`. It goes through with an older server too.
- `tests/e2e/options.mjs`: the real page with the real service, German and English. With `--record` it writes what the page says into `tests/MatCanDesktop.Tests/Rows`: run it when the row of the editor has changed.
- `tests/e2e/side.mjs` does the same for the column (`tests/MatCanDesktop.Tests/Sides`), with tiles that are dragged and files that are dropped; `tests/e2e/foot.mjs` for the foot (`tests/MatCanDesktop.Tests/Feet`), `tests/e2e/dialogs.mjs` for dialogs, menu and print (`tests/MatCanDesktop.Tests/Dialogs`).
- Headless (`OptionRowTests`, `SideColumnTests`, `PageFootTests` and `PageDialogTests`, with those files): every control sends the right order; pictures of every part, light and dark, German and English.
- `RealWindow` in the CI on both systems: an open text while the window has the keys, a tile that is pressed and one that is dragged into the design, the search with its keys, menus above the page, four dialogs, a picture that is chosen, the menu at the pointer, the bar of a print.
