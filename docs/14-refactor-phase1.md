# 重构 Phase 1 记录：基础层收口与死代码清理

## 修改内容

1. **Core 升级 net10.0**：src/RePKG.Core/RePKG.Core.csproj 目标框架由 netstandard2.0 改为 net10.0；Application 注释同步。Core 的枚举数值、格式表、DXT 位运算核心保持原样。
2. **PackageFileSource 路径索引**：打开包时一次构造 Ordinal Dictionary（保留首次出现的重复条目语义，新增 DuplicatePathCount 只读诊断）；FindEntry 由 O(n) 线性扫描改为 O(1)。新增 tests/RePKG.Tests/Package/PackageFileSourceIndexTests.cs，覆盖重复路径、非 ASCII 路径、区分大小写与缺失/空值。
3. **统一 EntryClassifier**：新增 RePKG.Application.Texture.EntryClassifier（EntryContentKind + 扩展名/音频扩展名/TEX 视频贴图头部探测），包内条目与独立文件各一个入口；坏头/权限错误降级为扩展名分类不中断清单。GUI EntryKinds 仅保留界面枚举映射，PackageMode.LoadPackage 与 ConvertMode.Classify 改为委托；Shared.AudioFormats.Supported 也由该唯一音频扩展名表生成。
4. **预览 TEX 合并开流**：PreviewService.LoadTex 只调用一次 open()，在同一可 seek 条目流上完成旧读取栈探测 → Position=0 → 按层解码；视频贴图由 probe 的 Header flags 判定，封面提取复用同一流，去掉独立 VideoTextureProbe 开流与第二次解析。保留内部 LoadTexForTests 计数钩子，tests/RePKG.Tests.Gui/RefactorPhase1Tests.cs 断言静态 RGBA 与视频 TEX 两条路径均只 open 一次。
5. **清理死代码写入栈**：按 docs/13-refactor-baseline.md §3 删除 Application/Texture/Writer 6 文件、Core Texture Writer 接口 6 个、IPackageWriter、PackageWriter；移除仅验证 PackageWriter 的旧单测。上游 MIT 许可与 LICENSE-RePKG 保留。

## 验收

- 全量 Release 构建：Build succeeded，**0 Warning / 0 Error**。
- 全量测试：Shared 372 / Tests 46 / Cli 38 / Gui 140 / Muxing 19 = **615 passed，0 failed，0 skipped**；BigFiles 2 项既有门禁未开启按条件 skipped。
- 金样本：tests/golden/manifest.json 28 项逐字节 SHA-256/长度全部一致（GoldenOutputTests 在 Tests 46 中通过）。
- 死代码残留扫描：TexWriter/TexHeaderWriter/TexImageWriter/TexMipmapCompressor/PackageWriter 等在产品源码与测试中零引用（仅基线文档历史说明）。
- 回归：B1–B16/O1–O8 的既有 65 项审查回归全部继续通过；GUI/CLI/Muxing 行为未回退。
- Phase 4 重打包未执行（仅用户明确要求时做）。
