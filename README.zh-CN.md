# RePKG-Enhanced

[English](README.md) | **简体中文**

**Wallpaper Engine `.pkg` 提取工具：大文件不崩、批量不卡、内存可控。**

[![release](https://img.shields.io/github/v/release/dieraun/RePKG-Enhanced?label=release)](https://github.com/dieraun/RePKG-Enhanced/releases)
[![CI](https://img.shields.io/github/actions/workflow/status/dieraun/RePKG-Enhanced/release.yml?label=CI)](https://github.com/dieraun/RePKG-Enhanced/actions/workflows/release.yml)
[![license](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
[![platform](https://img.shields.io/badge/platform-Windows%20x64-0078d4)](#下载)
[![.NET](https://img.shields.io/badge/.NET-10-512bd4)](https://dotnet.microsoft.com/)

基于 [notscuffed/RePKG](https://github.com/notscuffed/RePKG)（MIT，已停更）做**最小必要改动**：修掉它「大文件提取失败」的根因，并补上一个跨平台的 Avalonia 桌面界面。
解析内核与导出队列只有一份，**CLI 与 GUI 共用**。

![主窗口：纸素画廊浅色图片预览（中文，v5.0.0 实机截图）](docs/images/main-window-zh-light-v5.0.png)

---

## 5.1.0 新变化

- **预览、导出与 CLI 共用一条 TEX 管线（Phase 0–3）**：新增不可变 `TexInfo` 元数据、只读 `TexProbe`、迁入 Application 的 `MipmapSelectionPolicy`、池化 `TexDecoder` 与统一 `ITexImageEncoder`；旧读取/转码装配栈退出产品路径，旧入口仅作为历史测试的兼容适配器保留。
- **大纹理峰值内存明显下降**：固定语料实测，4096×4096 RGBA 峰值工作集由 **163.1 MiB 降到 99.9–100.0 MiB（-38.7%）**，4096×4096 DXT5 由 **183.0 MiB 降到 119.5–120.0 MiB（-34.5%）**。LZ4/DXT 直接解码到池化缓冲，RGBA 经 pinned 缓冲零拷贝编码 PNG，不再复制第二份 64 MiB 级像素；GIF 与大载荷视频样本基本持平。
- **元数据更省、只解所需**：`TexProbe` 记录每层 mipmap 的偏移/大小/格式并跳过像素区，大纹理探测实际读取 **不足 1 KiB**；TEX 预览由 **3 次开流合并为 1 次**，只 seek 解码选中的一级；包条目查找为 O(1)，解析元数据只在 Application 维护一份。
- **取消与可读错误贯穿全链路**：取消覆盖元数据探测、LZ4、DXT 块行与逐帧 GIF 编码，4096×4096 DXT 解码中途取消测试在 **100 ms 内**返回；10 类 `TexErrorCode` 在错误区各有独立中英文解释，不再从异常消息猜原因。尺寸/预算超限时仍按原有语义降级导出原始 `.tex`。
- **源码审查修复随 5.1.0 一并发布**：包含 B1–B16 / O1–O8 全部落地——导出并发按实际字节额度控制并共享目标锁，暂停/继续/取消与失败终态正确结算，设置 `Clone`/JSONC 往返完整且损坏 JSON 不挡启动，输出路径净化与保留设备名处理，切换语言复用预览缓存并按当前语言重算描述，兼容模式确认单飞，包清单有界并行加载、原生资源确定释放。
- **正确性基线不回退**：Release 全量干净构建 **0 warning / 0 error**；**638 项通过、0 失败**（2 项大文件门禁仍需显式开启）；**28 项金样本逐字节一致**；18 个真实工坊 TEX 经新旧管线生成的 PNG/视频字节与元数据全部一致。图片类与视频类真实样本已通过预览、完整解包与转换的本机端到端验收。

## 5.0.0 新变化

- **默认进入「石墨深廊」**：全新安装、缺少 `theme` 或旧版遗留 `light`/`system` 配置统一使用默认深色；设置 schema 升到 v8，旧主题字段一次性迁回 `dark` 并写回。只有在设置页主动选择「纸素画廊」后才进入浅色，而且重启保持。
- **「纸素画廊」彻底浅色化**：预览画布改为暖灰衬纸，标题条、指挥栏印记、空态卡、信息条、关于页横幅、缩放查看器、错误窗与 Flyout 全部改为暖纸色系；透明图预览使用暖灰两阶棋盘格。深色主题保留原石墨层次。
- **// 朱橙应用图标**：自绘矢量印记、256 PNG 与 16/24/32/48/64/128/256 七帧 ICO，接入 exe 文件、任务栏、Alt+Tab、标题栏以及主窗、启动窗、错误/提示/确认等全部窗口。
- **D1–D12 界面精修**：侧栏改为单一 `+` 菜单、单行六等分筛选（全部/图片/视频/文本/音频/其它）、真实选中态与左侧朱橙条、条目行去掉满屏橙点、无包时整段收起；转换页改为唯一主按钮、`+ 添加素材` 菜单、五张纵向格式单选卡与三段尺寸策略；设置页改为两张可视化主题预览卡；按钮/列表/输入控件统一悬停、焦点与禁用样式，状态点随就绪/进行中/成功/失败变色，并统一图标/文字对齐与边距。
- **全程序轻量动效**：模块切换 170ms 淡入上浮（首次进入 200ms 且只播一次），指挥栏选中 140ms，图标文字 120ms，按钮 110/90ms 且按下微缩至 0.985，列表行 110ms，Flyout 140ms，预览内容 130ms，进度条 160ms，状态点 120ms。只用 Avalonia 内置合成层动画，无常驻计时器、无弹跳/旋转/模糊，并提供 `GuiMotion.Enabled` 开关供低配机器或测试关闭。
- **中英界面继续同步**：v5 新增文案全部提供中文与英文；主题卡、语言下拉、Flyout 与错误窗行为保持，语言切换后下拉仍显示当前选中项。

### 4.1.1 未发布改进（已随 5.0.0 一并发布）

- **质量从三档变九档**：最低 / 极低 / 低 / 中等偏下 / 均衡（默认）/ 中等偏上 / 高 / 极高 / 最高，H.264 档内码率 1–16 Mbps；MPEG-4 Part 2 兜底仍用独立 qscale 阶梯，GIF/JPG 也遵循同一选择。
- **尺寸不一致不再靠猜**：可选**按首帧补边（默认）/ 裁剪填满 / 直接报错**；补边与裁剪只记一条汇总，硬失败逐条列出。
- **错误看得懂**：错误区从「原始报错」升级为「原始报错 + 一行建议」，覆盖权限、磁盘满、路径过长、文件被占用、缺原生库/编码器、FFmpeg 参数被拒、内存不足、图片损坏十类原因；可复制、导出 LOG / Markdown，普通导出不再往 exe 旁边写 `errors/*.log`。
- **设置文件可读可改**：`settings.json` 改成 **JSONC**——开头有说明、每个键带注释，加载时允许注释与尾逗号，缺键 / 多键 / 手改写坏都不会让程序起不来；设置页显示真实便携路径并能直接打开。
- **新增「环境检测」视图（v5 起内嵌在关于页）**：实测构建真正携带的运行时（Avalonia、CommunityToolkit.Mvvm、SkiaSharp、K4os、FFmpeg.AutoGen、5 个 FFmpeg 原生库、内置的 Inter / 思源黑体 SC），逐项 ✓/✗ 并给出上游仓库链接，可随时重新检测。
- **配置检测**：一次探测 CPU 核心、内存、显卡显存、**输出盘**剩余空间与系统版本，给出建议档位与理由；只建议，不擅自改设置。

## 4.1.0 新变化

- **输出目录不再互相踩**：不同文件夹里的同名 `scene.pkg` 现在分别落到 `scene\` 与 `scene (2)\`（指纹同时比对文件名、大小、mtime 与**绝对路径**），导出前先占位，并发解包也不会把两个包合流。
- **转换批次按目标格式分目录**：`<批次>-frames-jpg\`、`-frames-gif\`、`-frames-mp4\` 各自独立，同一组帧先转 JPG 再转 GIF 不会把上一轮产物删掉。
- **MP4 颜色正确**：修掉「RGB 缓冲按 BGR 读」的通道错位，并写入 **BT.709** 的 primaries / transfer / matrix / 有限范围，缩放矩阵与标记一致，VLC / MPC-BE 不再猜色彩。
- **MP4 时长可预期**：时长严格等于「每帧停留 × 帧数 × 循环数」，每帧停留（20–10000 ms）与循环（1–10）都能在 GUI 里调。
- **H.264 优先**：优先走平台编码器（`h264_mf`、QSV、NVENC、AMF，其次 `libopenh264`），输出 `yuv420p`，profile 回退会明确提示而不是悄悄降画质。
- **Windows 播放器兼容模式**：一个开关（默认关、需先确认）把 `moov` 前置，固定 H.264 + AAC-LC 48 kHz 与 BT.709 标记，代价是稍慢、文件稍大。
- **预览画质可调**：「自适应」按预览区实际尺寸选 mipmap，另有高质量 / 中质量 / 超快速；点图进放大视图，可拖动、滚轮缩放、双击在 100% 与适应窗口间切换、←/→ 切换同目录图片。
- **视频贴图归「视频」**：显示首帧封面与时长 / 分辨率 / 编码，不内联播放，也不会再出现在「图片」筛选里。
- **设置跨版本可用**：读取时先看版本号再走迁移链，缺键 / 未知键一律回落默认值，不会因为旧 `settings.json` 启动失败。

## 为什么需要它

Wallpaper Engine 的创意工坊包动辄几百 MB 到几 GB，原版 RePKG 在解析 pkg 时会这么干：

```csharp
private static void PopulateEntriesWithData(int dataStart, List<PackageEntry> entries, BinaryReader reader)
{
    foreach (var entry in entries)
    {
        reader.BaseStream.Seek(entry.Offset + dataStart, SeekOrigin.Begin);
        entry.Bytes = reader.ReadBytes(entry.Length);   // ← 整包所有条目一次性进内存
    }
}
```

于是**提取一个 5 MB 的贴图，也要先把整个 2 GB 的包读进内存**——32 位进程直接 OOM，64 位进程疯狂换页，大条目还会因为 `int` 偏移截断而读错位置。

RePKG-Enhanced 把**条目表与数据区彻底分离**：读表只记 `FullPath / Offset / Length`，提取时 `Seek` 到条目偏移，再用 1 MiB 缓冲**流式复制**到目标。峰值内存由缓冲区大小决定，与条目体积、包总体积**无关**。

### 实测数据

本机（Windows 10、7.9 GB 内存、SSD），`REPKG_BIG_TESTS=1` 门禁：

| 场景 | 包大小 | 提取耗时 | 托管分配增量 | 峰值工作集 | 输出校验 |
|---|---|---|---|---|---|
| 单条目 1 GiB | 1 073 741 867 B | 14.1 s | **1.0 MiB** | 40.2 MiB | SHA-256 与源逐字节一致 |
| 两个 1.1 GiB 条目 | 2 362 232 074 B | 20.9 s | **1.0 MiB** | 42.3 MiB | 同上 |

那 1.0 MiB 就是 `ArrayPool` 租的第一个缓冲区；**再大的包也不会让它变大**。原版路径下，同样场景需要至少「条目体积」级别的内存，2.2 GiB 的包在 32 位进程里必然失败。

<details>
<summary>门禁断言长什么样（点开）</summary>

```csharp
// 提取 1 GiB 条目，断言托管分配增量不随条目体积线性增长
var before = GC.GetTotalAllocatedBytes(precise: true);
EntryExtractor.CopyEntry(source, entry, destination, bufferSize: 1 << 20);
var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
Assert.True(allocated < 32 * 1024 * 1024);   // 实测 1.0 MiB
```

工作集只做打印、不做断言——7.9 GB 的机器上工作集受 OS 缓存与 GC 策略干扰，拿来做门禁会变成 flaky 测试。
</details>

---

## 核心特性

### 1. 大文件优先，条目不进内存
- 条目表与数据区分离，`ReadBytes(entry.Length)` 已从整条提取链路移除（`grep` 可验）。
- 单条提取走 `FileStream.Seek` + 1 MiB 分块复制；`RandomAccess.Read` 实现条目流，多线程可并行读同一个句柄。
- 源 pkg 以 `FileAccess.Read` + `FileShare.Read` 打开，**不锁死**其他读取方。
- 偏移按 **uint32** 解释、内部用 `long`：修掉原版 `int` 在 >2 GiB 包上的截断。

### 2. 批量导出：一个队列，失败隔离
- 目录递归 + 扩展名过滤（`-e/--onlyexts`、`-i/--ignoreexts`，与原版语义一致，`ignore` 优先）。
- 单一有界导出队列（`System.Threading.Channels`），并发数与队列上限都可配；**任一时刻只保留当前文件的一个流式读句柄**。
- 可选**包内条目并行**（1–4，默认关闭，少于 4 核自动为 1），并受 512 MB 在途字节预算约束，不会同时解多个大 TEX。
- 单条目失败记日志后继续，失败计数进入汇总与退出码；损坏的 pkg 不会拖垮整批。
- 暂停 / 取消在**条目边界**生效；取消后清理临时文件，已完成的条目默认保留。
- 输出**原子写入**（同目录临时文件 + `File.Move` 替换），中断不留半成品。
- **每个包独占一个输出目录、绝不合并**：目录里写入「文件名 + 大小 + mtime + 绝对路径」四项指纹，不同文件夹的同名包变成 `scene\` 与 `scene (2)\`，重复解同一个包则复用原目录。
- **转换批次按目标格式分目录**（`<首图>-frames-jpg|gif|mp4\`），同一组帧的 JPG / GIF / MP4 产物互不覆盖。

### 3. TEX / GIF / MP4：提取与预览
| 输入 | 输出 | 说明 |
|---|---|---|
| `TEX`（RGBA8888 / R8 / RG88 / DXT1·3·5 / LZ4） | `PNG` | SkiaSharp 解码；像素在 `TexToImageConverter` 里按 header 尺寸左上角裁剪 |
| 动画 `TEX`（`TEXS0001-0003` 帧表） | `GIF` | **自研 GIF89a 编码器**（LZW + 中位切分量化 + 逐帧局部色表），逐帧合成、写盘、释放，不物化全部帧 |
| 视频纹理（`FIF_MP4`） | `MP4` | 校验 `ftyp` box 后原样透传字节 |
| 任意图片容器格式（`FIF_PNG` 等） | 原样 | 直接透传字节 |
| 每个 TEX | `.json` | Wallpaper Engine 的纹理元信息（`format`、flags、GIF 序列信息） |

`--no-tex-convert` 可关掉转换、导出原始 `.tex`——**超大条目请用它**：TEX 转换必须把该条目读进内存（每条上限**默认 300 MB、可配置**：CLI 的 `--tex-max-entry-mb` 可到 8192 MB，GUI 上限控件 32–2048 MB；超过上限的条目会原样导出 `.tex` 并计入「超限」，不再算失败；多 mipmap 总和大、单级不超的条目也按同一路径降级），纯流式导出没有这个限制。

合成在进程内完成，优先 **H.264**（`h264_mf` → QSV/NVENC/AMF → `libopenh264`，最后才是 MPEG-4 Part 2），输出 `yuv420p`，并给视频流写入 **BT.709** 的 primaries / transfer / matrix / 有限范围，缩放器使用同一套系数，所以成片颜色与导出的 PNG 一致，而不是由播放器去猜。时长是显式写死的：`每帧停留 × 帧数 × 循环数`（停留 20–10000 ms，循环 1–10）。遇到挑剔的播放器时，**Windows 播放器兼容模式**会把 `moov` 移到 `mdat` 前面、固定 H.264 + AAC-LC 48 kHz 并写同一套 BT.709 标记；代价是一点速度与体积，默认关闭。

### 4. GUI（Avalonia 12）
- 单/批量加载 pkg，拖拽导入；左侧指挥栏五页常驻：**预览 / 解包 / 转换 / 设置 / 关于**，各工作页保留自己的包列表、文件树、条目列表与预览状态。
- **三态勾选**（全选 / 半选 / 全不选）双向传播；预览侧栏单行六等分筛选：全部 / 图片 / 视频 / 文本 / 音频 / 其它，左侧朱橙条只标记真正的当前包与当前条目。
- 预览：文件树在存在时置顶展开 `materials/` 与 `sounds/`，不伪造空目录；TEX 只读单个 mipmap 级别（超过 300 MB 条目上限或 512 MB 解码预算时降级到更小级别或只显示信息），文本文件带 64 KiB 截断提示，MP4 显示首帧与时长/分辨率/编码，OGG/MP3 显示时长与波形，其他二进制显示前 64 字节。
- **预览画质四档**：**自适应**按预览区实际像素选 mipmap 级别，**高质量**取最大可用级别，**中质量**取中间级别，**超快速**取最低可解码级别；切换立即重载并记住，大 TEX 解码时显示加载提示。
- **点击放大**：预览图（含视频贴图首帧封面）点开独立视图，可按住拖动平移、滚轮缩放、双击在 100% / 适应窗口间切换、←/→ 浏览同目录图片；Esc、关闭按钮或点遮罩空白处关闭。
- **视频贴图归「视频」**：预览为首帧封面 + 时长 / 分辨率 / 编码，**不内联播放**，只提供「导出首帧」；透明 TEX 在暖灰（浅色）或石墨（深色）棋盘格上显示，换图/切文本 130ms 淡入。
- 导出走**和 CLI 完全相同的队列与流式内核**，因此暂停、取消、失败隔离、进度全都有，没有第二套实现。
- **转换页**：有序图片序列 → JPG / GIF / MP4、MP4 + 音频 → MP4、整目录 → MP4；每帧停留、循环数、质量、帧率、GIF 延时都可调，**Windows 播放器兼容模式**（先确认，默认关）是一个开关。
- **仅两套主题**：「石墨深廊」（默认深色）与「纸素画廊」（暖纸浅色），设置页两张可视化预览卡点击即生效并写入本地配置；不再提供跟随系统选项。XAML 全部编译进程序（AOT 要求）；模块切换与控件过渡使用第 5.0.0 节所述的轻量动效；无云同步。

![转换页：五张纵向格式单选卡与三段尺寸策略（浅色，中文）](docs/images/convert-zh-light-v5.0.png)

![设置页：石墨深廊与纸素画廊双主题预览卡（浅色，中文）](docs/images/settings-zh-light-v5.0.png)

![主窗口：深色图片预览与石墨棋盘格（中文）](docs/images/main-window-zh-dark-v5.0.png)

### 5. 中英双语 + 关于窗口 + 更新检查（2.0 / 3.1）
- **GUI 与 CLI 全量中英双语**。首次启动的界面语言跟随系统，之后记住你的选择；GUI 设置保存在 exe 同目录的便携 `settings.json`（程序目录不可写时回落到 `%APPDATA%\RePKG-Enhanced\settings.json`）。
- GUI 里切语言**立即生效**、无需重启：所有文案都是 `DynamicResource`，换语言时整本资源字典被替换。
- CLI 的语言来源依次是 `--lang zh|en` → 环境变量 `REPKG_LANG` → `settings.json` → 系统。`repkg --lang en --help` 输出英文帮助。
- 环境变量：`REPKG_LANG`（`zh`/`en`）、`REPKG_NATIVE_CACHE`（把自解压目录挪走，便携使用或 `%LOCALAPPDATA%` 不可写时有用）。设 `REPKG_NATIVE_DEBUG=1` 可让 CLI 打印原生库的来源。
- **关于**页显示构建版本、完整版本号、作者、仓库、许可、运行环境，并列出第三方组件（Avalonia、CommunityToolkit.Mvvm、SkiaSharp、K4os.Compression.LZ4、FFmpeg.AutoGen 与 FFmpeg 共享库；共享库标注 LGPL-3.0-or-later 并提供源码入口），同时内嵌**环境检测**。**设置**页提供便携配置/错误文件夹入口、自动检查开关与「检查更新」按钮，对比 GitHub 最新 Release。
- **联网边界是「首启一次 + 手动」**：启动后设置模块会检查一次；关闭「启动时自动检查更新」或内部完成标记已写入时不再自动联网。标记在请求**之前**落盘，所以断网/失败不会每次启动重试。之后只有点设置页按钮（或 `repkg --check-update`）才会向 GitHub API 发请求。
- **设置跨版本可用**：读取时先看版本号、进迁移链，再解析；缺键与未知键一律回落默认值，旧 `settings.json` 不会挡住启动。schema v7 → v8 会把旧皮肤时代的主题一次性迁回 `dark`（石墨深廊）；v8 之后显式保存的 `light` 不会被改写。

![关于窗口：版本信息、第三方组件与环境检测（浅色，中文）](docs/images/about-zh-v5.0.png)

### 6. NativeAOT 原生程序，无需安装 .NET
`repkg.exe`（约 18 MiB）与 GUI 的 `RePKG-Enhanced-Gui.exe`（约 40 MiB）都是 **NativeAOT 原生程序**：.NET 运行时、SkiaSharp / HarfBuzz / ANGLE 的原生库全部内嵌，解压即用，目标机器不需要装 .NET。唯一需要与 exe 放在一起的是 5 个 libav DLL（`avcodec` / `avformat` / `avutil` / `swresample` / `swscale`，合计约 124 MB），且**只有 MP4 合成**会用到；缺了它们导出与 TEX 转换照常工作，合成降级为「跳过」。

---

## 下载

到 [Releases](https://github.com/dieraun/RePKG-Enhanced/releases/latest) 取最新 Windows x64 产物。当前发布版本：**v5.1.0**（GUI + CLI，Windows x64）：

| 文件 | 内容 |
|---|---|
| `RePKG-Enhanced-Gui-win64.zip` | 图形界面版——**推荐下载**：`RePKG-Enhanced-Gui.exe` + 5 个 libav DLL |
| `RePKG-Enhanced-Cli-win64.zip` | 命令行版——**推荐下载**：`repkg.exe` + 5 个 libav DLL |
| `SHA256SUMS.txt` | 只覆盖上面两个 zip 的 SHA-256 |

两个 zip 都已包含可执行文件与 5 个 libav DLL，解压即可做 MP4 合成；不再单独分发裸 exe。

文件名对照：

| 旧名 | 新名 |
|---|---|
| `RePKG-Enhanced-win-x64.zip` | `RePKG-Enhanced-Gui-win64.zip` |
| `repkg-win-x64.zip` | `RePKG-Enhanced-Cli-win64.zip` |

GUI 包内的可执行文件名为 `RePKG-Enhanced-Gui.exe`；构建时的程序集名仍是 `RePKG-Enhanced`。

> **Windows 会拦一下，这是正常的。** 见下面的[注意事项](#注意事项与已知限制)。

---

## 命令行用法

```powershell
# 提取单个 pkg（TEX 自动转 PNG/GIF/MP4，并写 .json 元信息）
repkg extract wallpaper.pkg -o out

# 递归提取一个目录下所有 pkg，只要 tex 和 png
repkg extract D:\workshop -r -o out -e tex,png

# 超大包：只导原始条目，不做 TEX 转换（纯流式，内存恒定）
repkg extract huge.pkg --no-tex-convert -o out

# 只默认勾选成品媒体（mp4/png/gif、.tex、音频），并把 .tex 单条上限提到 512 MB
repkg extract D:\workshop -r -o out --default-select media --tex-max-entry-mb 512

# 快速模式（不转 TEX）+ 分段计时；再加 --json 会输出一份汇总 JSON
repkg extract huge.pkg -o out --fast --stats --json

# 每个 pkg 一个子目录，目录名取 project.json 的 title，附带复制 project.json，并写资源清单
repkg extract D:\workshop -r -n -c --manifest

# 用 project.json 的 title 给输出目录命名，并覆盖已有文件
repkg extract wallpaper.pkg -n --overwrite

# 查看清单（文本 / JSON）
repkg info wallpaper.pkg
repkg info wallpaper.pkg --json

# 单独转换一个 .tex
repkg tex quad.tex -o out
```

常用参数：

| 参数 | 作用 |
|---|---|
| `-o, --output <目录>` | 输出根目录（默认 `output`） |
| `-e, --onlyexts <列表>` / `-i, --ignoreexts <列表>` | 扩展名白/黑名单，逗号分隔，`ignore` 优先 |
| `-r, --recursive` | 目录输入时递归找 `*.pkg` |
| `-s, --singledir` | 不保留 pkg 内目录结构（单包内压平） |
| `-n, --usename` | 用 `project.json` 的 `title` 作输出子目录名 |
| `-c, --copyproject` | 同时写出 `project.json` |
| `--no-tex-convert` | 不转换 TEX，原样导出 `.tex` |
| `--default-select <all\|media\|none>` | 默认勾选哪些条目：全部 / 仅媒体 / 不选（默认 `all`） |
| `--fast` | 快速模式：隐含 `--no-tex-convert`，只报包级进度 |
| `--overwrite` / `--no-log` / `--manifest` | 覆盖已有文件 / 不写日志 / 写资源清单 |
| `--concurrency <n>` / `--queue-capacity <n>` | 同时处理的包数（默认 1）/ 排队上限（默认 64） |
| `--lang <zh\|en>` | 本次运行的语言（优先于 `REPKG_LANG` 与 `settings.json`） |
| `--tex-max-entry-mb <n>` | 每条 `.tex` 的字节上限（MB，32–8192，默认 300；`0` 表示回退默认；超过 GUI 硬顶 2048 会打印警告后继续） |
| `--png-level <1\|6\|9>` | PNG 压缩等级（默认取 `settings.json`，即 `1`） |
| `--stats` | 导出结束后打印分段计时表 |
| `--json` | 机器可读输出：`info`；`extract` 时向 stdout 输出一份汇总对象 |
| `--compose-mp4` | 导出后把包内视频（`materials/` 优先，递归兜底）与 `.ogg`/`.mp3` 音频（`sounds/` 优先）合成一个 MP4（需随 exe 分发 `av*.dll`） |
| `--check-update` | 向 GitHub 查询最新版本（**唯一**会联网的命令） |

**退出码**：`0` 全部成功 · `1` 有失败项 · `2` 参数错误 · `130` 被用户中断。

> **3.0 的优先级与写回**：TEX 上限的解析顺序是 `--tex-max-entry-mb` → 环境变量 `REPKG_TEX_MAX_ENTRY_MB` → `settings.json` → 300 MB。显式传入的 `--default-select`、`--tex-max-entry-mb`、`--png-level` 会写回 `settings.json` 供下次沿用。`extract` 配 `--json` 时 stdout 只有一个对象（`packages`、`succeeded`、`skipped`、`failed`、`canceled`、`skippedTexLimit`、`bytesWritten`、`durationSeconds`、`isSuccess`、`stageTimings[]`、`errors[]`），并同时开启分段计时。

> **MP4 合成（3.0，3.1 扩展）**：`--compose-mp4` 在**进程内**经 libav 完成，不拉起 `ffmpeg.exe`。它递归扫描整个导出目录：视频优先 `materials/`，其次与包名同 stem，再按路径短优先；音频优先 `sounds/`，接受 `.ogg`/`.mp3`；没有音频也能合成无声 MP4。H.264 与 MPEG-4 Part 2 零转码直通（`avcodec_parameters_copy` + `av_interleaved_write_frame`），其它源编码解码后重编码为 MPEG-4 Part 2，并明确标注「有损」。音频 AAC 48 kHz / 2 声道，默认 160 kbps（高/低档 192/96）。输出名仍是 `<包文件名>.mp4`；结果分「成功 / 跳过 / 失败」并附第一条原因或说明，失败不改变导出结论，也不影响退出码；`--json` 不变。原生库为 LGPL-3.0-or-later 动态链接（约 124 MB，5 个 `av*.dll`）；缺失时合成降级为「跳过」。

> 与原版 CLI 的**有意差异**：批量时每个 pkg 导出到自己的子目录（原版摊平到同一目录，同名条目会互相覆盖）；不提供 `interactive` 子模式。`--help` 里写明了这两点。

### 导出产物

```
out\
  wallpaper\
    project.json               # -c 时复制
    scene.json
    materials\quad.png          # TEX 转出来的图
    materials\quad.json         # 纹理元信息
    scene\movie.mp4             # 视频纹理
    manifest.json               # --manifest 时的资源清单（条目表 + 偏移）
    export-log.jsonl            # 逐条目事件日志（默认写）
```

每个 pkg 导出到自己的子目录（`<输出根>/<包名>`，`-n` 时用 `project.json` 的 `title`）。同名包不会合并：若目录已存在、且不是 RePKG-Enhanced 为同一个包写的（源文件名、大小、修改时间**和绝对路径**四项都对得上——两个来自不同文件夹的 `scene.pkg` 会得到 `scene\` 与 `scene (2)\`），下一个就叫 `wallpaper (2)`、`wallpaper (3)`…；同一个包再解一次会复用原目录。`--package-dir suffix` 则每次都新建带序号的目录。`-s/--singledir` 只压平**单个包内部**的目录结构，从不合并多个包；GUI 不提供该开关。转换批次（GUI **转换**页）写入所选输出目录下的独立子目录：`<首图名去尾部序号>-frames-jpg|gif|mp4\`、`<视频名>-audio\`、`<目录名>-compose\`（每个目标格式一个目录，同一批图先转 JPG 再转 GIF 不会删掉前一次产物）；同名目录里只有本程序生成的产物（source.gif/source.mp4/0001.jpg/<批次名>.mp4 等）时直接复用并覆盖，混入其它文件才追加 ` (2)`。

---

## 图形界面

1. 双击 `RePKG-Enhanced-Gui.exe`（首次启动会解压原生库，见注意事项）。
2. 「添加 pkg」/「添加目录」，或直接把 `.pkg` 拖进窗口。
   在**设置**页的语言下拉（跟随系统 / 简体中文 / English）切换整个界面，立即生效且不会丢失当前选中项；同一页的两张主题预览卡可切换「石墨深廊 / 纸素画廊」，默认是深色石墨深廊。**关于**页有版本信息、第三方组件与环境检测；更新检查在设置页（首启自动一次，之后手动）。
3. 左侧是包列表与文件树（`materials/`、`sounds/` 存在时置顶展开，不伪造空目录）；中间栏按需勾选条目，右上角筛选可只看图片/文本/视频/音频；右侧实时预览。**全选 / 全不选 / 反选**只作用于当前筛选下可见的条目，包级三态框就是全选 / 全不选。
4. 左侧指挥栏五个入口：**预览 / 解包 / 转换 / 设置 / 关于**；五页常驻，预览与解包各自维护包列表和选择，切换页面不会清空另一个。预览页点 `+` 弹出「添加 pkg / 添加目录」菜单，右上是预览选项 Flyout；解包页选输出目录 → 勾选选项（递归子目录 / 覆盖已有文件 / TEX 转 PNG·GIF / 随贴图导出材质 JSON / 写 manifest 清单），并选**默认选中**（全部 / 成品媒体（MP4/图片/TEX）/ 推荐（媒体 + 音频）/ 文本 / 音频 / 其它 / 不选）；**性能**分组里是导出并发（默认 2，上限 `max(1, ProcessorCount/2)`）、条目并行（1–4，默认 1，少于 4 核自动关闭）、单条 TEX 上限（32–2048 MB，默认 300）与 PNG 等级（1/6/9）→「开始导出」。预览页右上「预览选项」Flyout 里的**预览上限**（32–2048 MB，默认 300）与解包上限互相独立；旁边的**预览画质**（默认高质量）决定解码多少像素。
5. **转换**页完全独立于 pkg：可添加/拖入有序的 PNG/JPG 序列、MP4 与可选的 OGG/MP3 音频；列表可拖拽排序，顺序就是帧顺序。选输出目录、质量九档（最低 → 最高，默认**均衡**，H.264 约 4 Mbps）、帧率（默认 30）、GIF 延时（20–500 ms，默认 100）、每帧停留（20–10000 ms，默认 1000）与循环数（1–10，默认 1），然后执行五个动作之一：**PNG→JPG**（`0001.jpg`，质量 90）、**PNG→GIF**（`source.gif`，每批一个文件）、**PNG→MP4**（`source.mp4`，有音频就带音轨）、**MP4+音频→有声 MP4**（`<原文件名>-audio.mp4`，绝不覆盖输入）、**目录合成**（`<目录名>.mp4`，与 `--compose-mp4` 同一套递归查找）。错误会指出具体文件，尺寸不一致会同时给出两个文件及尺寸；帧尺寸不一致时可选**按首帧补边（默认）/ 裁剪填满 / 直接报错**。右侧的**配置检测**会探测 CPU、内存、显卡显存、**输出盘**剩余空间与系统，给出建议档位与理由（只建议，不改设置）。选项下方的 **Windows 播放器兼容**开关打开前会先弹确认（默认焦点在**否**，Esc = 否，选否不写任何设置）；它默认关闭，并会记住上次选择。
6. 导出中可「暂停 / 继续 / 取消」；进度条与状态栏显示当前包、当前条目、累计字节与失败数。超过 TEX 上限的条目单独显示为**「超限 N」chip（不算失败）**；失败条目在错误区列出「路径 + 原始原因 + 一行可读建议」（权限、磁盘、路径过长、文件被占用、缺原生库/编码器、参数被拒、内存不足、图片损坏等）；错误区可拖动分栏、不会自动消失，可复制或导出 LOG/Markdown。普通导出不再写 `errors/*.log`，只有未捕获崩溃才记录。**快速模式**不转 TEX、只报包级进度。

---

## 构建

需要 **.NET 10 SDK**（Windows 上做 AOT 发布还需要 MSVC C++ 工具链 + Windows SDK）。

```powershell
dotnet build RePKG-Enhanced.slnx -c Release

dotnet test tests\RePKG.Tests\RePKG.Tests.csproj -c Release
dotnet test tests\RePKG.Tests.Shared\RePKG.Tests.Shared.csproj -c Release
dotnet test tests\RePKG.Tests.Cli\RePKG.Tests.Cli.csproj -c Release
dotnet test tests\RePKG.Tests.Gui\RePKG.Tests.Gui.csproj -c Release

# 大文件门禁：会产生 GB 级中间文件，建议 ≥10 GB 空闲磁盘
$env:REPKG_BIG_TESTS = '1'
$env:REPKG_BIG_TMP   = 'D:\tmp\repkg-bigfiles'
dotnet test tests\RePKG.Tests.BigFiles -c Release
```

当前测试规模（v5.1.0 工作树）：`RePKG.Tests.Shared` 383 + `RePKG.Tests` 56 + `RePKG.Tests.Cli` 38 + `RePKG.Tests.Gui` 142 + `RePKG.Tests.Muxing` 19 = **638 个单元/集成测试**，外加 2 个大文件门禁。这比 v5.0.0 正式版多 90 项：B1–B16 / O1–O8 源码审查修复补了 65 项（Shared +44、Gui +21），覆盖并发字节额度、全属性 Clone/往返、损坏 JSON、选中通知、净化路径、失败终态结算、真实语言切换、暂停/继续/取消等；Phase 0–3 重构又新增 25 项（Shared +11、Tests +11、Gui +3），覆盖包索引、预览单次开流、严格 TEX 元数据探测、解码预算/LZ4/DXT 错误码、取消响应与 TexErrorCode 中英文文案。详见 [源码审查修复验收记录](docs/12-v5.0.0-review-remediation.md) 与 [重构验收记录](docs/15-refactor-phase2.md)。

### 发布（Windows x64，NativeAOT）

```powershell
dotnet publish src\RePKG.Cli\RePKG.Cli.csproj -c Release -r win-x64 -o artifacts\cli
dotnet publish src\RePKG.Gui\RePKG.Gui.csproj -c Release -r win-x64 -o artifacts\gui
```

打 `v*` tag 会触发 [release.yml](.github/workflows/release.yml)：`windows-latest` 上 还原 → 编译 → 五套单测（含 `RePKG.Tests.Muxing`）→ AOT 发布 → 校验产物目录**恰好**有 5 个预期的 libav DLL → 把每个 exe 与这 5 个 DLL 打成 zip → 只上传两个 zip 与 `SHA256SUMS.txt` 到 Release（不再上传裸 exe）。

### 为什么不是 `PublishSingleFile`

`PublishAot` 与 `PublishSingleFile` 在 .NET 10 **无法共存**（[dotnet/runtime#117986](https://github.com/dotnet/runtime/discussions/117986)：原生 DLL 依旧躺在 exe 旁边），而 .NET 10 又取消了单文件应用在 exe 目录搜索原生库的行为。

所以本项目换了个路子：把 `libSkiaSharp.dll` / `libHarfBuzzSharp.dll` / `av_libglesv2.dll` 作为 `EmbeddedResource` **编进 exe**，启动时由 `NativeBootstrap` 解压到 `%LOCALAPPDATA%` 并 `NativeLibrary.Load` **预加载**；之后 SkiaSharp 的 `DllImport("libSkiaSharp")` 裸名加载会命中已加载模块，什么都不用改。5 个 libav DLL 则不同：`FFmpeg.AutoGen` 在运行时通过 P/Invoke 动态加载它们，无法内嵌，只能与 exe 同目录分发——只有 MP4 合成需要它们。

> 踩坑记录：MSBuild 里这个目标必须挂 `BeforeTargets="SplitResourcesByCulture"`。挂在 `PrepareResourceNames` 之前**已经太晚**——`SplitResourcesByCulture` 是它的依赖，会先把 `@(EmbeddedResource)` 快照走，资源被静默丢弃（现象：`repkg.dll` 只有 31 KB）。细节见 [docs/06-publish-and-ci.md](docs/06-publish-and-ci.md)。

---

## 项目结构

```
src/RePKG.Core         解析内核与不可变 TEX 元数据（net10.0，上游代码最小改动）
src/RePKG.Application  流式读取、TEX 解码、GIF 编码（net10.0）
src/RePKG.Shared       导出队列、原子写入、路径校验、JSONL 日志、资源清单、原生库引导
src/RePKG.Cli          命令行入口（repkg）
src/RePKG.Gui          Avalonia 桌面入口
build/                 MSBuild 片段（原生库内嵌）
docs/                  各阶段报告与决策记录（ADR）
tests/                 单元测试 + 大文件门禁 + CLI/GUI 集成测试
```

依赖方向：`Core ← Application ← Shared ← {Cli, Gui}`。入口层只做「装配 + 呈现」，**不允许**出现第二套条目循环、路径校验或落盘逻辑。

## 依赖

| 依赖 | 版本 | 许可 | 用途 |
|---|---|---|---|
| [K4os.Compression.LZ4](https://github.com/MiloszKrajewski/K4os.Compression.LZ4) | 1.3.8 | MIT | TEX 的 LZ4 解压 |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | 3.119.4 | MIT | 像素解码与 PNG 编码（与 Avalonia 后端同源） |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) | 12.1.4 | MIT | 跨平台 GUI |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | 8.4.2 | MIT | 源生成 MVVM（AOT 友好） |

DXT1/3/5 解码是原版 RePKG 自带的托管实现，没有引入额外原生依赖。所有依赖都是 OSI 认可的宽松许可。

---

## 注意事项与已知限制

1. **未做代码签名，Windows 可能提示 SmartScreen 拦截。**
   首次运行 exe 时可能看到「Windows 已保护你的电脑」。点 **「更多信息」→「仍要运行」** 即可；也可以右键 exe →「属性」→ 勾选「解除锁定」。这是未签名分发的正常现象，不是文件损坏。发布页提供只覆盖两个 zip 的 `SHA256SUMS.txt`，可用 `Get-FileHash <zip> -Algorithm SHA256` 或 `sha256sum -c SHA256SUMS.txt` 自行核对。
2. **首次启动会自解压原生库。**
   SkiaSharp / HarfBuzz / ANGLE 以资源形式内嵌在 exe 里，首次运行会解压到 `%LOCALAPPDATA%\RePKG-Enhanced\native\<版本>\`（CLI 约 11.6 MB，GUI 约 19 MB）。之后启动直接复用，没有额外开销。**升级版本会解压到新的版本目录，旧目录不会自动清理**，可手动删除。
3. **只提供 Windows x64 预编译产物。** 代码本身保持跨平台（`Core/Application/Shared` 与 GUI 都能在 Linux/macOS 上构建运行），但当前发布流水线只覆盖 Windows x64。
4. **TEX 转换需要整条读入内存，但上限可配。** 每条 TEX **默认上限 300 MB**，可用 `--tex-max-entry-mb`（CLI，32–8192 MB）或 GUI 的「单条 TEX 上限」（32–2048 MB）修改；判定在解压前按整条 TEX 的原始字节进行。超过上限**不再算失败**：改为原样导出 `.tex` 并计入「超限」（CLI 汇总行 `tex-limit=N`、JSON 的 `skippedTexLimit`、GUI 单独的超限 chip）。多 mipmap 累计超限、LZ4 数据畸形、解码内存预算（`min(1 GB, 可用物理内存/2)`）不足的条目也走同一条降级路径。超大条目仍可用 `--no-tex-convert` 走纯流式导出——那条路径内存恒定。
5. **动画 GIF 是有损的**：≤255 色 + 1 个透明索引（自研量化器的取舍）；只支持 raw mipmap 格式的 TEX，与上游行为一致。
6. **包内路径上限从 255 字节放宽到 1024 字节**（原版超长路径会被静默截断）。若你依赖「截断后仍能导出」的旧行为，会有差异。
7. **产物里会有 `.pdb`**：AOT 编译产生，不随 Release 分发（Release 只挂两个 zip 与校验和）。
8. **不支持**：云同步、在线工坊下载、pkg 的**写回/重打包**、`interactive` 交互模式。
9. **没有真实工坊样本做过端到端回归**：测试用的 pkg 是合成样本（含畸形/截断/路径穿越/超大条目等用例）。遇到具体包解析异常，欢迎带 `repkg info` 的输出提 issue。
10. **首次启动按系统语言选择，可能猜错。** 探测用的是 Windows 的界面语言（类 Unix 回退到 `LANG`）；猜错时在 GUI 的**设置 → 界面语言**下拉里改，或给 CLI 传 `--lang`——选择会被记住。
11. **更新检查是「首启一次 + 手动」。** 不下载也不安装任何东西：首次启动向 GitHub releases API 发一次 HTTPS 请求、写入完成标记并显示结果；可在设置页关闭自动检查。之后只有设置页「检查更新」按钮（或 `repkg --check-update`）才发请求；离线时只会提示连不上 GitHub。
12. **`settings.json` 默认是 exe 同目录的便携文件**（程序目录不可写时才回落到 `%APPDATA%\RePKG-Enhanced\`），保存语言、主题（`dark`/`light`）、默认选中、`includeMaterialJson`、解包 TEX 上限、预览上限、并发数、条目并行、复制缓冲区大小、PNG 等级、快速模式、转换质量（0–8）与尺寸策略（`conversionFrameFitMode`）/帧率/GIF 延时/每帧停留/循环数/输出目录、视频编码器、Windows 播放器兼容与预览画质模式，以及更新检查标记（`autoCheckUpdate`、`autoCheckUpdateDone`）。该文件是 **JSONC**：开头有说明、每个键都带注释，加载时允许注释与尾逗号，手改或写坏也不会让程序起不来。v8 schema 会把旧配置的 `light`/`system` 主题一次性迁回 `dark` 并写回新版本号。删掉该文件即恢复全部默认值（界面语言回到「跟随系统」，主题默认 `dark` = 石墨深廊）；新用户首启解包页显示「推荐」但不会把该档写进 `defaultSelection`。
13. **MP4 合成优先 H.264，兼容模式也不是万能保证。** 新合成的 MP4 用 H.264（`yuv420p`、BT.709 标记）编码，编码器有公开的回退链；MPEG-4 Part 2 只作最后兜底，profile 回退（如 High → Baseline）会在结果区提示。合成时源视频若本来就是 H.264 / MPEG-4 Part 2 仍然零转码直通。音频接受 `.ogg`/`.mp3`，AAC 输出 48 kHz 立体声。**Windows 播放器兼容模式**会额外把 `moov` 前置并固定 H.264 High/Baseline + AAC-LC；如果某个播放器仍然不认这个文件，请改用 VLC 或 MPC-BE——这不算缺陷。
14. **发布目录必须带 5 个 `av*.dll`**（`avcodec-63`、`avformat-63`、`avutil-61`、`swresample-7`、`swscale-10`，合计约 124 MB）。请与 exe 放在同一目录；缺失时 MP4 合成降级为「跳过」，其余功能不受影响。

## 特别鸣谢

- **[notscuffed/RePKG](https://github.com/notscuffed/RePKG)** —— 本项目的起点。pkg 格式、TEX 格式、DXT 解码、帧表解析等大量知识来自这个 MIT 项目；本项目对它的改动集中在「条目表 / 数据区分离」与「图像栈换 SkiaSharp」，其余尽量保持原样。原版许可证见 [LICENSE-RePKG](LICENSE-RePKG)。
- [Avalonia](https://github.com/AvaloniaUI/Avalonia)、[SkiaSharp](https://github.com/mono/SkiaSharp)、[K4os.Compression.LZ4](https://github.com/MiloszKrajewski/K4os.Compression.LZ4)、[CommunityToolkit](https://github.com/CommunityToolkit/dotnet) —— 撑起 GUI 与图像/压缩的底座。
- 以及所有逆向过 Wallpaper Engine 包格式、并把结论公开出来的人。

## 许可

[MIT](LICENSE)。逐文件改动点在源文件头部注释里标注「基于 notscuffed/RePKG (MIT) 二次修改」；决策与取舍记录在 [docs/DECISIONS.md](docs/DECISIONS.md)。

## 文档

| 文档 | 内容 |
|---|---|
| [阶段 0：事实核查与根因](docs/00-stage0-fact-check.md) | 原版缺陷逐行定位、发布策略选型的实测依据 |
| [阶段 1：目录与文件清单](docs/01-file-inventory.md) | 哪些文件原样保留、哪些修改、哪些新增 |
| [阶段 2：流式内核](docs/02-streaming-core.md) | 条目表/数据区分离、1 GiB & 2.2 GiB 门禁数据 |
| [阶段 3：Shared 层](docs/03-shared-layer.md) | 导出队列、原子写入、路径穿越防御、JSONL 日志 |
| [阶段 4：TEX 栈与 CLI](docs/04-cli-and-textures.md) | SkiaSharp 迁移、自研 GIF 编码器、CLI 语义 |
| [阶段 5：GUI 与清单](docs/05-gui.md) | Avalonia 12 界面、无头渲染测试、manifest |
| [阶段 6：发布与 CI](docs/06-publish-and-ci.md) | AOT 方案、内嵌 SkiaSharp/HarfBuzz/ANGLE、随包 5 个 libav DLL、Release 流水线 |
| [阶段 7：v2.0.0 —— 双语与更新检查](docs/07-i18n-and-updates.md) | 运行时切换语言、设置持久化、离线优先的更新检查 |
| [决策记录](docs/DECISIONS.md) | 40 条 ADR：每个"为什么不那样做" |

<details>
<summary>还有一条附记</summary>

4.1.0 的放大视图不只拿合成样本测过：一张来自 30 条目真实工坊包的 **5504×2752** 贴图（`materials/p43_3_ori_1.tex`，11.62 MiB）在放大约 2 倍后拖动、缩放依然跟手。仓库里没有打包这个包，也没有提交它的截图。

</details>
