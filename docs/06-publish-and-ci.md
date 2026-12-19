# 阶段 6：Windows x64 发布与 CI

- 状态：**已完成，待用户验收**
- 交付物：`src\RePKG.Cli\RePKG.Cli.csproj`、`src\RePKG.Gui\RePKG.Gui.csproj`、`build\NativeBundle.targets`、`src\RePKG.Shared\Native\NativeBootstrap.cs`、`.github\workflows\release.yml`、`global.json`

---

## 1. 需求与变更

阶段 0 定的发布方案是「三平台 × 单文件 NativeAOT」。本轮按用户指示（`m01552`）收敛为：

| 项 | 阶段 0 方案 | 阶段 6 实际 |
|---|---|---|
| 平台 | Windows / Linux / macOS | **只做 Windows x64**（其余平台暂时忽略） |
| 产物形态 | Win/Linux 单文件 + macOS `.app` | **单个 AOT `.exe` + 5 个 libav 原生 DLL**（SkiaSharp / HarfBuzz / ANGLE 仍内嵌进 exe） |
| CI | 三平台矩阵 | **只有 `windows-latest`**，打 tag 触发，产物作为 Release 附件上传 |
| 代码跨平台性 | — | **保持**：csproj 里的 AOT/内嵌配置全部带 `Condition="'$(RuntimeIdentifier)' == 'win-x64'"`，Linux/macOS 仍可正常 `dotnet build` / `dotnet run` |

---

## 2. 关键技术事实：`PublishSingleFile` 对 NativeAOT 无效

实测（阶段 0 探针，本阶段复验）：

- 同时设 `<PublishAot>true</PublishAot>` 与 `<PublishSingleFile>true</PublishSingleFile>`，发布目录里 **仍然有** `libSkiaSharp.dll`、`libHarfBuzzSharp.dll`、`av_libglesv2.dll`。
- 上游 dotnet/runtime Discussion **#117986**（2025-07-23）确认：这几个属性组合「并不工作（原生 DLL 依旧躺在 exe 旁边）」，只有去掉 `PublishAot` 才是真单文件。
- .NET 10 另有一条破坏性变更：单文件应用不再在 exe 目录搜索原生库（`learn.microsoft.com/en-us/dotnet/core/compatibility/interop/10.0/native-library-search`）。

结论：想同时要「AOT」和「单文件」，只能**自己把原生库打包进 exe，运行时自解压再预加载**。

---

## 3. 实现：原生库内嵌 + 自解压

### 3.1 机制（已用独立探针 `%TEMP%\aotembed` 验证）

1. 把原生 DLL 作为 `EmbeddedResource` 编进程序集（AOT 会保留嵌入资源）；
2. 启动时把资源解压到 `%LOCALAPPDATA%\RePKG-Enhanced\native\<版本>\`；
3. 用 `NativeLibrary.Load(绝对路径)` **预加载**；
4. 之后 SkiaSharp / HarfBuzz / ANGLE 的 `DllImport("libSkiaSharp")` 等**裸名加载会命中已加载模块**（Windows 加载器按基名匹配）——所以不需要任何 hook 或 `SetDllDirectory`。

探针实测输出：

```
[probe] resource present = True
[probe] extracted = ...\aotembed-cache\1\libSkiaSharp.dll (11628896 bytes)
[probe] NativeLibrary.Load handle = 0x7FFEBCA80000
[probe] png bytes = 94
[probe] RESULT=OK
```

### 3.2 工程落点

| 文件 | 作用 |
|---|---|
| `build\NativeBundle.targets` | 两个 MSBuild 目标：`_BundleNativeLibraries` 把 `@(NativeCopyLocalItems)` 里点名的那几个 DLL 变成 `EmbeddedResource`（`LogicalName = RePKG.Native.<文件名>`）；`_DropBundledNativeLibraries` 从 `ResolvedFileToPublish` 里删掉同名 DLL 与原生库 pdb |
| `src\RePKG.Shared\Native\NativeBootstrap.cs` | `EnsureLoaded()`：幂等、扫描入口程序集与 Shared 程序集里的 `RePKG.Native.*` 资源、按长度校验解压、`NativeLibrary.Load` 预加载；`LastError` / `LoadedLibraries` / `ExtractedFiles` 可观测；任何异常都被吞掉并记录（原生库加载失败不能让程序连一条错误信息都打不出来） |
| `src\RePKG.Cli\Program.cs` | `Main` 第一行 `NativeBootstrap.EnsureLoaded();` |
| `src\RePKG.Gui\Program.cs` | `Main` 里**在 `BuildAvaloniaApp()` 之前**调用（Avalonia 初始化时就要碰 Skia） |
| `src\RePKG.Cli\RePKG.Cli.csproj` / `src\RePKG.Gui\RePKG.Gui.csproj` | `win-x64` 条件组里开 `SelfContained` / `PublishAot` / `BundleNativeLibraries` / `BundledNativeLibraryNames`，并 `Import` 上面的 targets |

内嵌清单：

- CLI：`libSkiaSharp.dll`（TEX 解码与 PNG/GIF 编码需要；CLI 无 UI，不需要 HarfBuzz / ANGLE）
- GUI：`libSkiaSharp.dll` + `libHarfBuzzSharp.dll` + `av_libglesv2.dll`

### 3.3 踩过的坑：目标挂载点

第一版把目标挂在 `BeforeTargets="PrepareResourceNames"`，`Message` 明明打印了「内嵌原生库 → libSkiaSharp.dll」，但 `repkg.dll` 依旧是 **31 232 B**（资源根本没进去）。

用 `dotnet build -v:diag` 看目标顺序才定位到根因：

```
Target "SplitResourcesByCulture" ... (target "PrepareResourceNames" depends on it)
Target "CreateCustomManifestResourceNames" ...
Target "_BundleNativeLibraries" ...
Target "PrepareResourceNames" ...
```

`SplitResourcesByCulture` 是 `PrepareResourceNames` 的**依赖**，它会在 `PrepareResourceNames` 之前就把 `@(EmbeddedResource)` 快照进 `_CoreCompileResourceInputs`；挂在 `PrepareResourceNames` 的 `BeforeTargets` 已经太晚，资源被静默丢弃。

改成 `BeforeTargets="SplitResourcesByCulture"` 后立刻正常：`repkg.dll` 从 31 232 B 变成 **11 660 288 B**。这条经验已写进 `build\NativeBundle.targets` 的注释里。

---

## 4. 发布命令与实测产物

```powershell
# CLI
dotnet publish src\RePKG.Cli\RePKG.Cli.csproj -c Release -r win-x64 -o artifacts\cli

# GUI
dotnet publish src\RePKG.Gui\RePKG.Gui.csproj -c Release -r win-x64 -o artifacts\gui
```

实测（3.0.0）：

| 产物 | 大小 | 目录内其它文件 |
|---|---|---|
| `artifacts\cli\repkg.exe` | **18 844 160 B**（18.0 MiB） | `.pdb` + 5 个 libav DLL（合计 124 389 568 B） |
| `artifacts\gui\RePKG-Enhanced.exe` | **41 403 904 B**（39.5 MiB） | 同上 |

两个目录除 `.pdb` 外各有且仅有 5 个 DLL：`avcodec-63.dll` 94 983 168 B、`avformat-63.dll` 23 047 168 B、`avutil-61.dll` 3 062 784 B、`swresample-7.dll` 754 688 B、`swscale-10.dll` 2 528 768 B（合计 124 389 568 B ≈ 124.4 MB）。SkiaSharp / HarfBuzz / ANGLE 仍由 `_DropBundledNativeLibraries` 从产物目录删除，也没有 `libSkiaSharp.pdb` / `libHarfBuzzSharp.pdb` 这类几十 MB 的调试符号。

### 4.1 CLI 冒烟（清空原生缓存后运行）

```
> repkg.exe --version
repkg 0.4.0

> repkg.exe extract .bigtmp\demo\demo.pkg -o %TEMP%\repkg-cli-out --manifest
共 1 个 pkg → ...\repkg-cli-out（TEX 转 PNG/GIF/MP4）
[完成] demo.pkg → ...\repkg-cli-out\demo  成功 3 / 跳过 0 / 失败 0 / 取消 0，8.0 MiB，2.2s

> 目录内容
demo\project.json  37 B
demo\materials\quad.png  98 B          ← 证明 SkiaSharp 原生库真的加载成功了
demo\materials\quad.json 165 B
demo\scene\big.bin  8 388 608 B
demo\manifest.json  485 B
demo\export-log.jsonl 1 120 B

> 解压出来的原生库
%LOCALAPPDATA%\RePKG-Enhanced\native\1.0.0\libSkiaSharp.dll  11 628 896 B
```

### 4.2 libav 原生库为什么要随包

3.0.0 的产物目录不再「一个 DLL 都没有」，而是多出 5 个 `av*.dll`。原因不是内嵌机制失效，而是三条边界：

- **加载方式不同**：SkiaSharp / HarfBuzz / ANGLE 走裸名 `DllImport`，`NativeBootstrap` 可以把它们作为 `EmbeddedResource` 编进 exe、启动时解压再 `NativeLibrary.Load` 预加载；libav 由 `FFmpeg.AutoGen` 在运行时通过 P/Invoke **按名动态加载**，没有等价的「先塞进 exe 再命中」路径。
- **AOT 单文件本身不成立**：`PublishAot` + `PublishSingleFile` 不能共存（见 §2），这些共享库只能随包分发；LGPL 动态链接也要求它们是独立 DLL。
- **消费者的 csproj 必须显式收窄**：`FFmpeg.LGPL` 的传递依赖会把 `avfilter-12`（32 378 368 B）与 `avdevice-63`（4 950 528 B）也拷进来；因此消费者项目用 `<PackageReference Include="FFmpeg.LGPL" ExcludeAssets="all" PrivateAssets="all" />`，只有 `RePKG.Muxing.csproj` 里 5 条 `<None ... CopyToOutputDirectory="PreserveNewest">` 精确拷贝这 5 个文件。
- 缺失时 `Mp4Composer.IsAvailable == false`，合成记 `Skipped`，导出与退出码不受影响（见 ADR-030）。

### 4.3 GUI 冒烟（清空原生缓存后运行）

```
pid=6564 exited=False
title=[RePKG-Enhanced — Wallpaper Engine pkg 提取] handle=1967534
rect=52,52 size=1216x819        ← 1200×780 客户区 + 边框
```

解压出的原生库：`av_libglesv2.dll` 5 394 096 B、`libHarfBuzzSharp.dll` 1 816 088 B、`libSkiaSharp.dll` 11 628 896 B。

---

## 5. CI（`.github\workflows\release.yml`）

- **触发**：`push` tag `v*`；另加 `workflow_dispatch`（手动指定 tag，可为已存在的 Release 覆盖上传）。
- **矩阵**：只有 `windows-latest`（用户要求暂时只跑 Windows 流水线）。
- **权限**：`permissions: contents: write`（`gh release create/upload` 需要）；`concurrency` 按 ref 串行，避免两个 tag 同时抢 Release。
- **步骤**：
  1. checkout → `setup-dotnet` 安装 `10.0.x` → `dotnet --info`
  2. 用 `vswhere` 确认镜像里有 MSVC C++ 工具链（NativeAOT 需要 `link.exe`，缺失时**尽早失败**而不是等到链接阶段）
  3. `dotnet restore` → `dotnet build` → 五套单元测试（`RePKG.Tests` / `RePKG.Tests.Shared` / `RePKG.Tests.Cli` / `RePKG.Tests.Gui` / `RePKG.Tests.Muxing`，均 `--no-build`）
  4. `dotnet publish` CLI 与 GUI（`-c Release -r win-x64`）
  5. **产物校验**：目录里必须**恰好**有 5 个预期的 libav DLL（`avcodec-63` / `avformat-63` / `avutil-61` / `swresample-7` / `swscale-10`），多一个或少一个都 `throw`；出现其它 `.dll` 也 `throw`；exe 小于 5 MB 也 `throw`
  6. CLI `--version` 冒烟
  7. 打包成 `RePKG-Enhanced-Gui-win64.zip`（内含 `RePKG-Enhanced-Gui.exe` + 5 个 DLL）与 `RePKG-Enhanced-Cli-win64.zip`（内含 `repkg.exe` + 5 个 DLL）；旧的 `*-win-x64.zip` 名不再生成
  8. 只对两个 zip 生成 `SHA256SUMS.txt`（两行、小写十六进制），并立即按文件重算校验
  9. `actions/upload-artifact` 存档两个 zip 与校验和
  10. `gh release create`（不存在时）或 `gh release upload --clobber`（已存在时）把两个 zip 与校验和挂到 Release（不再上传裸 exe）

工作流仍是 15 个 step、单个 job；本次改动只调整打包、校验和上传步骤的 `run` 块。

工作流里的 pwsh 步骤已在本地逐段复现（`pwsh -Command` 跑同样的脚本片段）：

```
artifacts\cli\repkg.exe = 14369280 字节
artifacts\gui\RePKG-Enhanced.exe = 37118464 字节
== validation OK                      ← 无 DLL、体积达标

20f4f3a6...a372  RePKG-Enhanced-win-x64.exe
ddd11df7...1f30f  repkg-win-x64.exe
== smoke                              ← repkg --version → repkg 0.4.0，退出码 0
```

唯一无法在本地验证的是最后一步 `gh release create/upload`（要有真实 tag 才能触发）。

### 5.1 真实 CI 运行结果（v0.4.0）

打 tag `v0.4.0` 后流水线真实跑通：

| 项 | 值 |
|---|---|
| Run | [#41187917612](https://github.com/dieraun/RePKG-Enhanced/actions/runs/41187917612)，`success` |
| 耗时 | 09:15:03Z → 09:19:04Z（约 4 分 1 秒，含 restore/build/四套单测/AOT 发布/Release 上传） |
| Job | 只有 `Windows x64（NativeAOT 单文件）`，`success` |
| Release | [v0.4.0](https://github.com/dieraun/RePKG-Enhanced/releases/tag/v0.4.0) |

Release 附件（由 CI 产出，非本地产物）：

| 附件 | 大小 | SHA-256 |
|---|---|---|
| `repkg-win-x64.exe` | 14 369 280 B | `b03c57d248a1fa1d2d0fcf82ff61600bef3ef1b3cc6357704a7c103797564fb5` |
| `RePKG-Enhanced-win-x64.exe` | 37 120 000 B | `2cbf153bfa41180bb71eda8720084a7376f908b5281ca4f598e7baf985b96b1c` |
| `SHA256SUMS.txt` | 179 B | `ccfb527b61507fbb0703607b3d2bca19d893789bb6f754e025b7c3f605c7a621` |

校验方式（按项目约定）：**只取 `SHA256SUMS.txt` 这个几百字节的小文件**比对，不为了校验去下 35 MB 的 GUI 包；下载走镜像前缀 `shturl.cc/CWg7vrfEaC7`，镜像超时就直接放弃下载校验、改看 CI 日志里的哈希。

本次实测：`repkg-win-x64.exe` 本地 `Get-FileHash` 与 Release 附件 digest、`SHA256SUMS.txt` 三者完全一致；清空原生缓存后运行该 CI 产物：

```
> repkg-win-x64.exe --version
repkg 0.4.0

> repkg-win-x64.exe extract demo.pkg -o out --manifest --no-log
[完成] demo.pkg → ...\out\demo  成功 3 / 跳过 0 / 失败 0 / 取消 0，8.0 MiB，0.3s

> out\demo\materials\quad.png  98 B      ← CI 产物同样能加载内嵌 SkiaSharp
> %LOCALAPPDATA%\RePKG-Enhanced\native\1.0.0\libSkiaSharp.dll  11 628 896 B
```

CI 日志中唯一的两类注解都是环境/风格提示，不影响结论：

- `Node.js 20 is deprecated`（`actions/checkout@v4`、`actions/setup-dotnet@v4`、`actions/upload-artifact@v4` 被强制跑在 Node 24 上）—— 上游 action 的既有状况。
- 5 条 `xUnit1051`（测试里没用 `TestContext.Current.CancellationToken`）—— 仅测试项目的风格告警。

### 5.2 正式版 CI 运行结果（v1.0.0）

阶段 7 把版本号统一抬到 `1.0.0`（`Directory.Build.props` 的 `Version`/`AssemblyVersion`/`FileVersion` + `Cli/HelpText.Version`），打 `v1.0.0` tag 后流水线再次跑通：

| 项 | 值 |
|---|---|
| Run | [#41190337461](https://github.com/dieraun/RePKG-Enhanced/actions/runs/41190337461)，`success` |
| 耗时 | 09:50:48Z → 09:53:59Z（约 3 分 11 秒） |
| Tag 指向 | `c33a9a2`（`main` 上的 v1.0.0 提交） |
| Release | [v1.0.0](https://github.com/dieraun/RePKG-Enhanced/releases/tag/v1.0.0) |

Release 附件（CI 产出）：

| 附件 | 大小 | SHA-256（CI 日志与 Release digest 一致） |
|---|---|---|
| `repkg-win-x64.exe` | 14 369 792 B | `8413150f64a986e4e05eb0d2605d4ae07f5a810128123b9a8120f7ae052ee7e7` |
| `RePKG-Enhanced-win-x64.exe` | 37 120 512 B | `c7d9a0a29c5ca96a3e7775ed939774c7714fef97e113926e6c7fa730f7803567` |
| `SHA256SUMS.txt` | 179 B | `8801d49c33fd3a49d3d414b8821b52b20b8c762f204ed30849246888c23bf429` |

这次的校验走的是「下载降级」路径：镜像前缀 `shturl.cc/CWg7vrfEaC7` 在本机 **DNS 解析失败**（`The remote name could not be resolved: 'shturl.cc'`），于是按约定**放弃下载**，改为读 CI 日志里「计算校验和」那一步的输出——两条哈希与 Release API 返回的 asset digest 逐字符一致：

```
c7d9a0a2…3567  RePKG-Enhanced-win-x64.exe
8413150f…e7e7  repkg-win-x64.exe
```

> v1.0.0 与 v0.4.0 的 exe 字节数略有差异（AOT 编译产物不保证跨机器逐字节可复现），属于正常现象；两个版本的 `--version` 输出分别是 `repkg 1.0.0` 与 `repkg 0.4.0`。

---

## 6. 验收点对照

阶段 0 与用户验收清单中与本阶段相关的项：

| # | 验收点 | 结果 |
|---|---|---|
| 1 | Windows x64 单文件 `.exe`（CLI 与 GUI） | ✅ 14.4 MB / 37.1 MB，目录内无 DLL（阶段 6 当时；3.0.0 的产物形态见 §4 与 §5.4） |
| 2 | 原生库自解压机制可用 | ✅ 清空缓存后 CLI 转出 PNG、GUI 正常起窗，`%LOCALAPPDATA%` 下解出 3 个 DLL |
| 3 | CLI 功能不受 AOT 影响 | ✅ `--version` / `extract`（含 TEX→PNG、manifest、JSONL 日志）全部正常 |
| 4 | GUI 功能不受 AOT 影响 | ✅ 窗口标题/尺寸正确，无启动崩溃 |
| 5 | CI 只跑 Windows，tag 触发 | ✅ `on.push.tags: v*`，单 job `windows-latest`；真实 run `success`（4 分 1 秒） |
| 6 | 产物自动上传为 Release 附件 | ✅ [v0.4.0 Release](https://github.com/dieraun/RePKG-Enhanced/releases/tag/v0.4.0) 三个附件齐全，CI 产出的 exe 与 `SHA256SUMS.txt` 哈希一致且能实际跑 |
| 7 | 代码保持跨平台 | ✅ AOT/内嵌配置全部 `Condition="'$(RuntimeIdentifier)' == 'win-x64'"`；`dotnet build RePKG-Enhanced.slnx` 不带 `-r` 时照旧 0 error |
| 8 | 提交并 push 到远程 | ✅ 见 `docs\DECISIONS.md` ADR-020 与提交记录 |

全量回归（本次提交前）：

```
dotnet build RePKG-Enhanced.slnx -c Release   → 0 Error（5 条 xUnit1051 测试告警）
RePKG.Tests          40 passed
RePKG.Tests.Shared   63 passed
RePKG.Tests.Cli      13 passed
RePKG.Tests.Gui      15 passed
合计                 131 passed / 0 failed
（BigFiles 门禁另行以 REPKG_BIG_TESTS=1 运行：2 passed）
```

---

## 7. 已知限制

1. **只发布 Windows x64**：Linux/macOS 的发布配置与 CI 作业尚未恢复（阶段 0 的 B′/C′ 方案仍在 `docs\00-stage0-fact-check.md` 里，随时可接）。
2. **首次启动有一次性解压成本**：GUI 约 19 MB（三个原生库）、CLI 约 11.6 MB，解压到 `%LOCALAPPDATA%\RePKG-Enhanced\native\<版本>`；版本升级会重新解压一份，旧版本目录目前**不会自动清理**。
3. **exe 体积**：AOT + 内嵌 SkiaSharp/HarfBuzz/ANGLE，CLI 18.0 MiB、GUI 39.5 MiB，比框架依赖发布大，但换来无需安装 .NET；libav 的 5 个 DLL 不内嵌，单独占约 124 MB。
4. **`.pdb` 仍会生成在产物目录**：CI 只上传两个 zip 与校验和，pdb 不对外分发。
5. **未做代码签名 / 公证**：Windows SmartScreen 可能提示「未知发布者」。
6. **CI 与 `global.json` 的版本耦合已实测通过**：runner 上 SDK 为 10.0.4xx，`global.json`（`10.0.100` + `rollForward: latestFeature`）能正常匹配；若将来 runner 只剩 10.0.1xx，`latestFeature` 仍允许，无需改动。
7. **`gh release` 依赖 `GITHUB_TOKEN` 的 `contents: write`**：仓库当前默认 token 权限可用；若组织策略收紧，需要改用 PAT。
8. **tag 与 main 的偏移已收敛**：`v1.0.0` 指向 `c33a9a2`，即当时的 main HEAD；之后只有纯文档提交。后续打 tag 时建议仍先确认 main 上的版本号（`Directory.Build.props` 的 `Version` 与 `Cli/HelpText.Version` 两处）已对齐。

9. **MP4 合成要求 5 个 libav DLL 与 exe 同目录**（`avcodec-63` / `avformat-63` / `avutil-61` / `swresample-7` / `swscale-10`）：缺失时 `--compose-mp4` / GUI 目录合成降级为跳过，导出、TEX 转换等其余功能不受影响。合成输入不再要求固定目录：`materials/` 优先并递归兜底，音频接受 `.ogg`/`.mp3`，无音频输出无声 MP4；非 H.264/MPEG-4 源会转码为 MPEG-4 Part 2（有损，日志/界面标注）。

## 5.3 正式版 CI 运行结果（v2.0.0）

| 项目 | 结果 |
|---|---|
| 触发 | tag `v2.0.0`（指向 `e81579f`），`push` → Run [#41200685733](https://github.com/dieraun/RePKG-Enhanced/actions/runs/41200685733) |
| 耗时 | 3 分 32 秒，`success`（2026-10-31T12:20:48Z → 12:24:15Z） |
| 产物 | `RePKG-Enhanced-win-x64.exe` 39 589 888 B、`repkg-win-x64.exe` 17 021 952 B、`SHA256SUMS.txt` 179 B |
| 护栏 | 产物目录无 `.dll`、两 exe 均 > 5 MB；`repkg-win-x64.exe --version` 输出 `repkg 2.0.0` |

校验（按用户设定的规则：优先镜像下载 `SHA256SUMS.txt`、不下载二进制包）：

- 镜像前缀 `https://shturl.cc/CWg7vrfEaC7/...` 在本机 **DNS 解析失败**（`Could not resolve host: shturl.cc`），
  按规则放弃下载校验，改为读取 CI「计算校验和」步骤的输出；
- CI 输出 `78479ebf0d4454049278748c2653840153549baf6c46cdccc84a441d6d524d85  RePKG-Enhanced-win-x64.exe`、
  `6df88755f2792fdb18d67781bbab6de99b824f8f27316b00c905035ef6e3b45f  repkg-win-x64.exe`，
  与 Release 资产的 `digest` 字段逐字符一致。

发布说明由 workflow 生成（中文），列出两个 zip 与 libav 原生库的说明，并明确不再分发裸 exe。

## 5.4 v3.0.0 发布准备（本地实测）

3.0.0 的发布形态从「单个 exe，目录里不留 DLL」变成「exe + 5 个 libav 原生库」：

- **触发**：`push` tag `v*`（另加 `workflow_dispatch` 手动指定 tag），与之前一致。
- **测试**：单元测试步骤新增 `tests\RePKG.Tests.Muxing`，共五套（`RePKG.Tests` / `RePKG.Tests.Shared` / `RePKG.Tests.Cli` / `RePKG.Tests.Gui` / `RePKG.Tests.Muxing`），均 `--no-build`。
- **产物校验**：不再要求「目录里没有 DLL」，而是要求**恰好** 5 个：`avcodec-63.dll`、`avformat-63.dll`、`avutil-61.dll`、`swresample-7.dll`、`swscale-10.dll`；多一个、少一个或出现其它 DLL 都失败；exe 仍要求大于 5 MB。
- **打包**：每个 exe 与 5 个 DLL 一起压成 `*-win-x64.zip`；`SHA256SUMS.txt` 对 4 个文件（两个 exe、两个 zip）计算 SHA-256。
- **Release 附件（3 → 5）**：`repkg-win-x64.exe`、`RePKG-Enhanced-win-x64.exe`、`repkg-win-x64.zip`、`RePKG-Enhanced-win-x64.zip`、`SHA256SUMS.txt`；发布说明里明确 zip 为推荐下载。
- **CI 运行结果（已回填）**：Run [46228260587](https://github.com/dieraun/RePKG-Enhanced/actions/runs/46228260587) 于 2026-11-29T05:17:18Z 完成，结论 `success`；唯一作业「Windows x64（NativeAOT 单文件）」（job 141238076925）通过。五个附件实测字节数：`RePKG-Enhanced-win-x64.exe` 41,404,928、`RePKG-Enhanced-win-x64.zip` 71,556,233、`repkg-win-x64.exe` 18,844,672、`repkg-win-x64.zip` 62,690,132、`SHA256SUMS.txt` 358。
- **CI 产物 SHA-256**（读自 Release 的 `SHA256SUMS.txt`）：`12e7ef36…`（GUI exe）、`6bd7286c…`（GUI zip）、`37e7bbe1…`（CLI exe）、`34cb2496…`（CLI zip）；与本地制品（§4）字节数略有差异，属构建环境不同，正常。

---

## 8. T10 发布命名（当前契约）

自 T10 起，Release 附件只保留三个文件，旧 `*-win-x64.zip` / 裸 exe 不再生成、不再保留副本：

| 附件 | 内容 |
|---|---|
| `RePKG-Enhanced-Gui-win64.zip` | GUI：`RePKG-Enhanced-Gui.exe` + 5 个 libav DLL |
| `RePKG-Enhanced-Cli-win64.zip` | CLI：`repkg.exe` + 5 个 libav DLL |
| `SHA256SUMS.txt` | 只覆盖上面两个 zip，各一行 `<小写 sha256>  <文件名>` |

约束与实现：

- 只在打包步骤重命名文件：GUI 的构建产物仍叫 `RePKG-Enhanced.exe`，压进 zip 时改名为 `RePKG-Enhanced-Gui.exe`；`AssemblyName` 未改。
- `RuntimeIdentifier` 仍为 `win-x64`，只有 zip 文件名使用 `win64`。
- CLI 的 `--version` 文本保持原格式（`repkg <版本>`），不加 `-Cli` 之类后缀。
- `SHA256SUMS.txt` 只包含两个 zip，UTF-8 无 BOM、LF 换行；生成后逐行重算比对，校验失败则流水线失败。
- Release 标题追加 `— GUI`；更新检查仍只读 latest release 的 `tag_name` / `html_url`，不依赖附件名。
- 本地离线验证可用已有 exe + 5 个 DLL 重打包，不必为了改名重新 AOT 发布。

---

## 9. v4.0.0 发布验证（已回填）

- **触发**：tag `v4.0.0` → `f973391`（`release: v4.0.0`），Run [48792626418](https://github.com/dieraun/RePKG-Enhanced/actions/runs/48792626418) 于 2026-12-11T13:36:49Z 完成，结论 `success`；唯一作业「Windows x64（NativeAOT 单文件）」（job 150009419684）于 13:36:48Z 完成。
- **版本**：`repkg --version` 输出 `repkg 4.0.0`；`Directory.Build.props` 为 `4.0.0` / `4.0.0.0`；`AssemblyName` 与 `RuntimeIdentifier=win-x64` 未改。
- **Release**：标题 `RePKG-Enhanced v4.0.0 — GUI`，只挂三个附件（两个 win64 zip + `SHA256SUMS.txt`），不再有裸 exe；发布说明已补充 4.0.0 主要变化与下载说明。
- **附件实测**：`RePKG-Enhanced-Gui-win64.zip` 72,571,495 B；`RePKG-Enhanced-Cli-win64.zip` 62,753,167 B；`SHA256SUMS.txt` 190 B。
- **CI 产物 SHA-256**：GUI zip `8fd2fb8b3613d1a3e93b7ecee13c371e7e7391eb1957c343ea938ba83a41d7ca`，CLI zip `a0288b2730ab39eccc907d4367faea6aef5256a34a6dc34a08063fae86f6f282`；与 Release 资产的 `digest` 字段及 `SHA256SUMS.txt` 逐字符一致。
- **测试**：本地 Release Rebuild 0 error / 5 个既有 xUnit1051 警告；五套测试 403 项全绿（43 / 271 / 32 / 43 / 14）；CI「单元测试」步骤同样通过。

---

## 10. v4.1.0 发布验证（已回填）

- **触发**：tag `v4.1.0` → `e7baa94`（`release: v4.1.0 版本号、发布说明与 README 截图`），Run [48986313677](https://github.com/dieraun/RePKG-Enhanced/actions/runs/48986313677) 于 2026-12-12T14:35:36Z 启动、14:39:21Z 完成，结论 `success`；唯一作业「Windows x64（NativeAOT 单文件）」（job 150670491624）于 14:39:20Z 完成。
- **版本**：本地 Release 构建的 `repkg --version` 输出 `repkg 4.1.0`；`Directory.Build.props` 为 `4.1.0` / `4.1.0.0`；`AssemblyName` 与 `RuntimeIdentifier=win-x64` 未改。GUI 关于页同步显示 4.1.0。
- **Release**：标题 `RePKG-Enhanced v4.1.0 — GUI`，只挂三个附件（两个 win64 zip + `SHA256SUMS.txt`），不再有裸 exe；发布说明已补充「v4.1.0 主要变化」11 条。`releases/latest` 已指向 v4.1.0。
- **附件实测**：`RePKG-Enhanced-Gui-win64.zip` 101,274,778 B；`RePKG-Enhanced-Cli-win64.zip` 62,789,775 B；`SHA256SUMS.txt` 190 B。
- **CI 产物 SHA-256**：GUI zip `3e16afb1fa8c60f2eed3adcd31a06af769db7aeb3ab03baa2904bdd0234a8024`，CLI zip `b1ae093bb47df9603c59aa0f2f68455693865225d4abf4282b8d6e5ab90229cc`；与 Release 资产的 `digest` 字段及 `SHA256SUMS.txt` 逐字符一致（按约定只下载 `SHA256SUMS.txt` 比对，未拉取两个 zip）。
- **测试**：本地 Release Rebuild 0 error / 5 个既有 xUnit1051 警告；五套测试 469 项全绿（Shared 304 / Tests 44 / Cli 38 / Gui 64 / Muxing 19）；CI「单元测试」步骤同样通过。

---

## 11. v5.0.0 发布验证（已回填）

- **触发**：tag `v5.0.0` → `bb291c4f5c91c42ca8dd729680c46f9df14bc3aa`（`release: v5.0.0 版本号、发布说明、中英文 README 与实机截图`），Run [50448450395](https://github.com/dieraun/RePKG-Enhanced/actions/runs/50448450395) 于 2026-12-19T05:22:13Z 启动、05:25:49Z 完成，结论 `success`；唯一作业「Windows x64（NativeAOT 单文件）」（job 155660857709）于 05:22:16Z 开始、05:25:48Z 完成，全部 19 个步骤（含检出、还原、编译、五套单测、AOT 发布 CLI/GUI、产物校验、CLI 冒烟、打包、SHA256SUMS 生成校验、上传与发布）均为 `success`。
- **版本**：本地 Release 构建的 `repkg --version` 输出 `repkg 5.0.0`；`Directory.Build.props` 为 `5.0.0` / `5.0.0.0`；`AssemblyName`、`PublishAot`、`BundleNativeLibraries` 与 `RuntimeIdentifier=win-x64` 未改。GUI 真机摘要同步显示 `v5.0.0`，关于页版本随程序集为 5.0.0。
- **Release**：标题 `RePKG-Enhanced v5.0.0 — GUI`，于 2026-12-19T05:25:44Z 发布，非 draft、非 prerelease，目标提交即上面的发布提交；`releases/latest` 已指向 `v5.0.0`。只挂三个附件（两个 win64 zip + `SHA256SUMS.txt`），无裸 exe。发布说明已更新为「v5.0.0 主要变化」，同时收录此前未单独发布的 4.1.1 改进（质量九档、尺寸策略、可读错误、JSONC、环境/配置检测）。
- **附件实测**：`RePKG-Enhanced-Gui-win64.zip` 101,730,769 B；`RePKG-Enhanced-Cli-win64.zip` 62,803,476 B；`SHA256SUMS.txt` 190 B。
- **CI 产物 SHA-256**：GUI zip `4aecddc319a3161c6127c4c603bbe85ad106e80469bfed448dbcdfd9a60c02fe`，CLI zip `9beffda8b1785ebab380367eee53992c9aae266e96aa98d9d20cd4cc69fda839`；与 Release 资产的 `digest` 字段及下载的 `SHA256SUMS.txt` 两行逐字符一致（按约定只下载 190 B 的校验文件比对，未拉取两个 zip）。
- **测试**：本地 Release 全量构建 0 error / 0 warning；五套测试 548 项全绿、0 失败（Shared 328 / Tests 45 / Cli 38 / Gui 118 / Muxing 19），BigFiles 2 项既有门禁按条件跳过；CI「单元测试」步骤同样通过。
- **README 与截图**：中英文 README 同步更新 5.0.0 特性、下载版本、便携 JSONC v8 设置、主题与动效说明及 548 项测试规模；`docs/images` 新增 10 张 `*-v5.0.png` 实机截图（1600×848，取自新 Release 构建在真实 Windows 桌面的最大化窗口：中英浅/深主窗、浅色转换页、浅色设置页、浅色关于页）。

