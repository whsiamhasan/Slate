![Slate](docs/assets/slate_banner.png)

# Slate for Windows

**A fast, minimal Windows disk space analyzer.**

*Simple until you need to clean up, built natively for Windows x64, and completely local — no telemetry, no accounts, no bloat.*

Slate scans your drives using native Win32 file enumeration (`FindFirstFileExW`) and presents folders, file categories, and large or forgotten files in a clean dark/light interface. Everything runs locally on your machine.

**Download Slate for Windows:** installers and standalone builds are on the [Releases](../../releases) page.  
Like it? A ⭐ helps a lot.

<br>

## Why Slate

- **Fast native scanning.** Uses Win32 `FindFirstFileExW` with `FIND_FIRST_EX_LARGE_FETCH` in C# to scan hundreds of thousands of files in seconds.
- **Clean, distraction-free UI.** Built with React and [Astryx](https://github.com/meta/astryx) in a custom borderless window with dark and light themes.
- **Find what's actually taking space.** Browse by **Folders**, **Categories** (Videos, Archives, Installers, Disk Images, Documents, Audio, Photos), or **Forgotten & Huge** files.
- **Safe cleanup.** Move files to the Windows Recycle Bin, reveal them in File Explorer, or empty the Recycle Bin directly from the header.
- **Automatic updates.** Checks GitHub Releases on startup (and via the **About** menu) and updates silently in place when a new version ships.
- **100% local & open source.** No ads, no tracking, no network calls other than checking GitHub Releases for updates.

<br>

## Auto-Updates

Slate includes a built-in updater in [`SlateApp.cs`](SlateApp.cs) and [`SlateSetup.cs`](SlateSetup.cs):

1. On startup (or when clicking **Check for Updates** in the info popover), Slate queries `https://api.github.com/repos/whsiamhasan/Slate/releases/latest`.
2. If a newer version tag is found, an **Update** button appears in the header.
3. Confirming downloads `Slate-Setup.exe` to `%TEMP%`, runs a silent in-place update (`/S`), and relaunches Slate automatically.

<br>

## Architecture

Slate is a single-file native Windows host (`Slate.exe`) paired with a React UI:

- **Native Host ([`SlateApp.cs`](SlateApp.cs)):** WinForms + WebView2 (`x64`) with custom `WM_NCCALCSIZE` title bar controls, native startup splash screen, Win32 disk scanner, Recycle Bin integration, and GitHub auto-updater. Embedded `dist/` assets are served locally over `https://slate.local/*` with zero open ports.
- **Frontend ([`src/App.jsx`](src/App.jsx)):** React 19 + Vite + `@astryxdesign/core` communicating with C# over `window.chrome.webview.postMessage`.
- **Installer ([`SlateSetup.cs`](SlateSetup.cs)):** Native DPI-aware Windows installer (`Slate-Setup.exe`) that installs to `Program Files\Slate`, registers Windows **Installed Apps** uninstall support, and supports silent `/S` upgrades.

<br>

## Build from source

### Requirements
- Windows x64
- Node.js 20+
- .NET Framework 4.x (`csc.exe`, included with Windows)

### Steps
```powershell
git clone https://github.com/whsiamhasan/Slate.git
cd Slate
.\build.ps1
```

`build.ps1` builds the React frontend (`dist/`), downloads the WebView2 SDK NuGet package if needed, and compiles `out\Slate.exe` and `out\Slate-Setup.exe`.

<br>

## Contributing

Contributions are welcome — bug reports, feature requests, documentation, and pull requests. See [CONTRIBUTING.md](CONTRIBUTING.md) for guidelines.

<br>

## License

MIT License. See [LICENSE](LICENSE).
