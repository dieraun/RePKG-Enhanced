# 重构 Phase 0 基准记录（v5.0.0，重构前）

- 基线提交：1e76cc5（main，v5.0.0 保持不动；B1–B7 等上一份审查修复已在 e2bc43b/8f55d9e 落地）。
- 本文件记录**任何 TEX/包读取重构开始之前**的金样本与性能基线，供 Phase 1–3 逐项对比。
- 编译与测试环境：Windows x64，Intel Pentium G2010（2 逻辑处理器），7.9 GiB 内存，.NET SDK 10.0.405，Release 构建。

## 1. 金样本 SHA-256 基线

- 清单：tests/golden/manifest.json（schema 1，win-x64，共 28 个输出文件）。
- 生成/校验入口：tests/RePKG.Tests/Golden/GoldenOutputTests.cs；仅在需要重建基线时设 REPKG_UPDATE_GOLDEN=1。
- 语料：RGBA8888 单层/两级 mipmap；DXT1 5×3、DXT3 6×5、DXT5 7×9（非 4 倍数边界）；RG88 5×3；R8 7×2；真实 K4os LZ4 压缩的两级 mipmap；双 image + 4 帧矩形裁剪 GIF；TEXB0004 FIF_MP4 视频贴图原样透传；一个合成 pkg 走 ExportQueue + TexEntryConverter 的 Media + IncludeMaterialJson 导出。
- 完整导出产出：materials/pack.json（素材 JSON 联动）、tex_single.png/.json（nomip=true）、tex_multi.png/.json（两级只解 mipmap0，但 JSON nomip=false）、video.mp4/.json、manifest.json；notes/ignored.txt 未进入媒体模式输出。
- 唯一规范化：manifest.json 的 packagePath 是绝对路径，对拍前替换为 <golden-package>，其余文件全部按原始输出字节计算 SHA-256 与长度。

## 2. CLI --stats 与峰值工作集基线（Phase 0）

复现脚本：scripts/bench/run-benchmark.mjs（node scripts/bench/run-benchmark.mjs）。脚本在 artifacts/bench-corpus 合成固定语料，通过 Release CLI repkg extract --stats --lang en 逐样本运行，并轮询子进程 PeakWorkingSet64。单次运行，存在正常调度噪声；Phase 1–2 验收允许 ±5% 回退噪声，Phase 3 内存应明显下降。

固定语料：

| 样本 | 输入特征 |
|---|---|
| rgba4096 | 4096×4096 RGBA8888 单级，含半透明像素 |
| dxt5_4096 | 4096×4096 DXT5（16 MiB 压缩输入，解压后 64 MiB RGBA） |
| gif1024x16 | 1024×1024 RGBA spritesheet，16 帧全画布动画 |
| video_tex | TEXB0004 FIF_MP4 视频贴图，1 MiB 合法 ftyp 载荷 |

实测（重构前）：

| 样本 | PeakWorkingSet64 | tex-read | decode* | png-encode | gif-quantize | gif-lzw | write | read-index | open-package |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| rgba4096 | 163.1 MiB | 74.4 ms | 0（未单列） | 1338.2 ms | — | — | 1491.9 ms | 23.6 ms | 5.3 ms |
| dxt5_4096 | 183.0 MiB | 478.0 ms | 0（含在 tex-read） | 3763.1 ms | — | — | 4434.1 ms | 13.7 ms | 11.1 ms |
| gif1024x16 | 111.7 MiB | 31.5 ms | 0（含在 tex-read） | — | 4506.5 ms（16 次） | 509.6 ms（16 次） | 5360.1 ms | 14.3 ms | 6.2 ms |
| video_tex | 32.7 MiB | 18.7 ms | 0 | — | — | — | 26.6 ms | 14.3 ms | 6.0 ms |

说明：旧管线的 TexImageReader 把 LZ4/DXT 解压计入 tex-read，decode 阶段计数为 0；write 包含 PNG/GIF 编码之外的原子文件写入耗时。queue-wait 约 33.5–49.4 ms，属等待/调度噪声，未列入本表主列。原始机器可读结果在运行时输出到 artifacts/bench-baseline.json（忽略目录）。

## 3. 死代码清单（Phase 1 清理）

全仓引用核对确认，下列上游写入栈只被自身或彼此引用，无产品调用点：

- RePKG.Application/Texture/Writer/：TexWriter、TexHeaderWriter、TexImageContainerWriter、TexImageWriter、TexFrameInfoContainerWriter、TexMipmapCompressor（6 文件）
- RePKG.Core/Texture/Interfaces/Writer/：ITexWriter、ITexHeaderWriter、ITexImageContainerWriter、ITexImageWriter、ITexFrameInfoContainerWriter、ITexMipmapCompressor（6 接口）
- RePKG.Core/Package/Interfaces/IPackageWriter.cs
- RePKG.Application/Package/PackageWriter.cs（唯一测试引用 PackageStreamingTests.PackageWriter_RoundTripsNonAsciiPaths 随清理移除；读包语义由 PackageReader/PackageFileSource 测试继续覆盖）

处理方式选文档建议 A：直接删除，依赖历史与上游 MIT tag 可追溯；不把 entry.Bytes 整块模型继续带入新接口。
