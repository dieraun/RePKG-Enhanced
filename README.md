# RePKG-Enhanced

**English** | [简体中文](README.zh-CN.md)

**A Wallpaper Engine `.pkg` extractor: huge files don't crash, batches don't stall, memory stays bounded.**

[![release](https://img.shields.io/github/v/release/dieraun/RePKG-Enhanced?label=release)](https://github.com/dieraun/RePKG-Enhanced/releases)
[![CI](https://img.shields.io/github/actions/workflow/status/dieraun/RePKG-Enhanced/release.yml?label=CI)](https://github.com/dieraun/RePKG-Enhanced/actions/workflows/release.yml)
[![license](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
[![platform](https://img.shields.io/badge/platform-Windows%20x64-0078d4)](#download)
[![.NET](https://img.shields.io/badge/.NET-10-512bd4)](https://dotnet.microsoft.com/)

Built on [notscuffed/RePKG](https://github.com/notscuffed/RePKG) (MIT, no longer maintained) with **the minimum necessary changes**: fix the root cause of its "large file extraction fails" behaviour, and add a cross-platform Avalonia desktop UI.
There is exactly one parser core and one export queue — **the CLI and the GUI share both**.

![Main window: Paper Gallery light image preview (English, real v5.0.0 screenshot)](docs/images/main-window-en-light-v5.0.png)

---

## What's new in 5.1.0

- **One TEX pipeline for preview, export and CLI (Phases 0–3).** Immutable `TexInfo` metadata, a metadata-only `TexProbe`, `MipmapSelectionPolicy` moved into Application, a pooled `TexDecoder` and one `ITexImageEncoder` contract now replace the old reader/converter assembly in all product paths. The legacy readers remain only as compatibility adapters for historical tests.
- **Much lower peak memory on large textures.** On the fixed benchmark corpus, a 4096×4096 RGBA texture dropped from **163.1 MiB to 99.9–100.0 MiB (-38.7%)** peak working set, and a 4096×4096 DXT5 texture from **183.0 MiB to 119.5–120.0 MiB (-34.5%)**. LZ4/DXT decode directly into pooled buffers, RGBA is encoded to PNG through a pinned buffer without a second 64 MiB-class copy, and the large-input GIF/video samples stay flat.
- **Cheaper discovery, more selective decoding.** `TexProbe` records every mipmap's offset/size/format while skipping pixel bytes — less than 1 KiB is read from a large texture header. TEX preview opens the source **once instead of three times**, decoding only the selected layer; package entry lookup is O(1), and parser metadata remains single-source in Application.
- **Cancellation and actionable errors through the whole path.** Cancellation reaches metadata probing, LZ4, DXT block rows and per-frame GIF encoding; a 4096×4096 DXT cancellation test responds in **under 100 ms**. Ten `TexErrorCode` values map to distinct Chinese/English explanations in the error area instead of guessing from exception text. Size/budget limits still downgrade to raw `.tex` where that was the established behaviour.
- **Source-audit reliability fixes shipped in 5.1.0.** The B1–B16 / O1–O8 remediation is included: weighted byte-budget concurrency and shared target locks for exports, correct pause/resume/cancel and final-state settlement, full `Clone`/JSONC round-trips and malformed-settings resilience, sanitized output paths, preview cache reuse across language switches, single-flight compatibility confirmation, bounded parallel manifest loading and deterministic cleanup.
- **Correctness is unchanged where it matters.** Clean Release build: **0 warnings / 0 errors**. Test suite: **638 passed, 0 failed** (2 gated BigFiles tests remain opt-in). All **28 golden outputs are byte-identical**, and all 18 real workshop TEX files produced identical PNG/video pixels and metadata through the old and new pipelines. Real image- and video-class packages were exercised end to end through preview, full unpack and conversion.

## What's new in 5.0.0

- **Graphite Gallery is the default.** A fresh install, a settings file without `theme`, or a legacy `light`/`system` value all start in the dark Graphite Gallery. Settings schema v7 → v8 rewrites those old theme values to `dark` once. Light Paper Gallery is entered only when you choose it in Settings, and that explicit choice survives restarts.
- **Paper Gallery is paper all the way through.** The preview uses a warm-grey paper canvas; title strip, brand tile, empty-state card, info bar, About hero, zoom viewer, error dialogs and flyouts all use warm paper surfaces. Transparent previews sit on a two-tone warm-grey checkerboard. Graphite dark keeps its original layered tones.
- **A vermilion `//` application icon.** Hand-drawn vector mark, 256 PNG and a seven-frame ICO (16/24/32/48/64/128/256) wired into the exe, taskbar, Alt+Tab, title bar, main/splash windows and every error, notice, confirmation and preview dialog.
- **D1–D12 interface polish.** The sidebar gains a single `+` menu, a single-row six-part filter (All / Images / Video / Text / Audio / Other), true selected rows with an animated vermilion rail, a dot-free entry list and a collapsed empty state. Convert now has one primary action, a `+ Add media` menu, five stacked radio cards and a segmented frame-size policy. Settings uses two visual theme-preview cards. Buttons, lists and inputs share hover/focus/disabled styling; the status dot changes with ready/busy/success/error; spacing and alignment are unified.
- **Lightweight motion throughout.** Page changes fade up for 170 ms (200 ms once on first entry); the command rail takes 140 ms, its icon/label colours 120 ms, buttons 110/90 ms with a pressed `scale(0.985)`, list rows 110 ms, flyouts 140 ms, preview content 130 ms, progress 160 ms and status dots 120 ms. Everything uses Avalonia's composited animations on opacity/transform only — no permanent timers, bounce, spin, blur or glow — with a `GuiMotion.Enabled` switch for slow machines or tests.
- **Bilingual UI kept in sync.** All new v5 strings ship in Chinese and English; theme cards, the language dropdown, flyouts and error windows behave identically, and the selected language stays visible after switching.

### Previously unreleased 4.1.1 improvements (included in 5.0.0)

- **Nine quality levels, not three.** Conversion quality now runs from *lowest* to *maximum* (nine steps, default **balanced** ≈ 4 Mbps H.264); MPEG-4 Part 2 remains the fallback with its own qscale ladder, and GIF/JPG honour the same choice.
- **A frame-size policy instead of silent surprises.** When a sequence mixes resolutions, pick *pad to the first frame* (default), *crop to fill* or *stop with an error*; padding and cropping are reported as one summary line, hard failures stay per file.
- **Errors you can act on.** The export error area now shows the raw reason plus a one-line suggestion for ten common causes (permissions, disk full, path too long, file in use, missing native library/encoder, argument rejected, out of memory, corrupt image). Copy it, export it as LOG or export it as Markdown — and ordinary failures no longer spray `errors/*.log` files next to the exe.
- **Readable settings.** `settings.json` became **JSONC**: a short header explains the file, every key carries a comment, comments and trailing commas are accepted on load, and a missing/unknown/hand-edited key can never stop the app from starting. Settings now shows the real portable config path and opens it.
- **Environment check view (now embedded in About).** It probes the runtime the app actually ships with — Avalonia, CommunityToolkit.Mvvm, SkiaSharp, K4os, FFmpeg.AutoGen, the five FFmpeg native libraries and the bundled Inter / Source Han Sans SC fonts — with a ✓/✗ per component and a link to each upstream repository.
- **Configuration detection.** One button reads CPU cores, RAM, GPU memory, free space on the *output* drive and the OS, then suggests a quality level with its reasoning; it only suggests, never overwrites your setting.

## What's new in 4.1.0

- **Output directories can no longer collide.** Two same-named packages from different folders now become `scene\` and `scene (2)\` — the fingerprint checks the source name, size, mtime **and absolute path** — and directories are reserved before extraction starts, so parallel exports never merge into one folder.
- **Conversion batches are separated by target format.** `<batch>-frames-jpg\`, `-frames-gif\` and `-frames-mp4\` coexist, so converting the same frames to GIF no longer deletes an earlier MP4.
- **MP4 colours are correct.** A channel-order bug (an RGB buffer read as BGR) is fixed, and the stream is tagged **BT.709** (primaries, transfer, matrix, limited range) with matching scaler coefficients, so players stop guessing.
- **MP4 timing is predictable.** Duration is exactly `per-frame hold × frame count × loop count`; hold (20–10000 ms) and loops (1–10) are adjustable in the GUI.
- **H.264 first.** Platform encoders are preferred (`h264_mf`, then QSV/NVENC/AMF, then `libopenh264`), output is `yuv420p`, and profile fallback is reported instead of silently changing quality.
- **Windows player compatibility mode.** One toggle (off by default, confirmation required) moves `moov` in front of `mdat`, writes H.264 + AAC-LC 48 kHz and BT.709 tags, at the cost of speed and a slightly larger file.
- **Preview quality you can steer.** Four modes — **Auto** (fits the real preview viewport), **High**, **Medium**, **Fast** — plus a click-to-zoom viewer with drag-pan, wheel zoom, double-click 100%/fit and ←/→ to walk the folder.
- **Video textures are classed as video**, previewed as a first-frame cover with duration/resolution/codec, never played inline, and excluded from the image filter.
- **Settings survive upgrades**: the loader reads a version and runs a migration chain before parsing, and missing keys fall back to defaults instead of breaking start-up.

## Why this exists

Wallpaper Engine workshop packages are routinely hundreds of megabytes to several gigabytes, and the original RePKG does this while parsing a pkg:

```csharp
private static void PopulateEntriesWithData(int dataStart, List<PackageEntry> entries, BinaryReader reader)
{
    foreach (var entry in entries)
    {
        reader.BaseStream.Seek(entry.Offset + dataStart, SeekOrigin.Begin);
        entry.Bytes = reader.ReadBytes(entry.Length);   // ← every entry of the whole package, eagerly
    }
}
```

So **extracting a single 5 MB texture first pulls the entire 2 GB package into memory** — a 32-bit process dies with OOM, a 64-bit one thrashes the page file, and large entries are read from the wrong offset because the `int` arithmetic truncates.

RePKG-Enhanced **separates the entry table from the data region**: reading the table only records `FullPath / Offset / Length`, and extraction seeks to the entry offset and **streams** it to the destination through a 1 MiB buffer. Peak memory is a function of the buffer size and is **independent of entry size and of total package size**.

### Measured

On the development machine (Windows 10, 7.9 GB RAM, SSD), with the `REPKG_BIG_TESTS=1` gate enabled:

| Scenario | Package size | Extraction time | Managed allocation delta | Peak working set | Output check |
|---|---|---|---|---|---|
| Single 1 GiB entry | 1,073,741,867 B | 14.1 s | **1.0 MiB** | 40.2 MiB | SHA-256 matches the source byte for byte |
| Two 1.1 GiB entries | 2,362,232,074 B | 20.9 s | **1.0 MiB** | 42.3 MiB | same as above |

That 1.0 MiB is the first buffer rented from `ArrayPool`; **a larger package does not make it grow**. On the original code path the same scenario needs memory on the order of the entry size, and a 2.2 GiB package cannot work in a 32-bit process at all.

<details>
<summary>What the gate actually asserts (click to expand)</summary>

```csharp
// Extract a 1 GiB entry and assert the managed allocation delta does not scale with entry size
var before = GC.GetTotalAllocatedBytes(precise: true);
EntryExtractor.CopyEntry(source, entry, destination, bufferSize: 1 << 20);
var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
Assert.True(allocated < 32 * 1024 * 1024);   // measured: 1.0 MiB
```

Working set is printed but never asserted — on a 7.9 GB machine it is perturbed by the OS file cache and GC policy, and gating on it would produce a flaky test.
</details>

---

## Highlights

### 1. Large files first — entries never enter memory
- Entry table and data region are separated; `ReadBytes(entry.Length)` is gone from the whole extraction path (verifiable with `grep`).
- A single entry is extracted via `FileStream.Seek` plus a 1 MiB chunked copy; the entry stream is implemented on `RandomAccess.Read`, so several consumers can read the same handle in parallel.
- Source packages are opened with `FileAccess.Read` + `FileShare.Read`, so other readers are **not locked out**.
- Offsets are interpreted as **uint32** and held as `long` internally, fixing the original `int` truncation on packages larger than 2 GiB.

### 2. Batch export: one queue, failures isolated
- Directory recursion plus extension filtering (`-e/--onlyexts`, `-i/--ignoreexts`, same semantics as the original, `ignore` wins).
- A single bounded export queue (`System.Threading.Channels`); concurrency and queue capacity are both configurable, and **only one streaming read handle per file is alive at any moment**.
- Optional **entry-level parallelism** inside one package (1–4, off by default, automatically 1 on machines with fewer than 4 cores), bounded by a 512 MB in-flight byte budget so several large TEX files are never decoded at once.
- A failing entry is logged and skipped; the failure count feeds the summary and the exit code, and one corrupt package does not sink the batch.
- Pause/cancel take effect at **entry boundaries**; cancelling removes temporary files, and already finished entries are kept by default.
- Output is written **atomically** (temp file in the same directory, then `File.Move`), so an interruption never leaves a half-written target.
- **One output directory per package, never merged**: the directory is fingerprinted by file name, size, mtime **and absolute path**, so two `scene.pkg` from different folders get `scene\` and `scene (2)\`, while re-extracting the same package reuses its folder.
- **Conversion batches are split by target format** (`<first image>-frames-jpg|gif|mp4\`), so the JPG, GIF and MP4 results of the same frames never overwrite each other.

### 3. TEX / GIF / MP4: extraction and preview
| Input | Output | Notes |
|---|---|---|
| `TEX` (RGBA8888 / R8 / RG88 / DXT1·3·5 / LZ4) | `PNG` | Decoded with SkiaSharp; pixels are cropped to the header size from the top-left in `TexToImageConverter` |
| Animated `TEX` (`TEXS0001-0003` frame tables) | `GIF` | **Self-written GIF89a encoder** (LZW + median-cut quantisation + per-frame local colour tables); frames are composed, written and freed one at a time — never all materialised |
| Video texture (`FIF_MP4`) | `MP4` | Checks for an `ftyp` box, then passes the bytes through untouched |
| Any image container format (`FIF_PNG` etc.) | as-is | Bytes are passed straight through |
| Every TEX | `.json` | Wallpaper Engine texture metadata (`format`, flags, GIF sequence info) |

`--no-tex-convert` disables conversion and exports the raw `.tex` — **use it for very large entries**: TEX conversion has to buffer that entry in memory (a per-entry cap of **300 MB by default, configurable** via `--tex-max-entry-mb` — up to 8192 MB on the CLI, 2048 MB in the GUI; an entry over the cap is written out as the original `.tex` and counted as over-limit instead of failing; a multi-mipmap entry whose total exceeds the cap is downgraded the same way), while the pure streaming path has no such limit.

Composition runs in-process and prefers **H.264** through the platform encoders (`h264_mf`, then QSV/NVENC/AMF, then `libopenh264`, with MPEG-4 Part 2 as the last resort), writes `yuv420p`, and tags the stream **BT.709** — primaries, transfer, matrix and limited range — while the scaler uses the same coefficients, so the video matches the exported PNGs instead of being re-guessed by the player. Frame duration is explicit: `hold × frames × loops` (hold 20–10000 ms, loops 1–10). When a player is picky, **Windows player compatibility mode** moves `moov` in front of `mdat`, pins H.264 + AAC-LC 48 kHz and writes the same BT.709 tags; it costs a little speed and file size, and it is off unless you turn it on.

### 4. GUI (Avalonia 12)
- Load one or many packages, or drag and drop them. The left command rail keeps five pages alive: **Preview / Unpack / Convert / Settings / About**; each work page retains its own package list, file tree, entries and preview state.
- **Tri-state checkboxes** (all / partial / none) propagate both ways. The preview sidebar uses one row of six equal filter segments — All / Images / Video / Text / Audio / Other — and the vermilion rail marks only the genuinely selected package and entry.
- Preview: the file tree pins `materials/` and `sounds/` when present. TEX renders from a single mipmap level (falling back to a smaller level or file info under the 300 MB entry cap / 512 MB decode budget); text files show a 64 KiB truncation notice; MP4 shows the first frame plus duration/resolution/codec; OGG/MP3 show duration and a waveform; other binaries show the first 64 bytes.
- **Preview quality**: four modes — **Auto** (picks the mipmap level that fits the actual preview viewport), **High** (largest usable level), **Medium**, **Fast** (lowest decodable level). Changing it reloads the current entry immediately and is remembered; a loading badge covers large TEX decodes.
- **Click to zoom**: the preview image — including a video texture's first-frame cover — opens a viewer with drag-to-pan, wheel zoom, double-click for 100% / fit and ←/→ to walk the other images; Esc, the close button or a click on the backdrop closes it.
- **Video textures count as video**: first-frame cover plus duration / resolution / codec, **never inline playback**, and only "export first frame" is offered. Transparent TEX previews render over a two-tone warm-grey (light) or graphite (dark) checkerboard, and a new image or text block fades in over 130 ms.
- Export runs on **the exact same queue and streaming core as the CLI**, so pause, cancel, failure isolation and progress all come for free — there is no second implementation.
- **Convert tab**: ordered image sequence → JPG / GIF / MP4, MP4 + audio → MP4, or a whole folder → MP4; per-frame hold, loop count, quality, frame rate and GIF delay are all adjustable, and **Windows player compatibility mode** (confirmation first, default off) is a single switch.
- **Exactly two themes**: Graphite Gallery (dark, default) and Paper Gallery (warm-paper light). Two visual preview cards in Settings apply a theme immediately and persist it; there is no follow-system option. All XAML is compiled into the binary (an AOT requirement); page switches and control transitions use the lightweight motion described under 5.0.0 above; no cloud sync.

![Convert tab: five stacked format cards and the three-part size policy (light, English)](docs/images/convert-en-light-v5.0.png)

![Settings: Graphite Gallery and Paper Gallery visual theme cards (light, English)](docs/images/settings-en-light-v5.0.png)

![Main window: dark image preview with the graphite checkerboard (English)](docs/images/main-window-en-dark-v5.0.png)

### 5. Bilingual UI, About, and update checks (2.0 / 3.1)
- The **GUI and the CLI are fully bilingual (Simplified Chinese / English)**. On first start the GUI language follows the system setting; afterwards your choice is remembered in the portable `settings.json` next to the exe (falling back to `%APPDATA%\RePKG-Enhanced\settings.json` only when the program folder is not writable).
- Switching the language in the GUI takes effect **immediately** — no restart: every label is a `DynamicResource` looked up in a dictionary that is swapped on the fly.
- The CLI picks the language from `--lang zh|en`, then `REPKG_LANG`, then `settings.json`, then the system. `repkg --lang en --help` prints the English help.
- Environment variables: `REPKG_LANG` (`zh`/`en`) and `REPKG_NATIVE_CACHE` (moves the self-extraction directory, useful for portable installs or locked-down `%LOCALAPPDATA%`). Set `REPKG_NATIVE_DEBUG=1` to have the CLI print where its native libraries came from.
- **About** shows the build version, informational version, author, repository, license and runtime, lists the third-party components (Avalonia, CommunityToolkit.Mvvm, SkiaSharp, K4os.Compression.LZ4, FFmpeg.AutoGen and the FFmpeg shared libraries, with LGPL-3.0-or-later and a source link for FFmpeg), and embeds the **environment check**. The **Settings** page holds the portable config/errors shortcuts, the automatic-check toggle and the **Check for updates** button that compares against the latest GitHub release.
- **Networking is first-run once plus manual.** On startup the settings module performs one check unless you turn off **Automatically check for updates** or the internal done-marker is already set; the marker is written before the request, so a failed or offline check is not retried on every launch. After that, only the Settings button (or `repkg --check-update`) sends a request.
- **Settings survive upgrades**: the loader reads a version number and runs a migration chain before parsing, and missing or unknown keys fall back to defaults, so an older `settings.json` never blocks start-up. Schema v7 → v8 migrates legacy theme values (`light`/`system`) back to `dark` once; an explicit `light` saved after v8 is preserved.

![About window: version, third-party components and environment check (light, English)](docs/images/about-en-v5.0.png)

### 6. NativeAOT executables, no .NET installation needed
`repkg.exe` (~18 MiB) and the GUI `RePKG-Enhanced-Gui.exe` (~40 MiB) are **NativeAOT executables**: the .NET runtime plus the SkiaSharp / HarfBuzz / ANGLE native libraries are embedded, so they just run — no .NET installation on the target machine. The only files that stay next to the exe are the five libav DLLs (`avcodec` / `avformat` / `avutil` / `swresample` / `swscale`, ~124 MB in total), and **only MP4 composition** uses them; without them export and TEX conversion still work, and composition degrades to "skipped".

---

## Download

Grab the latest Windows x64 build from [Releases](https://github.com/dieraun/RePKG-Enhanced/releases/latest). Current release: **v5.1.0** (GUI + CLI, Windows x64):

| File | Contents |
|---|---|
| `RePKG-Enhanced-Gui-win64.zip` | GUI — **recommended**: `RePKG-Enhanced-Gui.exe` + the 5 libav DLLs |
| `RePKG-Enhanced-Cli-win64.zip` | CLI — **recommended**: `repkg.exe` + the 5 libav DLLs |
| `SHA256SUMS.txt` | SHA-256 of the two zips only |

Each archive already contains its executable and the five libav DLLs, so MP4 composition works out of the box. Bare executables are no longer published separately.

Renamed assets:

| Old name | New name |
|---|---|
| `RePKG-Enhanced-win-x64.zip` | `RePKG-Enhanced-Gui-win64.zip` |
| `repkg-win-x64.zip` | `RePKG-Enhanced-Cli-win64.zip` |

The GUI executable inside the archive is `RePKG-Enhanced-Gui.exe`; the build still uses the `RePKG-Enhanced` assembly name.

> **Windows will warn you once — that is expected.** See [Notes and known limitations](#notes-and-known-limitations).

---

## Command-line usage

```powershell
# Extract one package (TEX is converted to PNG/GIF/MP4, plus .json metadata)
repkg extract wallpaper.pkg -o out

# Recursively extract every package under a directory, tex and png only
repkg extract D:\workshop -r -o out -e tex,png

# Very large package: raw entries only, no TEX conversion (pure streaming, flat memory)
repkg extract huge.pkg --no-tex-convert -o out

# Pre-tick only the finished media (mp4/png/gif, .tex, sounds) and raise the .tex ceiling
repkg extract D:\workshop -r -o out --default-select media --tex-max-entry-mb 512

# Fast mode (no TEX conversion) with per-stage timings; --json also prints a summary object
repkg extract huge.pkg -o out --fast --stats --json

# One subdirectory per package named after project.json's title, copy project.json, write a manifest
repkg extract D:\workshop -r -n -c --manifest

# Name the output directory after project.json's title and overwrite existing files
repkg extract wallpaper.pkg -n --overwrite

# Inspect the entry table (text / JSON)
repkg info wallpaper.pkg
repkg info wallpaper.pkg --json

# Convert a standalone .tex
repkg tex quad.tex -o out
```

Common options:

| Option | Effect |
|---|---|
| `-o, --output <dir>` | Output root (default `output`) |
| `-e, --onlyexts <list>` / `-i, --ignoreexts <list>` | Extension allow/deny list, comma separated, `ignore` wins |
| `-r, --recursive` | When the input is a directory, recurse for `*.pkg` |
| `-s, --singledir` | Flatten the package's internal directory structure |
| `-n, --usename` | Use `project.json`'s `title` as the output subdirectory name |
| `-c, --copyproject` | Also write `project.json` |
| `--no-tex-convert` | Export `.tex` untouched instead of converting |
| `--default-select <all\|media\|none>` | Which entries are pre-selected: all / media only / none (default `all`) |
| `--fast` | Fast mode: implies `--no-tex-convert`, package-level progress only |
| `--overwrite` / `--no-log` / `--manifest` | Overwrite existing files / skip the log / write a resource manifest |
| `--concurrency <n>` / `--queue-capacity <n>` | Packages processed at once (default 1) / queue limit (default 64) |
| `--lang <zh\|en>` | Output language for this run (overrides `REPKG_LANG` and `settings.json`) |
| `--tex-max-entry-mb <n>` | Per-TEX entry ceiling in MB, 32–8192 (default 300); `0` falls back to the default; values above the GUI cap (2048) print a warning and continue |
| `--png-level <1\|6\|9>` | PNG compression level (default from `settings.json`, i.e. `1`) |
| `--stats` | Print a per-stage timing table after the export |
| `--json` | Machine-readable output: `info`, and for `extract` one summary object on stdout |
| `--compose-mp4` | After export, mux the package's video (`materials/` first, recursive fallback) with `.ogg`/`.mp3` audio (`sounds/` first) into one MP4 (needs the `av*.dll` next to the exe) |
| `--check-update` | Ask GitHub for the latest release (the **only** command that uses the network) |

**Exit codes**: `0` all succeeded · `1` some items failed · `2` usage error · `130` interrupted by the user.

> **3.0 precedence and persistence**: the TEX ceiling resolves as `--tex-max-entry-mb` → `REPKG_TEX_MAX_ENTRY_MB` → `settings.json` → 300 MB. An explicitly passed `--default-select`, `--tex-max-entry-mb` or `--png-level` is written back to `settings.json` for the next run. `--json` on `extract` prints a single object (`packages`, `succeeded`, `skipped`, `failed`, `canceled`, `skippedTexLimit`, `bytesWritten`, `durationSeconds`, `isSuccess`, `stageTimings[]`, `errors[]`) and turns stage timing on.

> **MP4 composition (3.0, expanded in 3.1)**: `--compose-mp4` runs in-process through libav — no `ffmpeg.exe` is spawned. It scans the whole export directory: the video prefers `materials/`, then the package-name stem, then the shortest path; audio prefers `sounds/` and accepts `.ogg`/`.mp3`; no audio is fine (video-only MP4). H.264 and MPEG-4 Part 2 are copied without re-encoding (`avcodec_parameters_copy` + `av_interleaved_write_frame`); any other source codec is decoded and re-encoded to MPEG-4 Part 2, flagged as lossy. AAC audio is 48 kHz / 2 ch at 160 kbps (192/96 for high/low). The output name stays `<package>.mp4`; results are reported as composed / skipped / failed with the first reason or note, and a failure never changes the export result or the exit code. `--json` is unchanged. The native libraries are LGPL-3.0-or-later, dynamically linked (~124 MB, 5 `av*.dll`); when they are missing, composition degrades to "skipped".

> **Deliberate differences from the original CLI**: in batch mode each package is exported into its own subdirectory (the original flattened everything into one directory, so same-named entries overwrote each other); the `interactive` sub-command is not provided. Both are stated in `--help`.

### Output layout

```
out\
  wallpaper\
    project.json               # copied when -c is given
    scene.json
    materials\quad.png          # image produced from the TEX
    materials\quad.json         # texture metadata
    scene\movie.mp4             # video texture
    manifest.json               # resource manifest (entry table + offsets) when --manifest is given
    export-log.jsonl            # per-entry event log (written by default)
```

Each package goes into its own directory (`<output root>/<pkg name>`, or the `title` from `project.json` with `-n`). Same-named packages never merge: if the directory already exists and was not written by RePKG-Enhanced for this same package (source file name, size, mtime **and absolute path** all match — two `scene.pkg` from different folders get `scene\` and `scene (2)\`), the next one becomes `wallpaper (2)`, `wallpaper (3)`, …; re-extracting the same package reuses its directory. `--package-dir suffix` forces a new numbered directory on every run. `-s/--singledir` still flattens only the *inside* of one package and never merges packages; the GUI does not offer that toggle. Conversion batches (GUI **Convert** tab) write into their own subdirectories under the chosen output directory: `<first image without its trailing index>-frames-jpg|gif|mp4\`, `<video>-audio\` and `<folder>-compose\` (one folder per target format, so converting the same frames to JPG then GIF never deletes the earlier output); if the directory only holds files this app writes itself (source.gif, source.mp4, 0001.jpg, `<batch>.mp4`, …) it is reused and overwritten; a foreign file makes the next one ` (2)`.

---

## GUI

1. Double-click `RePKG-Enhanced-Gui.exe` (the first start extracts the native libraries — see the notes).
2. Use "Add pkg" / "Add folder", or simply drop `.pkg` files onto the window.
   Switch the whole interface from the **Language** dropdown on **Settings** (System / 简体中文 / English); it updates immediately and keeps the current selection. The same page holds two visual theme cards for Graphite Gallery / Paper Gallery, with dark Graphite Gallery as the default. **About** carries version info, third-party components and the environment check; the update check lives on Settings (one automatic check on first launch, then manual-only).
3. Tick entries in the middle pane as needed; the filter at the top right narrows it to images/text/videos/audio, and the right pane previews the selection live. **Select all / none / invert** only touch the entries visible under the current filter, and the package-level box is a tri-state all/none switch.
4. Five entries in the left command rail: **Preview / Unpack / Convert / Settings / About**. All five pages stay alive, and Preview and Unpack keep their own package lists and selections, so switching pages never clears the other one. On Preview, the sidebar `+` opens the Add pkg / Add folder menu and the top-right button opens the Preview options flyout. Unpack lets you choose an output folder, options and performance settings before starting the export. The **Environment check** view embedded in About re-probes the runtime the build actually carries, shows ✓/✗ per component with a link to its upstream repository, and can re-run the probes at any time. On Unpack, choose an output directory → tick the options (recursive subdirectories / overwrite / TEX to PNG·GIF / material JSON next to textures / write manifest), pick a **default selection** (all / finished media (MP4/images/TEX) / recommended (media + audio) / text / audio / other / none), and use the **Performance** group — export concurrency (default 2, capped at `max(1, ProcessorCount/2)`), optional entry parallelism (1–4, default 1, automatically off on machines with fewer than 4 cores), per-entry TEX limit (32–2048 MB, default 300) and PNG level (1/6/9) → Start export. The **Preview limit** in the top-right Preview options flyout (32–2048 MB, default 300) is independent of the unpack limit; **Preview quality** next to it (High by default) decides how many pixels are decoded.
5. The **Convert** tab is independent of pkg files: add or drop an ordered PNG/JPG sequence, an MP4, and optional OGG/MP3 audio, then reorder the list by dragging (the order is the frame order). Pick an output directory, quality (nine levels from lowest to maximum, default **balanced** ≈ 4 Mbps H.264), frame rate (default 30), GIF delay (20–500 ms, default 100), per-frame hold (20–10000 ms, default 1000) and loop count (1–10, default 1), then run one of five actions: **PNG→JPG** (`0001.jpg`, q90), **PNG→GIF** (`source.gif`, one file per batch), **PNG→MP4** (`source.mp4`, with the audio track when audio is present), **MP4+audio→MP4** (`<name>-audio.mp4`, never overwrites the input), or **compose a directory** (`<directory>.mp4`, using the same recursive lookup as `--compose-mp4`). Errors name the exact file; size mismatches name both frames. A **frame-size policy** — pad to the first frame (default), crop to fill, or stop with an error — decides what happens when a sequence mixes sizes, and the quality panel's **configuration detection** probes CPU, RAM, GPU memory, free space on the output drive and the OS, then suggests a level with its reasoning (it never changes the setting by itself). The **Windows player compatibility** switch under the options asks for confirmation before turning on (focus starts on **No**, Esc = No, and No writes nothing); it is off by default and remembered.
6. While exporting you can pause, resume or cancel; the progress bar and status line show the current package, current entry, cumulative bytes and failure count. Entries over the TEX limit show up as a separate **"over limit"** chip (not a failure); failed entries are listed in the error area with path, raw reason and a one-line plain-language suggestion (permissions, disk space, path length, file in use, missing native library or encoder, rejected arguments, out of memory, corrupt image); the area has a draggable splitter, stays visible until you clear it, and can be copied or exported as LOG/Markdown. Ordinary exports no longer write `errors/*.log` — only an unhandled crash still logs. **Fast mode** skips TEX conversion and reports package-level progress only.

---

## Building

You need the **.NET 10 SDK** (AOT publishing on Windows additionally needs the MSVC C++ toolchain and the Windows SDK).

```powershell
dotnet build RePKG-Enhanced.slnx -c Release

dotnet test tests\RePKG.Tests\RePKG.Tests.csproj -c Release
dotnet test tests\RePKG.Tests.Shared\RePKG.Tests.Shared.csproj -c Release
dotnet test tests\RePKG.Tests.Cli\RePKG.Tests.Cli.csproj -c Release
dotnet test tests\RePKG.Tests.Gui\RePKG.Tests.Gui.csproj -c Release

# Large-file gate: creates GB-sized temporary files, so keep >=10 GB free
$env:REPKG_BIG_TESTS = '1'
$env:REPKG_BIG_TMP   = 'D:\tmp\repkg-bigfiles'
dotnet test tests\RePKG.Tests.BigFiles -c Release
```

Current test size (v5.1.0 working tree): `RePKG.Tests.Shared` 383 + `RePKG.Tests` 56 + `RePKG.Tests.Cli` 38 + `RePKG.Tests.Gui` 142 + `RePKG.Tests.Muxing` 19 = **638 unit/integration tests**, plus 2 gated large-file tests. This is 90 more than the v5.0.0 release: the B1–B16 / O1–O8 source-audit remediation adds 65 (Shared +44, Gui +21) for concurrency budgets, full-property clone/round-trip, malformed JSON, selection notifications, sanitized paths, failure settlement, live language switching and cancel/pause; the Phase 0–3 refactor adds 25 (Shared +11, Tests +11, Gui +3) covering package indexing, single-stream preview, strict TEX metadata, decode budgets/LZ4/DXT errors, cancellation, and localized TexErrorCode explanations. See the [remediation verification record](docs/12-v5.0.0-review-remediation.md) and [refactor records](docs/15-refactor-phase2.md).

### Publishing (Windows x64, NativeAOT)

```powershell
dotnet publish src\RePKG.Cli\RePKG.Cli.csproj -c Release -r win-x64 -o artifacts\cli
dotnet publish src\RePKG.Gui\RePKG.Gui.csproj -c Release -r win-x64 -o artifacts\gui
```

Pushing a `v*` tag triggers [release.yml](.github/workflows/release.yml): on `windows-latest` it restores → builds → runs the five test suites (including `RePKG.Tests.Muxing`) → publishes with AOT → verifies that each output directory contains **exactly the 5 expected libav DLLs** → zips each exe together with those DLLs → uploads the two zips and `SHA256SUMS.txt` to the release (no bare executables).

### Why not `PublishSingleFile`

`PublishAot` and `PublishSingleFile` **cannot be combined** on .NET 10 ([dotnet/runtime#117986](https://github.com/dotnet/runtime/discussions/117986): the native DLLs still end up next to the exe), and .NET 10 also removed the behaviour where a single-file app searches its own directory for native libraries.

So this project takes a different route: `libSkiaSharp.dll` / `libHarfBuzzSharp.dll` / `av_libglesv2.dll` are compiled into the exe as `EmbeddedResource`s; at startup `NativeBootstrap` extracts them to `%LOCALAPPDATA%` and **pre-loads** them with `NativeLibrary.Load`. Afterwards SkiaSharp's bare-name `DllImport("libSkiaSharp")` resolves to the already-loaded module — nothing else needs to change. The five libav DLLs are a different story: `FFmpeg.AutoGen` loads them at runtime through P/Invoke, so they cannot be embedded and ship next to the exe — only MP4 composition needs them.

> War story: in MSBuild this target must hang off `BeforeTargets="SplitResourcesByCulture"`. Hooking before `PrepareResourceNames` is **already too late** — `SplitResourcesByCulture` is a dependency of it and snapshots `@(EmbeddedResource)` first, so the resource is silently dropped (symptom: a 31 KB `repkg.dll`). Details in [docs/06-publish-and-ci.md](docs/06-publish-and-ci.md).

---

## Project layout

```
src/RePKG.Core         Parser core and immutable TEX metadata (net10.0; upstream code kept with minimal changes)
src/RePKG.Application  Streaming reads, TEX decoding, GIF encoding (net10.0)
src/RePKG.Shared       Export queue, atomic writes, path validation, JSONL log, manifest, native bootstrap
src/RePKG.Cli          Command-line entry point (repkg)
src/RePKG.Gui          Avalonia desktop entry point
build/                 MSBuild fragment (native library embedding)
docs/                  Per-stage reports and decision records (ADRs)
tests/                 Unit tests + large-file gate + CLI/GUI integration tests
```

Dependency direction: `Core ← Application ← Shared ← {Cli, Gui}`. The entry layers only do "wiring plus presentation"; a second entry loop, path validator or file-writing path is **not allowed** there.

## Dependencies

| Dependency | Version | License | Purpose |
|---|---|---|---|
| [K4os.Compression.LZ4](https://github.com/MiloszKrajewski/K4os.Compression.LZ4) | 1.3.8 | MIT | LZ4 decompression for TEX |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | 3.119.4 | MIT | Pixel decoding and PNG encoding (same version Avalonia's backend uses) |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) | 12.1.4 | MIT | Cross-platform GUI |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | 8.4.2 | MIT | Source-generated MVVM (AOT-friendly) |

DXT1/3/5 decoding is the managed implementation that shipped with upstream RePKG, so no extra native dependency was introduced. Every dependency uses an OSI-approved permissive license.

---

## Notes and known limitations

1. **The executables are not code signed, so Windows may show a SmartScreen prompt.**
   On first run you may see "Windows protected your PC". Click **"More info" → "Run anyway"**; you can also right-click the exe → "Properties" → tick "Unblock". This is normal for unsigned distribution, not a corrupted file. Each release ships `SHA256SUMS.txt` for the two zips; verify with `Get-FileHash <zip> -Algorithm SHA256` or `sha256sum -c SHA256SUMS.txt`.
2. **The first start self-extracts the native libraries.**
   SkiaSharp / HarfBuzz / ANGLE are embedded as resources and extracted to `%LOCALAPPDATA%\RePKG-Enhanced\native\<version>\` on first run (about 11.6 MB for the CLI, 19 MB for the GUI). Subsequent starts reuse them with no extra cost. **Upgrading extracts into a new version directory and the old one is not cleaned up automatically** — delete it by hand if you like.
3. **Only Windows x64 binaries are published.** The code itself stays cross-platform (the `Core/Application/Shared` layers and the GUI all build and run on Linux/macOS), but the current release pipeline covers Windows x64 only.
4. **TEX conversion needs the whole entry in memory, but the ceiling is configurable.** A single TEX entry is capped at **300 MB by default**; `--tex-max-entry-mb` (CLI, 32–8192 MB) or the GUI per-entry TEX limit (32–2048 MB) changes it, and the check runs on each entry's raw byte size before decompression. An entry over the ceiling is **no longer a failure**: it is written out as the original `.tex` and reported as over-limit (CLI summary `tex-limit=N`, JSON `skippedTexLimit`, a separate GUI chip). Multi-mipmap entries whose total exceeds the cap, malformed LZ4 payloads and entries that would exceed the decode memory budget (`min(1 GB, half the available RAM)`) take the same downgrade path. For very large entries `--no-tex-convert` still gives the pure streaming path, where memory stays flat.
5. **Animated GIF output is lossy**: at most 255 colours plus one transparent index (the trade-off of the self-written quantiser), and only raw mipmap formats are supported — same as upstream.
6. **The in-package path limit was raised from 255 to 1024 bytes** (the original silently truncated longer paths). If you depended on the old "truncate but still export" behaviour, you will see a difference.
7. **A `.pdb` is produced** by AOT compilation; it is not distributed with releases (only the two zips and the checksum file are attached).
8. **Not supported**: cloud sync, online workshop downloads, **writing back / repacking** a pkg, and the `interactive` mode.
9. **No end-to-end regression against real workshop packages** — the test packages are synthetic (covering malformed, truncated, path-traversal and very large entries). If a specific package fails to parse, an issue with the output of `repkg info` is the fastest way to get it looked at.
10. **The language follows the system on first start, not the installer.** Detection uses the Windows UI language (falling back to `LANG` on Unix); if it guesses wrong, pick the language under **Settings → Language** (GUI) or pass `--lang` (CLI) — the choice is saved.
11. **The update check runs once on first launch and then on demand.** Nothing is downloaded or installed: the first launch performs one HTTPS request to the GitHub releases API, writes the done-marker, and shows the result; you can disable the automatic check on Settings. Afterwards only the Settings **Check for updates** button (or `repkg --check-update`) sends a request. Offline, it simply reports that it could not reach GitHub.
12. **`settings.json` is portable by default and lives next to the exe** (falling back to `%APPDATA%\RePKG-Enhanced\` only when the program folder is not writable). It holds the language, the theme (`dark`/`light`), the default selection, `includeMaterialJson`, the unpack TEX ceiling, the preview limit, concurrency, entry parallelism, copy buffer size, PNG level, fast mode, conversion quality (0–8) and frame-size policy (`conversionFrameFitMode`)/frame rate/GIF delay/per-frame hold/loop count/output directory, the video encoder, Windows player compatibility and the preview quality mode, and the update-check flags (`autoCheckUpdate`, `autoCheckUpdateDone`). The file is **JSONC**: a short header plus a comment on every key, comments and trailing commas are tolerated on load, and a hand-edited or partially broken file falls back to defaults instead of blocking start-up. Schema v8 migrates legacy `light`/`system` themes back to `dark` once and writes the new version. Delete the file to fall back to the defaults (language: follow the system; theme: `dark` Graphite Gallery). A first-time user sees "recommended" on the Unpack tab, but that choice is not written to `defaultSelection`.
13. **MP4 composition prefers H.264, and compatibility mode is not a universal guarantee.** New MP4s are encoded as H.264 (`yuv420p`, BT.709 tags) with a documented encoder fallback chain; MPEG-4 Part 2 stays as the last resort, and a profile fallback (e.g. High → Baseline) is reported. Sources in H.264/MPEG-4 Part 2 are still copied without re-encoding when composing. Audio accepts `.ogg`/`.mp3`, and AAC output is 48 kHz stereo. **Windows player compatibility mode** additionally moves `moov` to the front and pins H.264 High/Baseline + AAC-LC; if a specific player still refuses the file, use VLC or MPC-BE — that is not treated as a bug.
14. **The publish directory must carry 5 `av*.dll` files** (`avcodec-63`, `avformat-63`, `avutil-61`, `swresample-7`, `swscale-10`, ~124 MB in total). Keep them next to the exe; without them MP4 composition degrades to "skipped" and everything else keeps working.

## Credits

- **[notscuffed/RePKG](https://github.com/notscuffed/RePKG)** — where this project starts. A large amount of knowledge about the pkg format, the TEX format, DXT decoding and frame-table parsing comes from that MIT project; this project's changes to it are concentrated on "separating the entry table from the data region" and "moving the imaging stack to SkiaSharp", with everything else kept as close to the original as possible. The upstream license is in [LICENSE-RePKG](LICENSE-RePKG).
- [Avalonia](https://github.com/AvaloniaUI/Avalonia), [SkiaSharp](https://github.com/mono/SkiaSharp), [K4os.Compression.LZ4](https://github.com/MiloszKrajewski/K4os.Compression.LZ4) and [CommunityToolkit](https://github.com/CommunityToolkit/dotnet) — the foundation under the GUI, imaging and compression.
- And everyone who reverse-engineered the Wallpaper Engine package formats and published their findings.

## License

[MIT](LICENSE). Per-file changes are marked with "based on notscuffed/RePKG (MIT), modified" in the file header; the decisions and trade-offs are recorded in [docs/DECISIONS.md](docs/DECISIONS.md).

## Documentation

| Document | Contents |
|---|---|
| [Stage 0: fact-finding and root cause](docs/00-stage0-fact-check.md) | Line-by-line location of the upstream defect, measured basis for the publishing strategy |
| [Stage 1: file inventory](docs/01-file-inventory.md) | Which files are kept as-is, which are modified, which are new |
| [Stage 2: streaming core](docs/02-streaming-core.md) | Entry table / data region separation, 1 GiB & 2.2 GiB gate data |
| [Stage 3: Shared layer](docs/03-shared-layer.md) | Export queue, atomic writes, path-traversal defence, JSONL log |
| [Stage 4: TEX stack and CLI](docs/04-cli-and-textures.md) | SkiaSharp migration, self-written GIF encoder, CLI semantics |
| [Stage 5: GUI and manifest](docs/05-gui.md) | Avalonia 12 UI, headless rendering tests, manifest |
| [Stage 6: publishing and CI](docs/06-publish-and-ci.md) | AOT approach, embedded SkiaSharp/HarfBuzz/ANGLE, 5 libav DLLs next to the exe, release pipeline |
| [Stage 7: v2.0.0 — i18n and update check](docs/07-i18n-and-updates.md) | Runtime language switching, settings persistence, offline-first update check |
| [Decision records](docs/DECISIONS.md) | 40 ADRs: the "why not that" behind every choice |

<details>
<summary>One more note</summary>

The 4.1.0 zoom viewer was also tried against real material, not only synthetic fixtures: a **5504×2752** texture (`materials/p43_3_ori_1.tex`, 11.62 MiB) from a 30-entry Workshop scene opens at roughly 2× and still pans and zooms smoothly. The package is not bundled with this repository, and no screenshot from it is committed.

</details>
