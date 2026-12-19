# 重构 Phase 2 记录：不可变探测、统一解码与编码切换

## 目标架构落地

1. **不可变 Core 模型**（src/RePKG.Core/Texture/Info/）：TexHeaderInfo、TexMipmapInfo、TexFrameInfoInfo、TexInfo（含 TexImageInfo）。保留 Header.ImageWidth/ImageHeight 裁剪语义、TotalMipmapCount、每层 DataOffset/StoredBytes/DecompressedBytes/IsLz4Compressed，以及 GIF 多 image 与浮点帧矩形。
2. **TexProbe**（Application/Texture/Decoding）：复用上游 Header/Container/FrameInfo 读取顺序与全部魔数、计数上限校验，以 readMipmapBytes:false 跳过像素区，只在可 seek 流上移动指针；输出纯元数据 TexInfo。计数流单测读取 <1 KiB。
3. **MipmapSelectionPolicy**：PreviewQualityMode、PreviewMipmapSize 与选层算法从 GUI 迁入 Application.Texture.Decoding；保留 Auto/High/Medium/Fast 原断言；新增 Choose(TexInfo, 存储预算, 解码预算, mode, vw, vh) 返回选中原始层下标或 NoFittingMipmap / BudgetExceeded / TooLarge。GUI PreviewMipmapPlanner 删除，GUI 仅引用策略。
4. **TexDecoder / DecodedTex**：按 TexInfo 只 seek 选中层，ArrayPool 租用像素缓冲，DecodedTex.Dispose 全路径归还。LZ4 长度/损坏、DXT 非法尺寸、单层存储上限、累计估算解码预算都抛 TexReadException(TexErrorCode)。兼容旧错误文案中的“解码后超出内存预算”检索。DXT.DecompressImageInto 直接写调用方缓冲；位运算核心未改。
5. **ITexImageEncoder**：TexToImageConverter 实现新 Write(DecodedTex,...)，同时保留旧 WriteTo(ITex) 兼容 API 供历史单测。新 PNG 路径对 RGBA8888 使用固定 GCHandle + SKBitmap.InstallPixels 零拷贝编码，不再复制第二份 64 MB SKBitmap；R8/RG88 仍复用 SkiaPixels 展开。GIF 由 DecodedTex 的多 image 池化缓冲零拷贝包装后复用原 GifFrameEnumerator/量化/LZW，输出逐字节一致。视频贴图直接写原始 ftyp 载荷。
6. **TexJsonInfoGenerator.GenerateInfo(TexInfo)**：字段顺序/布尔字面量/缩进与原重载一致；单个 mipmap 的 nomip="true"，多级只读 mipmap0 时仍由 TotalMipmapCount 输出 nomip="false"。
7. **调用方切换**：
   - Shared.TexEntryConverter：包条目 Convert 与独立文件 ConvertFile 均改为 TexProbe → TexDecoder(MipmapLevel=0) → 新 encoder / TexInfo JSON；tex-read 与 decode 分阶段计时；TexReadException 的 MipmapTooLarge / DecodeBudgetExceeded / Lz4Corrupt 与 OOM 降级原始 .tex，其余错误失败；IEntryConverter/IEntryOutputPlanner 契约未变。
   - Gui.PreviewService.LoadTex：单次 open() → TexProbe → 策略选层 → TexDecoder(选中层) → encoder 写 MemoryStream；视频贴图判定直接由 TexInfo.IsVideoTexture 得出，封面解码也复用同一流与新产品，不再 new 旧 TexReader/TexToImageConverter 探测栈。
   - Cli.TexCommand 只经 TexEntryConverter.ConvertFile，无直接 TexReader 调用；其余项目也零直接旧读取栈调用（仅 TexProbe 内部复用旧 metadata 读取器、旧兼容单测保留）。

## 验收数据

- Release 全量构建：**0 Warning / 0 Error**。
- 金样本 tests/golden/manifest.json 原基线未改动：28 个输出逐字节 SHA-256/长度全部一致。GoldenOutputTests 的直接样本与完整 pkg 导出都已切到 TexProbe + TexDecoder + ITexImageEncoder 新路径，证明 PNG/GIF/MP4/JSON/nomip/manifest 无行为漂移。
- 测试总数：最终 638 passed / 0 failed（Shared 383 / Tests 56 / Cli 38 / Gui 142 / Muxing 19）；其中 Phase 2 新增 TexProbe 3 项、TexDecoder 7 项；既有 DXT、TexReader、JSON、GIF、Preview、CLI、Muxing、BigFiles 门禁全部保持。
- 性能：见 docs/16-refactor-phase3.md；新路径总耗时与基线噪声范围内，峰值内存显著下降。
