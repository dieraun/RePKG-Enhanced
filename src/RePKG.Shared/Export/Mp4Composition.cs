// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 导出后的收尾步骤：一个 pkg 的导出目录里若恰好只有一个顶层 .mp4，且 sounds 下至少有一个 .ogg，
// 就把两者混成 <pkg 文件名>.mp4（H.264 视频轨原样直通 + AAC 音频，进程内 libav，不起子进程）。
// 铁律：失败绝不上抛给导出主流程，一律降级成结果对象里的 Reason，由调用方记日志/打印。

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using RePKG.Muxing;

namespace RePKG.Shared.Export
{
    /// <summary>MP4 合成的三种结局。</summary>
    public enum Mp4CompositionStatus
    {
        /// <summary>已写出 MP4。</summary>
        Composed,

        /// <summary>条件不满足（没有唯一顶层 MP4、没有 ogg、原生库不可用），不做合成。</summary>
        Skipped,

        /// <summary>条件满足但合成失败（原生库报错、IO 错误）。</summary>
        Failed
    }

    /// <summary>单包合成结果；<see cref="Reason"/> 在未成功时说明原因。</summary>
    public sealed class Mp4CompositionResult
    {
        private Mp4CompositionResult(Mp4CompositionStatus status, string? outputPath, string? reason, long bytesWritten)
        {
            Status = status;
            OutputPath = outputPath;
            Reason = reason;
            BytesWritten = bytesWritten;
        }

        public Mp4CompositionStatus Status { get; }

        /// <summary>写出路径；未成功时为 null。</summary>
        public string? OutputPath { get; }

        /// <summary>跳过/失败原因；成功时为 null。</summary>
        public string? Reason { get; }

        /// <summary>写出的 MP4 字节数；未成功时为 0。</summary>
        public long BytesWritten { get; }

        public bool Success => Status == Mp4CompositionStatus.Composed;

        public bool Skipped => Status == Mp4CompositionStatus.Skipped;

        public bool Failed => Status == Mp4CompositionStatus.Failed;

        internal static Mp4CompositionResult Composed(string outputPath, long bytesWritten)
            => new Mp4CompositionResult(Mp4CompositionStatus.Composed, outputPath, null, bytesWritten);

        internal static Mp4CompositionResult Skip(string reason)
            => new Mp4CompositionResult(Mp4CompositionStatus.Skipped, null, reason, 0);

        internal static Mp4CompositionResult Fail(string reason)
            => new Mp4CompositionResult(Mp4CompositionStatus.Failed, null, reason, 0);
    }

    /// <summary>一批包的合成计数（控制台只打一行，明细留在 <see cref="Results"/> 里给日志用）。</summary>
    public sealed class Mp4CompositionSummary
    {
        private readonly List<Mp4CompositionResult> _results = new List<Mp4CompositionResult>();

        public IReadOnlyList<Mp4CompositionResult> Results => _results;

        /// <summary>成功写出数量。</summary>
        public int Composed { get; private set; }

        /// <summary>条件不满足而跳过的数量。</summary>
        public int Skipped { get; private set; }

        /// <summary>条件满足但失败的数量。</summary>
        public int Failed { get; private set; }

        /// <summary>合成产出的总字节数。</summary>
        public long BytesWritten { get; private set; }

        public int Total => _results.Count;

        internal void Add(Mp4CompositionResult result)
        {
            _results.Add(result);
            BytesWritten += result.BytesWritten;

            switch (result.Status)
            {
                case Mp4CompositionStatus.Composed:
                    Composed++;
                    break;
                case Mp4CompositionStatus.Skipped:
                    Skipped++;
                    break;
                default:
                    Failed++;
                    break;
            }
        }
    }

    /// <summary>
    /// 导出后置的 MP4 合成（pkg 里"一段视频 + 一组音效"的壁纸）。
    /// 判定规则：导出目录顶层恰好一个 <c>*.mp4</c>，且 <c>sounds/</c> 下至少一个 <c>*.ogg</c>。
    /// </summary>
    public static class Mp4Composition
    {
        /// <summary>音效目录名（pkg 内约定）。</summary>
        public const string SoundsDirectoryName = "sounds";

        /// <summary>视频源允许的扩展名（只处理已导出的 MP4）。</summary>
        private const string VideoExtension = ".mp4";

        /// <summary>音频源允许的扩展名（只支持 ogg；mp3 不处理）。</summary>
        private const string AudioExtension = ".ogg";

        /// <summary>
        /// 尝试为一个已导出的 pkg 目录合成 MP4。永不抛异常（参数为 null 除外）。
        /// </summary>
        /// <param name="packagePath">源 pkg 路径，仅用来生成输出文件名。</param>
        /// <param name="outputDirectory">该 pkg 的导出目录。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        public static Mp4CompositionResult TryCompose(
            string packagePath,
            string outputDirectory,
            CancellationToken cancellationToken = default)
        {
            if (packagePath == null) throw new ArgumentNullException(nameof(packagePath));
            if (outputDirectory == null) throw new ArgumentNullException(nameof(outputDirectory));

            try
            {
                if (!Directory.Exists(outputDirectory))
                    return Mp4CompositionResult.Skip("导出目录不存在。");

                var videos = FindTopLevelVideos(outputDirectory);

                if (videos.Count == 0)
                    return Mp4CompositionResult.Skip("没有顶层 MP4。");

                if (videos.Count > 1)
                    return Mp4CompositionResult.Skip($"顶层 MP4 有 {videos.Count} 个，无法确定视频源。");

                var audio = FindSounds(outputDirectory);

                if (audio.Count == 0)
                    return Mp4CompositionResult.Skip("sounds 目录下没有 ogg。");

                if (!Mp4Composer.IsAvailable)
                    return Mp4CompositionResult.Skip("缺少 av*.dll（FFmpeg 共享库），跳过合成。");

                var outputPath = BuildOutputPath(packagePath, outputDirectory);

                // 目标与源同名时绝不写：宁可跳过，也不能把刚导出的视频覆盖掉。
                if (string.Equals(
                        Path.GetFullPath(videos[0]),
                        Path.GetFullPath(outputPath),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return Mp4CompositionResult.Skip("目标 MP4 与源 MP4 同名，跳过以免覆盖源文件。");
                }

                var result = Mp4Composer.Compose(
                    new Mp4ComposeRequest(videos[0], audio, outputPath),
                    cancellationToken);

                return Mp4CompositionResult.Composed(outputPath, result.BytesWritten);
            }
            catch (OperationCanceledException)
            {
                return Mp4CompositionResult.Skip("已取消。");
            }
            catch (Exception ex)
            {
                return Mp4CompositionResult.Fail(ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// 对一批已完成的导出任务逐包合成（整包失败或没有输出目录的直接跳过）。
        /// 合成异常不会外泄：<see cref="TryCompose"/> 已经全部吞掉。
        /// </summary>
        public static Mp4CompositionSummary ComposeExported(
            IEnumerable<ExportJobResult> jobs,
            CancellationToken cancellationToken = default)
        {
            if (jobs == null) throw new ArgumentNullException(nameof(jobs));

            var summary = new Mp4CompositionSummary();

            foreach (var job in jobs)
            {
                if (job == null || job.FatalError != null || string.IsNullOrEmpty(job.OutputDirectory))
                    continue;

                summary.Add(TryCompose(job.PackagePath, job.OutputDirectory!, cancellationToken));
            }

            return summary;
        }

        /// <summary>输出文件名：<c>&lt;pkg 文件名&gt;.mp4</c>（含原扩展名，避免与包内视频同名）。</summary>
        private static string BuildOutputPath(string packagePath, string outputDirectory)
            => Path.Combine(outputDirectory, Path.GetFileName(packagePath) + ".mp4");

        /// <summary>导出目录顶层的 MP4（不递归）。</summary>
        private static List<string> FindTopLevelVideos(string outputDirectory)
        {
            var videos = new List<string>();

            foreach (var path in Directory.EnumerateFiles(outputDirectory, "*", SearchOption.TopDirectoryOnly))
            {
                if (string.Equals(Path.GetExtension(path), VideoExtension, StringComparison.OrdinalIgnoreCase))
                    videos.Add(path);
            }

            videos.Sort(StringComparer.Ordinal);

            return videos;
        }

        /// <summary><c>sounds/</c> 下（任意深度）的 ogg，按相对路径排序，保证合成顺序稳定。</summary>
        private static List<string> FindSounds(string outputDirectory)
        {
            var soundsRoot = Path.Combine(outputDirectory, SoundsDirectoryName);
            var audio = new List<string>();

            if (!Directory.Exists(soundsRoot))
                return audio;

            foreach (var path in Directory.EnumerateFiles(soundsRoot, "*", SearchOption.AllDirectories))
            {
                if (string.Equals(Path.GetExtension(path), AudioExtension, StringComparison.OrdinalIgnoreCase))
                    audio.Add(path);
            }

            audio.Sort(StringComparer.Ordinal);

            return audio;
        }
    }
}
