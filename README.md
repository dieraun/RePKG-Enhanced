<div align="center">

# 🎨 RePKG-Enhanced

**A focused toolkit for extracting, previewing and converting Wallpaper Engine `.pkg` files · Windows x64**

[![Release](https://img.shields.io/github/v/release/dieraun/RePKG-Enhanced?style=flat-square&label=release&color=ef6c35)](https://github.com/dieraun/RePKG-Enhanced/releases)
[![Release build](https://img.shields.io/github/actions/workflow/status/dieraun/RePKG-Enhanced/release.yml?style=flat-square&label=release%20build)](https://github.com/dieraun/RePKG-Enhanced/actions/workflows/release.yml)
[![License](https://img.shields.io/badge/license-MIT-2ea44f?style=flat-square)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078d4?style=flat-square)](#download)
[![.NET](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)](https://dotnet.microsoft.com/)

[简体中文](README.zh-CN.md) · **English**

</div>

RePKG-Enhanced is a Wallpaper Engine asset tool evolved from [notscuffed/RePKG](https://github.com/notscuffed/RePKG), available as both a desktop GUI and a command-line program. It keeps the package entry table separate from the data region, extracts resources as streams, and brings texture conversion, batch unpacking, preview and media conversion into one workflow.

<a id="v520"></a>
## 🆕 What's new in v5.2.0

> This release focuses on three things: **faster texture export, faster GIF export and a smoother big-image preview path**. Timings below were measured on one Windows 10 machine (Intel Pentium G2010, 2 cores, 7.9 GiB RAM, no AVX2) against the repository's fixed synthetic corpus with `--stats` stage timings. Exact numbers vary with hardware, input and environment.

- 🖼️ **Lighter PNG encoding.** Using an `Up` filter row brings 4K RGBA PNG encoding from **1373 ms down to about 123–126 ms**, while the file shrinks from **6.39 MB to 0.54 MB** and decoded RGBA pixels stay identical. It is not universally smaller on noisy input: the 4K DXT5 random-noise sample grows from 57.38 MB to 59.48 MB, yet its encoding stage still drops from 3939 ms to about 2678–2906 ms.
- 🧱 **Lower-overhead DXT decoding.** The decoder now uses `Span`, small stack buffers, colour lookup tables and whole-block copies, reading all 16 alpha indices at once. 4K DXT5 random-noise decode falls from **454 ms to about 161–184 ms**, with pixels identical to the previous implementation. Machines without AVX2 use the `Vector128` path; AVX2-capable hardware can use `Vector256`.
- 🎞️ **Faster GIF quantization and LZW writing.** Histogram buckets and the LZW dictionary use pooled arrays, median-cut sorting happens in place, and nearest-colour search uses SIMD with a bounded memoization cache. For a 16-frame 1024×1024 GIF, quantization drops from **4869 ms to about 2106–2110 ms** and the whole package write from **5882 ms to about 2826–2885 ms**. The generated GIF is **byte-for-byte identical** to the previous output.
- 🖥️ **More considerate preview loading.** Consecutive previews of one package reuse the parsed package source, invalidated when the path, length or last-write time changes. On a cache miss, decoding and bitmap construction run on a background thread, and rapid clicks or cancellation do not leave stale results on screen. On Windows the Skia GPU resource cache ceiling is raised to **256 MB** to give 4K textures headroom; real frame rate still depends on the GPU, driver and scene.

**Verification:** the Windows Release build has 0 warnings / 0 errors and **640 tests pass with 0 failures** (2 conditional large-file gates skipped). All 83 PNG cases decode to identical pixels before and after the change, and the 17 GIF cases plus 136 codec-probe files match byte for byte. See the [v5.2.0 release notes and verification record](docs/18-v5.2.0-release-notes.md) for full data, limits and evidence.

<a id="features"></a>
## ✨ Highlights

- 📦 **Streaming core for large packages.** Raw entries are copied in bounded chunks, so memory is driven mainly by the copy buffer rather than the size of one entry. Package offsets are handled as 64-bit values, supporting packages beyond 2 GiB.
- 🧩 **Textures and media in one place.** RGBA8888, R8, RG88, DXT1/3/5 and LZ4-compressed TEX inputs can become PNG; animated TEX textures can become GIF; video textures pass through as MP4, alongside a JSON texture metadata file.
- 🖥️ **A complete desktop workspace.** Preview, Unpack, Convert, Settings and About keep their own state. Drag and drop packages, filter by category, use tri-state selection, zoom and pan large images, and pause, resume or cancel exports.
- 🎛️ **Flexible media conversion.** Turn an image sequence into JPG, GIF or MP4, mux video with audio into MP4, or compose a whole folder into one MP4. Quality, frame rate, GIF delay, per-frame hold and loop count are adjustable.
- ⌨️ **Scriptable CLI.** The GUI and CLI share the same export queue and streaming core. The CLI adds recursive batch processing, extension filters, resource manifests, machine-readable summaries and per-stage timings.
- 🌗 **Two themes, two languages, native binaries.** Graphite Gallery is the default dark theme; Paper Gallery is the warm light alternative. Switch between Chinese and English instantly. NativeAOT executables need no separately installed .NET runtime.

<a id="download"></a>
## 📦 Download and install

Current version: **v5.2.0**. Get the Windows x64 build from [Releases](https://github.com/dieraun/RePKG-Enhanced/releases/latest):

| Release asset | Contents |
| --- | --- |
| `RePKG-Enhanced-Gui-win64.zip` | Desktop edition: `RePKG-Enhanced-Gui.exe` plus the 5 native libav DLLs. Recommended for most users. |
| `RePKG-Enhanced-Cli-win64.zip` | Command-line edition: `repkg.exe` plus the 5 native libav DLLs. |
| `SHA256SUMS.txt` | SHA-256 hashes of the two zip archives. |

1. Extract the whole archive into a writable folder and keep the executable next to all five bundled `av*.dll` files.
2. Double-click `RePKG-Enhanced-Gui.exe`. On first start the embedded SkiaSharp, HarfBuzz and ANGLE libraries are extracted to `%LOCALAPPDATA%\RePKG-Enhanced\native\5.2.0\` and reused afterwards.
3. For the CLI, open a terminal in the extracted folder and run `.\repkg.exe --help`, or add the folder to `PATH` and call `repkg`.

> [!NOTE]
> The executables are not code-signed, so Windows SmartScreen may show a warning on first launch. Once you trust the source, choose **More info → Run anyway**. To check a download, compare `Get-FileHash <zip> -Algorithm SHA256` with `SHA256SUMS.txt`.

<a id="usage"></a>
## 🧭 Usage guide

### 🖱️ Desktop GUI

Drop `.pkg` files onto the window, or use **Add pkg / Add folder**. The left rail switches between these pages:

| Page | What it is for | How to use it |
| --- | --- | --- |
| **Preview** | Inspect package contents before exporting | Add and select a package, then narrow entries by category or search. The right pane renders textures, GIF textures, video-texture cover frames, audio waveforms, text or a hex view. Click an image to zoom, drag to pan and use the wheel to scale. |
| **Unpack** | Export selected entries locally | Add a package, tick entries in the tree or by category (select all / none / invert operate on visible entries), choose an output folder, TEX ceiling and performance options, then start the export. Pause, resume or cancel at any time. Entries above the TEX ceiling are kept as raw `.tex` and reported separately rather than failing. |
| **Convert** | Convert media independently of packages | Use **Add media** to queue images, video or audio; dragging rows changes frame order. Pick JPG sequence, GIF animation, MP4 video, muxed MP4 or folder compose, then adjust quality, frame rate, GIF delay, hold time and loop count. Results go to dedicated subfolders such as `frame-frames-gif\` or `video-audio\`. |
| **Settings** | Appearance, configuration and updates | Switch language and choose Graphite Gallery or Paper Gallery immediately. Open the portable `settings.json` or error folder, toggle the first-run automatic update check, or check manually. |
| **About** | Version and runtime information | Shows version, author, licence, third-party components and the embedded environment self-check. |

Preview and Unpack keep separate package lists and selections, so switching pages does not discard the other page's work. When an export fails, the error area lists the path, raw reason and a one-line suggestion that you can copy or export as log / Markdown.

### ⌨️ Command line

```powershell
# Unpack one package: convert TEX to PNG/GIF/MP4 and write texture metadata JSON
repkg extract wallpaper.pkg -o out

# Recursively process a folder, exporting only tex and png
repkg extract D:\workshop -r -o out -e tex,png

# Huge package: keep raw .tex, no conversion, pure streaming path
repkg extract huge.pkg --no-tex-convert -o out

# Fast mode with stage timings and a machine-readable summary
repkg extract huge.pkg -o out --fast --stats --json

# Write a resource manifest; prefer the project.json title as folder name
repkg extract D:\workshop -r -o out --manifest -n

# Inspect entries as JSON, or convert a standalone .tex
repkg info wallpaper.pkg --json
repkg tex quad.tex -o out
```

Common options:

| Option | Effect |
| --- | --- |
| `-o, --output <dir>` | Output root, default `./output` |
| `-e, --onlyexts <list>` / `-i, --ignoreexts <list>` | Comma-separated extension allow / deny list; deny wins |
| `-r, -n, -c` | Recurse through directories / use the project title as folder name / copy `project.json` |
| `--no-tex-convert` / `--fast` | Export raw `.tex` without conversion; `--fast` also omits per-entry progress |
| `--overwrite` / `--manifest` / `--no-log` | Overwrite existing files / write a resource manifest / skip `export-log.jsonl` |
| `--default-select <mode>` | Pre-selected entries: `all`, `media`, `recommended`, `text`, `audio`, `other`, `none` and related modes |
| `--tex-max-entry-mb <n>` / `--png-level <1\|6\|9>` | Per-TEX conversion ceiling in MB (default 300, CLI accepts 32–8192) / PNG compression level |
| `--stats` / `--json` | Print per-stage timings / emit structured JSON for `info` and `extract` |
| `--compose-mp4` | After export, compose the package video with `.ogg`/`.mp3` audio into MP4; needs the bundled libav libraries |
| `--concurrency <n>` / `--queue-capacity <n>` | Concurrent export jobs / export queue capacity |
| `--lang <zh\|en\|system>` / `--check-update` | Interface language / actively check GitHub for the latest release |

Run `repkg --help` for the complete option list and any current limitations. Exit codes: `0` everything succeeded, `1` some entries failed or were skipped, `2` invalid arguments, `130` cancelled by the user.

### 📁 Output layout

Every package gets its own output folder, so packages with the same name do not overwrite each other:

```text
out/
└─ wallpaper/
   ├─ materials/
   │  ├─ quad.png          # converted from TEX
   │  └─ quad.json         # texture metadata
   ├─ scene/movie.mp4      # video texture passed through
   ├─ project.json         # copied only with -c
   ├─ manifest.json        # generated only with --manifest
   └─ export-log.jsonl     # written by default; disable with --no-log
```

<a id="build"></a>
## 🛠️ Build and test

You need the **.NET 10 SDK**. Publishing NativeAOT on Windows also requires the MSVC C++ toolchain and the Windows SDK.

```powershell
dotnet build RePKG-Enhanced.slnx -c Release
dotnet test RePKG-Enhanced.slnx -c Release --no-build

# Publish native Windows x64 executables using the local toolchain
dotnet publish src\RePKG.Cli\RePKG.Cli.csproj -c Release -r win-x64 -o artifacts\cli
dotnet publish src\RePKG.Gui\RePKG.Gui.csproj -c Release -r win-x64 -o artifacts\gui
```

Pushing a `v*` tag triggers [release.yml](.github/workflows/release.yml): it builds and tests the five test projects, publishes GUI and CLI, verifies the bundled DLLs, creates the two zip archives and `SHA256SUMS.txt`, then publishes the official GitHub Release.

<details>
<summary><strong>Project layout, dependencies and current test scope</strong></summary>

```text
src/RePKG.Core         parser core and immutable TEX metadata
src/RePKG.Application  streaming reads, texture decoding and encoding, GIF encoding
src/RePKG.Shared       export queue, atomic writes, settings, logs, manifests, native bootstrap
src/RePKG.Cli          command-line entry point repkg
src/RePKG.Gui          Avalonia desktop entry point
tests/                 unit tests, golden outputs, CLI/GUI integration tests and large-file gates
```

Dependency direction: `Core ← Application ← Shared ← {Cli, Gui}`. Main dependencies: Avalonia 12.1.4, SkiaSharp 3.119.4, K4os.Compression.LZ4 1.3.8, CommunityToolkit.Mvvm 8.4.2, FFmpeg.AutoGen 9.0.1.1 and the FFmpeg shared libraries (LGPL).

v5.2.0 verification scope: `RePKG.Tests` 56, `Tests.Shared` 383, `Tests.Cli` 38, `Tests.Gui` 144 and `Tests.Muxing` 19 — **640 passed / 0 failed**. Two `RePKG.Tests.BigFiles` gates are conditionally skipped; they create GB-sized temporary files and require `REPKG_BIG_TESTS=1` plus sufficient free disk space.

</details>

## ⚠️ Notes and limits

- **Official binaries are Windows x64 only.** GUI and CLI work on local packages; there is no workshop downloader, cloud sync, pkg repacking / write-back or legacy `interactive` mode.
- **TEX conversion reads the whole entry.** Raw extraction is always streamed. Conversion is protected by a configurable ceiling and decode budget; over-limit entries are kept as raw `.tex`. For very large textures, use `--no-tex-convert` or GUI Fast mode.
- **GIF is lossy.** Each frame uses at most 255 colours plus one transparent index.
- **MP4 composition depends on the bundled libav libraries and an available encoder.** H.264 is preferred with fallbacks. The Windows player compatibility option adjusts container and codec settings, but cannot guarantee every player; if one refuses a file, try VLC or MPC-BE.
- **Native libraries and settings are portable-friendly.** `REPKG_NATIVE_CACHE` relocates native self-extraction, and upgrading does not automatically remove old version caches. Scripts and diagnostics can also use `REPKG_LANG`, `REPKG_TEX_MAX_ENTRY_MB` and `REPKG_NATIVE_DEBUG=1`.
- **Local-first UI and offline operation.** `settings.json` is commented JSONC stored beside the exe, falling back to `%APPDATA%\RePKG-Enhanced\` if that folder is not writable. The app may check for updates once on first launch; afterwards it contacts the network only when you press Check for updates or run `repkg --check-update`. It never downloads or installs an update automatically.

## 🤝 Credits and licence

Thanks to [notscuffed/RePKG](https://github.com/notscuffed/RePKG) for exploring and implementing the pkg/TEX formats, and to Avalonia, SkiaSharp, K4os, CommunityToolkit, FFmpeg and the other open-source projects that make this possible.

This project is released under the [MIT licence](LICENSE). Portions derived from upstream follow [LICENSE-RePKG](LICENSE-RePKG); modified files record their origin in the file header. Further design notes and decisions live in [docs/DECISIONS.md](docs/DECISIONS.md).

<div align="center"><sub>🎨 RePKG-Enhanced v5.2.0 · built for Wallpaper Engine asset workflows</sub></div>
