// 基于 notscuffed/RePKG (MIT) 二次修改 —— 重写文件（RePKG-Enhanced）
// 预览服务：TEX 按预览上限挑选可解码的 mipmap 级别；视频只解首帧、音频只做波形；
// 文本最多读 64 KiB；原生库缺失时返回提示而不是抛栈。
// 预览只在用户点选条目时发生，每次只读一个条目 → 内存与 pkg 体积无关。
// P0-3：新增独立文件预览（拖入 .mp4/.png/.tex 时不构造 pkg）与视频/音频 512 MB / 30 秒预算。

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using RePKG.Application.Exceptions;
using RePKG.Application.Package;
using RePKG.Application.Texture;
using RePKG.Core.Package;
using RePKG.Core.Texture;
using RePKG.Gui.ViewModels;
using RePKG.Muxing;
using RePKG.Shared.Localization;
using SkiaSharp;

namespace RePKG.Gui.Services
{
    public sealed class PreviewData
    {
        public PreviewData(
            byte[]? imageBytes = null,
            string? text = null,
            string? note = null,
            string? details = null,
            byte[]? framePng = null)
        {
            ImageBytes = imageBytes;
            Text = text;
            Note = note;
            Details = details;
            FramePng = framePng;
        }

        public byte[]? ImageBytes { get; }
        public string? Text { get; }
        public string? Note { get; }

        /// <summary>信息栏补充（尺寸/时长/编码/降级级别等），已按当前语言生成。</summary>
        public string? Details { get; }

        /// <summary>视频首帧 PNG（视频或视频贴图预览成功时非空），供「导出首帧 PNG」直接复用。</summary>
        public byte[]? FramePng { get; }
    }

    public static class PreviewService
    {
        public const int TextPreviewLimit = 64 * 1024;

        /// <summary>预览解码内存预算：512 MB（按 RGBA 峰值估算，与预览字节上限独立）。</summary>
        public const long PreviewDecodeBudgetBytes = 512L * 1024 * 1024;

        // 待确认：P0-3 §3 要求「单独预算：视频 512 MB、解码超时 30 秒」，未给出具体常量名，这里按文档数值落地。
        /// <summary>媒体（视频/音频）预览字节上限：512 MB，超过直接放弃解码。</summary>
        public const long MaxMediaBytes = 512L * 1024 * 1024;

        /// <summary>媒体（视频/音频）预览解码超时：30 秒，超时按「超出媒体预览预算」处理。</summary>
        public static readonly TimeSpan MediaTimeout = TimeSpan.FromSeconds(30);

        /// <summary>预览画质档位：0 原图不限制，1 高清（最长边 4096），2 均衡（最长边 2048）。</summary>
        public static int MaxDimensionForQuality(int quality) => quality switch
        {
            1 => 4096,
            2 => 2048,
            _ => 0
        };

        public static PreviewData Load(
            string packagePath,
            string fullPath,
            EntryKind kind,
            ILocalizer localizer,
            long maxBytes = long.MaxValue,
            long maxDecodeBytes = PreviewDecodeBudgetBytes,
            CancellationToken cancellationToken = default,
            int maxDimension = 0)
        {
            if (localizer == null) throw new ArgumentNullException(nameof(localizer));

            using var source = PackageFileSource.Open(packagePath);
            var entry = source.FindEntry(fullPath);

            if (entry == null)
                return new PreviewData(note: localizer.Get("gui.preview.entryMissing"));

            return LoadEntry(
                () => source.OpenEntry(entry),
                entry.FullPath,
                entry.Length,
                kind,
                maxBytes,
                maxDecodeBytes,
                localizer,
                cancellationToken,
                maxDimension);
        }

        /// <summary>
        /// 预览一个独立文件（拖入的 .mp4/.png/.tex）：不构造 pkg，直接从文件流读。
        /// 失败语义与包内条目一致（原生库缺失/解码失败/超预算 三类提示）。
        /// </summary>
        public static PreviewData LoadStandalone(
            string filePath,
            EntryKind kind,
            ILocalizer localizer,
            long maxBytes = long.MaxValue,
            long maxDecodeBytes = PreviewDecodeBudgetBytes,
            CancellationToken cancellationToken = default,
            int maxDimension = 0)
        {
            if (localizer == null) throw new ArgumentNullException(nameof(localizer));

            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("文件路径为空", nameof(filePath));

            var info = new FileInfo(filePath);

            if (!info.Exists)
                return new PreviewData(note: localizer.Get("gui.preview.entryMissing"));

            return LoadEntry(
                () => new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
                    FileOptions.SequentialScan),
                info.Name,
                info.Length,
                kind,
                maxBytes,
                maxDecodeBytes,
                localizer,
                cancellationToken,
                maxDimension);
        }

        private static PreviewData LoadEntry(
            Func<Stream> open,
            string fullPath,
            long length,
            EntryKind kind,
            long maxBytes,
            long maxDecodeBytes,
            ILocalizer localizer,
            CancellationToken cancellationToken,
            int maxDimension)
        {
            if (maxBytes <= 0)
                maxBytes = long.MaxValue;

            if (maxDecodeBytes <= 0)
                maxDecodeBytes = PreviewDecodeBudgetBytes;

            cancellationToken.ThrowIfCancellationRequested();

            switch (kind)
            {
                case EntryKind.Text:
                    if (length > maxBytes)
                        return TooLarge(length, maxBytes, localizer);

                    using (var stream = open())
                        return new PreviewData(text: ReadText(stream, length, localizer));

                case EntryKind.Image:
                    return LoadImage(open, fullPath, length, maxBytes, maxDecodeBytes, localizer, cancellationToken,
                        maxDimension);

                case EntryKind.Video:
                case EntryKind.Audio:
                    return LoadMedia(open, fullPath, length, localizer, cancellationToken);

                default:
                    return LoadBinary(open, length, maxBytes, localizer);
            }
        }

        private static PreviewData LoadBinary(
            Func<Stream> open,
            long length,
            long maxBytes,
            ILocalizer localizer)
        {
            if (length > maxBytes)
                return TooLarge(length, maxBytes, localizer);

            if (length == 0)
                return new PreviewData(note: localizer.Get("gui.preview.empty"));

            var take = (int) Math.Min(length, 64);
            var buffer = new byte[take];

            using (var stream = open())
            {
                var read = 0;

                while (read < take)
                {
                    var n = stream.Read(buffer, read, take - read);

                    if (n <= 0)
                        break;

                    read += n;
                }

                if (read < take)
                    Array.Resize(ref buffer, read);
            }

            return new PreviewData(
                text: HexDump(buffer),
                details: localizer.Format("gui.preview.binaryHead", FormatBytes(length)));
        }

        private static string HexDump(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 4);

            for (var offset = 0; offset < bytes.Length; offset += 16)
            {
                if (offset > 0)
                    builder.AppendLine();

                builder.Append(offset.ToString("X4", CultureInfo.InvariantCulture)).Append("  ");

                for (var i = 0; i < 16; i++)
                {
                    if (offset + i < bytes.Length)
                        builder.Append(bytes[offset + i].ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
                    else
                        builder.Append("   ");
                }

                builder.Append(" |");

                for (var i = 0; i < 16 && offset + i < bytes.Length; i++)
                {
                    var value = bytes[offset + i];
                    builder.Append(value is >= 32 and < 127 ? (char) value : '.');
                }

                builder.Append('|');
            }

            return builder.ToString();
        }

        public static string ReadText(Stream stream, long length, ILocalizer localizer)
        {
            var take = (int) Math.Min(length, TextPreviewLimit);
            var buffer = new byte[take];
            var read = 0;

            while (read < take)
            {
                var n = stream.Read(buffer, read, take - read);

                if (n <= 0)
                    break;

                read += n;
            }

            var text = Encoding.UTF8.GetString(buffer, 0, read);

            if (length > TextPreviewLimit)
                text += Environment.NewLine + Environment.NewLine + localizer.Get("gui.preview.truncated");

            return text;
        }

        private static PreviewData LoadImage(
            Func<Stream> open,
            string fullPath,
            long length,
            long maxBytes,
            long maxDecodeBytes,
            ILocalizer localizer,
            CancellationToken cancellationToken,
            int maxDimension)
        {
            var extension = Path.GetExtension(fullPath);

            if (!string.Equals(extension, ".tex", StringComparison.OrdinalIgnoreCase))
            {
                if (length > maxBytes)
                    return TooLarge(length, maxBytes, localizer);

                using var memory = new MemoryStream();

                using (var stream = open())
                    stream.CopyTo(memory);

                return new PreviewData(imageBytes: LimitDimension(memory.ToArray(), maxDimension));
            }

            return LoadTex(open, maxBytes, maxDecodeBytes, localizer, cancellationToken, maxDimension);
        }

        private static PreviewData LoadTex(
            Func<Stream> open,
            long maxBytes,
            long maxDecodeBytes,
            ILocalizer localizer,
            CancellationToken cancellationToken,
            int maxDimension)
        {
            ITex probe;

            using (var probeStream = open())
                probe = TexReader.Create(long.MaxValue, decompressMipmaps: false, maxDecodeBytes: 0,
                    mipmapLevel: null, readMipmapBytes: false).ReadFrom(probeStream, leaveOpen: true);

            cancellationToken.ThrowIfCancellationRequested();

            if (probe.IsVideoTexture)
            {
                // P0-3：视频贴图不再只给一句提示，先尝试用嵌入的 MP4 解出首帧做封面。
                var cover = TryLoadVideoTextureCover(open, localizer, cancellationToken, maxDimension);

                if (cover != null)
                    return cover;

                return new PreviewData(
                    note: localizer.Get("gui.preview.videoTexture"),
                    details: DescribeTex(probe, null, localizer));
            }

            var choice = SelectMipmap(probe, maxBytes, maxDecodeBytes, maxDimension);

            // 画质档位只是「用更小的 mipmap」，没有满足尺寸的级别时退回原选择，不能让预览变成不可用。
            if (choice == null && maxDimension > 0)
                choice = SelectMipmap(probe, maxBytes, maxDecodeBytes);

            if (choice == null)
                return NoFittingMipmap(probe, maxBytes, maxDecodeBytes, localizer);

            cancellationToken.ThrowIfCancellationRequested();

            ITex tex;

            try
            {
                using var texStream = open();
                tex = TexReader.Create(maxBytes, decompressMipmaps: true, maxDecodeBytes: maxDecodeBytes,
                    mipmapLevel: choice.Value.Level, readMipmapBytes: true).ReadFrom(texStream, leaveOpen: true);
            }
            catch (TexDecodeBudgetException)
            {
                return BudgetExceeded(probe, maxDecodeBytes, localizer);
            }
            catch (TexEntryLimitException)
            {
                return TooLargeForMipmap(probe, maxBytes, localizer);
            }

            cancellationToken.ThrowIfCancellationRequested();

            var converter = new TexToImageConverter();
            var format = converter.GetConvertedFormat(tex);
            var details = DescribeTex(tex, choice, localizer);

            if (format != MipmapFormat.ImagePNG && format != MipmapFormat.ImageGIF)
                return new PreviewData(note: localizer.Format("gui.preview.texUnsupported", format), details: details);

            using var output = new MemoryStream();
            converter.WriteTo(tex, output, new TexImageWriteOptions
            {
                MaxGifFrames = tex.IsGif ? 16 : 0
            });

            // 动画 GIF 不缩放（缩放会丢掉后续帧），静态图按画质档位下采样。
            var imageBytes = tex.IsGif ? output.ToArray() : LimitDimension(output.ToArray(), maxDimension);

            if (choice.Value.Level > 0)
                details = details + Environment.NewLine + localizer.Format(
                    "gui.preview.texDowngraded", choice.Value.Level, choice.Value.Width, choice.Value.Height);

            if (tex.IsGif)
                details = details + Environment.NewLine + localizer.Get("gui.preview.gifInfo");

            return new PreviewData(imageBytes: imageBytes, details: details);
        }

        /// <summary>
        /// 视频贴图：从 TEX 里取出嵌入的 MP4 字节，解首帧转 PNG 做封面。
        /// 原生库缺失/解码失败/超时都返回 null（调用方退回「只显示文件信息」的提示），不抛异常。
        /// </summary>
        private static PreviewData? TryLoadVideoTextureCover(
            Func<Stream> open,
            ILocalizer localizer,
            CancellationToken cancellationToken,
            int maxDimension)
        {
            try
            {
                ITex videoTex;

                using (var stream = open())
                    videoTex = TexReader.Create(long.MaxValue, decompressMipmaps: false, maxDecodeBytes: 0,
                        mipmapLevel: null, readMipmapBytes: true).ReadFrom(stream, leaveOpen: true);

                using var video = new MemoryStream();
                new TexToImageConverter().WriteTo(videoTex, video);

                if (video.Length == 0)
                    return null;

                video.Position = 0;

                MediaPreviewResult result;

                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    timeout.CancelAfter(MediaTimeout);
                    result = MediaPreview.Load(video, ".mp4", timeout.Token);
                }

                if (!result.NativeAvailable || result.FrameBgra is not {Length: > 0} ||
                    result.FrameWidth <= 0 || result.FrameHeight <= 0)
                    return null;

                var png = LimitDimension(EncodeBgra(result.FrameBgra, result.FrameWidth, result.FrameHeight),
                    maxDimension);

                return new PreviewData(imageBytes: png, details: DescribeMedia(result, localizer), framePng: png);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return null;
            }
        }

        private static PreviewData NoFittingMipmap(
            ITex probe,
            long maxBytes,
            long maxDecodeBytes,
            ILocalizer localizer)
        {
            var details = DescribeTex(probe, null, localizer);
            var mipmaps = probe.FirstImage?.Mipmaps;

            if (mipmaps == null || mipmaps.Count == 0)
                return new PreviewData(
                    note: localizer.Format("gui.preview.texTooLarge", FormatMegabytes(maxBytes)),
                    details: details);

            var anyWithinBudget = false;

            foreach (var mipmap in mipmaps)
            {
                if (EstimateDecodedBytes(mipmap.Width, mipmap.Height) <= maxDecodeBytes)
                {
                    anyWithinBudget = true;
                    break;
                }
            }

            if (!anyWithinBudget)
                return BudgetExceeded(probe, maxDecodeBytes, localizer);

            return new PreviewData(
                note: localizer.Format("gui.preview.texTooLarge", FormatMegabytes(maxBytes)),
                details: details);
        }

        private static PreviewData BudgetExceeded(ITex probe, long maxDecodeBytes, ILocalizer localizer)
        {
            return new PreviewData(
                note: localizer.Format("gui.preview.texBudget", FormatMegabytes(maxDecodeBytes)),
                details: DescribeTex(probe, null, localizer));
        }

        private static PreviewData TooLargeForMipmap(ITex probe, long maxBytes, ILocalizer localizer)
        {
            return new PreviewData(
                note: localizer.Format("gui.preview.texTooLarge", FormatMegabytes(maxBytes)),
                details: DescribeTex(probe, null, localizer));
        }

        private static MipmapChoice? SelectMipmap(ITex tex, long maxBytes, long maxDecodeBytes, int maxDimension = 0)
        {
            var mipmaps = tex.FirstImage?.Mipmaps;

            if (mipmaps == null || mipmaps.Count == 0)
                return null;

            for (var i = 0; i < mipmaps.Count; i++)
            {
                var mipmap = mipmaps[i];
                var stored = mipmap.StoredByteCount > 0 ? mipmap.StoredByteCount : mipmap.Bytes?.LongLength ?? 0;
                var decoded = EstimateDecodedBytes(mipmap.Width, mipmap.Height);

                if (stored > maxBytes || decoded > maxDecodeBytes)
                    continue;

                if (maxDimension > 0 && (mipmap.Width > maxDimension || mipmap.Height > maxDimension))
                    continue;

                return new MipmapChoice(i, mipmap.Width, mipmap.Height, mipmaps.Count);
            }

            return null;
        }

        private static long EstimateDecodedBytes(int width, int height)
        {
            if (width <= 0 || height <= 0)
                return 0;

            var pixels = (long) width * height;

            return pixels > long.MaxValue / 4 ? long.MaxValue : pixels * 4;
        }

        private static string DescribeTex(ITex tex, MipmapChoice? choice, ILocalizer localizer)
        {
            var mipmaps = tex.FirstImage?.Mipmaps;
            var level = choice?.Level ?? 0;
            var width = choice?.Width ?? (mipmaps != null && mipmaps.Count > 0 ? mipmaps[0].Width : 0);
            var height = choice?.Height ?? (mipmaps != null && mipmaps.Count > 0 ? mipmaps[0].Height : 0);
            var count = choice?.Count ?? mipmaps?.Count ?? 0;

            return localizer.Format("gui.preview.texInfo", width, height, level, count);
        }

        private static PreviewData LoadMedia(
            Func<Stream> open,
            string fullPath,
            long length,
            ILocalizer localizer,
            CancellationToken cancellationToken)
        {
            if (length > MaxMediaBytes)
                return new PreviewData(note: localizer.Format(
                    "gui.preview.budgetExceeded", FormatMegabytes(MaxMediaBytes)));

            MediaPreviewResult result;

            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(MediaTimeout);

                try
                {
                    using var stream = open();
                    result = MediaPreview.Load(stream, Path.GetExtension(fullPath), timeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // 超时单独成类：既不是「原生库缺失」，也不是「解码失败」。
                    return new PreviewData(note: localizer.Format(
                        "gui.preview.budgetExceeded", FormatMegabytes(MaxMediaBytes)));
                }
            }

            if (!result.NativeAvailable)
                return new PreviewData(note: localizer.Format(
                    "gui.preview.nativeUnavailable", result.Error ?? string.Empty));

            var hasFrame = result.FrameBgra is {Length: > 0} && result.FrameWidth > 0 && result.FrameHeight > 0;
            var hasWaveform = result.Waveform is {Length: > 0};

            if (!hasFrame && !hasWaveform)
                return new PreviewData(note: localizer.Format(
                    "gui.preview.mediaFailed", result.Error ?? localizer.Get("gui.preview.mediaNoFrame")));

            byte[]? image = null;
            byte[]? framePng = null;

            if (hasFrame)
            {
                image = EncodeBgra(result.FrameBgra!, result.FrameWidth, result.FrameHeight);
                framePng = image;
            }
            else if (hasWaveform)
            {
                image = EncodeWaveform(result.Waveform!);
            }

            return new PreviewData(imageBytes: image, details: DescribeMedia(result, localizer), framePng: framePng);
        }

        private static string DescribeMedia(MediaPreviewResult result, ILocalizer localizer)
        {
            var lines = new List<string>();

            if (result.Width > 0 && result.Height > 0)
                lines.Add(localizer.Format("gui.preview.videoInfo",
                    result.Width, result.Height, FormatDuration(result.Duration, localizer),
                    result.VideoCodec ?? localizer.Get("gui.preview.unknown")));

            if (!string.IsNullOrEmpty(result.AudioCodec))
                lines.Add(localizer.Format("gui.preview.audioInfo",
                    FormatDuration(result.Duration, localizer), result.AudioCodec));

            return string.Join(Environment.NewLine, lines);
        }

        private static string FormatDuration(TimeSpan duration, ILocalizer localizer)
        {
            if (duration <= TimeSpan.Zero)
                return localizer.Get("gui.preview.unknown");

            // TimeSpan 自定义格式里冒号必须转义，否则 FormatCustomized 会抛 FormatException。
            return duration.TotalHours >= 1
                ? duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
                : duration.ToString(@"m\:ss", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 按最长边上限下采样 PNG；maxDimension&lt;=0、解码失败或本来就不超限时原样返回。
        /// SkiaSharp 3.x 只有 DrawImage 接受 SKSamplingOptions（DrawBitmap 仍走 SKPaint），这里用 Surface 重绘。
        /// </summary>
        private static byte[] LimitDimension(byte[] imageBytes, int maxDimension)
        {
            if (maxDimension <= 0 || imageBytes.Length == 0)
                return imageBytes;

            using var source = SKBitmap.Decode(imageBytes);

            if (source == null)
                return imageBytes;

            var longest = Math.Max(source.Width, source.Height);

            if (longest <= maxDimension)
                return imageBytes;

            var scale = (double) maxDimension / longest;
            var width = Math.Max(1, (int) Math.Round(source.Width * scale));
            var height = Math.Max(1, (int) Math.Round(source.Height * scale));
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);

            using var surface = SKSurface.Create(info);

            if (surface == null)
                return imageBytes;

            using var image = SKImage.FromBitmap(source);
            surface.Canvas.DrawImage(image, new SKRect(0, 0, width, height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

            using var snapshot = surface.Snapshot();
            using var data = snapshot.Encode(SKEncodedImageFormat.Png, 90);

            return data.ToArray();
        }

        private static byte[] EncodeBgra(byte[] bgra, int width, int height)
        {
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);

            using var bitmap = new SKBitmap(info);
            Marshal.Copy(bgra, 0, bitmap.GetPixels(), Math.Min(bgra.Length, info.BytesSize));
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 90);

            return data.ToArray();
        }

        private static byte[] EncodeWaveform(float[] waveform)
        {
            const int width = 480;
            const int height = 120;
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);

            using var surface = SKSurface.Create(info);

            if (surface == null)
                throw new InvalidOperationException("Failed to create waveform surface");

            var canvas = surface.Canvas;
            canvas.Clear(new SKColor(0, 0, 0, 0));

            using var paint = new SKPaint
            {
                Color = new SKColor(0x5B, 0xB8, 0xF5),
                IsAntialias = true,
                StrokeWidth = 1
            };

            canvas.DrawLine(width / 2f, 0, width / 2f, height, paint);

            for (var i = 0; i < waveform.Length; i++)
            {
                var x = waveform.Length == 1 ? width / 2f : i * (width - 1f) / (waveform.Length - 1);
                var value = Math.Clamp(waveform[i], 0f, 1f);
                var half = (height / 2f - 4) * value;

                canvas.DrawLine(x, height / 2f - half, x, height / 2f + half, paint);
            }

            using var image = surface.Snapshot();
            using var data = image.Encode(SKEncodedImageFormat.Png, 90);

            return data.ToArray();
        }

        private static PreviewData TooLarge(long length, long maxBytes, ILocalizer localizer)
        {
            return new PreviewData(note: localizer.Format(
                "gui.preview.tooLarge", FormatBytes(length), FormatMegabytes(maxBytes)));
        }

        private static string FormatMegabytes(long bytes)
        {
            return (bytes / (1024d * 1024d)).ToString("0.##", CultureInfo.InvariantCulture);
        }

        public static string FormatBytes(long bytes)
        {
            string[] units = {"B", "KiB", "MiB", "GiB", "TiB"};
            double value = bytes;
            var unit = 0;

            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return unit == 0
                ? $"{bytes} B"
                : $"{value:0.##} {units[unit]}";
        }

        private readonly record struct MipmapChoice(int Level, int Width, int Height, int Count);
    }
}
