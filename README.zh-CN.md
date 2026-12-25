<div align="center">

# 🎨 RePKG-Enhanced

**Wallpaper Engine `.pkg` 提取、预览与转换工具 · Windows x64**

[![Release](https://img.shields.io/github/v/release/dieraun/RePKG-Enhanced?style=flat-square&label=release&color=ef6c35)](https://github.com/dieraun/RePKG-Enhanced/releases)
[![Release build](https://img.shields.io/github/actions/workflow/status/dieraun/RePKG-Enhanced/release.yml?style=flat-square&label=release%20build)](https://github.com/dieraun/RePKG-Enhanced/actions/workflows/release.yml)
[![License](https://img.shields.io/badge/license-MIT-2ea44f?style=flat-square)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078d4?style=flat-square)](#download)
[![.NET](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)](https://dotnet.microsoft.com/)

**简体中文** · [English](README.md)

</div>

RePKG-Enhanced 是基于 [notscuffed/RePKG](https://github.com/notscuffed/RePKG) 演进的 Wallpaper Engine 资源工具，提供图形界面与命令行。它把包条目表和数据区分开，以流式方式提取资源，并将贴图转码、批量解包、预览与媒体转换整合到一套工作流中。

<a id="v520"></a>
## 🆕 v5.2.0 更新

> 这一版聚焦三件事：**贴图导出更省时、GIF 导出更快、大图预览更顺手**。下列耗时是在同一台 Windows 10 电脑（Intel Pentium G2010 2 核 / 7.9 GiB，无 AVX2）上用仓库固定合成语料测得，使用 `--stats` 阶段计时；具体数值会随硬件、输入内容和环境变化。

- 🖼️ **PNG 编码更轻量**：采用 `Up` 过滤行，4K RGBA 贴图 PNG 编码由 **1373 ms 降到约 123–126 ms**，输出由 **6.39 MB 降到 0.54 MB**，解码后的 RGBA 像素与原实现完全一致。该策略对高熵噪声并非总是更小：4K DXT5 随机噪声样本的 PNG 由 57.38 MB 变为 59.48 MB，但编码阶段仍由 3939 ms 降到约 2678–2906 ms。
- 🧱 **DXT 解码更省内存分配**：改写为 `Span`、栈上小缓冲、颜色查表与整块拷贝，并一次解开 16 个 alpha 索引。4K DXT5 随机噪声解码由 **454 ms 降到约 161–184 ms**，输出像素与原实现一致。非 AVX2 机器使用 `Vector128` 路径，支持 AVX2 的硬件可使用 `Vector256` 路径。
- 🎞️ **GIF 量化与 LZW 写入提速**：分桶与字典改为池化数组，中位切分原地排序，最近色搜索使用 SIMD 与有界记忆化缓存。16 帧 1024×1024 GIF 的量化耗时由 **4869 ms 降到约 2106–2110 ms**，整包写出由 **5882 ms 降到约 2826–2885 ms**；生成文件与优化前**逐字节一致**。
- 🖥️ **预览加载更顺手**：同一包的连续预览复用已解析的包源，文件路径、长度或最后写入时间变化时自动失效；未命中时将解码和位图构造放到后台线程，快速连点或取消不会显示过期结果。Windows 下 Skia GPU 资源缓存上限提高到 **256 MB**，为 4K 贴图留出余量；实际帧率仍取决于显卡、驱动与显示场景。

**验证**：Windows Release 构建 0 警告 / 0 错误，**640 项测试通过、0 失败**（另有 2 项大文件门禁按条件跳过）。优化前后 83 个 PNG 用例解码像素完全一致，17 个 GIF 用例与编解码差分探针的 136 个输出文件逐字节一致。完整数据、限制与验收记录见 [v5.2.0 发布说明与验收记录](docs/18-v5.2.0-release-notes.md)。

<a id="features"></a>
## ✨ 核心特性

- 📦 **适合大包的流式提取** — 原始条目按需分块读取，内存占用主要由复制缓冲决定，不随单个条目大小线性增长；条目偏移使用 64 位计算，支持超过 2 GiB 的包。
- 🧩 **贴图与媒体一站式处理** — 支持 RGBA8888、R8、RG88、DXT1/3/5 与 LZ4 贴图，可转为 PNG；动图 TEX 可导出 GIF，视频贴图可透传导出 MP4，并同时写出贴图元数据 JSON。
- 🖥️ **完整的桌面界面** — 预览、解包、转换、设置、关于五个页面各自保有工作状态；支持拖放、分类筛选、三态勾选、大图缩放平移、暂停/继续/取消导出。
- 🎛️ **灵活的媒体转换** — 图片序列可转为 JPG、GIF 或 MP4，视频与音频可混流为 MP4，整个目录可合成为一个 MP4；质量、帧率、GIF 延时、停留时间与循环次数可调。
- ⌨️ **可脚本化的命令行** — GUI 与 CLI 共用同一套提取队列与流式内核，CLI 支持批量、递归、扩展名过滤、资源清单、机器可读汇总与分段计时。
- 🌗 **双主题、双语言、原生发布** — 默认石墨深廊，另有暖纸风格纸素画廊；中英文界面即点即换。NativeAOT 原生可执行文件无需安装 .NET 运行时。

<a id="download"></a>
## 📦 下载与安装

当前版本：**v5.2.0**。前往 [Releases](https://github.com/dieraun/RePKG-Enhanced/releases/latest) 下载 Windows x64 版本：

| 发布文件 | 内容 |
| --- | --- |
| `RePKG-Enhanced-Gui-win64.zip` | 图形界面版：`RePKG-Enhanced-Gui.exe` + 5 个 libav 原生库，推荐大多数用户 |
| `RePKG-Enhanced-Cli-win64.zip` | 命令行版：`repkg.exe` + 5 个 libav 原生库 |
| `SHA256SUMS.txt` | 上面两个 zip 的 SHA-256 校验值 |

1. 将整个压缩包解压到有写入权限的目录，保持 exe 与随包的 5 个 `av*.dll` 在同一目录。
2. 双击 `RePKG-Enhanced-Gui.exe`；首次启动会把内嵌的 SkiaSharp、HarfBuzz、ANGLE 原生库释放到 `%LOCALAPPDATA%\RePKG-Enhanced\native\5.2.0\`，之后直接复用。
3. CLI 用户可在解压目录打开终端运行 `.\repkg.exe --help`，或把该目录加入 `PATH` 后使用 `repkg`。

> [!NOTE]
> 可执行文件未做代码签名，Windows SmartScreen 首次可能提示“Windows 已保护你的电脑”。确认来源后可选“更多信息 → 仍要运行”。下载后建议用 `Get-FileHash <zip> -Algorithm SHA256` 与 `SHA256SUMS.txt` 核对。

<a id="usage"></a>
## 🧭 使用指南

### 🖱️ 图形界面

打开后把 `.pkg` 拖入窗口，或点击“添加 pkg / 添加文件夹”。左侧导航各页职责如下：

| 页面 | 适合做什么 | 要点 |
| --- | --- | --- |
| **预览** | 不导出，先看包内资源 | 在左侧添加并选中条目，用分类和搜索缩小范围；右侧实时显示贴图、GIF 贴图、视频贴图首帧、音频波形、文本或十六进制。点击图片可放大、拖动平移与滚轮缩放。 |
| **解包** | 把选中的条目导出到本地 | 添加 pkg，按分类或树形列表勾选条目（全选/全不选/反选只作用于当前可见项），设置输出目录、TEX 上限与性能选项，然后点击开始导出。可暂停、继续或取消；超出 TEX 上限的条目保留为原始 `.tex` 并单独标注，不算失败。 |
| **转换** | 不受 pkg 限制的媒体转换 | 通过“添加素材”加入图片、视频或音频，拖动列表调整顺序即帧顺序。选择 JPG 序列、GIF 动画、MP4 视频、混流 MP4 或整目录合成，再设置质量、帧率、GIF 延时、停留时间与循环次数。结果写入独立子目录，例如 `frame-frames-gif\`、`video-audio\`。 |
| **设置** | 外观、配置与更新 | 即时切换界面语言与 Graphite Gallery / Paper Gallery 主题；查看便携 `settings.json` 与错误目录；开关首次启动自动检查更新或手动检查。 |
| **关于** | 版本与运行环境 | 查看版本、作者、许可、第三方组件，以及内嵌的环境自检结果。 |

预览页与解包页各自保存包列表和勾选状态，切页不会清空另一页的工作。导出出错时，错误区会列出路径、原因和一行可执行建议，可复制或导出为日志 / Markdown。

### ⌨️ 命令行

```powershell
# 解包单个 pkg：TEX 转 PNG/GIF/MP4，并写出贴图元数据 JSON
repkg extract wallpaper.pkg -o out

# 递归处理目录，只导出 tex 与 png
repkg extract D:\workshop -r -o out -e tex,png

# 超大包：保留原始 .tex，不做转换，走纯流式路径
repkg extract huge.pkg --no-tex-convert -o out

# 快速模式 + 分段计时 + 机器可读汇总
repkg extract huge.pkg -o out --fast --stats --json

# 写资源清单；输出目录优先使用 project.json 的 title
repkg extract D:\workshop -r -o out --manifest -n

# 查看包条目（文本 / JSON）与单独转换 .tex
repkg info wallpaper.pkg --json
repkg tex quad.tex -o out
```

常用选项：

| 选项 | 作用 |
| --- | --- |
| `-o, --output <dir>` | 输出根目录，默认 `./output` |
| `-e, --onlyexts <列表>` / `-i, --ignoreexts <列表>` | 扩展名白名单 / 黑名单，逗号分隔，黑名单优先 |
| `-r, -n, -c` | 递归扫描目录 / 用项目标题命名子目录 / 一并复制 `project.json` |
| `--no-tex-convert` / `--fast` | 原样导出 `.tex`，不做 TEX 转换；`--fast` 另省略逐条进度 |
| `--overwrite` / `--manifest` / `--no-log` | 覆盖已有文件 / 写资源清单 / 不写 `export-log.jsonl` |
| `--default-select <模式>` | 默认选中范围：`all`、`media`、`recommended`、`text`、`audio`、`other`、`none` 等 |
| `--tex-max-entry-mb <n>` / `--png-level <1\|6\|9>` | 单条 TEX 转换上限（MB，默认 300，CLI 可设 32–8192）/ PNG 压缩等级 |
| `--stats` / `--json` | 输出各阶段耗时 / `info` 与 `extract` 提供结构化 JSON 汇总 |
| `--compose-mp4` | 导出后把包内视频与 `.ogg`/`.mp3` 音频合成为 MP4，需要随包 libav 库 |
| `--concurrency <n>` / `--queue-capacity <n>` | 并发导出任务数 / 导出队列容量 |
| `--lang <zh\|en\|system>` / `--check-update` | 界面语言 / 主动检查 GitHub 最新版本 |

更多选项与当前版本限制请以 `repkg --help` 为准。退出码：`0` 全部成功，`1` 有失败或跳过，`2` 参数错误，`130` 用户取消。

### 📁 输出结构

每个包导出到独立子目录，同名包不会互相覆盖：

```text
out/
└─ wallpaper/
   ├─ materials/
   │  ├─ quad.png          # 由 TEX 转换得到
   │  └─ quad.json         # 贴图元数据
   ├─ scene/movie.mp4      # 视频贴图透传
   ├─ project.json         # 仅 -c 时复制
   ├─ manifest.json        # 仅 --manifest 时生成
   └─ export-log.jsonl     # 默认写入，可用 --no-log 关闭
```

<a id="build"></a>
## 🛠️ 构建与测试

需要 **.NET 10 SDK**；Windows 上发布 NativeAOT 还需要 MSVC C++ 工具链与 Windows SDK。

```powershell
dotnet build RePKG-Enhanced.slnx -c Release
dotnet test RePKG-Enhanced.slnx -c Release --no-build

# 发布 Windows x64 原生单文件（框架依赖本机工具链）
dotnet publish src\RePKG.Cli\RePKG.Cli.csproj -c Release -r win-x64 -o artifacts\cli
dotnet publish src\RePKG.Gui\RePKG.Gui.csproj -c Release -r win-x64 -o artifacts\gui
```

推送 `v*` 标签会触发 [release.yml](.github/workflows/release.yml)：构建并测试五个测试项目、发布 GUI 与 CLI、校验随包 DLL、打包两个 zip 并生成 `SHA256SUMS.txt`，由 GitHub Actions 创建正式 Release。

<details>
<summary><strong>项目结构、依赖与当前验证规模</strong></summary>

```text
src/RePKG.Core         解析核心与不可变 TEX 元数据
src/RePKG.Application  流式读取、贴图解码与编码、GIF 编码
src/RePKG.Shared       导出队列、原子写入、设置、日志、清单、原生库引导
src/RePKG.Cli          命令行入口 repkg
src/RePKG.Gui          Avalonia 桌面入口
tests/                 单元测试、金样本、CLI/GUI 集成测试与大文件门禁
```

依赖方向：`Core ← Application ← Shared ← {Cli, Gui}`。主要依赖：Avalonia 12.1.4、SkiaSharp 3.119.4、K4os.Compression.LZ4 1.3.8、CommunityToolkit.Mvvm 8.4.2、FFmpeg.AutoGen 9.0.1.1 与 FFmpeg 共享库（LGPL）。

v5.2.0 验证规模：`RePKG.Tests` 56、`Tests.Shared` 383、`Tests.Cli` 38、`Tests.Gui` 144、`Tests.Muxing` 19，共 **640 项通过 / 0 失败**；`RePKG.Tests.BigFiles` 2 项按环境条件跳过。大文件门禁会产生 GB 级临时文件，需设置 `REPKG_BIG_TESTS=1` 并准备足够磁盘空间。

</details>

## ⚠️ 注意事项

- **仅正式发布 Windows x64 产物。** GUI 与 CLI 的功能相同地围绕本地 pkg 工作，不提供工坊下载、云同步、pkg 回写/重打包或旧版 `interactive` 模式。
- **TEX 转换需要读入整个条目。** 原始导出始终是流式的；进行 TEX 转换时受可配置上限保护，超限或超出解码预算时保留原始 `.tex`。要导出超大贴图，使用 `--no-tex-convert` 或 GUI 快速模式。
- **GIF 是有损格式。** 每帧最多使用 255 色加一个透明索引。
- **MP4 合成依赖随包 libav 库与可用编码器。** 优先 H.264 并支持回退；“Windows 播放器兼容”选项会调整封装与编码参数，但不能保证所有播放器兼容，遇到问题可尝试 VLC 或 MPC-BE。
- **原生库与设置都便于携带。** 可用 `REPKG_NATIVE_CACHE` 改变自解压目录，升级到新版本不会自动删除旧版本缓存；`REPKG_LANG`、`REPKG_TEX_MAX_ENTRY_MB` 与 `REPKG_NATIVE_DEBUG=1` 可用于脚本或诊断。
- **界面保持本地与离线。** `settings.json` 为带注释的 JSONC，默认放在 exe 同目录，程序目录不可写时回退到 `%APPDATA%\RePKG-Enhanced\`。首次启动可能联网检查一次更新，之后仅在手动点击检查或运行 `repkg --check-update` 时联网；不会自动下载或安装更新。

## 🤝 致谢与许可

感谢 [notscuffed/RePKG](https://github.com/notscuffed/RePKG) 对 pkg/TEX 格式的探索与实现，以及 Avalonia、SkiaSharp、K4os、CommunityToolkit、FFmpeg 等开源项目。

本项目以 [MIT](LICENSE) 许可发布；上游衍生部分遵循 [LICENSE-RePKG](LICENSE-RePKG)，修改过的文件在文件头注明来源。更多设计与决策见 [docs/DECISIONS.md](docs/DECISIONS.md)。

<div align="center"><sub>🎨 RePKG-Enhanced v5.2.0 · 为 Wallpaper Engine 资源工作流而打造</sub></div>
