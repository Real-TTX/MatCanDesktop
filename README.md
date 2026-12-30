# MatCan (Desktop)

MatCan für Windows, macOS und Linux: Etiketten, Karten, Plakate, Social-Media-Bilder und mehr gestalten, mit demselben Editor und denselben Vorlagen wie [MatCan](https://github.com/Real-TTX/MatCan) im Browser. Ohne Server und ohne Internet; die Designs sind Dateien in einem Ordner deiner Wahl, auch auf einem NAS. Wer ein eigenes MatCan hat, verbindet es und bearbeitet auch dessen Designs.

| | |
| --- | --- |
| ![Startseite: Formate und die letzten Designs](docs/images/start-light.png) | ![Der Editor mit einem Flyer](docs/images/editor-light.png) |

| Variante | Repo |
| --- | --- |
| MatCan im Browser | [Real-TTX/MatCan](https://github.com/Real-TTX/MatCan) |
| **MatCan für Windows und macOS** | dieses |

## Laden

[Neueste Version](https://github.com/Real-TTX/MatCanDesktop/releases/tag/release-channel): unter Windows `MatCanSetup.exe`, auf dem Mac `MatCan-macOS-arm64.dmg` (Apple Silicon) oder `MatCan-macOS-x64.dmg` (Intel). Die Mac-App ist noch nicht bei Apple beglaubigt; beim ersten Mal unter Systemeinstellungen › Datenschutz & Sicherheit „Dennoch öffnen“ wählen.

Ohne Server nicht dabei: Seriendruck, Etikettenbögen, KI und Fotosuche.

- **Linux** (x64): `MatCan-linux-x64.tar.gz` entpacken und `./install.sh` starten – ohne Root-Rechte; `./install.sh --remove` entfernt es wieder.

## Mit einem MatCan-Server

Einstellungen › Verbindungen › „Server verbinden“: Der Browser öffnet sich, du meldest dich an deinem MatCan an und bestätigst den Code. Danach steht „Server“ im Menü. Ein Design lässt sich zwischen Computer und Server kopieren. Der Schlüssel dieses Computers liegt geschützt beim Betriebssystem, gilt nur für die Designs und endet mit „Trennen“ oder am Server unter „Verbundene Programme“. Der Server braucht die Schnittstelle [`/api/apps`](https://github.com/Real-TTX/MatCan/blob/main/docs/APPS-API.md).

## Deine Dateien

```
Dokumente/MatCan/
  Einladung.dtx.json            ein Design; Unterordner sind erlaubt
  Bilder/  Schriften/           was du hochgeladen hast
  Marke.json                    Farben, Schriften, Logos
  .matcan/                      Vorschauen, Verlauf (30 Stände), Papierkorb (30 Tage, samt Verlauf)
```

Ein Design lässt sich mit seinen Bildern und Schriften als eine Datei exportieren, in jedem MatCan importieren und umgekehrt. Ändern zwei Computer dasselbe Design auf einem NAS, sagt der Editor es und überschreibt nichts.

Benennst oder verschiebst du ein Design im Dateimanager, bleiben Vorschau und Verlauf am alten Namen zurück. Bekommt den später ein anderes Design, kommen sie nach `.matcan/verwaist`; dort wird nichts gelöscht.

## Aufbau

| Ordner | Inhalt |
| --- | --- |
| `external/MatCan` | MatCan als Submodul: Editor, Vorlagen, Regeln für Dokumente. Hier wird nichts daran geändert. |
| `src/MatCanDesktop.Core` | Ablage in Dateien (`Storage`), der lokale Dienst für den Editor (`Editor`), Updates; keine Oberfläche |
| `src/MatCanDesktop` | Fenster (Avalonia; `MatDesktop/` ist eine Kopie und wird hier nicht geändert) und der Browser darin: WebView2 oder WKWebView |

Kopfzeile, Optionsleiste, linke Spalte, Seitenleiste und Dialoge zeichnet das Fenster selbst, das Design in der Mitte die Seite des Servers (`docs/SURFACE.md`). Statt des Servers antwortet ihm ein Dienst auf `127.0.0.1`, den nur dieses Fenster erreicht: Ein Schlüssel je Start öffnet ihn, fremde Seiten und andere Herkünfte weist er ab. `desktop.js` ergänzt, was der eingebettete Browser nicht kann: Speichern, Drucken, Dateien wählen, den Weg zurück ins Programm. Bei Designs eines Servers steht der Dienst zwischen Fenster und Server: Er setzt die Sitzung dieses Computers ein, die der Browser nie sieht.

## Bauen und ausprobieren

```powershell
git clone --recurse-submodules https://github.com/Real-TTX/MatCanDesktop.git
dotnet run --project src/MatCanDesktop
```

Mit `MATCAN_DATA_DIR=<Ordner>` bleibt alles in einem eigenen Ordner, auch die Designs.

| Prüfung | |
| --- | --- |
| `dotnet test tests/MatCanDesktop.Tests` | Ablage, Updates und der Weg durch alle Seiten ohne Bildschirm. `MATCAN_SHOTS=<Ordner>` legt Bilder ab, `MATCAN_SHOTS_THEME=dark` dunkle. |
| `dotnet run --project tests/RealWindow -- <leerer Ordner>` | das echte Fenster mit dem Browser des Systems; auf dem Mac auch die ⌘-Tasten im Editor, dabei geht der Inhalt der Zwischenablage verloren |
| `… tests/RealWindow -- <leerer Ordner> --pictures light` (`dark`) | macht die Bilder für README und MatLauncher neu, `docs/images` (Windows) |
| `node tests/e2e/editor.mjs` (`mac`) | der Editor gegen den lokalen Dienst; vorher `dotnet build tests/EditorHost` und `npm ci` |
| `node tests/e2e/english.mjs` | geht den Editor auf Englisch durch und meldet jedes deutsche Wort |
| `node tests/e2e/options.mjs` (`--record`) | die Optionsleiste gegen den lokalen Dienst, Deutsch und Englisch; `--record` schreibt die Beschreibungen für `OptionRowTests` neu |
| `node tests/e2e/side.mjs` (`--record`) | die linke Spalte gegen den lokalen Dienst: alle Bereiche, Ziehen, Bilder; `--record` schreibt die Beschreibungen für `SideColumnTests` neu |
| `node tests/e2e/foot.mjs` (`--record`) | der Fuß gegen den lokalen Dienst: Seiten, Menüs, Zoom; `--record` schreibt die Beschreibungen für `PageFootTests` neu |
| `node tests/e2e/dialogs.mjs` (`--record`) | Dialoge, Bildauswahl, Kontextmenü und Druckansicht gegen den lokalen Dienst; `--record` schreibt die Beschreibungen für `PageDialogTests` neu |
| `node tests/e2e/closing.mjs [Runden]` | schließt das Fenster mitten im Tippen, immer wieder; nichts darf fehlen |
| `node tests/e2e/server.mjs <Adresse>` (`--record`) | der Weg mit einem echten MatCan, dessen Datenbank leer ist, auch Teilen, Bildnachweise und Schriften; `--record` schreibt deren Beschreibungen für `PageDialogTests` neu |

Nach einem neuen Stand des Submoduls: `node tests/e2e/previews.mjs` zeichnet die Vorschauen der Vorlagen neu; ein Test meldet, wenn es fällig ist.

Pakete: `dotnet publish src/MatCanDesktop -c Release -r win-x64 -o publish`. `publish/MatCanDesktop.exe` ist zugleich das Setup (`--quiet --start`, `--update`, `--uninstall --quiet` ohne Fragen). Auf dem Mac mit `-r osx-arm64` und danach `scripts/package-macos.sh`.

### Release

`.github/workflows/build.yml` baut, prüft und packt bei jedem Push. **Veröffentlicht wird nur von `main`**: Ein Push dorthin erneuert `release-channel` (dort sehen MatCan und MatLauncher nach) und legt `v<Version>` an. Auf jedem anderen Branch bleiben die Pakete am Lauf der Actions hängen.

MatCan sieht alle sechs Stunden nach, prüft die Prüfsumme und tauscht sich beim Beenden aus, nie während der Arbeit. Hat MatLauncher es installiert, kommen die Updates von dort.
