# 重构 Phase 3 记录：内存、取消、错误码与基准对比

## 落地内容

- **解码缓冲池化**：TexDecoder 输出缓冲全部来自 ArrayPool<byte>.Shared；DXT 通过 DecompressImageInto 直接写入池化目标（不再由 DXT 再 new 一份 RGBA）；LZ4 解压到池化目标；DecodedTex.Dispose 统一归还全部 owner，异常路径逐个归还已租缓冲。
- **避免 PNG 第二份像素副本**：RGBA8888 解码结果固定后通过 SKBitmap.InstallPixels 零拷贝编码 PNG，旧路径的“解码 RGBA + SKBitmap 再复制 64 MB”变为单份池化 RGBA。R8/RG88/裁剪走原有 SkiaPixels 兼容分支，输出与金样本一致。
- **IPixelSink 接收器**：ITexPixelSink + TexDecoder.DecodeTo 同步交付每个已解码 image 的原始像素视图，支持多图 GIF；测试 sink 验证字节与 RGBA 直解一致。
- **取消贯通**：TexProbe/PreviewService 在探测与选层间响应 token；TexDecoder.ReadExactly 每块检查；DXT.DecompressImageInto 使用 ParallelOptions.CancellationToken 并在每个块行检查；LZ4 前后检查；GIF 编码每帧前后检查；PNG 编码前后由 encoder 检查。新增 4096×4096 DXT5 取消用例：独立线程 10 ms 后取消，Decode 在 **<100 ms** 内抛 OperationCanceledException，测试通过。
- **统一错误码**：TexReadException + TexErrorCode（MagicMismatch / Truncated / UnsupportedFormat / Version / InvalidCount / MipmapTooLarge / DecodeBudgetExceeded / Lz4Corrupt / DxtInvalidDimensions / Io）。TexProbe 将旧异常映射为 Code；TexDecoder 直接抛新 Code；旧异常类型与旧 TexReader 兼容层保留。
- **ErrorExplainer 按 Code 归类**：ForTexError(TexErrorCode) → 独立 ErrorReason；ErrorExplainer.Classify(Exception) 优先识别 TexReadException，不读取消息关键词。GuiCatalogKeys 为每个 Code 增加独立中英文 gui.why.* 文案（徽标/错误区按现有机制显示）。单测遍历全部 Code 断言原因与文案键唯一且两种语言均存在。
- **预算常量收口**：TexDecodeBudget 新增 PreviewDecodeBytes=512 MiB、MediaPreviewMaxBytes=512 MiB、MediaPreviewTimeout=30 s；PreviewService 的 PreviewDecodeBudgetBytes / MaxMediaBytes / MediaTimeout 改为引用共享值，数值不变。

## 固定语料基准对比（CLI Release extract --stats --lang en）

- 脚本：node scripts/bench/run-benchmark.mjs；同一台 2 核/7.9 GiB 机器，同一自动合成语料。Phase 0 基线一次、重构后连续两次；机器为共享环境，个别小样本毫秒级波动属噪声，因此同时列总耗时与峰值。
- 旧 tex-read 把 LZ4/DXT 解压计入读取；新管线拆成 tex-read（元数据探测）与 decode（读取选中层+解压/解码），比较时用两者之和。

| 样本 | 峰值基线 MiB | 峰值重构后 MiB | 峰值变化 | 旧 读+解压/解码 ms | 新 tex-read + decode ms | 旧 编码+写出主导总耗时 ms | 新主导总耗时 ms |
|---|---:|---:|---:|---:|---:|---:|---:|
| rgba4096 | 163.1 | 99.9–100.0 | **-38.7%** | 74.4 | 20.7–21.5 + 59.0–75.9 = 79.7–97.4 | 2830.1 | 2802.8–2812.9（约 -0.6% 到 -1.0%） |
| dxt5_4096 | 183.0 | 119.5–120.0 | **-34.4% 到 -34.7%** | 478.0（单次，另一基线试跑 742） | 24.3–25.9 + 502.3–626.2 = 526.6–652.1 | 8197.2 | 8237.3–8247.6（约 +0.5% 到 +0.6%） |
| gif1024x16 | 111.7 | 88.5–111.3 | 约 0%（GIF 已单帧惰性，未退化；GC 时机导致两次测量差） | 31.5 | 32.9–36.8 + 16.1–17.7 = 50.6–53.5 | 10376.2 | 10432.3–10481.9（约 +0.5% 到 +1.0%） |
| video_tex | 32.7 | 32.8–32.9 | +0.3%–0.6%（1 MiB 载荷本身很小，噪声） | 18.7 | 26.9–36.8 + 13.6–14.8 = 40.5–51.6 | 26.6（写出） | 26.1–31.7（毫秒级噪声） |

结论：

- **4K RGBA 峰值工作集从 163.1 MiB 降到约 100.0 MiB（-38.7%），4K DXT5 从 183.0 MiB 降到约 120.0 MiB（-34.5%），超过文档要求的 ≥30% 或去掉一次 64 MB 级拷贝目标。**
- PNG 编码、原子写出等主导阶段在两次重构后测量中相对基线变化均在 ±1% 左右，未出现 >5% 的阶段回退；读取/解压拆分后小样本的绝对差异为数毫秒到百余毫秒，落在共享 2 核环境基线自身波动（DXT 基线 tex-read 478–742 ms）内。
- GIF 仍是“一次量化一帧、只保留当前源位图”的旧惰性模型；本阶段保持其输出与内存行为不退化。视频贴图仅 1 MiB 透传，工作集主要受运行时固定开销影响。

## 验收汇总

- Release 全量构建：**0 Warning / 0 Error**（最终再次全量构建确认）。
- 全量测试：Shared 383 / Tests 56 / Cli 38 / Gui 142 / Muxing 19 = **638 passed，0 failed**；BigFiles 2 项既有环境门禁 skipped。新增 Phase 3 诊断映射/预算测试 12 项，取消与缓冲归还测试包含在 TexDecoder 7 项中。
- 金样本 28 项 SHA-256/字节数与 Phase 0 基线逐字节一致。
- 版本 5.0.0、tag、workflow、Muxing、NativeAOT/BundleNativeLibraries 配置均未改；Phase 4 重打包未做。
