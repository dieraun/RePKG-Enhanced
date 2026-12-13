// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 导出后/手动目录的 MP4 合成内核：查找视频与音频，交给 Mp4Composer 混流。
// 铁律：失败绝不上抛给导出主流程，一律降级成结果对象里的 Reason，由调用方记日志/打印。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using RePKG.Muxing;

namespace RePKG.Shared.Export
{
    /// <summary>MP4 合成的三种结局。</summary>
    public enum Mp4CompositionStatus
    {
        /// <summary>已写出 MP4。</summary>
        Composed,

        /// <summary>条件不满足（没有可用视频、原生库不可用等），不做合成。</summary>
        Skipped,

        /// <summary>条件满足但合成失败（原生库报错、IO 错误）。</summary>
        Failed
    }

    /// <summary>单包/单目录合成结果；<see cref="Reason"/> 在未成功时说明原因。</summary>
    public sealed class Mp4CompositionResult
    {
        private Mp4CompositionResult(
            Mp4CompositionStatus status,
            string? outputPath,
            string? reason,
            long bytesWritten,
            string? sourceVideoPath,
            IReadOnlyList<string>? sourceAudioPaths,
            IReadOnlyList<string>? skippedAudioPaths,
            bool transcoded,
            string? note)
        {
            Status = status;
            OutputPath = outputPath;
            Reason = reason;
            BytesWritten = bytesWritten;
            SourceVideoPath = sourceVideoPath;
            SourceAudioPaths = sourceAudioPaths ?? Array.Empty<string>();
            SkippedAudioPaths = skippedAudioPaths ?? Array.Empty<string>();
            Transcoded = transcoded;
            Note = note;
        }

        public Mp4CompositionStatus Status { get; }

        /// <summary>写出路径；未成功时为 null。</summary>
        public string? OutputPath { get; }

        /// <summary>跳过/失败原因；成功时为 null。</summary>
        public string? Reason { get; }

        /// <summary>写出的 MP4 字节数；未成功时为 0。</summary>
        public long BytesWritten { get; }

        /// <summary>实际选中的视频源；未选中时为 null。</summary>
        public string? SourceVideoPath { get; }

        /// <summary>实际选中的音频源（按写入顺序）。</summary>
        public IReadOnlyList<string> SourceAudioPaths { get; }

        /// <summary>位于 sounds/ 下但扩展名不支持合成、已跳过的音频（P1-3：不再静默丢弃）。</summary>
        public IReadOnlyList<string> SkippedAudioPaths { get; }

        /// <summary>视频轨是否经过有损转码。</summary>
        public bool Transcoded { get; }

        /// <summary>成功时的附加说明（转码有损、覆盖已有文件等）。</summary>
        public string? Note { get; }

        public bool Success => Status == Mp4CompositionStatus.Composed;

        public bool Skipped => Status == Mp4CompositionStatus.Skipped;

        public bool Failed => Status == Mp4CompositionStatus.Failed;

        internal static Mp4CompositionResult Composed(
            string outputPath,
            long bytesWritten,
            string? sourceVideoPath,
            IReadOnlyList<string> sourceAudioPaths,
            IReadOnlyList<string> skippedAudioPaths,
            bool transcoded,
            string? note)
            => new Mp4CompositionResult(
                Mp4CompositionStatus.Composed,
                outputPath,
                null,
                bytesWritten,
                sourceVideoPath,
                sourceAudioPaths,
                skippedAudioPaths,
                transcoded,
                note);

        internal static Mp4CompositionResult Skip(
            string reason,
            string? sourceVideoPath = null,
            IReadOnlyList<string>? sourceAudioPaths = null,
            IReadOnlyList<string>? skippedAudioPaths = null)
            => new Mp4CompositionResult(Mp4CompositionStatus.Skipped, null, reason, 0, sourceVideoPath, sourceAudioPaths, skippedAudioPaths, false, null);

        internal static Mp4CompositionResult Fail(
            string reason,
            string? sourceVideoPath = null,
            IReadOnlyList<string>? sourceAudioPaths = null,
            IReadOnlyList<string>? skippedAudioPaths = null)
            => new Mp4CompositionResult(Mp4CompositionStatus.Failed, null, reason, 0, sourceVideoPath, sourceAudioPaths, skippedAudioPaths, false, null);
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
    /// 目录级 MP4 合成内核。优先 materials/ 与 sounds/，找不到时递归整个目录；
    /// CLI 用 &lt;包文件名&gt;.mp4，GUI 目录合成用 &lt;目录名&gt;.mp4。
    /// </summary>
    public static class Mp4Composition
    {
        /// <summary>音效目录名（pkg 内约定，仅作首选）。</summary>
        public const string SoundsDirectoryName = "sounds";

        /// <summary>贴图/媒体目录名（仅作首选）。</summary>
        public const string MaterialsDirectoryName = "materials";

        private const string VideoExtension = ".mp4";

        /// <summary>
        /// 尝试为一个已导出的 pkg 目录合成 MP4，输出名保持 &lt;包文件名&gt;.mp4（CLI 兼容契约）。
        /// 永不抛异常（参数为 null 除外）。
        /// </summary>
        public static Mp4CompositionResult TryCompose(
            string packagePath,
            string outputDirectory,
            CancellationToken cancellationToken = default)
        {
            if (packagePath == null) throw new ArgumentNullException(nameof(packagePath));

            return ComposeFrom(
                outputDirectory,
                outputDirectory,
                Path.GetFileName(packagePath) + ".mp4",
                Mp4EncodeQuality.Balanced,
                cancellationToken);
        }

        /// <summary>GUI 目录合成：输出名为 &lt;目录名&gt;.mp4。</summary>
        public static Mp4CompositionResult ComposeDirectory(
            string outputDirectory,
            CancellationToken cancellationToken = default)
            => ComposeDirectory(outputDirectory, Mp4EncodeQuality.Balanced, cancellationToken);

        /// <summary>GUI 目录合成：输出名为 &lt;目录名&gt;.mp4，可指定质量档。</summary>
        public static Mp4CompositionResult ComposeDirectory(
            string outputDirectory,
            Mp4EncodeQuality quality,
            CancellationToken cancellationToken = default)
        {
            if (outputDirectory == null) throw new ArgumentNullException(nameof(outputDirectory));

            var name = new DirectoryInfo(Path.GetFullPath(outputDirectory)).Name;

            if (string.IsNullOrWhiteSpace(name))
                name = "output";

            return ComposeFrom(outputDirectory, outputDirectory, name + ".mp4", quality, cancellationToken);
        }

        /// <summary>
        /// 兼容入口：在输出目录内查找素材并把结果写回同一目录。
        /// 新代码应使用 <see cref="ComposeFrom"/>，它允许输出到独立目录。
        /// </summary>
        public static Mp4CompositionResult Compose(
            string outputDirectory,
            string outputFileName,
            CancellationToken cancellationToken = default)
            => ComposeFrom(outputDirectory, outputDirectory, outputFileName, Mp4EncodeQuality.Balanced, cancellationToken);

        /// <summary>
        /// 合成内核：在 <paramref name="sourceDirectory"/> 查找素材，把结果写到
        /// <paramref name="outputDirectory"/>/<paramref name="outputFileName"/>。
        /// GUI、CLI 与转换模式必须走这里，不得各自实现查找/合成。
        /// </summary>
        public static Mp4CompositionResult ComposeFrom(
            string sourceDirectory,
            string outputDirectory,
            string outputFileName,
            Mp4EncodeQuality quality = Mp4EncodeQuality.Balanced,
            CancellationToken cancellationToken = default)
        {
            if (sourceDirectory == null) throw new ArgumentNullException(nameof(sourceDirectory));
            if (outputDirectory == null) throw new ArgumentNullException(nameof(outputDirectory));
            if (outputFileName == null) throw new ArgumentNullException(nameof(outputFileName));

            try
            {
                if (string.IsNullOrWhiteSpace(outputFileName) ||
                    !string.Equals(Path.GetFileName(outputFileName), outputFileName, StringComparison.Ordinal) ||
                    outputFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    return Mp4CompositionResult.Fail("输出文件名无效：" + outputFileName);
                }

                if (!Directory.Exists(sourceDirectory))
                    return Mp4CompositionResult.Skip("导出目录不存在。");

                var root = Path.GetFullPath(sourceDirectory);
                var targetRoot = Path.GetFullPath(outputDirectory);
                var outputPath = Path.Combine(targetRoot, outputFileName);
                var enumerated = EnumerateFiles(root);
                var files = enumerated.Files;
                var skippedAudio = enumerated.SkippedAudio;

                var video = SelectVideo(files, root, outputPath);

                if (video.Ambiguous.Count > 0)
                {
                    return Mp4CompositionResult.Skip(
                        "找到多个同优先级视频，无法确定视频源：" +
                        string.Join("、", video.Ambiguous.Select(path => Relative(root, path))),
                        skippedAudioPaths: skippedAudio);
                }

                if (video.Selected == null)
                    return Mp4CompositionResult.Skip("没有找到可合成的 MP4 视频（已递归搜索整个目录）。", skippedAudioPaths: skippedAudio);

                var audio = SelectAudio(files, root);

                if (!Mp4Composer.IsAvailable)
                    return Mp4CompositionResult.Skip("缺少 av*.dll（FFmpeg 共享库），跳过合成。", video.Selected, audio, skippedAudio);

                var outputExisted = File.Exists(outputPath);

                var result = Mp4Composer.Compose(
                    new Mp4ComposeRequest(video.Selected, audio, outputPath, quality, AllowNoAudio: true),
                    cancellationToken);

                var note = result.Note;

                if (outputExisted)
                    note = string.IsNullOrEmpty(note) ? "目标文件已存在，已覆盖。" : note + "；目标文件已存在，已覆盖。";

                return Mp4CompositionResult.Composed(
                    outputPath,
                    result.BytesWritten,
                    video.Selected,
                    audio,
                    skippedAudio,
                    result.Transcoded,
                    note);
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

        // 返回候选视频/音频；sounds/ 下扩展名不受支持的音频单独记下来，供调用方提示（P1-3）。
        private static (List<string> Files, List<string> SkippedAudio) EnumerateFiles(string root)
        {
            var files = new List<string>();
            var skippedAudio = new List<string>();

            foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var extension = Path.GetExtension(path);

                if (string.Equals(extension, VideoExtension, StringComparison.OrdinalIgnoreCase) ||
                    AudioFormats.IsSupported(extension))
                {
                    files.Add(path);
                }
                else if (IsInDirectory(root, path, SoundsDirectoryName))
                {
                    skippedAudio.Add(path);
                }
            }

            files.Sort(StringComparer.Ordinal);
            skippedAudio.Sort(StringComparer.Ordinal);
            return (files, skippedAudio);
        }

        private static (string? Selected, IReadOnlyList<string> Ambiguous) SelectVideo(
            List<string> files,
            string root,
            string outputPath)
        {
            var candidates = files
                .Where(path => string.Equals(Path.GetExtension(path), VideoExtension, StringComparison.OrdinalIgnoreCase))
                .Where(path => !string.Equals(Path.GetFullPath(path), outputPath, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (candidates.Count == 0)
                return (null, Array.Empty<string>());

            var outputStem = Path.GetFileNameWithoutExtension(outputPath);
            var trimmedStem = Path.GetFileNameWithoutExtension(outputStem);
            var hasTrimmedStem = !string.Equals(trimmedStem, outputStem, StringComparison.OrdinalIgnoreCase);

            // CLI 的输出名是 <包文件名>.mp4（scene.pkg.mp4），去掉一层扩展名后是 scene.pkg，
            // 而包内视频通常叫 scene.mp4；两个 stem 都算“同类”，否则 CLI 永远匹配不到同 stem。
            bool IsPreferredStem(string path)
            {
                var stem = Path.GetFileNameWithoutExtension(path);

                return string.Equals(stem, outputStem, StringComparison.OrdinalIgnoreCase) ||
                       (hasTrimmedStem && string.Equals(stem, trimmedStem, StringComparison.OrdinalIgnoreCase));
            }

            var ranked = candidates
                .OrderByDescending(path => IsInDirectory(root, path, MaterialsDirectoryName))
                .ThenByDescending(IsPreferredStem)
                .ThenBy(path => Relative(root, path).Length)
                .ThenBy(path => Relative(root, path), StringComparer.Ordinal)
                .ToList();

            var best = ranked[0];
            var bestMaterials = IsInDirectory(root, best, MaterialsDirectoryName);
            var bestSameStem = IsPreferredStem(best);
            var bestLength = Relative(root, best).Length;

            var ambiguous = ranked
                .Where(path => IsInDirectory(root, path, MaterialsDirectoryName) == bestMaterials &&
                               IsPreferredStem(path) == bestSameStem &&
                               Relative(root, path).Length == bestLength)
                .ToList();

            return ambiguous.Count > 1 ? (null, ambiguous) : (best, Array.Empty<string>());
        }

        private static List<string> SelectAudio(List<string> files, string root)
        {
            var candidates = files
                .Where(path => AudioFormats.IsSupported(path))
                .ToList();

            if (candidates.Count == 0)
                return candidates;

            var inSounds = candidates
                .Where(path => IsInDirectory(root, path, SoundsDirectoryName))
                .ToList();

            if (inSounds.Count > 0)
                candidates = inSounds;

            candidates.Sort((left, right) => string.CompareOrdinal(Relative(root, left), Relative(root, right)));
            return candidates;
        }

        private static bool IsInDirectory(string root, string path, string directoryName)
        {
            var relative = Relative(root, path);
            return relative.StartsWith(directoryName + "/", StringComparison.OrdinalIgnoreCase);
        }

        private static string Relative(string root, string path)
            => Path.GetRelativePath(root, path).Replace('\\', '/');
    }
}
