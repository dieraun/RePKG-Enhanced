# 决策记录（ADR）

格式：编号 · 决策 · 理由 · 影响面 · 状态。日期用本地时区（America/La_Paz）。

---

## ADR-001 项目形态：独立新仓库，基于 RePKG 最小改动
- **决策**：`D:\BetterRePKG` 独立 Git 仓库，MIT，基线 `notscuffed/RePKG@8005eb2`。原版文件保留在 `src/` 下并保留原 header，改动文件额外加"二次修改"说明。
- **理由**：用户要求与本机其它项目隔离；上游 MIT 且停更，fork 后独立演进成本最低。
- **状态**：已定（阶段 0）。

## ADR-002 根因修复：条目表与数据区彻底分离
- **决策**：`PackageReader` 只读条目表（`FullPath/Offset/Length/Type`），删除 `PopulateEntriesWithData`；条目数据经 `PackageEntryStream` 按需 seek 后分块复制。
- **理由**：根因即 `PackageReader.cs:54-61` 的 `entry.Bytes = reader.ReadBytes(entry.Length)`，提取单条也要载入整包。
- **影响**：`PackageEntry.Bytes` 不再被解析流程填充；所有消费方改走 `PackageFileSource`。
- **状态**：已定（阶段 0）。

## ADR-003 偏移宽度：uint32 语义 + `long` 内部类型
- **决策**：`PackageEntry.Offset/Length` 由 `int` 改 `long`；读写按 `uint32` 解释。
- **理由**：原版 `int` 把可用数据区限制在 2 GiB 以内；用户要求支持 ≥2 GB 总数据量且不引入新格式。
- **影响**：破坏 Core 公开 API（本项目新仓库可接受）；`PackageWriter` 写回 `(uint)`。
- **状态**：已定（阶段 0，Q2）；阶段 1 记为 D2，已确认。

## ADR-004 TFM：Core 保持 netstandard2.0，其余 net10.0
- **决策**：`RePKG.Core` = netstandard2.0；`RePKG.Application`/`Shared`/`Cli`/`Gui`/测试 = net10.0。
- **理由**：Application 需要 `Span<byte>`、`BinaryPrimitives`、`NativeLibrary`、AOT 注解；Shared 需要 `NativeLibrary.SetDllImportResolver` 与 `System.Threading.Channels`。Core 是纯模型，无需上移。
- **影响**：Application 不再是 netstandard2.0 库（不再能被 .NET Framework 消费）——本项目无此需求。
- **状态**：阶段 1 记为 D1，已确认。

## ADR-005 图像栈：SkiaSharp 取代 ImageSharp
- **决策**：SkiaSharp 3.119.4（MIT），删除 `Texture/Helpers/RG88.cs` 的像素路径（改手工展开灰度/透明度）。
- **理由**：① 2.1.13 虽为 Apache-2.0（与 MIT 兼容），但 2.x 无 trim/AOT 注解；② 纯增载荷；③ 动画 GIF 必须物化全部帧；④ 2.1.13 是 2.x 末代。SkiaSharp 已被 Avalonia 依赖，AOT 实测 0 warning。
- **影响**：TEX→PNG/GIF 全链路重写；GIF 编码需自研（SkiaSharp `Encode(Gif)` 不可用，issue #1130）。
- **状态**：已定（阶段 0，Q8/Q10）。

## ADR-006 发布形态：平台差异化
- **决策**：Win/Linux = 单文件 AOT + 原生库内嵌首启解压；macOS = `.app` 包。
- **理由**：SDK 不支持 AOT + 单文件共存（dotnet/runtime#117986），去掉 `PublishAot` 才真单文件；macOS 本身要求 bundle 形态。
- **影响**：新增 `RePKG.Shared/Native/NativeBootstrap.cs`；首次启动有解压开销。
- **状态**：已定（阶段 0，Q1′）。

## ADR-007 批量导出：单一队列、有界、失败隔离
- **决策**：`RePKG.Shared/Export/ExportQueue` 为 CLI 与 GUI 的唯一导出通道；并发上限默认 2、队列上限 64；单条目失败记日志并继续；取消在条目边界生效、保留已完成。
- **理由**：用户硬约束（§四）；避免 GUI/CLI 各写一套循环导致口径漂移。
- **影响**：Cli/Gui 只能做"装配 + 呈现"，不得包含条目循环。
- **状态**：已定（阶段 0/1）。

## ADR-008 大文件测试口径
- **决策**：门禁断言用 `GC.GetTotalAllocatedBytes(precise: true)` 的增量；工作集仅作辅助。测试默认 `Skip`，`REPKG_BIG_TESTS=1` 启用。
- **理由**：本机 7.9 GB 内存，工作集受 OS 缓存与 GC 策略干扰，无法稳定断言。
- **状态**：已定（阶段 0，Q3/Q11）。

## ADR-009 取消 `PackageTable` / `IPackageTableReader` 抽象
- **决策**：`PackageReader.ReadFrom` 继续返回 `Core.Package.Package`，数据区起点由 `stream.Position` 直接给出；不引入额外的"表对象 + 读表接口"。
- **理由**：该抽象只是把已有对象再包一层，对"数据区不经内存"这一目标没有任何贡献，却新增 2 个公共类型与一层间接。真正的流式要求由 `PackageFileSource`（持句柄 + 偏移）满足。
- **影响**：阶段 1 清单中 `Package/PackageTable.cs`、`IPackageTableReader.cs` 两项不再创建。
- **状态**：已定（阶段 2，已确认）。

## ADR-010 分块复制只保留一处实现
- **决策**：分块 `Read/Write` 循环只存在于 `Application/Package/EntryExtractor.cs`；原计划放入 `Shared/IO/StreamPump.cs` 的实现**在阶段 2 不创建**。
- **理由**：阶段 1 自查规则"不得有第二处复制循环"要求唯一实现；提前在 `Shared` 建 `StreamPump` 会造成 Application 与 Shared 两份近似代码。等阶段 3 出现第二个真实调用点（原子写入落盘）时再抽公共件，并让 `EntryExtractor` 委托过去。
- **影响**：阶段 3 若抽出 `StreamPump`，`EntryExtractor.CopyStream` 改为转发，签名不变。
- **状态**：已定（阶段 2，已确认）。

## ADR-011 阶段 3 未抽 `StreamPump`、未建 `PackageCatalog`
- **决策**：阶段 3 结束时，分块复制仍只存在于 `Application/Package/EntryExtractor.cs`；`Shared/IO/StreamPump.cs` 与 `Shared/Catalog/PackageCatalog.cs` 均不创建。
- **理由**：`EntryExtractor.CopyEntry` 已经接收任意 `Stream` 目标（`AtomicFileWriter.Stream` 就是普通 `FileStream`），没有出现"第二处复制循环"，此时抽 `StreamPump` 只会多一层转发；`PackageCatalog`（批量清单/预览）在阶段 3 没有任何消费者，等 `RePKG.Cli` 的目录枚举与 GUI 的批量列表落地后，按真实需求一次性设计。
- **影响**：阶段 1 清单中 `Shared/IO/StreamPump.cs`、`Shared/Catalog/PackageCatalog.cs` 标注为"未建"；若阶段 4/5 出现第二调用点或真实清单需求，再引入并更新本 ADR。
- **状态**：已定（阶段 3）。

## ADR-012 导出日志句柄由队列统一关闭
- **决策**：`ExportQueue.DisposeAsync` 在 worker 全部结束后，逐个 `Dispose()` `_sharedLogs` 里的 `JsonlExportLog` 并清空字典，然后才 `Dispose()` 构造注入的 `IExportLog`。
- **理由**：按输出目录共享的日志（`append: true`，避免 GUI 连续导出互相截断）此前只在 `ExportQueue` 生命周期内有效，但 `DisposeAsync` 漏关，导致 `export-log.jsonl` 被本进程独占、外部工具读不到；这属于资源泄漏而非测试假象。
- **影响**：日志在 `ExportQueue` 释放后即可被读取；GUI 若需导出后立即展示日志，只需先 `DisposeAsync` 队列（阶段 5 用法）。
- **状态**：已定（阶段 3）。

## ADR-013 TEX 转换以 `IEntryConverter` 注入 `ExportQueue`
- **决策**：`ExportQueue(ExportOptions, IExportLog?, IEntryConverter?)`；TEX → png/gif/mp4/json 的转换由 `Shared/Export/TexEntryConverter.cs` 实现，作为第三个构造参数注入。CLI 与将来的 GUI 用同一组合。
- **理由**：用户硬约束「CLI 与 GUI 共用同一导出队列，不得各写一套循环」。若把转换写在 `ExtractCommand` 里，GUI 必然复制一遍；若写死在队列里，`--no-tex-convert` 与将来的其他转换器又要加开关。
- **影响**：跳过判定的责任被切开——非转换条目由队列用 `File.Exists` 判；转换条目的真实目标扩展名要解析 TEX 头才知道，由转换器返回 `ConversionResult.Skip`。队列里因此多一个 `convertible` 分支，但条目循环仍只有一处。
- **状态**：已定（阶段 4）。

## ADR-014 GIF 编码器自研，逐帧不物化
- **决策**：`Texture/Gif/{GifWriter,ColorQuantizer,GifFrameEnumerator}.cs` 自研 GIF89a 编码（LZW + 中位切分量化 + 每帧局部位图色表），逐帧合成、写盘、释放。
- **理由**：SkiaSharp 的 `SKImage.Encode(SKEncodedImageFormat.Gif)` 在 3.119.4 返回 null（上游 issue #1130），ImageSharp 的 `GifEncoder` 要求全部帧同时在内存（帧数 × W × H × 4）。用户 Q8 选择 G1（自研）。
- **影响**：GIF 输出有损（≤255 色 + 1 透明索引）；只支持 raw mipmap 格式（与原版一致）。正确性由 `GifEncodingTests` 用 **SKCodec 独立解码**回读像素与帧延迟来保证，而不是自己验自己。LZW 码长增长规则经该测试确认（`nextCode > (1 << codeSize)` 即可，不需要 `>=` 变体）。
- **状态**：已定（阶段 4）。

## ADR-015 CLI 的目录约定与退出码
- **决策**：`repkg extract` 把每个 pkg 导出到 `<输出根>/<pkg 名>`（`-n` 用 `project.json` 的 title，非法名经 `SafePath`/`FileNameSanitizer` 处理）；退出码 `0` 全成功 / `1` 有失败项 / `2` 参数错误 / `130` 取消；不实现 `interactive` 子模式。
- **理由**：原版把多个 pkg 的条目摊平到同一输出目录，批量时同名条目会互相覆盖；每包一个子目录让批量天然可并发且可回溯。退出码要能被脚本判断（用户 §四/§九 要求失败计数可见）。
- **影响**：与原版 CLI 的输出布局不同（属**有意的兼容性差异**，已在 `--help` 里写明）；`-s/--singledir` 仍在**单包内**压平。
- **状态**：已定（阶段 4，Q7 决策的落地）。

## ADR-016 GUI 通过 `entrySelector` 复用 `ExportQueue`
- **决策**：`ExportQueue.EnqueueAsync/EnqueueManyAsync` 增加可选参数 `Func<PackageEntry, bool>? entrySelector`；GUI 只把「勾选中的 `FullPath` 集合」作为谓词传进队列，不在 GUI 里写任何条目循环、不自行打开 pkg、不自行落盘。
- **理由**：功能规范硬约束「CLI 与 GUI 必须共用同一流式内核与导出队列」。GUI 与 CLI 的唯一真实差异是「导出哪些条目」——把差异收敛成一个谓词，比复制一份循环（并随时间漂移）安全得多；同时避免了 GUI 侧出现第二份 `SafePath`/`AtomicFileWriter`/取消语义。
- **影响**：`WorkItem` 多带一个委托；条目循环里多一次 `selector(entry)` 调用（O(1) 哈希查表）。GUI 的暂停/取消/进度/失败隔离全部继承队列行为，没有第二套实现。
- **状态**：已定（阶段 5）。

## ADR-017 资源清单（manifest）归 `RePKG.Shared/Catalog`
- **决策**：新增 `PackageManifest`（`ToJson` / `Write`）作为清单 JSON 的唯一实现；`repkg info --json`、`repkg extract --manifest`、GUI「写 manifest 清单」三处共用；`ExportOptions.WriteManifest` 默认 `false`（CLI 显式开关，GUI 默认勾选）。
- **理由**：清单是「包内容的属性」，不是「导出器的属性」——放进 Shared 才能同时服务只读命令（info）与写盘命令（extract）。若两边各写一份 `Utf8JsonWriter`，字段名与数值类型必然漂移（阶段 4 的 `info --json` 就已经是一份手写实现）。
- **影响**：`ExportQueue` 在 job 结束时用 `AtomicFileWriter` 写 `<输出目录>/manifest.json`，失败只记 `manifest.failed` 警告（清单不是导出产物，不该把 job 判失败）；测试覆盖 Shared/CLI/GUI 三层。
- **状态**：已定（阶段 5）。

## ADR-018 Avalonia 12 拖拽迁移到 `IDataTransfer`
- **决策**：窗口拖拽改用 `DragEventArgs.DataTransfer`（`IDataTransfer`）+ `DataTransferExtensions.TryGetFiles()`；测试侧用 `DataTransfer` + `DataTransferItem.CreateFile` 构造载荷，并走无头的 `RawDragEventType.DragOver/Drop` 真实事件链。
- **理由**：Avalonia 12 移除了 `DragEventArgs.Data` 与 `DataFormats`（`CS0619: 'DataFormats' is obsolete: 'Use DataFormat instead'`），旧代码直接编译失败。用真实事件链而非直接调 VM，是因为「拖拽在 UI 层被正确接线」本身就是功能规范的一项，只能靠事件路径验证。
- **影响**：`DataFormatKind`/`DataFormat<T>` 成为文件载荷入口；未来若要支持「拖入图片作为纹理」等，也走同一套 `IDataTransfer` 抽象。
- **状态**：已定（阶段 5）。

## ADR-019 Windows 单文件 AOT：原生库内嵌 + 启动自解压预加载
- **决策**：不用 `PublishSingleFile`（对 `PublishAot` 无效），改为把 `libSkiaSharp.dll`（GUI 另加 `libHarfBuzzSharp.dll`、`av_libglesv2.dll`）作为 `EmbeddedResource` 编进程序集，启动时由 `NativeBootstrap.EnsureLoaded()` 解压到 `%LOCALAPPDATA%\RePKG-Enhanced\native\<版本>` 并 `NativeLibrary.Load` 预加载；随后 `DllImport("libSkiaSharp")` 的裸名加载命中已加载模块。MSBuild 目标必须挂 `BeforeTargets="SplitResourcesByCulture"`。
- **理由**：实测 `PublishAot` + `PublishSingleFile` 产物仍带三个原生 DLL（上游 dotnet/runtime#117986 明确「这些属性并不工作」）；.NET 10 又取消了单文件应用在 exe 目录搜索原生库的行为。两条叠加后唯一可靠路径就是「自己打包 + 自己加载」。目标挂载点是 `-v:diag` 才定位到的坑：`SplitResourcesByCulture` 是 `PrepareResourceNames` 的依赖，会在它之前把 `@(EmbeddedResource)` 快照进 `_CoreCompileResourceInputs`，挂 `PrepareResourceNames` 之前已经太晚，资源会被静默丢弃（现象是 `repkg.dll` 只有 31 KB）。
- **影响**：CLI 13.7 MiB / GUI 35.4 MiB 单文件；首次启动解压约 11.6 MB（CLI）或 19 MB（GUI），旧版本目录暂不自动清理；`NativeBootstrap.LastError` 承担「静默失败」的可观测性。Linux/macOS 不受影响（配置全部带 `Condition="'$(RuntimeIdentifier)' == 'win-x64'"`）。
- **状态**：已定（阶段 6）。

## ADR-020 发布流水线：单 job `windows-latest` + tag 触发 + `gh` 上传 Release
- **决策**：`.github/workflows/release.yml` 只有 `windows-x64` 一个 job；触发条件 `push.tags: v*` 与 `workflow_dispatch`（可指定 tag 覆盖已存在的 Release）；用 `gh release create/upload --clobber` 上传 `repkg-win-x64.exe`、`RePKG-Enhanced-win-x64.exe`、`SHA256SUMS.txt`；流水线内置两条「假单文件」护栏——产物目录出现任何 `.dll` 或 exe < 5 MB 直接失败。
- **理由**：用户本轮明确「只要 Windows x64、只跑 windows 流水线」，三平台矩阵此时只会制造看不到的红叉；用官方 `gh` CLI 而不是第三方 Release action，少一个供应链依赖；`vswhere` 提前验证 MSVC 工具链，避免 20 分钟 AOT 编译后在链接阶段才失败；产物校验把「原生库到底有没有进去」变成 CI 断言，而不是靠人肉看体积。
- **影响**：`global.json` 的 SDK 版本放宽为 `10.0.100` + `rollForward: latestFeature`，避免 runner 上只有 10.0.1xx 时直接报错。**已在真实 runner 上验证两次**：`v0.4.0`（Run #41187917612）与 `v1.0.0`（Run #41190337461）均 success，无需按日志微调。Linux/macOS 发布作业留待后续阶段恢复。
- **状态**：已定（阶段 6，已在真实 CI 上验证）。

## ADR-021 README 双语排布：英文为首页 + `README.zh-CN.md`
- **决策**：`README.md` 用英文（GitHub 首页默认展示），中文版放 `README.zh-CN.md`，两个文件顶部各有一行语言切换（`**English** | [简体中文](README.zh-CN.md)` 与反向链接），章节结构与数据表一一对应。
- **理由**：GitHub 的惯例是首页英文、本地语言另立文件（`README.<locale>.md`），这样仓库首屏对国际读者可读，同时中文读者一键切换；两版都放正文而非折叠块，避免单文件内中英文并列导致篇幅翻倍与锚点冲突（徽章里的 `#download` 只能指向一种语言）。
- **影响**：任何 README 改动必须**同时改两个文件**（数据、命令、限制条目保持一致），否则会出现版本漂移；`docs/01-file-inventory.md` 已登记两份文件。
- **状态**：已定（v1.0.0 之后）。

## ADR-022 运行时语言切换：静态文案用 `DynamicResource`，动态文案用「键 + 参数」重渲染
- **决策**：XAML 里的所有文案写成 `{DynamicResource key}`；ViewModel 里会随状态变化的消息（状态栏、进度、导出汇总）不再直接拼中文，而是 `SetStatus(key, args)` 存下键与参数、由 `RenderStatus()` 查表；换语言时 `LocalizationResources` 把整本文案字典从 `Application.Resources.MergedDictionaries` 摘下、清空、重灌、插回，再对每个 VM 调一次 `RefreshLanguage()`。
- **理由**：Avalonia 的 `DynamicResource` 只在**资源字典集合**变化时重求值——只改字典内容不会刷新任何已绑定的控件，所以必须摘下再插回；而命令生成的文本（"已取消：成功 3 / ..."）没有绑定路径可刷新，只能保留键与参数、按当前语言重渲染。
- **影响**：任何新增文案都必须进 `CatalogGui` 并同时给中英两值（单测断言两本字典键集合与占位符完全一致）；换语言立即生效、无需重启；副作用是 VM 与本地化耦合更紧（VM 构造必须拿到 `ILocalizer`）。
- **状态**：已定（v2.0.0）。

## ADR-023 系统语言探测绕开 `CultureInfo`：Windows API + 环境变量
- **决策**：新增 `SystemLanguage.Detect()`：Windows 用 `GetUserDefaultUILanguage()` 取主语言 ID（`& 0x3FF`，`0x04` = 中文），类 Unix 读 `LC_ALL`/`LC_MESSAGES`/`LANG`，都拿不到才回退 `CultureInfo.CurrentUICulture.Name`。`AppLanguages.Resolve` 不再构造 `CultureInfo` 实例。
- **理由**：项目开启 `InvariantGlobalization=true`（AOT 体积与行为稳定），该模式下 `new CultureInfo("zh-CN")` 直接抛 `CultureNotFoundException`，`CurrentUICulture.Name` 永远返回 `iv`——即「跟随系统」在中文 Windows 上也会静默变英文。这是实测暴露的**产品缺陷**，不是测试问题。
- **影响**：首次启动能正确识别中文系统；单测里不能构造真实区域（用 `CultureInfo.InvariantCulture` 或 stub）。若将来关闭 invariant globalization，`Detect()` 的 API 分支仍优先，行为不变。
- **状态**：已定（v2.0.0）。

## ADR-024 更新检查：`Shared/Updates` 里一个可注入 `HttpClient` 的客户端，只有手动触发
- **决策**：`UpdateChecker` 放在 `RePKG.Shared/Updates`（CLI 与 GUI 共用），`CheckAsync` 只发一次 `GET https://api.github.com/repos/dieraun/RePKG-Enhanced/releases/latest`，8 秒超时，结果用 `UpdateCheckResult`（含 `Error`）表达，不抛异常；版本比较由 `SemanticVersion.IsNewer` 做逐段数字比较；**绝不在启动时调用**（该限制后被 ADR-036 取代：首启自动检查一次，之后仍只在手动触发时联网）。
- **理由**：用户明确要求「纯离线本地运行、不要启动自动联网」，所以能力必须存在但触发点只有两处（关于窗口按钮、`repkg --check-update`）。把 `HttpMessageHandler` 做成可注入，测试才能覆盖「有新版 / 已最新 / 403 / 断网 / 坏 JSON」而完全不联网。
- **影响**：`SettingsStore` 只存 `language`，不存「上次检查时间」——没有后台轮询也就没有时间戳需求；未认证 GitHub API 限 60 次/小时/IP，失败只提示原因。
- **状态**：已定（v2.0.0）；「绝不启动时调用」部分被 ADR-036 取代（首启自动检查一次，之后仍只在手动触发时联网）。

## ADR-025 默认选中规则集中到 `EntrySelectionRules`，默认值保持 `All`
- **决策**：`RePKG.Shared/Catalog/EntrySelectionRules.cs` 定义 `DefaultSelectionMode { Media, All, None }`、`ParseMode(string?)`、`ToSettingValue` 与 `IsSelectedByDefault(fullPath, mode, includeMaterialJson)`；CLI 的 `--default-select`、GUI 的默认选中下拉、`settings.json` 的 `defaultSelection` 都只经过这一处。**默认值 `All`**；空值、空白或无法识别的值一律回退 `All`。`Media` 勾选成品媒体（`.mp4/.png/.gif/.jpg/.jpeg/.webp`）、`materials/**/*.tex`、`sounds/` 下的 `.ogg/.mp3/.wav/.flac/.aac/.m4a`；`includeMaterialJson` 打开时再加上 `materials/**/*.json`；`models/`、`effects/`、`shaders/` 与 `.frag/.vert/.glsl/.hlsl` 默认不勾。
- **理由**：2.0 的行为就是「全选」，升级不能悄悄改变导出结果，所以默认必须是 `All`；同时「只要成品贴图/音频」是最高频诉求，必须成为一个显式选项而不是让用户逐条点。规则只写一份，CLI 与 GUI 才不会对同一个包给出两套勾选结果——两处各写一份判定必然漂移。`materials/**/*.json` 单独用 `includeMaterialJson` 控制，是因为它只在二次加工时有用，默认带上只会制造噪音文件。
- **影响**：导出条目集随勾选变化，`ExportSummary` 的 ok/skipped 计数跟着变；新增条目类型必须登记进 `EntrySelectionRules`，否则 `Media` 会漏掉它。规则只决定**初始勾选**，与筛选（只影响「全选/全不选/反选」的作用域）是两层，不要混在一起。
- **状态**：已定（v3.0.0），默认选中部分被 ADR-031 取代（`Media` 拆成「成品媒体」与「推荐」两档，默认值仍为 `All`）。

## ADR-026 单条 TEX 上限做成可配置，超限降级为导出 `.tex` 而不是失败
- **决策**：`RePKG.Shared/Export/TexLimits.cs` 定义 `DefaultMegabytes = 300`、`MinimumMegabytes = 32`、`MaximumMegabytes = 8192`、`GuiMaximumMegabytes = 2048` 与环境变量 `REPKG_TEX_MAX_ENTRY_MB`；`0`、负数、无法解析的值回退 300。`NormalizeMegabytes(value, maximum)` 先把 `maximum` 自身夹进 `[32, 8192]`，再把生效值夹进 `[32, maximum]`：GUI 传 `GuiMaximumMegabytes`，CLI 传 `MaximumMegabytes`；`BytesFromMegabytes` 与 `ExportOptions.SetTexMaxMegabytes` 也接受同一个上限参数。优先级：`--tex-max-entry-mb` > `REPKG_TEX_MAX_ENTRY_MB` > `settings.json` > 300。判定在解压之前按**每条 TEX 的原始字节数**（`entry.Length` / `FileInfo.Length`）进行，mipmap 级上限保留为第二道。`TexEntryConverter` 捕获 `TexEntryLimitException` / `TexDecodeBudgetException` / `OutOfMemoryException` 后调用 `ExportRawTex` **原样写出 `.tex`**，返回带具体原因的 `ConversionResult.Limit`；`ExportQueue` 把它累加进 `ExportSummary.SkippedTexLimit`，**不计 `Skipped`、不计 `Failed`**。`Lz4Decompress` 先校验 `knownLength` 非负且不超过上限（超限直接抛异常、不预分配），再校验 `Decode` 返回的长度与 `knownLength` 一致。解码前按 `width * height * 4` 逐级累计估算，超过预算（`min(1 GB, 可用物理内存 / 2)`）同样降级为 raw `.tex` 并记录估算值与预算值。`settings.json` 新增 `previewMaxMegabytes`（默认 300，GUI 载入时夹到 2048），`SettingsStore.CurrentVersion` 升到 3。
- **理由**：300 MB 与 GUI 预览的默认预算对齐，同时仍能覆盖绝大多数贴图；2048 MB 是 GUI 的硬顶——再往上单帧 RGBA + Skia 位图 + PNG 缓冲的峰值会轻易超过常见机器的可用内存。而「一条超限让整包失败」在批量场景里代价极高——降级成原始 `.tex` 至少保住了数据，而且 `.tex` 本来就是合法产物（`--no-tex-convert` 产出的就是它），信息没有丢失。注意判定按整条 TEX 的原始字节做：多 mipmap 总和大、单级却不超的条目也会从转换降级为 raw `.tex`。
- **影响**：`ExportSummary.IsSuccess` 仍是 `Failed == 0`，所以超限**不改变退出码**；但「导出成功」不再等于「每个 TEX 都变成了 PNG」，文档与 GUI 必须把「超限」单独呈现（CLI 汇总行 `tex-limit=N`、`--json` 的 `skippedTexLimit`、GUI 的「超限 N」chip）。GUI 数值范围 32–2048 MB；CLI 的 `--tex-max-entry-mb` 仍接受 `0`（回退默认）或正整数、生效值可到 8192，超过 2048 只打印一行警告并继续执行。LZ4 长度不符或解码预算不足都不再产出全零图，而是抛异常后走同一条降级路径。
- **状态**：已定（v3.0.0）。

## ADR-027 PNG 压缩等级可配（`--png-level`）+ 导出分段计时（`--stats`）
- **决策**：PNG 编码改用 SkiaSharp 的 `SKPngEncoderOptions`，`ExportOptions.PngCompressionLevel` 只接受 `1`/`6`/`9`（**默认 1**），`Validate()` 对非法值回 1；CLI `--png-level`、GUI 下拉（`PngCompressionLevels = { 1, 6, 9 }`）、`settings.json` 的 `pngCompressionLevel` 是同一个值。计时由 `ExportMetrics` 用 `Interlocked` 累加十个阶段（`open-package` / `read-index` / `queue-wait` / `copy` / `tex-read` / `decode` / `png-encode` / `gif-quantize` / `gif-lzw` / `write`），`Snapshot()` 产出 `ExportStageTiming(Name, Elapsed, Count)`；`--stats` 按耗时降序打印分段表，`--json` 附 `stageTimings[]`。
- **理由**：默认 1 是「先把导出跑完」的取舍——等级 6/9 在大图上能明显压小 PNG，但 CPU 时间成倍增长，而导出是 I/O 与 CPU 混合负载。做成三档而不是自动选择，是因为用户更清楚自己是在「快速看一眼」还是「长期归档」；只开放 1/6/9 这三个真实有区别的档位，避免给出一堆没有可感知差异的中间值。计时必须内建，否则「哪一步慢」只能靠猜；阶段名与 `ConversionStage` 枚举一一对应，CLI 表格与 JSON 不会各自造词。
- **影响**：`CollectStats` 关闭时转换路径完全不读时钟、不加锁；`--json` 隐式开启收集。PNG 产物体积随等级变化，测试只能断言像素、不能断言字节。
- **状态**：已定（v3.0.0）。

## ADR-028 DXT 解压按块行并行，低于 256×256 保持串行
- **决策**：`DXT.DecompressImage` 在 `width * height >= 256 * 256`（`ParallelDecompressMinimumPixels = 65536`）时用 `Parallel.For(0, blockRows, ...)` 按**块行**（每块行 4 行像素，`blockRows = (height + 3) / 4`）并行，每个线程自带 64 字节（`4 * 16`）暂存区；小于阈值走原来的串行循环。
- **理由**：DXT 解压是纯 CPU 的逐块循环，并且块行之间**没有写冲突**——一个块行只写 `rgba` 里属于自己的那 4 行，所以按块行切分既不需要锁，也不会像按 4×4 块并行那样频繁伪共享邻近像素。阈值存在是因为小图上并行的调度开销会盖过收益。
- **影响**：`decode` 阶段耗时随核数下降，DXT 路径的峰值内存不变（仍是最终 RGBA buffer + 每线程 64 B）；并行度交给运行时线程池，不额外限流。
- **状态**：已定（v3.0.0）。

## ADR-029 快速模式：不注入转换器，只报包级进度
- **决策**：`ExportOptions.FastMode` + CLI `--fast`（隐含 `--no-tex-convert`）+ GUI「快速模式」勾选。开启后转换器为 `null`（走阶段 2 的纯复制分支），进度只按**包**汇报，不再逐条目回调。
- **理由**：批量搬包时用户要的是「先把数据拿出来」，TEX 转换既慢又占内存；逐条进度在大批量下本身也是跨线程回调开销。做成显式开关而不是默认，是因为默认关掉转换会静默改变产物形态——「快速」必须由用户说出口。
- **影响**：产物只有原始条目（`.tex` 仍是 `.tex`），失败/超限统计照常。GUI 里快速模式与「TEX 转 PNG·GIF」互斥（`ConvertTex && !FastMode` 才注入 `TexEntryConverter`）；CLI 里 `--fast` 与 `--no-tex-convert` 是同一件事的两种说法。
- **状态**：已定（v3.0.0）。

## ADR-030 MP4 / ogg 混流：进程内 libav（FFmpeg.LGPL）实现
- **决策**：引入 `FFmpeg.LGPL` 20261129.1.0（LGPL-3.0-or-later，win-x64 共享库）+ `FFmpeg.AutoGen` 9.0.1.1 + `FFmpeg.AutoGen.Bindings.DynamicallyLoaded` 9.0.1.1，新增 `src/RePKG.Muxing` 做**进程内**混流（不拉起 `ffmpeg.exe`）：`FIF_MP4` 视频轨 H.264 **零转码直通**（`avcodec_parameters_copy` + `av_interleaved_write_frame`），`sounds/*.ogg`（vorbis/opus）解码后重采样并以 AAC 编码（48 kHz / 2 ch / 192 kbps）写入同一 MP4。CLI `--compose-mp4`、GUI「导出后合成 MP4」（`settings.json` 键 `composeMp4`，默认 `false`）触发；AOT 发布实测可行（`repkg.exe` 18,844,160 B，另随包 5 个 `av*.dll`）。
- **理由**：用户明确选择「引入原生库并完整集成、接受 +122 MB」。H.264 零转码避免画质损失与二次编码耗时；进程内调用不依赖用户机器上的 `ffmpeg.exe`（路径/版本都不需要），并且能在导出队列全部落盘后直接复用每个包已展开的输出目录。
- **影响**：
  - 发布目录落盘 5 个 dll：`avcodec-63` 94,983,168 B、`avformat-63` 23,047,168 B、`avutil-61` 3,062,784 B、`swresample-7` 754,688 B、`swscale-10` 2,528,768 B，合计 124.4 MB（相对无混流版本约 +122 MB）。
  - AutoGen 主版本必须与 avcodec 主版本一致：`9.x` ↔ `63`。
  - LGPL 动态链接：发布产物需附 LGPL 许可文本；只动态链接、不修改 FFmpeg 源码。
  - `ExcludeAssets` 不随传递依赖下发：CLI 侧必须**直接** `PackageReference` `FFmpeg.LGPL` 并设 `ExcludeAssets=all`，否则 `-r win-x64` 发布还会多拷 `avfilter-12`（32.4 MB）与 `avdevice-63`（4.95 MB）；只保留上述 5 个最少可用库。
  - 只处理 `ogg`：`Mp4Composition` 只认 `sounds/` 下的 `.ogg`，`mp3` 音轨跳过（不转码）。
  - 原生库缺失（`Mp4Composer.IsAvailable == false`）时降级为 `Skipped`，**不失败、不影响导出结果与退出码**；`Mp4Composition` 的公开契约是永不向导出主流程抛异常。
- **状态**：已采纳（v3.0.0）。验证：`tests/RePKG.Tests.Muxing` 6/6、Shared 210/210、CLI 28/28、GUI 26/26；AOT 发布目录恰好 5 个原生 dll。

## ADR-031 四栏导航、六档默认选中与错误报告（推翻 ADR-025 的默认选中部分）

- **决策**：
  1. GUI 拆成四个标签页：**预览 / 解包 / 转换 / 关于**。`MainWindowViewModel` 只保留语言、标签索引、启动自检、全局异常与共享对话框；预览、解包各有独立的 `PackageModeViewModel` 实例（各自的包列表、条目、筛选、当前选择），解包导出与暂停/继续/取消随导出一起迁入 `UnpackModeViewModel`，转换在 T8 接入。切换标签页不取消、不清空另一模式正在进行的任务。
  2. `DefaultSelectionMode` 扩为 `All / Media / Recommended / Text / Audio / Other / None`。`Media` = 成品媒体（`.mp4/.png/.gif/.jpg/.jpeg/.webp`）+ `materials/**/*.tex`；`Recommended` = `Media` + `sounds/` 下的六种音频；`Text` = json/txt/frag/vert 等文本；`Audio` = 音频；`Other` = 其余二进制。`includeMaterialJson` 只影响 `Media` 与 `Recommended`，默认关。
  3. 序列化：`Media` 写 `"media-only"`，`Recommended` 写 `"media"`，`All`/`None` 不变。**旧字符串 `"media"` 必须继续解析为 `Recommended`**，老用户与 CLI 的既有语义不变。CLI `--default-select` 接受 `all|media|media-only|recommended|text|audio|other|none`，无参仍是 `All`。
  4. GUI 的界面选择与 `AppSettings.DefaultSelection` 解耦：`DefaultSelectionTouchedByUser` 是**运行时不持久化**的布尔值，只有用户亲自操作档位控件才置 true 并写回；启动、改并发、改窗口宽度、点导出、退出都不能写回。`settings.json` 不存在的新用户首启显示「推荐」且置顶，但保持 `defaultSelection` 不落盘；已有配置的用户仍用保存值。
  5. 删除 GUI 的「导出后合成 MP4」勾选及其 `MainWindowViewModel` 尾段调用（T5 起合成为独立入口）。
  6. 预览上限 `previewMaxMegabytes` 与解包 `texMaxEntryMegabytes` **各自显示、各自持久化**：默认 300，GUI 硬顶 2048；预览上限放在预览模式底栏，解包上限放在性能分组，互不覆盖。CLI 的 TEX 上限仍接受 8192，超过 2048 只警告并继续。
  7. 错误报告统一由 `RePKG.Shared/Diagnostics/ErrorReportWriter` 写：`<exe 目录>/errors/yyyyMMdd-HHmmss-<模式>.log`，exe 目录不可写时回落到 `%APPDATA%/RePKG-Enhanced/errors/`，界面显示**实际写入路径**。GUI 挂 `AppDomain.UnhandledException` 与 `Dispatcher.UIThread.UnhandledException`（标记已处理以免进程立刻消失），只弹一次「已记录，建议重启」；CLI 未捕获异常退出码 1，默认只打印类型/消息/报告路径，`--verbose` 才打印堆栈。解包失败条目在错误区列出「路径 + 原因」，不自动消失。
- **理由**：预览与解包的目标不同——预览要的是「点条目看内容」，解包要的是「选条目导文件」；共用一个 ViewModel 会让切换模式时互相污染选择、筛选和进度。默认选中的六档是按用户真实动作切的，旧 `Media` 同时含音频，导致「只想拿贴图和视频」的人每次都要手动取消音频；把旧 `Media` 映射到 `Recommended` 则保证升级不改变既有导出结果。新用户首启推荐、但不写回，是因为「推荐」是引导，不是用户做出的选择；一旦写回，用户以后永远看不到真正的默认值。错误必须留下现场：进程内 libav 与 TEX 解码都可能抛非托管侧异常，只弹一个消息框而不落盘等于丢掉唯一线索。
- **影响**：`EntrySelectionRules` 的 `Media` 不再包含音频，新增 `Recommended`；任何新增条目类型必须同时登记进 `EntrySelectionRules`，否则对应档位会漏。GUI 的导出入口只在解包页，预览页没有导出按钮；转换页在 T8 前只有占位。错误报告路径会出现在状态区与失败区，测试不得假定固定目录可写。
- **状态**：已定（v3.1.0 / T7），推翻 ADR-025 的默认选中部分。

## ADR-032 预览文件树、按需 mipmap 与媒体首帧/波形

- **决策**：
  1. 预览模式左侧改为**真实文件树**：目录节点只由当前包的条目路径前缀生成，`materials/`、`sounds/` 存在时置顶并默认展开，不存在就不显示；选中目录节点后条目表按该前缀过滤，根节点显示全部。不伪造空目录，也不为树额外读取包数据。
  2. TEX 预览按**单个 mipmap 级别**读取：第一次解析用 `TexReader.Create(..., decompressMipmaps:false, readMipmapBytes:false)` 只探测每级的宽高与 `StoredByteCount`；在探测结果里从第 0 级向上选第一个同时满足「存储字节 ≤ 预览上限」且「`width * height * 4` ≤ 512 MB 解码预算」的级别，第二次解析只读/只解这一级。选不到时只显示文件信息并标注原因，不抛栈。
  3. 预览上限 `previewMaxMegabytes`（默认 300，GUI 硬顶 2048，1 MB = 1024×1024）对**所有条目**生效：非 TEX 图片先比较 `entry.Length`，超限只显示信息；TEX 比较所选级别的存储字节；视频/音频只读头部和必要帧；GIF 最多渲染 16 帧并受同一字节预算约束。界面不显示原始字节数。
  4. 解码内存预算按 `width * height * 4` 估算 RGBA 峰值，预览固定 512 MB。超过预算时优先降级到更小的 mipmap；所有级别都超预算才只显示文件信息，并注明「超出预览内存预算」；降级时明确标注当前显示第几级（N×N），不假装原图。
  5. MP4 预览由进程内 libav 解**首帧**，显示时长/分辨率/视频编码；OGG/MP3 解音频并降采样为 200 bin 峰值波形，显示时长/音频编码。原生库不可用时返回「原生库未加载」的可读提示，不抛异常。不内嵌播放器，不新增依赖。
  6. 其他二进制条目显示前 64 字节的十六进制 + ASCII，并标注「仅显示前 64 字节」。
  7. 预览请求带递增序号与 `CancellationTokenSource`：快速连点条目时只允许最后一次结果落到界面，过期结果直接丢弃；切换包/节点/快速模式都会取消在途预览。
- **理由**：预览是「点一下看内容」，不能因为一个 283 MB 的 DXT/LZ4 条目把进程撑爆；先探测再只解一级，既避免「先抛上限异常再重开流重试」，也避免把用不到的 mipmap 全解出来。512 MB 是单帧 RGBA + Skia 位图 + PNG 编码缓冲的安全上限。文件树把 `materials/` 与 `sounds/` 置顶，是因为这两个目录占了实际使用的绝大多数；不伪造空目录是为了让「包里到底有什么」保持诚实。媒体预览只解首帧/波形，能满足「确认这是什么」而不引入播放器依赖。
- **影响**：`ITexMipmap` 增加 `StoredByteCount`；`TexReader.Create` 增加 `mipmapLevel` 与 `readMipmapBytes` 参数；`GifFrameEnumerator`/`TexImageWriteOptions` 增加 `MaxGifFrames`；新增 `RePKG.Muxing.MediaPreview`。预览上限与解包上限仍是两个独立设置，互不覆盖。
- **状态**：已定（v3.1.0 / T4）。

## ADR-033 合成输入扩展：目录解耦、mp3/无声、白名单直通与转码

- **决策**：
  1. `Mp4Composition.Compose(outputDirectory, outputFileName)` 是 GUI/CLI **唯一内核**；`TryCompose` 保持 CLI 契约输出 `<包文件名>.mp4`，`ComposeDirectory` 供 GUI 目录合成输出 `<目录名>.mp4`。内核不猜来源，只接收目录与输出名。
  2. 查找不再要求固定目录：递归整个导出目录。视频优先 `materials/`，其次与输出名同 stem（`scene.pkg.mp4` 同时接受 `scene.pkg` 与 `scene`），再按相对路径短→Ordinal；仍有多个同优先级候选才 Skip，并把候选列进 `Reason`。音频优先 `sounds/`，否则全目录；接受 `.ogg` 与 `.mp3`。
  3. 允许无音频：`AllowNoAudio=true`，输出复核视频 1 / 音频 0 或 1；短音频补静音，长音频按视频时长 + 0.1s 容差裁剪。
  4. 视频白名单 H.264 与 MPEG-4 Part 2 参数直通；其它编码先 `avcodec_find_decoder`，缺失报「该源编码不支持转码」，可解码则 `Mp4Transcoder` 重编码 MPEG-4 Part 2（YUV420P、GOP60、无 B 帧、奇数裁偶、qscale 2/5/8 + 8/4/2 Mbps），结果 `Transcoded=true`、`Note` 标注「已转码，画质有损」。
  5. CLI 在汇总行后打印首条非成功原因与首条说明；`--json` 不变。GUI 目录合成复用同一内核（T8 接入）。
- **理由**：真实导出目录并不总是 `materials/` + `sounds/`；写死「顶层唯一 mp4」会让合法包整包跳过。把视频/音频查找收敛到内核，才能保证 GUI 与 CLI 不会各长一套。H.264 直通保画质、零转码；MPEG-4 兼容老素材；其它编码转码比静默跳过更符合用户预期，但必须有损标注。mp3 与无声都是实际存在的包形态，跳过它们没有收益。
- **影响**：旧「顶层唯一 mp4 + ogg」判定与其测试全部改写；新增 `Mp4Encoder`/`Mp4Transcoder`，T8 的 PNG→MP4 / MP4→有声直接复用；`Mp4CompositionResult` 增来源与 `Note`；音频扩展名扩到 `.ogg`/`.mp3`；转码是 CPU 密集操作，失败收敛为 `Failed`，不影响导出退出码；缺 `av*.dll` 仍整批 `Skipped`。HEVC 样本加入 `tests/RePKG.TestSupport/Fixtures/sample-hevc.mp4`。
- **状态**：已定（v3.1.0 / T5）。验证：Muxing 14/14（H.264 直通、AAC、无声、HEVC 转码、MPEG4 编码/转码、媒体预览），Shared 合成判定 8/8，CLI 合成集成 3/3。

## ADR-034 队列取消结算、订阅者隔离与条目级并行

- **决策**：
  1. 每个被队列接受的 job 在入队时登记进 `_pending`；`CancelAsync`/`CompleteAsync`/`DisposeAsync` 先等 worker 退出，再 drain channel 并对所有未处理项 `TrySetCanceled()`，同时补一条 `Canceled` 结果进入汇总。`EnqueueAsync` 捕获 `OperationCanceledException` 后返回取消结果而不是抛出，保证调用方的 `Task.WhenAll` 不会永久挂起。
  2. `JobCompleted` 改为在 `item.Completion.TrySetResult(result)` **之后**触发，并 try/catch 订阅者异常（写 `queue.job-completed-failed` 警告）。worker 的单项异常也收敛为带 `FatalError` 的结果，不再让 worker 提前退出并把排队项留在半空。
  3. 新增 `ExportOptions.EntryConcurrency`（默认 1，队列夹到 1–4；`ProcessorCount < 4` 时强制 1）与 `EntryConcurrencyByteLimit`（默认 512 MiB，0 = 不限）。同一 pkg 内用 `Parallel.ForEachAsync` 并行处理条目，字节预算按条目原始长度预占；条目结果、进度与失败列表在锁内汇总，取消/回滚语义与串行路径一致。
  4. GUI 的导出入口改为先把所有 `EnqueueAsync` 的 Task 收进列表，再统一 `Task.WhenAll`，否则 `await` 每个入队调用会让 GUI 实际串行导出。
  5. 条目并行默认关闭：小包和机械盘上并行只会增加寻道与内存峰值；不足 4 核的机器自动退回 1，避免在弱机上把线程池打满。
- **理由**：取消是用户最需要「立刻有确定结果」的路径，靠 worker 排空 channel 在订阅者或 worker 异常时必然留下永远不完成的 `TaskCompletionSource`；显式登记与结算把「谁负责完成这个 job」变成队列的硬契约。订阅者是外部代码（GUI/CLI/测试），它抛异常不应该能杀死 worker。条目并行只在单包内提升 CPU 利用率，必须同时限制在途字节，否则并发解多个大 TEX 会把内存打爆。
- **影响**：`ExportQueue` 增加 `_pending` 注册表、`SettleUnprocessed`/`CompleteItem` 与条目并行路径；`ExportOptions` 新增两个字段并在 `Validate` 中拒绝 `EntryConcurrency < 1`；`AppSettings` 新增 `entryConcurrency`（`settings.json` 版本升到 4，读取兼容旧版）；GUI 新增「条目并行」控件并先批量入队。取消后排队项现在一定出现在结果与 `summary.Canceled` 中。
- **状态**：已定（v3.1.0 / T6）。验证：Shared 255/255（含 2 核自适应条目并发与 1 KiB 在途字节预算用例）；全解决方案 379 项通过（Tests 43 / Shared 255 / Cli 32 / Gui 35 / Muxing 14），Release Rebuild 0 error / 5 个既有 xUnit1051 警告。

## ADR-035 转换模式：独立输入序列与复用导出/编码内核

- **决策**：
  1. 转换模式**完全独立**于 pkg：不读包、不依赖解包结果、不需要先解包；输入是用户拖入或添加的 PNG/JPG 序列、MP4、OGG/MP3，顺序就是帧顺序（可拖拽排序，界面显示序号），允许任意目录。
  2. 五个动作并列：PNG 序列→JPG（`0001.jpg` 起，质量 90）、→GIF（`source.gif`，帧延时 20–500 ms，默认 100）、→MP4（`source.mp4`，帧率默认 30、范围 1–120，可选 OGG/MP3 音轨）；MP4+音频→有声 MP4（`<原文件名>-audio.mp4`，必须给音频）；手动选一个导出目录→目录合成 MP4（`<目录名>.mp4`，T5 查找规则）。
  3. GIF 与 MP4 每批只产一个文件；同名输出覆盖并记 note，跨批允许。MP4→有声的输出不得等于输入文件，即使输出目录与输入同目录也必须靠 `-audio` 后缀区分。
  4. 转换内核放在 `RePKG.Shared.Conversion.ConversionEngine`；图像探测/解码与 JPEG/GIF 写在 `RePKG.Application.Texture.Gif.ImageFrameCodec`。PNG→MP4 复用 T5 的 `Mp4Encoder`（MPEG-4 Part 2、YUV420P、GOP 60、无 B 帧、奇数裁偶、`.partial` 后改名），音轨重建与 MP4→有声复用 `Mp4Composer`，目录合成复用 `Mp4Composition.ComposeFrom`。
  5. 质量三档映射到 `Mp4EncodeQuality.High/Medium/Low`（qscale 2/5/8 + 8/4/2 Mbps），默认中；GIF 复用 `GifWriter` + `ColorQuantizer`，直接吃 PNG 解码出的 RGBA。
  6. 错误必须具体到文件：尺寸不一致指出是哪两个文件及各自尺寸，0 帧、非图片、文件名重复、缺音频、输出会覆盖输入分别给出独立错误键，不静默按第一帧缩放；所有失败收敛为界面错误区，不抛栈。
  7. 转换设置持久化到 `settings.json`（`conversionQuality`、`conversionFrameRate`、`conversionGifDelayMilliseconds`、`conversionOutputDirectory`），版本升到 5，旧版缺键回默认。
- **理由**：用户手上的 PNG 序列、MP4、音频往往来自解包之后的手工整理，如果转换必须先加载 pkg，就把「转换」错误地绑在「解包」上。把查找/编码收敛到内核，避免 T8 再写第三套 MP4 编码；GIF/MP4 每批一个文件是因为容器本身只表达一条时间线，多文件会让命名与顺序失去意义。MP4→有声不覆盖输入是数据安全底线。
- **影响**：新增 `ConversionEngine`、`ImageFrameCodec`、`GifSequenceWriter`、`ConvertModeViewModel`/`ConvertItemViewModel` 与转换页；`IDialogService` 增加通用 `PickFilesAsync`；`Mp4Composition` 增加可指定输出目录/文件名的 `ComposeFrom`；`AppSettings` 升到版本 5。CLI 不新增转换子命令，转换仍是 GUI 能力。
- **状态**：已定（v3.1.0 / T8）。验证：Shared 269/269（含 12 项转换内核测试与 4 项原生 MP4 集成）、Gui 38/38（含转换列表/错误/PNG→JPG）；全解决方案 396 项通过（Tests 43 / Shared 269 / Cli 32 / Gui 38 / Muxing 14），Release Rebuild 0 error / 5 个既有 xUnit1051 警告。

## ADR-036 首启一次更新检查、关于页第三方许可与基础视觉规范（推翻 ADR-024 的「绝不启动时调用」部分）

- **决策**：
  1. `settings.json` 版本升到 6，新增 `autoCheckUpdate`（默认 `true`）与 `autoCheckUpdateDone`（默认 `false`）。主窗口显示后异步调用 `AboutWindowViewModel.AutoCheckOnStartupAsync()`：若开关关闭或标记已为 `true` 则直接返回；否则先把 `autoCheckUpdateDone` 写盘，再发一次 GitHub Releases 请求。成功、失败、离线都不重试；用户关闭开关后启动不再联网。手动「检查更新」与 `repkg --check-update` 行为不变。
  2. 关于页（独立窗口与主窗口关于标签）新增**第三方组件**清单：Avalonia、CommunityToolkit.Mvvm、SkiaSharp、K4os.Compression.LZ4、FFmpeg.AutoGen 与 FFmpeg 共享库，逐项列出许可证；FFmpeg 共享库标注 **LGPL-3.0-or-later**，并提供 `AppInfo.FfmpegSourceUrl` 的「获取 FFmpeg 源码」链接。界面只陈列许可与来源，不内嵌完整许可正文。
  3. 建立最小视觉规范：`GapSmall/GapMedium/GapLarge`（8/12/16）、`Border.card`、`TextBlock.sectionTitle`、全局细进度条（4 px）与禁用态透明度（0.45）；全部用主题动态资源，不硬编码颜色。关于页与独立窗口共享这套样式。
- **理由**：用户明确要求「启动时自动检查一次是否更新」，但不需要后台轮询；用一次性标记既满足首启提示，又避免每次启动都联网。标记必须在请求**之前**写入，否则断网/崩溃会变成每次启动都重试。LGPL 动态链接要求发布产物可提供对应源码，关于页把许可证与源码入口放在用户能找到的地方，比只塞一个文本文件更可核验。视觉规范解决关于页与主窗口间距/卡片/进度条各写一套的问题。
- **影响**：`IDialogService` 新增 `OpenExternalAsync`；`StorageDialogService` 接收 `SettingsStore` 并把设置传给 `AboutWindowViewModel`；`MainWindowViewModel.Initialize()` 触发一次后台自检（不阻塞窗口、异常吞掉）；`AppSettings` 增加两个布尔键并升到版本 6，旧版缺键回默认；ADR-024 的「绝不启动时调用」被本 ADR 取代，手动检查的契约不变。
- **状态**：已定（v3.1.0 / T9）。验证：Gui 43/43（新增第三方许可/源码链接、首启一次、关闭后不联网、离线失败、开关持久化）、Shared 271/271（含 v2→v6 迁移与标记往返）；全解决方案 403 项通过（Tests 43 / Shared 271 / Cli 32 / Gui 43 / Muxing 14），Release Rebuild 0 error / 5 个既有 xUnit1051 警告。
## ADR-037 界面字体随包分发（Inter + 思源黑体 SC，全量 OTF 未子集化）

- **决策**：
  1. `src/RePKG.Gui/Assets/Fonts/` 随包分发四个字重文件：`Inter-Regular.ttf`（411,640 B）、`Inter-Medium.ttf`（417,300 B）、`SourceHanSansSC-Regular.otf`（16,529,832 B）、`SourceHanSansSC-Medium.otf`（16,546,328 B），另附 `OFL.txt`（SIL OFL 1.1 全文 + 两份版权行）。csproj 用 `<AvaloniaResource Include="Assets\Fonts\**" />` 打进程序集，不新增 NuGet 依赖。
  2. 默认族由 `Program.BuildAvaloniaApp()` 的 `FontManagerOptions` 指定：`DefaultFamilyName = "avares://RePKG.Gui/Assets/Fonts/Inter-Regular.ttf#Inter"`，`FontFallbacks` 放 `#Source Han Sans SC`。URI 必须写到**具体字体文件**，因为 Avalonia 按 name 表 `nameID1` 解析族名：Inter-Regular 的 `nameID1` 是 `Inter`，Inter-Medium 是 `Inter Medium`，思源黑体是 `Source Han Sans SC`（Medium 字重为 `Source Han Sans SC Medium`，`nameID16` 才是去掉字重的族名）。
  3. `App.axaml` 加 `Window` 级 `TextElement.FontFamily` / `FontSize=14` 样式（族名列表末尾保留 `Microsoft YaHei UI, Segoe UI` 系统兜底），并把原 `Consolas,Menlo,monospace` 的等宽区收敛成 `TextBlock.mono` 样式；关于页第三方组件补三行（Inter / Source Han Sans·Noto Sans CJK / Maple Mono CN，均 OFL-1.1）。
  4. 体积取舍：思源黑体 SC 全量 OTF 每字重约 16.5 MB，两字重合计 33 MB，未做子集化——本机没有可用的 `fonttools`（pip 无版本、无法安装），手工裁剪 CJK 字形风险高于收益。作为交换，界面在无系统中文字体的机器上也不会出豆腐块，且不需要用户预装字体。
- **理由**：用户机器缺字体时，中文会整片回退到不可控的系统族，导致同一界面在不同机器上字重/行高不一致；随包分发把渲染结果固定下来。Inter 管西文（字形干净、字间距稳定），思源黑体 SC 管中文（与 Noto Sans CJK 同源）。必须写文件 URI 而不是裸族名，是因为同名族在系统与资源里可能同时存在，裸名会让 Avalonia 静默选中系统版本，导致字重对不上。
- **影响**：发布产物增大约 33 MB（未压缩）；`RePKG.Gui` 的 AOT/裁剪仍需保留 `Assets/Fonts/**` 资源；等宽日志区若系统没有 Maple Mono CN / Sarasa Mono SC，会按 `Cascadia Mono → Consolas → Menlo → monospace` 逐级回退。
- **状态**：已定（v4.1.0 / T3）。验证：`grep -rn "FontFamily" src/RePKG.Gui` 命中 `App.axaml`（两条样式）、`Program.cs`（回退族）与 `TextBlock.mono` 三处；GUI 测试全绿；手工切换系统主题后中英文均为无衬线、无豆腐块。

## ADR-038 新增设置键不升版本，迁移链只保留结构

- **决策**：`SettingsStore.CurrentVersion` 只在设置**语义**变化（键改名、枚举重定义、路径格式变更）时提高；单纯新增设置键不升版本——缺键在 `Load()` 时落默认值，越界值由 `AppSettings.Normalize()` 夹紧。`Load()` 先读 `version`（缺失或非法按 0），低于当前版本时调用 `Migrate(JsonObject, int, int)` 就地升级 JSON；该链当前逐版本分支为空（v1..v5 → v6 全是新增键），但结构就位，未来在对应版本的 `case` 里改写即可，不必重构读取通路。
- **理由**：全字段默认值 + Normalize 已能兼容旧文件；每次加开关都升版本会逼出一次假迁移，反而掩盖真正需要迁移的语义变更。空迁移链保证将来真需要改写时数据通路已经在跑（`JsonObject` 就地改写 → `JsonDocument` 读取）。
- **影响**：`docs/05-gui.md` 的版本号与实际一致为 6；`settings.json` 手改删掉新键、或 version 为 2/3/5 的旧文件，加载都不抛异常、值回默认，保存后统一写成 6。
- **状态**：已定（v4.1.0 / T8，对应 P1-4）。

## ADR-039 质量档 3 → 9 视为设置语义变化，升到 v7 并重映射旧下标

- **决策**：`Mp4EncodeQuality` 从 `High=0 / Medium=1 / Low=2` 改为 `Lowest=0 … Balanced=4 … Maximum=8`。同一数值的含义变了（旧的 `0`「高」在新表里是「最低」），按 ADR-038 属于必须迁移的语义变化，`SettingsStore.CurrentVersion` 升到 7；`Migrate` 的 `case 6` 调 `RemapLegacyQuality`（0 高→6 高、1 中→4 均衡、2 低→2 低）。`version` 已是 7 的文件不再重映射，避免打开两次被降两档。
- **理由**：不升版本就会让老用户静默从「高」掉到「最低」，画质断崖且难排查；只升版本不重映射同样错。新增的 `conversionFrameFitMode` 缺键走默认 `pad`，由 `NormalizeFrameFitMode` 归一，不需要额外迁移。
- **影响**：`docs/05-gui.md` 的设置版本记为 7；`settings.json` 手写的非法 `conversionFrameFitMode` 一律回落 `pad`；CLI 没有质量入口，不受影响。
- **状态**：已定（v4.1.0 / 第五轮）。

## ADR-040 设置文件带注释（JSONC），导出失败不再自动落盘 .log

- **决策**：`SettingsStore.Save` 手写输出带 `//` 注释的 JSONC——每个键上一行中文说明（语言/档位/范围/自动维护项分开写），字符串自己转义，数组自己拼；`Load` 用 `JsonDocumentOptions { CommentHandling = Skip, AllowTrailingCommas = true }` 与同一套 `JsonNode.Parse` 选项，`Migrate` 仍按 `JsonObject` 就地改写。关于页新增「配置文件」卡片，显示真实路径并用系统默认程序打开（文件不存在就先写一份）。同时**删除解包失败时自动写 `<exe>/errors/*.log` 的行为**：失败条目、原因与「→ 人话」解释全部留在 GUI 错误区，可复制、可导出 LOG/Markdown；`ErrorReportWriter` 只保留给崩溃钩子（启动期未捕获异常）与 CLI。
- **理由**：用户要能自己改配置，注释比另写说明文档更不容易走丢；设置文件只有本程序读写，JSONC 的兼容成本为零。导出失败的 .log 与 GUI 错误区重复，且会让 exe 目录长出 `errors/` 噪音。
- **影响**：任何解析 `settings.json` 的代码必须跳过注释（目前只有 `SettingsStore`，CLI 也走它）；`gui.errorReport.path` 文案下线；崩溃日志仍会出现在 `<exe>/errors/`，只是不再由普通导出失败触发。
- **状态**：已定（v4.1.0 / 第五轮）。
