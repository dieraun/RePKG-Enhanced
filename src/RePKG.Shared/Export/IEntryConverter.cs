// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 导出链路的可插拔转换器：让 TEX→PNG 这类"条目内容变换"也走同一条队列与同一套原子写入，
// 而不是让 CLI / GUI 各自在入口层写一套条目循环。

using System;
using System.Threading;
using RePKG.Application.Package;
using RePKG.Core.Package;

namespace RePKG.Shared.Export
{
    /// <summary>一次条目转换的结果分类。</summary>
    public enum ConversionOutcome
    {
        /// <summary>转换成功，写出了主输出。</summary>
        Converted,

        /// <summary>按"不覆盖"规则跳过。</summary>
        Skipped,

        /// <summary>超过单条 TEX 上限：未转换，原样导出 .tex（单独计入"超限"）。</summary>
        SkippedByLimit
    }

    /// <summary>一次条目转换的结果。</summary>
    public readonly struct ConversionResult
    {
        public ConversionResult(
            string? primaryPath,
            long bytesWritten,
            ConversionOutcome outcome = ConversionOutcome.Converted,
            string? reason = null)
        {
            PrimaryPath = primaryPath;
            BytesWritten = bytesWritten;
            Outcome = outcome;
            Reason = reason;
        }

        /// <summary>主输出文件路径；为 null 表示按"不覆盖"规则跳过。</summary>
        public string? PrimaryPath { get; }

        public long BytesWritten { get; }

        /// <summary>结果分类。</summary>
        public ConversionOutcome Outcome { get; }

        /// <summary>降级/跳过的具体原因（可空）；用于导出日志与界面提示。</summary>
        public string? Reason { get; }

        public bool Skipped => Outcome == ConversionOutcome.Skipped;

        /// <summary>是否因超过单条上限而降级为原始导出。</summary>
        public bool SkippedByLimit => Outcome == ConversionOutcome.SkippedByLimit;

        public static ConversionResult Skip => new ConversionResult(null, 0, ConversionOutcome.Skipped);

        /// <summary>超过上限：导出原始 .tex，并把计为"超限"而不是失败。</summary>
        public static ConversionResult Limit(string rawTexPath, long bytesWritten, string? reason = null)
            => new ConversionResult(rawTexPath, bytesWritten, ConversionOutcome.SkippedByLimit, reason);
    }

    /// <summary>
    /// 条目转换器。实现方负责按 <see cref="ExportOptions"/> 决定是否覆盖，并自行原子写入输出。
    /// </summary>
    /// <summary>
    /// 可选：转换器声明一条源条目在给定目标路径下可能写出的全部路径。
    /// 导出队列据此对派生目标（例如 a.tex → a.png / a.json）与同名的直接条目串行，避免并发互相覆盖。
    /// 未实现的转换器只按其 <c>targetPath</c> 本身加锁。
    /// </summary>
    public interface IEntryOutputPlanner
    {
        /// <summary>返回本次转换可能写出的绝对/相对路径集合（保守超集即可，扩展名可能在解码后才知道）。</summary>
        System.Collections.Generic.IReadOnlyCollection<string> GetPlannedOutputPaths(
            PackageEntry entry,
            string targetPath,
            ExportOptions options);
    }

    public interface IEntryConverter
    {
        /// <summary>是否由本转换器处理该条目。</summary>
        bool CanConvert(PackageEntry entry);

        /// <summary>
        /// 把条目转换后写入 <paramref name="targetPath"/> 所在位置。
        /// <paramref name="targetPath"/> 是队列按条目路径推导出的目标路径（扩展名未必正确，实现方可改写）。
        /// </summary>
        ConversionResult Convert(
            PackageFileSource source,
            PackageEntry entry,
            string targetPath,
            ExportOptions options,
            CancellationToken cancellationToken);
    }
}
