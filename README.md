# Pawse 🐾

A cat-proof keyboard lock for Windows. One click (or a hotkey) freezes the
keyboard so a cat walking across it can't wreak havoc, close your work, or leave
a modifier "stuck". Unlock it deliberately - a chord, a lockphrase, a
hold-to-unlock button, or an auto-timer.

<img src="docs/screenshots/app-lock-popup.png" alt="The Pawse lock popup: Keyboard locked, how to unlock, and a Hold to unlock button" width="460">

**Status:** released and maintained - the current version is on the [releases page](https://github.com/phoen-ix/pawse/releases/latest).

Step by step: [user guide](docs/manual.md) · every window in the [screenshot gallery](docs/screenshots/README.md).

A native Windows app (C# / .NET 11, WPF + a WinForms tray).

## Quick start

Two ways to install, both from the [latest release](https://github.com/phoen-ix/pawse/releases)
(or via [pawse.at](https://www.pawse.at)):

- **Installer** - run a `Pawse-Setup-<version>*.exe`.
  - Installs per-user by default (no admin), or machine-wide if you'd rather (it asks for
    administrator rights only if that's what you pick).
  - Offers Start Menu/Desktop shortcuts, and uninstalls from Windows' "Installed apps".
  - If Pawse is running, installing or uninstalling asks before closing it and lets the app
    shut itself down properly, so its Win+L and media-key blocks are always undone.
  - **Uninstalling leaves nothing behind**: the program, its settings and log, its registry
    entries and its temporary files - for every account on the PC, when it was installed
    machine-wide.
- **Portable** - grab one zip, unzip it, and run the exe inside; no admin needed.
  - A portable copy **writes nothing outside its folder**: settings and log sit next to the
    exe and nothing goes into the registry, so deleting the folder removes it.
  - The self-contained build unpacks itself (~143 MB) to `%TEMP%\.net` on the first start of
    each version, before Pawse runs; Windows' own temp cleanup removes that.
  - Three things need the installed version for that reason: **starting with Windows**,
    **Block Win+L** and the **browser/media-key block**. Settings shows them greyed out.

A paw appears in the system tray either way.

**If you're not sure, take `Pawse-Setup-<version>-full.exe`** - it carries everything
and asks you nothing about builds.

| Installer | Size | Needs anything installed? |
| --- | --- | --- |
| **`Pawse-Setup-<version>-full.exe`** | ~63 MB | **No** - all-in-one, the runtime is inside. |
| **`Pawse-Setup-<version>-min.exe`** | ~0.5 MB | Yes - the [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0) (x64), fetched via `winget` if it's missing. |
| **`Pawse-Setup-<version>.exe`** | ~63 MB | It asks which of the two builds above to install. |

| Portable | Size | Needs anything installed? |
| --- | --- | --- |
| **`Pawse-<version>.zip`** → `Pawse.exe` | ~63 MB zipped (69 MB unzipped) | **No** - the runtime is bundled. Just run it. |
| **`Pawse-<version>-min.zip`** → `Pawse-min.exe` | ~0.3 MB | Yes - the [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0) (x64), installed once. |

Same app in every row:
- `Pawse.exe` is self-contained (bundled + compressed); `Pawse-min.exe` is a tiny launcher
  that reuses a runtime you install once.
- Every download is built and attached by CI, with `SHA256SUMS.txt` alongside them; the
  installers are built from [`packaging/`](packaging/).
- Windows may flag a downloaded file - if an exe won't start, right-click it or the zip →
  **Properties → Unblock** first.

## Use

- **Left-click** the tray paw to lock, or press the lock hotkey (`Ctrl+L`). While locked,
  **double-click** the paw to unlock - a single click only shows a hint. **Right-click** for
  the menu.
- Unlock deliberately, each method switched on or off in Settings: the unlock chord (`Ctrl+L`),
  a lockphrase, holding the popup's button or paw (~1.2 s), or an auto timer.
- While locked, a small popup - a window or a paw icon - names what unlocks it, on the displays
  you choose.
- Blocking the mouse and on-screen keyboards is off by default - see
  [What it can and can't block](#what-it-can-and-cant-block).

Step by step, with every setting: [user guide](docs/manual.md) - the
[tray menu](docs/manual.md#the-tray-icon-and-its-menu),
[unlocking](docs/manual.md#unlocking-the-keyboard),
[the lock popup](docs/manual.md#the-lock-popup) and
[each Settings page](docs/manual.md#changing-settings).

### Updates

**Settings → About** is the only thing in Pawse that goes online, and by default only when you
press **Check now**; it can also look once a day and tell you, or install updates itself. An
update is downloaded from GitHub Releases and its checksum cross-checked against pawse.at before
anything runs - see [Privacy](#privacy). The three levels, when an automatic install holds back,
and the one manual step some older copies need: [Updating Pawse](docs/manual.md#updating-pawse).

## Screenshots

<img src="docs/screenshots/app-settings-unlocking.png" alt="Settings, Unlocking page: key combination, lockphrase, mouse hold and auto timer" width="784">

<img src="docs/screenshots/app-lock-popup-paw.png" alt="The paw-icon lock popup with its unlock hint" width="335">
<img src="docs/screenshots/app-shortcut-recorder.png" alt="The shortcut recorder showing Ctrl+Shift+U" width="440">

<img src="docs/screenshots/app-settings-lock-popup-paw.png" alt="Settings, Lock popup page with the paw icon style" width="784">

Every window, and the website, in the [screenshot gallery](docs/screenshots/README.md). They
are regenerated by `scripts/docs-screenshots.sh` - the app's windows on Windows only, through
the manual **docs-screenshots** workflow; see the gallery for how.

## Configuration & logs

Settings live in `pawse.json` and the optional log (off by default) in `pawse.log`: next to
`Pawse.exe`, or in `%APPDATA%\Pawse` for an install in Program Files. A portable copy keeps both
in its own folder, and uninstalling removes them. Details, and editing the file by hand:
[Where settings and the log live](docs/manual.md#where-settings-and-the-log-live).

## What it can and can't block

The global low-level keyboard hook swallows **all physical keys while locked**,
including the F-keys and normal typing, and it clears any stuck modifier on lock
(fixing the "Ctrl seems held → the browser zooms when I scroll" problem).

- **On-screen keyboards keep working** - the lock is about the hardware keyboard.
  - `osk.exe`, the Windows touch keyboard and third-party ones type as usual while locked,
    and the unlock chord can be tapped on them.
  - Turn on "Also block on-screen keyboards while locked" (**Settings → Locking**) if you
    want them frozen too.
  - One caveat worth knowing: Windows only tells the hook that a keystroke was *simulated*,
    never which program simulated it, so leaving this off also lets macro tools type while locked.
- **`Win+L`** travels *around* that hook (winlogon locks the screen below the hook), so Pawse
  can optionally block it **only while locked**.
  - Off by default; turn it on under **Settings → Locking** (installed copies only: it is a
    registry value, and a portable copy writes nothing to the registry).
  - It sets the per-user `DisableLockWorkstation` policy on lock and restores its previous
    state on unlock. A value that was already there before Pawse (e.g. set by an admin) is
    left exactly as found.
  - Needs no admin on a normal PC. On **managed / corporate** machines the policy key is
    ACL-locked and needs elevation: enabling it prompts to **Restart as administrator** (also
    available in the tray menu, shown only when Pawse isn't already elevated).
- The **browser / calculator / media / volume keys** are already swallowed by the lock on any edition.
  - The "Block browser / calculator / media keys" option (**Settings → Locking**) additionally
    engages the Windows **Keyboard Filter** to catch the few consumer keys that reach Windows
    as `WM_APPCOMMAND` and bypass the hook.
  - That part needs **Windows Enterprise / Education / IoT** with the Keyboard Filter feature,
    Pawse running as administrator, and an installed copy (it changes a machine-wide Windows setting).
- **Touch is not the mouse**: even with mouse blocking on, native touch / pen input reaches
  pointer-aware apps (browsers, UWP, Office) through the `WM_POINTER` pipeline, which the
  low-level mouse hook never sees. On a touchscreen, screen taps still land.
- **Still out of reach**: input to windows running **as administrator** (unless Pawse itself
  runs elevated), and `Ctrl+Alt+Del` and vendor-driver hotkeys, which would need a signed
  kernel driver (out of scope).
- **Killed while locked?** Pawse sweeps its own leftover `DisableLockWorkstation` state on
  next start (the uninstaller does the same), so nothing Pawse blocked stays blocked - while
  a block it didn't set is never touched.
  - That sweep is the safety net, not the normal path: the installer and uninstaller ask
    Pawse to quit and let it undo its own blocks, and only force it if you tell them to.

## Privacy

Out of the box Pawse makes **no network connections at all** - no telemetry, no background
check, no phone-home. The update setting starts at **Only when I ask**, so nothing leaves the
machine until you press **Check now** or move it up a level. Whatever Pawse sends is a
`Pawse/<version>` user agent and nothing else.

What a check touches:
- **GitHub**: `https://github.com/phoen-ix/pawse/releases/latest`, to learn which release is
  newest - just the redirect, no API. When nothing is newer, that is the only request.
- **pawse.at**: when GitHub names a newer release (or doesn't answer), Pawse also reads
  `https://pawse.at/latest.json` for the checksum.
- **Logs**: that request to pawse.at is logged like any other visit to the site (IP address,
  time, the `Pawse/<version>` user agent) and kept for two weeks; GitHub, being GitHub, logs
  what it likes.

The full picture is on the [privacy page](https://www.pawse.at/privacy.html).

If there's something newer and you agree, Pawse downloads it from GitHub Releases, checks it
against the SHA-256 pawse.at published, and only then runs it.
- **Two hosts is the point**: a hash served alongside the binary only tells you the transfer
  wasn't corrupted.
- **How far that goes**: this repository serves both the release and the feed, so the split
  protects against a compromised CDN edge or a MITM, not against a compromised source.
  (Signed binaries would; Pawse doesn't have them yet.)
- **Fallback**: when pawse.at can't vouch for a release, Pawse falls back to the release's own
  `SHA256SUMS.txt`, says so before installing, and refuses to do it unattended.

Decline, or leave the setting alone, and Pawse never touches the network at all. Your
settings and keystrokes stay on the machine either way.

Nothing is written about what you type. The optional log (off by default, see
[Configuration & logs](#configuration--logs)) records what Pawse did, not what you pressed -
the one exception being which keys were still held when a lock engaged, which exists to
diagnose an unlock chord that won't complete. Your lockphrase is never written to it.

## Build from source

Built on Windows by CI (`.github/workflows/`). To build yourself:

```powershell
dotnet publish src/Pawse/Pawse.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The project compiles on Linux too (for type-checking) via `EnableWindowsTargeting`;
the runnable exe is produced on Windows, and the tests
(`dotnet test tests/Pawse.Tests/Pawse.Tests.csproj`) run there only. The installers
are built from the same `makensis` lines CI runs - see
[`packaging/README.md`](packaging/README.md). The Microsoft Store package (MSIX, no
built-in updater) has its own build script and notes in
[`packaging/msix/README.md`](packaging/msix/README.md).

### E2E

`scripts/e2e.sh` runs the website's Playwright suite (`e2e/tests/`) and,
on Windows, the app's UI suite (`tests/Pawse.Tests/E2E/`, which drives the real windows and
the tray icon). What each covers is mapped in [`e2e/COVERAGE.md`](e2e/COVERAGE.md); CI runs
both in the `e2e` job. The suite's own checks (ESLint, TypeScript, Prettier):
`cd e2e && npm run lint && npm run typecheck && npm run format:check`.

### Releases

CI cuts a release on every push to `main` that carries a release-worthy
[Conventional Commit](https://www.conventionalcommits.org/) subject (`.github/workflows/release.yml`):
- `fix:` makes a patch release, `feat:` a minor one, `feat!:` (or a `BREAKING CHANGE:` footer) a major one;
- `docs:`, `chore:`, `ci:` and the rest make none.

The website, [pawse.at](https://www.pawse.at), is served from [`web/site/`](web/site/); its
`latest.json` is the update feed, which the release workflow rewrites.

## License

MIT - see [LICENSE](LICENSE).
