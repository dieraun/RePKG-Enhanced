# 阶段 5 · RePKG.Gui（Avalonia 12）

状态：**待用户验收**
分支/提交：见本文件末尾「提交记录」
上游基线：`notscuffed/RePKG`（MIT，`8005eb2` 2025-03-12）
本阶段新增/修改的代码全部逐文件标注「基于 notscuffed/RePKG (MIT) 二次修改」。

---

## 1. 目标核对（阶段 5 说明书要求 → 实现）

| 要求 | 实现位置 | 证据 |
|---|---|---|
| 单/批量加载 pkg | `src\RePKG.Gui\ViewModels\MainWindowViewModel.cs:171` `LoadAsync`、`:163` `CollectPackages` | `MainWindowViewModelTests.LoadAsync_PopulatesPackagesAndEntries`、`LoadAsync_DeduplicatesAndSkipsCorruptPackages` |
| 拖拽导入 | `src\RePKG.Gui\Views\MainWindow.axaml:11` `DragDrop.AllowDrop="True"`、`Views\MainWindow.axaml.cs:29` `OnDrop` | `MainWindowTests.Drop_PackageFile_LoadsItThroughTheRealDragDropPath`（走真实 `RawDragEventType.Drop`） |
| 清单/条目列表 + 三态勾选 | `ViewModels\PackageViewModel.cs`（`bool? IsSelected`、`RefreshSelectionState`）、`EntryViewModel.cs` | `MainWindowViewModelTests.Selection_PropagatesBetweenPackageAndEntries` |
| 按图片/文本/视频分类筛选 | `ViewModels\EntryKind.cs`、`MainWindow.axaml:25` 筛选 ComboBox、VM `RefreshVisibleEntries` `:362` | `MainWindowViewModelTests.Filter_HidesEntriesOfOtherKinds`（5 类条目 × 5 个筛选档） |
| TEX/图片/文本/媒体预览 | `Services\PreviewService.cs`（.tex 按需解一级 mipmap→PNG；MP4 首帧、OGG/MP3 波形走 `RePKG.Muxing.MediaPreview`；文本 ≤64 KiB；其他二进制头 64 字节） | `MainWindowViewModelTests.Preview_*` / `MediaPreviewTests` |
| 自定义输出目录 | `MainWindow.axaml` 输出目录行 + VM `ChooseOutputAsync` | `MainWindowViewModelTests.AddFolderCommand_UsesDialogAndRecursionSetting` |
| 导出任务队列（与 CLI 同一实现） | `src\RePKG.Shared\Export\ExportQueue.cs`；GUI 只做 `entrySelector` 传入（VM `:483`） | `Export_WritesOnlySelectedEntriesIntoPerPackageFolder`、`Export_ConvertsTexAndWritesJson`；ADR-013/016 |
| 暂停 / 继续 / 取消 | VM `PauseCommand/ResumeCommand/CancelCommand` → `ExportQueue.Control` | `Cancel_StopsExportAndLeavesNoTemporaryFiles`（断言无 `.tmp` 残留） |
| 明暗主题跟随系统 | `src\RePKG.Gui\App.axaml` `RequestedThemeVariant="Default"` + `<FluentTheme/>` | `MainWindowTests.MainWindow_RendersBothThemeVariants`（截图见 `docs\images\`） |
| 导出日志 | `ExportQueue` 每包 `export-log.jsonl`（阶段 3 已实现，GUI 复用） | `ExtractsEntriesAndWritesLog`（CLI）、`WriteManifest_EmitsEntryTableJson`（Shared） |
| 资源清单 | `src\RePKG.Shared\Catalog\PackageManifest.cs`；CLI `--manifest`、GUI「写 manifest 清单」 | Shared/CLI/GUI 三处测试 |
| TEX 转 PNG/GIF | 阶段 4 的 `TexEntryConverter`（`IEntryConverter`）；GUI 勾选框 `ConvertTex` | `Export_ConvertsTexAndWritesJson` |
| 禁止冗余动画 / 云同步 / 臃肿依赖 | XAML 无 `Transition`/`Animation`；无云同步；唯一的启动联网是首启一次更新检查（可关） | `grep -i "transition\|animation"` 无命中；更新检查只在 `AboutWindowViewModel` |

---

## 2. 逐文件改动（本阶段）

**新增（`src\RePKG.Gui`，全部为本项目原创，未从上游复制）**

| 文件 | 职责 |
|---|---|
| `RePKG.Gui.csproj` | net10.0、`WinExe`、`IsAotCompatible`、`BuiltInComInteropSupport=false`、`AvaloniaUseCompiledBindingsByDefault=true` |
| `Program.cs` | `[STAThread] Main` → `BuildAvaloniaApp().StartWithClassicDesktopLifetime(args)` |
| `App.axaml` / `App.axaml.cs` | `RequestedThemeVariant="Default"`（跟随系统）+ Fluent 主题；组合根：MainWindow + `StorageDialogService` + `MainWindowViewModel` |
| `Services\IDialogService.cs` / `StorageDialogService.cs` | 文件/目录选择与「在文件管理器中显示」；真实现用 `IStorageProvider`，测试用 fake |
| `Services\PreviewService.cs` | 预览数据装配（文本截断、.tex→PNG 字节） |
| `ViewModels\ConvertModeViewModel.cs` / `ConvertItemViewModel.cs` | 独立转换模式：有序输入列表、拖拽排序、五个动作、质量/帧率/GIF 延时、具体错误 |
| `Views\ConvertModeView.axaml(.cs)` | 转换页布局与列表拖放（`DataTransfer` + `DragDrop.DoDragDropAsync`） |
| `ViewModels\MainWindowViewModel.cs` | 主窗口壳：四栏导航、语言、启动自检、全局异常；不再持有包列表或导出状态 |
| `ViewModels\PackageModeViewModel.cs` + `PreviewModeViewModel.cs` / `UnpackModeViewModel.cs` / `ConvertModeViewModel.cs` | 各模式独立状态：预览与解包各自维护包列表、选择、筛选与状态栏；解包额外持有导出队列、暂停/继续/取消、失败条目 |
| `ViewModels\PackageViewModel.cs` / `EntryViewModel.cs` | 包与条目的可观察模型（三态 `bool?`） |
| `ViewModels\EntryKind.cs` / `ByteSize.cs` | 分类与容量格式化 |
| `Views\MainWindow.axaml`（162 行）/ `MainWindow.axaml.cs` | 三栏布局 + 底栏三行；拖拽事件接 `DataTransfer.TryGetFiles()` |

**修改（Shared / CLI，为 GUI 复用而做的最小增量）**

| 文件 | 改动 |
|---|---|
| `src\RePKG.Shared\Export\ExportQueue.cs` | `EnqueueAsync`/`EnqueueManyAsync` 增 `Func<PackageEntry,bool>? entrySelector`（VM 传勾选集合，**GUI 不复制条目循环**）；`WriteManifest` 后置写 `manifest.json` |
| `src\RePKG.Shared\Export\ExportOptions.cs` | 新增 `WriteManifest`（默认 false） |
| `src\RePKG.Shared\Export\ConversionEngine.cs` | 新增：PNG 序列→JPG/GIF/MP4、MP4→有声、目录合成；复用 `Mp4Encoder`/`Mp4Composer`/`Mp4Composition` |
| `src\RePKG.Application\Texture\Gif\ImageFrameCodec.cs` | 新增：PNG/JPG 探测与解码、JPEG 写出、GIF 序列写出 |
| `src\RePKG.Shared\Settings\SettingsStore.cs` | `settings.json` 版本升到 7（v6→v7 是质量档 3 档改 9 档的语义迁移，`Migrate` 的 `case 6` 重映射旧下标；单纯新增键仍不升版本），新增转换质量/帧率/GIF 延时/输出目录/每帧停留/循环次数/视频编码器/Windows 播放器兼容模式/尺寸不一致策略 |
| `src\RePKG.Shared\Catalog\PackageManifest.cs` | 新增：清单 JSON 唯一实现，`info --json` 与 `extract --manifest` 共用 |
| `src\RePKG.Cli\Cli\{CliOptions,CliParser,HelpText}.cs`、`Commands\{ExtractCommand,InfoCommand}.cs` | `--manifest`；`InfoCommand` 改为调用 `PackageManifest.ToJson` |
| `Directory.Packages.props` | `Avalonia 12.1.4`、`Avalonia.Desktop`、`Avalonia.Themes.Fluent`、`CommunityToolkit.Mvvm 8.4.2`、`Avalonia.Headless.XUnit 12.1.4` |

**新增测试工程**

| 文件 | 内容 |
|---|---|
| `tests\RePKG.Tests.Gui\RePKG.Tests.Gui.csproj` | net10.0 Exe + xunit.v3 + `Avalonia.Headless.XUnit 12.1.4` |
| `tests\RePKG.Tests.Gui\TestAppBuilder.cs` | `UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseSkia()`（走真实 Skia 才能截图/解码） |
| `tests\RePKG.Tests.Gui\MainWindowViewModelTests.cs` | 覆盖加载/去重/坏包、筛选、三态勾选、导出（结构、TEX 转换、manifest）、暂停/取消、集合增删、目录对话框、预览树/上限/预算/媒体/二进制头、转换列表/错误/PNG→JPG |
| `tests\RePKG.Tests.Gui\LocalizationAndAboutTests.cs` | 覆盖中英键集合、语言切换、关于页版本/链接、第三方许可与 FFmpeg 源码、首启自动检查一次、关闭不联网、离线失败、开关持久化 |
| `tests\RePKG.Tests.Gui\MainWindowTests.cs` | 4 项（含 theory）：窗口渲染、明暗两套主题截图、真实拖拽事件路径 |

---

## 3. 编译与测试命令（实测）

```powershell
cd D:\BetterRePKG

# 1) 全量编译
dotnet build RePKG-Enhanced.slnx -c Release
# → Build succeeded. 5 Warning(s)（仅测试项目 xUnit1051），0 Error(s)，约 1m22s

# 2) GUI 无头测试（含真实 Skia 渲染与截图）
dotnet test tests\RePKG.Tests.Gui -c Release
# → Passed! Failed: 0, Passed: 15, Total: 15, Duration: 19 s

# 3) 其余三套（回归）
dotnet test tests\RePKG.Tests        -c Release   # → Passed: 40
dotnet test tests\RePKG.Tests.Shared -c Release   # → Passed: 63
dotnet test tests\RePKG.Tests.Cli    -c Release   # → Passed: 13

# 4) 大文件门禁（重跑，确认 GUI 阶段没碰坏流式内核）
$env:REPKG_BIG_TESTS=1; $env:REPKG_BIG_TMP='D:\BetterRePKG\.bigtmp'
dotnet test tests\RePKG.Tests.BigFiles -c Release
# → Passed: 2（1 GiB 单条目 + 2.2 GiB 包，分配增量 1.0 MiB）

# 5) 真实 GUI 冒烟（人工）
dotnet run --project src\RePKG.Gui -c Release
```

实测汇总（2026-10-31）：

| 套件 | 结果 |
|---|---|
| `RePKG.Tests` | 40 passed |
| `RePKG.Tests.Shared` | 63 passed |
| `RePKG.Tests.Cli` | 13 passed |
| `RePKG.Tests.Gui` | 15 passed |
| `RePKG.Tests.BigFiles`（门禁） | 2 passed，3 m 35 s |
| 合计 | **133 passed / 0 failed** |

截图产物（由无头测试真实渲染，非手绘 moke，随仓库提交在 `docs\images\`）：

![浅色主题主窗口](images/main-window-light.png)

![深色主题主窗口](images/main-window-dark.png)

- `docs\images\main-window-light.png`（1200×780）
- `docs\images\main-window-dark.png`（1200×780）

---

## 4. 验收点对照

| # | 验收点 | 结果 |
|---|---|---|
| 1 | 单/批量加载 pkg，清单可读 | ✅ 单元测试 + 截图（「1 个包 / 5 个条目 / 145 B」） |
| 2 | 三态勾选（全选/半选/全不选）双向传播 | ✅ `Selection_PropagatesBetweenPackageAndEntries` |
| 3 | 筛选（全部/图片/文本/视频/其它） | ✅ `Filter_HidesEntriesOfOtherKinds` |
| 4 | 预览（TEX→PNG、文本、MP4 首帧、OGG/MP3 波形、二进制头） | ✅ `Preview_ShowsTextAndImage` / `MediaPreviewTests` |
| 5 | 导出走 CLI 同一 `ExportQueue`，逐条目勾选生效 | ✅ `Export_WritesOnlySelectedEntriesIntoPerPackageFolder`；`ExportQueueTests` 共用实现 |
| 6 | 暂停/取消在条目边界生效，无 `.tmp` 残留 | ✅ `Cancel_StopsExportAndLeavesNoTemporaryFiles` |
| 7 | 拖拽导入 | ✅ `Drop_PackageFile_LoadsItThroughTheRealDragDropPath` |
| 8 | 明暗主题跟随系统 | ✅ `main-window-{light,dark}.png`，亮度断言 |
| 9 | 输出目录可自定义 + 打开 | ✅ `ChooseOutputAsync` / `RevealOutput` |
| 10 | 无动画、无云同步、依赖最小 | ✅ XAML 无动画；新增依赖仅 Avalonia 栈 + CommunityToolkit.Mvvm（源生成，AOT 友好） |
| 11 | 预览文件树：`materials/`、`sounds/` 置顶展开，不伪造空目录 | ✅ `PreviewTree_PinsMaterialsAndSounds_AndFiltersByNode` / `PreviewTree_DoesNotFabricateMaterialsOrSounds` |
| 12 | TEX 按需单级 mipmap，超限降级并标注当前级 | ✅ `Preview_TexOverLimit_DowngradesToSmallerMipmap` |
| 13 | 预览解码预算（512 MB）超限只显示信息 | ✅ `Preview_TexOverDecodeBudget_ShowsBudgetNote` |
| 14 | 非 TEX 图片超预览上限只显示信息 | ✅ `Preview_NonTexOverLimit_ShowsInfoWithoutBitmap` |
| 15 | 其他条目显示头 64 字节 | ✅ `Preview_Binary_ShowsFirst64Bytes` |
| 16 | 关于页列出第三方组件与 FFmpeg LGPL 源码入口 | ✅ `About_ListsThirdPartyLicensesAndFfmpegSource` |
| 17 | 首启自动检查一次，之后不重复；关闭后启动不联网 | ✅ `AutoCheck_RunsOnceAndPersistsDoneMarker` / `AutoCheck_WhenDisabled_DoesNotConnect` / `AutoCheckCheckbox_PersistsChoice` |
| 18 | 离线首启检查显示可读失败，不阻塞、不挂起 | ✅ `AutoCheck_Offline_ShowsFailureWithoutHanging` |
| 19 | 卡片/标题/间距/细进度条/禁用态统一，不硬编码颜色 | ✅ `App.axaml` 资源与样式；关于页两种入口共用 |

---

## 5. 本阶段修掉的问题（都是真问题，不是测试凑数）

1. **取消后状态文案错误**：`ExportSummary.IsSuccess` 只看 `Failed == 0`，于是「取消了 24 个条目」被显示成「导出完成：0 个文件」。→ VM 先把 `Canceled > 0` 单独分支出来（`ViewModels\MainWindowViewModel.cs:487` 附近），文案改为「已取消：成功/跳过/失败/取消（已完成的条目已保留）」。
2. **Avalonia 12 拖拽 API 迁移**：`DragEventArgs.Data` + `DataFormats.Files` 在 12 已移除（`CS0619`）。→ 改用 `e.DataTransfer.TryGetFiles()`（`IDataTransfer` 扩展方法），`DataTransferItem.CreateFile` 用于测试侧构造。
3. **`Application` 命名冲突**：本项目命名空间 `RePKG.Application` 会遮蔽 `Avalonia.Application`，`App : Application` 报 `CS0118`。→ 显式写 `Avalonia.Application`。
4. **布局被裁切**：首版底栏用 `WrapPanel ItemHeight="34"`，「并发」被挤到第二行并截断（截图可见）。→ 重建工具栏/底栏为三行结构，截图复核通过。
5. **`ExportQueue` 日志句柄泄漏**（阶段 3 发现、本阶段复用路径再次覆盖）：`_sharedLogs` 未随队列释放 → 测试里 `export-log.jsonl` 被占用。→ `DisposeAsync` 统一关闭。

---

## 6. 已知限制

1. **视频预览只解首帧**（不内嵌播放器）：MP4 显示首帧、时长、分辨率与编码；不播放、不拖动、不读整段码流；界面不提供「用系统播放器打开」，需要播放请自行用播放器打开导出文件。
2. **大包清单加载是全量元数据**：`PackageFileSource.Open` 会读完整条目表（只读元数据，不碰数据区）。10 万条目级别的包会占用可观内存（每条 ≈ 100 B 级）；阶段 0 已确认这是可接受口径，未做分页。
3. **预览是 fire-and-forget**：快速连点条目时只保留最后一次结果（VM 用 token 丢弃过期结果），预览无进度条。
4. **导出并发默认 2，上限 `max(1, ProcessorCount/2)`**：GUI 的并发 NumericUpDown 由 `ConcurrencyMax` 封顶，`settings.json` 载入时取值被夹到 `[1, ProcessorCount]`；CLI 的 `--concurrency` 不受此限。默认 2 而非 CPU 数，是因为并发写同一块磁盘时收益很快变负。**条目并行**是包内并发，默认 1（关闭）、上限 4，不足 4 核时队列自动按 1 运行；在途字节预算 512 MiB，避免同时解多个大 TEX。
5. **`manifest.json` 写失败只记警告**：不把 job 判失败（清单是「包内容快照」，不是导出产物），因此失败时用户只会在日志里看到 `manifest.failed`。
6. **无头测试不能替代真机**：Linux/macOS 的字体、窗口装饰、文件管理器「显示」行为未在本机验证（阶段 6 由 CI 覆盖构建，交互仍需人工）。
7. **AOT 与 GUI**：`IsAotCompatible=true` 且阶段 0 的探针已证明 Avalonia 12 + SkiaSharp 可 AOT 发布，但**完整 GUI 的 AOT 发布要到阶段 6 才实跑**（本阶段只保证 `dotnet build` 与无头测试）。

---

## 7. 3.0 增强（GUI 控件与交互）

v3.0.0 在导出面板与条目列表上新增：

| 位置 | 控件 | 行为 |
|---|---|---|
| 导航 | **预览 / 解包 / 转换 / 环境检测** 四个标签页（「关于」移到顶部菜单，只保留一个入口） | 预览与解包各自持有 `PackageModeViewModel`，切换标签页不清空另一模式的选择与进度；导出只存在于解包页 |
| 转换 · 输入列表 | 添加图片/视频/音频、移除、上移/下移、清空、拖拽排序 | 顺序即帧顺序，条目显示序号；PNG/JPG 归图片，MP4 归视频，OGG/MP3 归音频；目录、缺失文件与未知后缀进入错误区 |
| 转换 · 输出 | 输出目录、质量九档、尺寸不一致策略、帧率、GIF 延时 | 质量九档（最低/极低/低/中等偏下/均衡/中等偏上/高/极高/最高，默认均衡；H.264 档内码率 1–16 Mbps，MPEG-4 兜底 qscale 1–18），只影响转换模式，帧率 1–120（默认 30，只用于从动画解出的连续帧），GIF 延时 20–500 ms（默认 100），每帧停留 20–10000 ms（默认 1000，图片序列按它会话时长），循环次数 1–10（默认 1）；连同输出目录共六项写入 `settings.json`。产物按批次落在独立子目录：`<首图名去尾部序号>-frames-<格式>/`（jpg/gif/mp4 分开）、`<视频名>-audio/`、`<目录名>-compose/`；同名目录里只有本程序产物时复用并覆盖，混入其它文件才追加 ` (2)` |
| 转换 · MP4 色彩 | 图片序列合成 MP4 的着色 | 图片帧是 RGBA，编码前换序成 BGRA 再交给编码器；容器写 BT.709 色彩标记（`color_primaries`/`color_trc`/`colorspace`=bt709、`color_range`=tv），缩放矩阵与标记一致（sRGB 全范围→BT.709 limited），避免导出视频色偏 |
| 转换 · 动作 | PNG→JPG / PNG→GIF / PNG→MP4 / MP4→有声 / 目录合成 | JPG 从 `<批次>-frames-jpg/0001.jpg` 起；GIF 为 `<批次>-frames-gif/source.gif`；MP4 为 `<批次>-frames-mp4/source.mp4`；有声为 `<原文件名>-audio.mp4` 且绝不覆盖输入；目录合成输出 `<目录名>.mp4`。GIF/MP4 每批只产一个文件 |
| 转换 · 兼容模式 | Windows 播放器兼容开关（默认关） | 打开前弹确认框（默认焦点「否」，Esc=否；选否开关回弹且不写 `settings.json`）；开启后强制 H.264（不支持时回退 Baseline 并在结果区提示）、`yuv420p`、BT.709 色彩标记、AAC-LC 48 kHz、moov 前置（faststart），结果区顶部显示「已启用兼容模式 · Windows 播放器优先」；关闭立即持久化，默认关闭路径与旧版完全一致。关于页信息卡显示当前开关状态。开关的 `OnContent`/`OffContent` 均为空，Fluent 主题不会渲染 `On`/`Off` 前缀；Windows 自带 Media Player 仍可能拒绝播放，验收只认 VLC / MPC-BE 等通用播放器（作者已决定封存该功能，不再迭代） |
| 转换 · 错误区 | 具体到文件的失败原因 | 尺寸不一致指出两个文件及尺寸、0 帧、非图片、文件名重复、缺音频、输出会覆盖输入分别报错；不静默缩放 |
| 解包 · 导出选项 | **默认选中**下拉 | `DefaultSelectionOptions`：全部 / 成品媒体（MP4/图片/TEX）/ 推荐（媒体 + 音频）/ 文本 / 音频 / 其它 / 不选，对应 `DefaultSelectionMode`。只有用户操作该控件才写回 `settings.json` 的 `defaultSelection`；`settings.json` 不存在的新用户首启显示「推荐」但不写回；旧值 `media` 解析为「推荐」，新「成品媒体」写 `media-only` |
| 导出选项 | **随贴图导出材质 JSON** 勾选 | 写入 `includeMaterialJson`；打开后 `materials/**/*.json` 也默认勾选 |
| 导出选项 | **快速模式** 勾选（提示文案 `gui.fastMode.hint`） | `FastMode`：不注入 `TexEntryConverter`，只报包级进度；与「TEX 转 PNG·GIF」互斥 |
| 解包 · 输出目录 | 每包一个子目录 | `<输出根>/<包名>`（`-n` 用 `project.json` 的 title）；同名目录已存在且不是同一个包时弹窗「覆盖 / 新建文件夹 / 取消」，选取消则该包跳过并进错误区（不抛异常）；同一次运行里放进多个包，目录当场占位，第二个起自动拿 ` (2)`、` (3)`，不会与之合流也不弹窗；目录内写 `.repkg-package.json` 指纹（含来源包绝对路径）供下次复用。GUI 不提供 `-s/--singledir` 平铺开关 |
| 解包 · 错误区 | **失败条目**（路径 + 原因 + 一行可读解释） | `ExportJobResult.FailedEntries` 累积到 `UnpackModeViewModel.FailedEntries`；**不再自动写 `errors/*.log`**（GUI 已重构错误输出），错误区不自动消失，可复制/导出 LOG/Markdown |
| 性能分组 | **并发度** NumericUpDown | 1 .. `ConcurrencyMax = max(1, ProcessorCount/2)`，默认 2；写回 `concurrency` |
| 性能分组 | **条目并行** NumericUpDown | 1–4，默认 1（关闭）；写回 `entryConcurrency`；不足 4 核时队列强制 1，在途字节预算 512 MiB |
| 预览 · 底栏 | **预览上限（MB）** NumericUpDown + **预览画质** ComboBox | 上限 32–2048，默认 300，写回 `previewMaxMegabytes`；与解包上限独立；对**所有条目**生效（非 TEX 先比 `entry.Length`，TEX 按所选 mipmap 存储字节 + 512 MB 解码预算）。画质四档（下拉顺序）：自适应（按预览区挑装得下的最大级别，且不比中质量更糊；显示上按窗口等比适配）/ 高质量（默认，选最大可用 mipmap）/ 中质量（中间级别，非 TEX 最长边按预览区 2 倍）/ 超快速（最小级别，非 TEX 最长边按预览区），写回 `previewQualityMode`（`high`/`auto`/`medium`/`fast`，非法值兜底 `high`），切换后重载当前预览 |
| 预览 · 视频贴图 | `.tex` 里嵌 MP4 的贴图 | 条目类型判为「视频」，但预览仍走 TEX 分支：从容器取内嵌 MP4 字节解首帧做封面；直接喂整个 TEX 给 libav 会得到 `AVERROR_INVALIDDATA`（-1094995529）|
| 预览 · 文件树 | 包列表右侧的目录树 | 只由真实条目前缀生成；`materials/`、`sounds/` 存在时置顶并展开，不存在不伪造；选中节点过滤条目 |
| 预览 · 信息栏 | 条目/包信息 | 条目=大小、包内偏移、类型；包=大小、作者、包文件修改时间；不显示原始字节数 |
| 预览 · 媒体 | MP4 首帧 / OGG·MP3 波形 | 进程内 libav 读头部与必要帧；首帧 BGRA→PNG，波形 200 bin；原生库缺失显示「原生库未加载」而非抛栈；点击图片/首帧弹出可滚动放大窗口（Esc 关闭），左下角提示拖动/滚轮/双击，右上角「上一张 / 下一张」只在同筛选的图片条目间切换（←/→ 同效，边界禁用），不改动预览数据 |
| 关于 · 配置文件 | 显示 `settings.json` 实际路径 + 「打开配置文件」 | 用系统默认程序打开（不存在就先按当前设置写一份）；文件里每个键上方都有一行中文注释，删键回落默认值；设置文件是 JSONC（`//` 注释 + 尾逗号宽容），加载时跳过注释 |
| 错误区 · 可读原因 | 原始报错后追加「→ 人话」 | `RePKG.Shared.Diagnostics.ErrorExplainer` 归类权限/磁盘满/路径过长/找不到/被占用/缺 FFmpeg 原生库/缺编码器/FFmpeg 参数/内存不足/图片损坏十类，文案中英双语（`gui.why.*`） |
| 环境检测 · 表格 | 三列：组件 / 状态（只有 ✓ 或 ✗）/ 官方仓库（可点开浏览器） | Avalonia / CommunityToolkit.Mvvm / SkiaSharp（含 `libSkiaSharp` 原生可用性）/ K4os.Compression.LZ4 / FFmpeg.AutoGen / FFmpeg 共享库 / Inter / Noto Sans CJK SC / Maple Mono CN；探测在后台线程跑，字体行回 UI 线程查；链接一律是仓库主页，不是下载页 |
| 转换 · 配置检测 | 「配置检测」按钮 → 只读小窗口 | 自动读 CPU / 逻辑核数 / 物理内存 / 显卡与显存 / 输出盘剩余，给出建议档位与理由；检测明细默认折叠可展开；**只建议、不改变用户所选档位**；窗口默认 520×460，可缩放 |
| 转换 · 尺寸不一致 | 「尺寸不一致时」下拉：等比缩放+补黑边（默认）/ 等比缩放+裁剪填满 / 停止并报错 | 画布取第一张图尺寸；补边与裁剪各写一条汇总提示（不一致张数、首图、画布尺寸），报错档逐条列出不一致的帧 |
| 错误输出（转换/解包） | 上沿 8px 拖拽条 + 可调高度面板 + 只读文本框 + 复制全部 / 导出 LOG / 导出 Markdown | 面板高度 80 到「窗口高 − 160」，窗口缩小时自动夹紧；拖拽期间捕获指针，鼠标快拖也不会脱手；导出文本带时间、版本、环境与上下文 |
| 关于（菜单入口）· 更新检查 | 「启动时自动检查更新」勾选 | 默认开；首启（或标记未写入时）只检查一次，先写 `autoCheckUpdateDone` 再请求；关闭后启动不联网；手动按钮始终可用 |
| 全局样式 | 卡片 / 标题 / 间距 / 细进度条 / 禁用态 | `App.axaml` 的 `GapSmall/Medium/Large`、`Border.card`、`TextBlock.sectionTitle`、4 px 进度条、0.45 禁用透明度；全部使用主题动态资源 |
| 性能分组 | **单条 TEX 上限（MB）** NumericUpDown | 32–2048，默认 300，写回 `texMaxEntryMegabytes`；大值时有内存提示文案（`gui.texLimit.memoryWarning`） |
| 性能分组 | **PNG 等级** ComboBox | 1 / 6 / 9，默认 1 |
| 状态区 | **「超限 N」chip** | `HasSkippedTexLimit`，琥珀色（#C9A227），**不计入失败** |
| 状态区 | **失败 toast** | 导出失败改为非模态 toast，不再弹模态对话框 |
| 条目列表 | **全选 / 全不选 / 反选** | 只作用于**当前筛选下可见**的条目；包级三态框 = 全选 / 全不选 |
| 布局 | 左右栏宽度持久化 | `PackagePaneWidth`（默认 280）/ `PreviewPaneWidth`（默认 340）随窗口关闭写回 `settings.json`；中栏（条目栏）宽度的键已存在但**尚未接线** |

- 导出选项构造：`SetTexMaxMegabytes(TexMaxMegabytes, TexLimits.GuiMaximumMegabytes)` 归一化上限；`converter = ConvertTex && !FastMode ? new TexEntryConverter() : null`；汇总后 `SkippedTexLimit = summary.SkippedTexLimit`。
- 新增本地化键：`gui.export.skippedTexLimit`（「超限 {0}」/「{0} over limit」）、`gui.texLimit.memoryWarning`、`gui.fastMode.hint`、`gui.defaultSelection.{media,all,none}`；中英两本字典的键集合与占位符必须一致（见 ADR-022）。

## 8. 决策记录（本阶段新增 ADR，详见 `docs\DECISIONS.md`）

- **ADR-016**：GUI 通过 `ExportQueue.EnqueueAsync(entrySelector:)` 复用导出内核，不在 GUI 里写条目循环。理由：功能规范要求「CLI 与 GUI 共用同一流式内核与导出队列」，selector 是唯一需要的差异点（勾选集合）。
- **ADR-017**：`manifest.json` 归 `RePKG.Shared/Catalog`，CLI 与 GUI 共用。理由：清单是包的属性，不是导出器的属性；两处各写一份必然格式漂移（`info --json` 与 `extract --manifest` 必须同构）。
- **ADR-018**：Avalonia 12 拖拽迁移到 `IDataTransfer`/`DataFormat`（`DataFormats` 已废弃）；测试用 `RawDragEventType.Drop` 走真实事件链而不是直接调 VM。
- **ADR-025 / 026 / 027 / 029 / 030**：3.0 的默认选中规则、TEX 上限与超限降级、PNG 等级与分段计时、快速模式、MP4 混流（详见 `docs\DECISIONS.md`）。
- **ADR-031**：四栏导航、六档默认选中（旧 `media` → 推荐、新成品媒体 `media-only`）、新用户推荐不落盘、预览/解包双上限独立、错误报告写入器与 GUI/CLI 异常钩子。**推翻 ADR-025 的默认选中部分。**
- **ADR-032**：预览文件树、按需单级 mipmap、512 MB 解码预算、MP4 首帧/OGG·MP3 波形与 64 字节二进制头；不引入播放器，预览上限对所有条目生效。
- **ADR-033 / 034**：合成内核统一 GUI/CLI（mp3、无声、白名单+转码）与队列取消结算/条目并行。
- **ADR-035**：转换模式独立于 pkg；有序 PNG/MP4/音频输入，五个动作复用 `Mp4Encoder`/`Mp4Composer`/`GifWriter`；GIF/MP4 每批一个文件，MP4→有声绝不覆盖输入。
- **ADR-039**：质量档 3 → 9 视为设置语义变化，`settings.json` 升到 7 并重映射旧下标（0 高→6、1 中→4、2 低→2）。
- **ADR-040**：`settings.json` 改为带中文注释的 JSONC，加载跳过注释与尾逗号；不再为导出失败自动写 `errors/*.log`。
- **ADR-036**：首启一次自动更新检查（`autoCheckUpdate` + `autoCheckUpdateDone`，版本 6）、关于页第三方许可与 FFmpeg LGPL 源码入口、基础视觉规范；推翻 ADR-024 的「绝不启动时调用」部分。

---

## 9. 阶段 6 计划（下一步）

1. `docs\06-release.md`：三平台产物形态（Win/Linux 单文件 + macOS `.app`）与阶段 0 的 B′ 方案一致。
2. `build\publish.ps1`：`win-x64`/`linux-x64`/`linux-arm64`/`osx-x64`/`osx-arm64` 的 `PublishAot` + 原生库自解压引导（`NativeBootstrap`）。
3. GitHub Actions：三平台矩阵构建 + 产物上传 + `REPKG_BIG_TESTS` 冒烟（小尺寸版本，避免 CI 磁盘爆掉）。
4. 发布前检查：`LICENSE`/`LICENSE-RePKG`/`THIRD-PARTY-NOTICES.txt` 齐全，逐文件版权标注齐全。

---

## 提交记录

- 本阶段代码与测试：见仓库 git 历史中 `stage5:` 提交（`docs\05-gui.md` 与代码同批提交）。
