# CLAUDE.md

Guidance for working in this repository. What the program is, its map, building, checks and the release are in `README.md`; here is what the code does not tell by itself. Keep both in sync with the code.

## Rules

- **Two copies are never edited here:** `external/MatCan` (the submodule: the editor is that of the server) and `src/MatCanDesktop/MatDesktop`. What the embedded browser needs beside the editor is in `src/MatCanDesktop.Core/Editor/desktop.js`.
- **Linux** (x86-64): `scripts/package-linux.sh` builds `MatCan-linux-x64.tar.gz` with its `install.sh` (no root, `~/.local/opt/MatCan`; the app's own values in `scripts/linux-app.conf`),
  `scripts/smoke-linux.sh` installs and starts it on an empty desktop in the CI job `linux`. The browser there is `Browser/LinuxBrowser` (WebKitGTK 4.1). The three scripts and `LinuxApp.cs`,
  `LinuxWebView.cs` are COPIES from MatLauncher (`tools/linux`; package, places and limits: its docs/LINUX.md): never edit them here, change them there and run `node tools/linux/copy.mjs
  ../MatCanDesktop`.
- **What page and program say to each other is `docs/HOST.md` in MatCan** (`window.DtHost` in `desktop.js`, `js/designer.native.js` there): a change begins there, both sides only ever add. The page of an older server knows nothing of it: `desktop.js` then looks at its hidden head, and `EditorBar.WordsOf` has the words. Keep that way.
- **The row above the design is `OptionRow`, but the editor says what is in it** (`js/designer.options.js` in MatCan): a new control is made there, not here. After a change of it `node tests/e2e/options.mjs --record` writes the rows anew that `OptionRowTests` draws.
  The generic parts (`MatFormView`, `MatOrders`, `MatPictures`, `MatFreshMenu` …) are in MatDesktop, for MatPixel too: a mistake in them is mended in MatDesign.
- **The column at the left is `SideColumn`** (its blocks `SideParts`, a grid `TileGrid`, the layers `LayerList`), and the editor says what is in it (`js/designer.side.js` in MatCan). After a change there `node tests/e2e/side.mjs --record` writes anew what `SideColumnTests` draws. KI, Kommentare and Fotos are drawn by the page in the place of the column.
- **What lies below the design is `PageFoot`** (the pages `PageStrip`), described by `js/designer.foot.js` in MatCan. After a change there `node tests/e2e/foot.mjs --record` writes anew what `PageFootTests` draws.
- **A dialog of the page is a window, `PageDialog`** (`PageDialogs` keeps them and the menu at the pointer, `PrintBar` is the bar above a print), described by `js/designer.dialogs.js` and `js/output.native.js` in MatCan. After a change there `node tests/e2e/dialogs.mjs --record` writes anew what `PageDialogTests` draws; sharing, credits, fonts and copies need a server: `node tests/e2e/server.mjs <address> --record`.
- **A pressed pointer belongs to the window until it is let go**, also over the page: `SideColumn` tells the page where it is, and the page draws what hangs on it.
- **Who has the keys gets the keys with ⌘:** the menu "Edit" asks `Mac.HasKeys` whether a field of the window or the page has them.
- **The editor speaks the language of the program**, with words of its own (Bilder, Exportieren; never Uploads or Herunterladen). Its texts are in MatCan (`say('…')`, `js/dt-text.*.js`); `node tests/e2e/english.mjs` walks through all of it and reports what is still German.
- What becomes native next, and what stays a page: `docs/SURFACE.md`.
- **Nothing lies above the browser:** it is a native view. Menus are windows of their own (`OverlayPopups` stays off).
- **The view between browser and window on a Mac stays** (`WebKitBrowser.FrameType`). The page sees a key with ⌘ first, the menu bar only what the page leaves alone, and the editor leaves ⌘C, ⌘X and ⌘V alone:
  it waits for the events `copy`, `cut` and `paste`, which only the menu "Edit" (`Mac.AddEditMenu`) brings about. WebKit sends a key on when no view above it takes its command (`noop:`), and Avalonia's view takes every
  command. So that one goes around it to the window; without the view between, ⌘C, ⌘X, ⌘V, ⌘A in a field, ⌘Q and every other key of the menu bar do nothing in the editor. All other commands end in it, as they did in Avalonia's.
- **One press is one step:** a key the page handles itself (`preventDefault`: ⌘Z, ⌘A and ⌘D at an element) never reaches the menu. After a change of keys, menu or browser run `tests/RealWindow` on a Mac: it presses them for real, also behind a locked screen, and counts.
- **Programs of different versions share one folder** on a NAS. Older ones take every `*.dtx.json` in `.matcan/papierkorb` for a deleted design, and when they bring one back they delete the rest of its folder:
  nothing but deleted designs goes in there. Their previews and earlier versions are beside it, in `papierkorb-verlauf` (`DesignHistory`).
- **Previews and earlier versions lie under the name of their design, and a name goes from one design to the next.** Whose a version is, its `revision` says: every save counts on, so going back in time it falls,
  and where it does not, another design begins. Nothing may ever set it back. Only what is proven that way is ever deleted; what belongs to nobody goes to `.matcan/verwaist` when its name is given away.
- Texts: `T("Deutsch", "English")` side by side. Code and comments in English.
- The repository is public: no private host names, no links to private things.
- **Git:** commit under the owner's name only, no co-author trailers and no "generated with" lines. A push to `main` is a release; work goes to `work/…` or `dev`.
