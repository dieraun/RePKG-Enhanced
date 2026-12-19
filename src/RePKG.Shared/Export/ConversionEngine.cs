// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 转换模式内核：PNG 序列 -> JPG/GIF/MP4、MP4 加音轨、目录合成。
// 不读 pkg，不依赖解包结果；GUI 和后续 CLI 入口都只调用这里。

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using RePKG.Application.Texture.Gif;
using RePKG.Muxing;
using RePKG.Shared.Export;
using RePKG.Shared.IO;
using RePKG.Shared.Paths;
using System.Text.RegularExpressions;

namespace RePKG.Shared.Conversion
{
    /// <summary>一条可本地化的结果/错误；Arguments 交给 ILocalizer.Format。</summary>
    public sealed class ConversionMessage
    {
        public ConversionMessage(string key, params string[] arguments)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            Arguments = arguments ?? Array.Empty<string>();
        }

        public string Key { get; }

        public IReadOnlyList<string> Arguments { get; }
    }

    /// <summary>一次转换的结果。Fail 时 OutputPath 为 null。</summary>
    public sealed class ConversionOutcome
    {
        private ConversionOutcome(
            bool success,
            string? outputPath,
            long bytesWritten,
            int fileCount,
            IReadOnlyList<ConversionMessage> notes,
            IReadOnlyList<ConversionMessage> errors,
            string? detail)
        {
            Success = success;
            OutputPath = outputPath;
            BytesWritten = bytesWritten;
            FileCount = fileCount;
            Notes = notes;
            Errors = errors;
            Detail = detail;
        }

        public bool Success { get; }

        public string? OutputPath { get; }

        public long BytesWritten { get; }

        public int FileCount { get; }

        public IReadOnlyList<ConversionMessage> Notes { get; }

        public IReadOnlyList<ConversionMessage> Errors { get; }

        /// <summary>未本地化的底层异常文本，仅用于诊断。</summary>
        public string? Detail { get; }

        public static ConversionOutcome Ok(
            string? outputPath,
            long bytesWritten,
            int fileCount,
            IReadOnlyList<ConversionMessage>? notes = null)
            => new(true, outputPath, bytesWritten, fileCount,
                notes ?? Array.Empty<ConversionMessage>(),
                Array.Empty<ConversionMessage>(),
                null);

        public static ConversionOutcome Fail(params ConversionMessage[] errors)
            => new(false, null, 0, 0,
                Array.Empty<ConversionMessage>(),
                errors,
                null);

        public static ConversionOutcome Fail(string? detail, params ConversionMessage[] errors)
            => new(false, null, 0, 0,
                Array.Empty<ConversionMessage>(),
                errors,
                detail);
    }

    /// <summary>
    /// 转换模式内核。所有输出先写 .partial 再改名；GIF/MP4 每批只产一个文件，
    /// JPG 批量编号 0001.jpg 起。输入顺序就是帧顺序，不重排。
    /// </summary>
    public static class ConversionEngine
    {
        public const int JpegQuality = 90;
        public const string GifFileName = "source.gif";
        public const string Mp4FileName = "source.mp4";

        /// <summary>PNG/JPG 序列 -> 0001.jpg、0002.jpg...（固定质量 90）。</summary>
        public static ConversionOutcome ImagesToJpeg(
            IReadOnlyList<string> imagePaths,
            string outputDirectory,
            CancellationToken cancellationToken = default,
            FrameFitMode fitMode = FrameFitMode.Pad)
        {
            if (imagePaths == null) throw new ArgumentNullException(nameof(imagePaths));
            if (string.IsNullOrWhiteSpace(outputDirectory))
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.invalidOutput"));

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!TryReadImageBatch(imagePaths, fitMode, out var batch, out var errors))
                    return ConversionOutcome.Fail(errors.ToArray());

                var batchDirectory = PackageOutputPlanner.ResolveBatchDirectory(
                    outputDirectory,
                    BuildImageBatchName(batch!, "jpg"));

                Directory.CreateDirectory(batchDirectory);

                // B10：清理会删掉上一批同名产物；覆盖提示必须在清理之前记录目标是否已存在。
                var overwrittenTargets = new bool[batch!.Paths.Count];
                for (var i = 0; i < overwrittenTargets.Length; i++)
                {
                    overwrittenTargets[i] = File.Exists(Path.Combine(
                        batchDirectory, (i + 1).ToString("D4") + ".jpg"));
                }

                PackageOutputPlanner.CleanBatchDirectory(batchDirectory);

                var written = new List<string>(batch!.Paths.Count);
                long bytes = 0;

                for (var i = 0; i < batch.Paths.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var target = Path.Combine(batchDirectory, (i + 1).ToString("D4") + ".jpg");
                    var overwritten = overwrittenTargets[i];
                    var frame = LoadFrame(batch.Paths[i], batch, fitMode);

                    // 统一走 AtomicFileWriter：先写临时文件再原子替换，中断不会留下半截 JPG。
                    // O6：逐帧小图用 64 KiB 缓冲并免去每帧 fsync；原子改名语义保留，耐久语义由调用方按批次权衡。
                    using (var writer = AtomicFileWriter.Create(
                               target, AtomicFileWriter.SmallBufferSize, flushToDisk: false))
                    {
                        ImageFrameCodec.WriteJpeg(writer.Stream, frame, JpegQuality);
                        writer.Commit();
                    }

                    written.Add(target);
                    bytes += new FileInfo(target).Length;

                    if (overwritten)
                        batch.Notes.Add(new ConversionMessage("gui.convert.note.overwritten", Path.GetFileName(target)));
                }

                return ConversionOutcome.Ok(null, bytes, written.Count, batch.Notes);
            }
            catch (OperationCanceledException)
            {
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.cancelled"));
            }
            catch (Exception ex)
            {
                return ConversionOutcome.Fail(ex.Message,
                    new ConversionMessage("gui.convert.error.failed", ex.Message));
            }
        }

        // 待确认：P0-2 要求 GIF 与 MP4 的时长口径一致，任务卡 T2 又写明「GIF 侧只保证时长口径一致、
        // 不改既有行为」，因此这里维持原有按帧延时写 GIF 的行为，不在 T2 内调整。
        /// <summary>PNG/JPG 序列 -> source.gif；帧延时 20-500 毫秒。</summary>
        public static ConversionOutcome ImagesToGif(
            IReadOnlyList<string> imagePaths,
            string outputDirectory,
            int delayMilliseconds,
            CancellationToken cancellationToken = default,
            FrameFitMode fitMode = FrameFitMode.Pad)
        {
            if (imagePaths == null) throw new ArgumentNullException(nameof(imagePaths));
            if (string.IsNullOrWhiteSpace(outputDirectory))
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.invalidOutput"));

            if (delayMilliseconds < 20 || delayMilliseconds > 500)
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.invalidDelay", delayMilliseconds.ToString()));

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!TryReadImageBatch(imagePaths, fitMode, out var batch, out var errors))
                    return ConversionOutcome.Fail(errors.ToArray());

                var batchDirectory = PackageOutputPlanner.ResolveBatchDirectory(
                    outputDirectory,
                    BuildImageBatchName(batch!, "gif"));

                Directory.CreateDirectory(batchDirectory);
                var target = Path.Combine(batchDirectory, GifFileName);
                var overwritten = File.Exists(target);
                PackageOutputPlanner.CleanBatchDirectory(batchDirectory);

                // 先把 GIF trailer 写完（writer 释放时写 0x3B），再 Commit 原子改名；
                // 顺序颠倒会在 Commit 关流后继续写入而报「Cannot access a closed Stream」。
                using (var atomic = AtomicFileWriter.Create(target))
                {
                    using (var writer = new GifSequenceWriter(atomic.Stream, batch!.Width, batch.Height, delayMilliseconds))
                    {
                        foreach (var path in batch.Paths)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var frame = LoadFrame(path, batch!, fitMode);
                            writer.WriteFrame(frame.Rgba);
                        }
                    }

                    atomic.Commit();
                }

                if (overwritten)
                    batch.Notes.Add(new ConversionMessage("gui.convert.note.overwritten", GifFileName));

                return ConversionOutcome.Ok(target, new FileInfo(target).Length, 1, batch.Notes);
            }
            catch (OperationCanceledException)
            {
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.cancelled"));
            }
            catch (Exception ex)
            {
                return ConversionOutcome.Fail(ex.Message,
                    new ConversionMessage("gui.convert.error.failed", ex.Message));
            }
        }

        /// <summary>PNG/JPG 序列 -> source.mp4；有音频时先编码无声视频再复用 Mp4Composer。</summary>
        public static ConversionOutcome ImagesToMp4(
            IReadOnlyList<string> imagePaths,
            IReadOnlyList<string> audioPaths,
            string outputDirectory,
            int framesPerSecond,
            Mp4EncodeQuality quality,
            int holdMilliseconds = 0,
            int loops = 1,
            string? preferredEncoder = null,
            bool compatibilityMode = false,
            CancellationToken cancellationToken = default,
            FrameFitMode fitMode = FrameFitMode.Pad)
        {
            if (imagePaths == null) throw new ArgumentNullException(nameof(imagePaths));
            if (audioPaths == null) throw new ArgumentNullException(nameof(audioPaths));
            if (string.IsNullOrWhiteSpace(outputDirectory))
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.invalidOutput"));

            if (framesPerSecond < 1 || framesPerSecond > 120)
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.invalidFps", framesPerSecond.ToString()));

            // 与设置键的合法区间一致：每帧停留 20-10000 ms（0 表示沿用旧行为），循环 1-10 次。
            holdMilliseconds = Math.Clamp(holdMilliseconds, 0, 10000);
            loops = Math.Clamp(loops, 1, 10);

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!TryReadImageBatch(imagePaths, fitMode, out var batch, out var errors))
                    return ConversionOutcome.Fail(errors.ToArray());

                if (!TryReadAudioBatch(audioPaths, out var audio, out var audioErrors))
                    return ConversionOutcome.Fail(audioErrors.ToArray());

                if (audio!.Count == 0 && audioPaths.Count > 0)
                    return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.needAudio"));

                var batchDirectory = PackageOutputPlanner.ResolveBatchDirectory(
                    outputDirectory,
                    BuildImageBatchName(batch!, "mp4"));

                Directory.CreateDirectory(batchDirectory);
                var target = Path.Combine(batchDirectory, Mp4FileName);
                var overwritten = File.Exists(target);
                PackageOutputPlanner.CleanBatchDirectory(batchDirectory);

                if (audio.Count == 0)
                {
                    EncodeImagesToMp4(batch!, target, framesPerSecond, quality, holdMilliseconds, loops, preferredEncoder, compatibilityMode, fitMode, cancellationToken);
                }
                else
                {
                    var tempVideo = Path.Combine(
                        batchDirectory,
                        "." + Guid.NewGuid().ToString("N") + ".video.mp4");

                    try
                    {
                        EncodeImagesToMp4(batch!, tempVideo, framesPerSecond, quality, holdMilliseconds, loops, preferredEncoder, compatibilityMode, fitMode, cancellationToken);
                        var composed = Mp4Composer.Compose(
                            new Mp4ComposeRequest(tempVideo, audio, target, quality, AllowNoAudio: false, CompatibilityMode: compatibilityMode),
                            cancellationToken);

                        if (composed.AudioPackets > 0)
                            batch!.Notes.Add(new ConversionMessage("gui.convert.note.audioAttached"));

                        if (composed.Transcoded && !string.IsNullOrEmpty(composed.Note))
                            batch!.Notes.Add(new ConversionMessage("gui.convert.note.transcoded", composed.Note));
                    }
                    finally
                    {
                        TryDelete(tempVideo);
                    }
                }

                if (overwritten)
                    batch!.Notes.Add(new ConversionMessage("gui.convert.note.overwritten", Mp4FileName));

                if (compatibilityMode)
                    ApplyFastStart(target, batch!.Notes);

                return ConversionOutcome.Ok(target, new FileInfo(target).Length, 1, batch!.Notes);
            }
            catch (OperationCanceledException)
            {
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.cancelled"));
            }
            catch (Exception ex)
            {
                return ConversionOutcome.Fail(ex.Message,
                    new ConversionMessage("gui.convert.error.failed", ex.Message));
            }
        }

        /// <summary>MP4 + 音频 -> &lt;原文件名&gt;-audio.mp4；绝不覆盖输入文件本身。</summary>
        public static ConversionOutcome Mp4WithAudio(
            string videoPath,
            IReadOnlyList<string> audioPaths,
            string outputDirectory,
            Mp4EncodeQuality quality,
            bool compatibilityMode = false,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(videoPath))
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.needVideo"));
            if (audioPaths == null) throw new ArgumentNullException(nameof(audioPaths));
            if (string.IsNullOrWhiteSpace(outputDirectory))
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.invalidOutput"));

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!File.Exists(videoPath))
                    return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.missingFile", videoPath));

                if (!string.Equals(Path.GetExtension(videoPath), ".mp4", StringComparison.OrdinalIgnoreCase))
                    return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.needMp4", videoPath));

                if (!TryReadAudioBatch(audioPaths, out var audio, out var audioErrors))
                    return ConversionOutcome.Fail(audioErrors.ToArray());

                if (audio!.Count == 0)
                    return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.needAudio"));

                var stem = Path.GetFileNameWithoutExtension(videoPath);
                var batchDirectory = PackageOutputPlanner.ResolveBatchDirectory(outputDirectory, stem + "-audio");

                Directory.CreateDirectory(batchDirectory);

                var target = Path.Combine(batchDirectory, stem + "-audio.mp4");

                if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(videoPath), StringComparison.OrdinalIgnoreCase))
                    return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.overwriteInput", videoPath));

                var overwritten = File.Exists(target);
                var result = Mp4Composer.Compose(
                    new Mp4ComposeRequest(videoPath, audio, target, quality, AllowNoAudio: false, CompatibilityMode: compatibilityMode),
                    cancellationToken);

                var notes = new List<ConversionMessage>();

                if (overwritten)
                    notes.Add(new ConversionMessage("gui.convert.note.overwritten", Path.GetFileName(target)));

                if (result.Transcoded && !string.IsNullOrEmpty(result.Note))
                    notes.Add(new ConversionMessage("gui.convert.note.transcoded", result.Note));

                if (result.AudioPackets > 0)
                    notes.Add(new ConversionMessage("gui.convert.note.audioAttached"));

                if (compatibilityMode)
                    ApplyFastStart(target, notes);

                return ConversionOutcome.Ok(target, new FileInfo(target).Length, 1, notes);
            }
            catch (OperationCanceledException)
            {
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.cancelled"));
            }
            catch (Exception ex)
            {
                return ConversionOutcome.Fail(ex.Message,
                    new ConversionMessage("gui.convert.error.failed", ex.Message));
            }
        }

        /// <summary>手工选一个导出目录，按 T5 规则递归找视频与音频，输出 &lt;目录名&gt;.mp4。</summary>
        public static ConversionOutcome ComposeDirectory(
            string inputDirectory,
            string outputDirectory,
            Mp4EncodeQuality quality,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(inputDirectory) || !Directory.Exists(inputDirectory))
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.missingDirectory", inputDirectory ?? string.Empty));
            if (string.IsNullOrWhiteSpace(outputDirectory))
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.invalidOutput"));

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var directoryName = new DirectoryInfo(Path.GetFullPath(inputDirectory)).Name;

                if (string.IsNullOrEmpty(directoryName))
                    directoryName = "output";

                var batchDirectory = PackageOutputPlanner.ResolveBatchDirectory(outputDirectory, directoryName + "-compose");

                Directory.CreateDirectory(batchDirectory);

                var fileName = directoryName + ".mp4";
                var result = Mp4Composition.ComposeFrom(
                    inputDirectory,
                    batchDirectory,
                    fileName,
                    quality,
                    cancellationToken);

                if (result.Success)
                {
                    var notes = new List<ConversionMessage>();

                    if (!string.IsNullOrEmpty(result.Reason))
                        notes.Add(new ConversionMessage("gui.convert.note.compose", result.Reason));

                    // P1-3：sounds/ 下不受支持的音频不能再静默消失，逐一点名提示。
                    if (result.SkippedAudioPaths.Count > 0)
                        notes.Add(new ConversionMessage(
                            "gui.convert.note.audioSkipped",
                            string.Join("、", result.SkippedAudioPaths.Select(path => Path.GetFileName(path)))));

                    return ConversionOutcome.Ok(
                        result.OutputPath,
                        result.BytesWritten,
                        1,
                        notes);
                }

                return ConversionOutcome.Fail(
                    result.Reason ?? "MP4 合成未完成。",
                    new ConversionMessage("gui.convert.error.compose", result.Reason ?? string.Empty));
            }
            catch (OperationCanceledException)
            {
                return ConversionOutcome.Fail(new ConversionMessage("gui.convert.error.cancelled"));
            }
            catch (Exception ex)
            {
                return ConversionOutcome.Fail(ex.Message,
                    new ConversionMessage("gui.convert.error.failed", ex.Message));
            }
        }

        // p43_3_ori_1.png -> p43_3_ori-frames-<格式>：只去掉最后一组连续数字及其前面的分隔符。
        // 目标格式必须进目录名，否则同一批图转 MP4 再转 GIF 会落到同一个目录里，
        // 批次清理会把上一轮的 source.mp4 当成残留产物删掉——用户看到的就是"转完 GIF，MP4 没了"。
        private static string BuildImageBatchName(ImageBatch batch, string targetSuffix)
        {
            var stem = Path.GetFileNameWithoutExtension(batch.Paths[0]);
            var trimmed = Regex.Replace(stem, "[_-]\\d+$", string.Empty);

            if (string.IsNullOrEmpty(trimmed))
                trimmed = stem;

            return trimmed + "-frames-" + targetSuffix;
        }

        private static void EncodeImagesToMp4(
            ImageBatch batch,
            string outputPath,
            int framesPerSecond,
            Mp4EncodeQuality quality,
            int holdMilliseconds,
            int loops,
            string? preferredEncoder,
            bool compatibilityMode,
            FrameFitMode fitMode,
            CancellationToken cancellationToken)
        {
            using var encoder = new Mp4Encoder(
                outputPath,
                batch.Width,
                batch.Height,
                framesPerSecond,
                quality,
                preferredEncoder,
                holdMilliseconds,
                compatibilityMode);

            // ImageFrameCodec 输出 RGBA；编码器的 EncodeBgra 入口按 BGRA 解释字节，必须先换序，
            // 否则红蓝通道互换（图片没色偏、合成视频色偏的根因之一）。
            var bgraBuffer = new byte[checked(batch.Width * batch.Height * 4)];

            // loops（1-10）把同一批帧重复写入，时长 = 帧数 × 每帧停留 × loops。
            for (var pass = 0; pass < loops; pass++)
            {
                foreach (var path in batch.Paths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var frame = LoadFrame(path, batch, fitMode);
                    CopyRgbaToBgra(frame.Rgba, bgraBuffer);
                    encoder.EncodeBgra(bgraBuffer, frame.Width, frame.Height, frame.Width * 4, cancellationToken);
                }
            }

            encoder.Finish(cancellationToken);

            // 让用户能直接核对「所有图片都进去了」：帧数 × 每帧停留 × 循环数 = 视频时长。
            var totalMilliseconds = holdMilliseconds > 0
                ? batch.Paths.Count * (long)holdMilliseconds * loops
                : (long)Math.Round(batch.Paths.Count * (double)loops * 1000d / Math.Max(1, framesPerSecond));

            batch.Notes.Add(new ConversionMessage(
                "gui.convert.note.frameSummary",
                batch.Paths.Count.ToString(CultureInfo.InvariantCulture),
                (totalMilliseconds / 1000d).ToString("0.#", CultureInfo.InvariantCulture)));

            // 自动优选全部失败、回退 MPEG-4 Part 2 时给出可见警告（任务卡 T2）。
            if (encoder.UsedCodecFallback)
                batch.Notes.Add(new ConversionMessage("gui.convert.note.codecFallback", encoder.EncoderName));

            // 兼容模式要求 High profile；编码器不接受时退回 Baseline，必须让用户看到。
            if (compatibilityMode && encoder.UsedBaselineProfile)
                batch.Notes.Add(new ConversionMessage("gui.convert.note.compatBaseline"));

            if (encoder.Cropped)
                batch.Notes.Add(new ConversionMessage(
                    "gui.convert.note.cropped",
                    batch.Width + "×" + batch.Height,
                    encoder.Width + "×" + encoder.Height));
        }

        /// <summary>兼容模式：把 moov 移到 mdat 之前（faststart），失败只提示、不丢产物。</summary>
        private static void ApplyFastStart(string target, List<ConversionMessage> notes)
        {
            if (!Mp4FastStart.TryRelocate(target, out var error))
                notes.Add(new ConversionMessage("gui.convert.note.fastStartFailed", error ?? string.Empty));
        }

        private static void CopyRgbaToBgra(byte[] rgba, byte[] bgra)
        {
            if (rgba.Length != bgra.Length)
                throw new ArgumentException("RGBA 与 BGRA 缓冲长度不一致。", nameof(bgra));

            for (var i = 0; i + 3 < rgba.Length; i += 4)
            {
                bgra[i] = rgba[i + 2];
                bgra[i + 1] = rgba[i + 1];
                bgra[i + 2] = rgba[i];
                bgra[i + 3] = rgba[i + 3];
            }
        }

        private sealed class ImageBatch
        {
            public ImageBatch(IReadOnlyList<string> paths, int width, int height)
            {
                Paths = paths;
                Width = width;
                Height = height;
            }

            public IReadOnlyList<string> Paths { get; }

            public int Width { get; }

            public int Height { get; }

            public List<ConversionMessage> Notes { get; } = new();
        }

        /// <summary>按批次画布策略取一帧；尺寸一致时零拷贝直接返回解码结果。</summary>
        private static ImageFrame LoadFrame(string path, ImageBatch batch, FrameFitMode fitMode)
        {
            var frame = ImageFrameCodec.Decode(path);

            if (frame.Width == batch.Width && frame.Height == batch.Height)
                return frame;

            // Reject 在 TryReadImageBatch 里就已经拦下，这里只可能是 Pad / Crop。
            return ImageFrameCodec.Fit(frame, batch.Width, batch.Height, fitMode == FrameFitMode.Crop);
        }

        private static bool TryReadImageBatch(
            IReadOnlyList<string> imagePaths,
            FrameFitMode fitMode,
            out ImageBatch? batch,
            out List<ConversionMessage> errors)
        {
            batch = null;
            errors = new List<ConversionMessage>();

            if (imagePaths.Count == 0)
            {
                errors.Add(new ConversionMessage("gui.convert.error.noFrames"));
                return false;
            }

            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var infos = new List<ImageFrameInfo>(imagePaths.Count);

            foreach (var path in imagePaths)
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    errors.Add(new ConversionMessage("gui.convert.error.missingFile", path ?? string.Empty));
                    continue;
                }

                var name = Path.GetFileName(path);

                if (!seenNames.Add(name))
                {
                    errors.Add(new ConversionMessage("gui.convert.error.duplicateName", name));
                    continue;
                }

                try
                {
                    infos.Add(ImageFrameCodec.Probe(path));
                }
                catch (Exception ex)
                {
                    errors.Add(new ConversionMessage("gui.convert.error.notImage", path, ex.Message));
                }
            }

            if (errors.Count > 0)
                return false;

            var first = infos[0];
            var firstPath = imagePaths[0];
            var mismatched = 0;

            for (var i = 1; i < infos.Count; i++)
            {
                var info = infos[i];

                if (info.Width == first.Width && info.Height == first.Height)
                    continue;

                mismatched++;

                // Reject 保留旧口径：逐条列出不一致的帧，用户自己决定怎么预处理。
                if (fitMode == FrameFitMode.Reject)
                {
                    errors.Add(new ConversionMessage(
                        "gui.convert.error.sizeMismatch",
                        imagePaths[i],
                        info.Width + "×" + info.Height,
                        firstPath,
                        first.Width + "×" + first.Height));
                }
            }

            if (errors.Count > 0)
                return false;

            batch = new ImageBatch(imagePaths, first.Width, first.Height);

            if (mismatched > 0)
            {
                // 只记一条汇总，避免几十张图把结果区刷满。
                batch.Notes.Add(new ConversionMessage(
                    fitMode == FrameFitMode.Crop
                        ? "gui.convert.note.sizeCropped"
                        : "gui.convert.note.sizePadded",
                    mismatched.ToString(),
                    imagePaths[0],
                    first.Width + "×" + first.Height));
            }

            return true;
        }

        private static bool TryReadAudioBatch(
            IReadOnlyList<string> audioPaths,
            out List<string> audio,
            out List<ConversionMessage> errors)
        {
            audio = new List<string>(audioPaths.Count);
            errors = new List<ConversionMessage>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var path in audioPaths)
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    errors.Add(new ConversionMessage("gui.convert.error.missingFile", path ?? string.Empty));
                    continue;
                }

                if (!AudioFormats.IsSupported(Path.GetExtension(path)))
                {
                    errors.Add(new ConversionMessage("gui.convert.error.notAudio", path));
                    continue;
                }

                if (!seen.Add(Path.GetFileName(path)))
                {
                    errors.Add(new ConversionMessage("gui.convert.error.duplicateName", Path.GetFileName(path)));
                    continue;
                }

                audio.Add(path);
            }

            return errors.Count == 0;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (IOException)
            {
            }
        }
    }
}
