// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// --stats 的分段计时容器：各阶段用 Interlocked 累加，导出结束后一次性快照。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace RePKG.Shared.Export
{
    /// <summary>可计时的转换阶段（对应规格 §5 ①）。</summary>
    public enum ConversionStage
    {
        /// <summary>打开 pkg 文件句柄。</summary>
        PackageOpen,

        /// <summary>读取 pkg 条目表。</summary>
        PackageIndex,

        /// <summary>排队等待 worker。</summary>
        QueueWait,

        /// <summary>非 TEX 条目的流式拷贝。</summary>
        Copy,

        /// <summary>解析 TEX 头与条目表。</summary>
        TexRead,

        /// <summary>LZ4/DXT 解压解码。</summary>
        Decode,

        /// <summary>PNG 编码。</summary>
        PngEncode,

        /// <summary>GIF 调色板量化。</summary>
        GifQuantize,

        /// <summary>GIF LZW 写出。</summary>
        GifLzw,

        /// <summary>落盘（原子写入提交）。</summary>
        Write
    }

    /// <summary>线程安全的分段计时器。</summary>
    public sealed class ExportMetrics : RePKG.Application.Texture.IConversionStageTimer
    {
        private static readonly string[] StageNames =
        {
            "open-package", "read-index", "queue-wait", "copy", "tex-read",
            "decode", "png-encode", "gif-quantize", "gif-lzw", "write"
        };

        private readonly long[] _ticks = new long[StageNames.Length];
        private readonly long[] _counts = new long[StageNames.Length];

        /// <summary>累加一个阶段的耗时。</summary>
        public void Add(ConversionStage stage, TimeSpan elapsed)
        {
            var index = (int) stage;

            if (index < 0 || index >= _ticks.Length || elapsed <= TimeSpan.Zero) return;

            Interlocked.Add(ref _ticks[index], elapsed.Ticks);
            Interlocked.Increment(ref _counts[index]);
        }

        /// <summary>用秒表测一段代码并累加。</summary>
        public void Measure(ConversionStage stage, Stopwatch stopwatch)
        {
            Add(stage, stopwatch.Elapsed);
        }

        /// <summary>各阶段累计耗时；数量为 0 的阶段也保留（值为 0）。</summary>
        /// <summary>应用层计时回调：阶段名使用与应用层共享的一套字符串。</summary>
        public void Add(string stage, TimeSpan elapsed)
        {
            switch (stage)
            {
                case "tex-read": Add(ConversionStage.TexRead, elapsed); break;
                case "decode": Add(ConversionStage.Decode, elapsed); break;
                case "png-encode": Add(ConversionStage.PngEncode, elapsed); break;
                case "gif-quantize": Add(ConversionStage.GifQuantize, elapsed); break;
                case "gif-lzw": Add(ConversionStage.GifLzw, elapsed); break;
                case "write": Add(ConversionStage.Write, elapsed); break;
                case "copy": Add(ConversionStage.Copy, elapsed); break;
                default: break;
            }
        }

        public IReadOnlyList<ExportStageTiming> Snapshot()
        {
            var result = new List<ExportStageTiming>(StageNames.Length);

            for (var i = 0; i < StageNames.Length; i++)
            {
                result.Add(new ExportStageTiming(
                    StageNames[i],
                    TimeSpan.FromTicks(Interlocked.Read(ref _ticks[i])),
                    Interlocked.Read(ref _counts[i])));
            }

            return result;
        }
    }

    /// <summary>单个阶段的累计耗时与次数。</summary>
    public sealed class ExportStageTiming
    {
        public ExportStageTiming(string name, TimeSpan elapsed, long count)
        {
            Name = name;
            Elapsed = elapsed;
            Count = count;
        }

        public string Name { get; }
        public TimeSpan Elapsed { get; }
        public long Count { get; }
    }
}
