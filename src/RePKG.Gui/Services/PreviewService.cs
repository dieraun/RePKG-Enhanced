// 基于 notscuffed/RePKG (MIT) 二次修改 —— 重写文件（RePKG-Enhanced）
// 预览服务：TEX 按预览上限挑选可解码的 mipmap 级别；视频只解首帧、音频只做波形；
// 文本最多读 64 KiB；原生库缺失时返回提示而不是抛栈。
// 预览只在用户点选条目时发生，每次只读一个条目 → 内存与 pkg 体积无关。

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
        public PreviewData(byte[]? imageBytes = null, string? text = null, string? note = null, string? details = null)
        {
            ImageBytes = imageBytes;
            Text = text;
            Note = note;
            Details = details;
        }

        public byte[]? ImageBytes { get; }
        public string? Text { get; }
        public string? Note { get; }

        /// <summary>信息栏补充（尺寸/时长/编码/降级级别等），已按当前语言生成。</summary>
        public string? Details { get; }
    }

    public static class PreviewService
    {
        public const int TextPreviewLimit = 64 * 1024;

        /// <summary>预览解码内存预算：512 MB（按 RGBA 峰值估算，与预览字节上限独立）。</summary>
        public const long PreviewDecodeBudgetBytes = 512L * 1024 * 1024;

        public static PreviewData Load(
            string packagePath,
            string fullPath,
            EntryKind kind,
            ILocalizer localizer,
            long maxBytes = long.MaxValue,
            long maxDecodeBytes = PreviewDecodeBudgetBytes,
            CancellationToken cancellationToken = default)
        {
            if (localizer == null) throw new ArgumentNullException(nameof(localizer));

            if (maxBytes <= 0)
                maxBytes = long.MaxValue;

            if (maxDecodeBytes <= 0)
                maxDecodeBytes = PreviewDecodeBudgetBytes;

            using var source = PackageFileSource.Open(packagePath);
            var entry = source.FindEntry(fullPath);

            if (entry == null)
                return new PreviewData(note: localizer.Get("gui.preview.entryMissing"));

            cancellationToken.ThrowIfCancellationRequested();

            switch (kind)
            {
                case EntryKind.Text:
                    if (entry.Length > maxBytes)
                        return TooLarge(entry.Length, maxBytes, localizer);

                    using (var stream = source.OpenEntry(entry))
                        return new PreviewData(text: ReadText(stream, entry.Length, localizer));

                case EntryKind.Image:
                    return LoadImage(source, entry, maxBytes, maxDecodeBytes, localizer, cancellationToken);

                case EntryKind.Video:
                case EntryKind.Audio:
                    return LoadMedia(source, entry, localizer, cancellationToken);

                default:
                    return LoadBinary(source, entry, maxBytes, localizer);
            }
        }

        private static PreviewData LoadBinary(
            PackageFileSource source,
            PackageEntry entry,
            long maxBytes,
            ILocalizer localizer)
        {
            if (entry.Length > maxBytes)
                return TooLarge(entry.Length, maxBytes, localizer);

            if (entry.Length == 0)
                return new PreviewData(note: localizer.Get("gui.preview.empty"));

            var take = (int) Math.Min(entry.Length, 64);
            var buffer = new byte[take];

            using (var stream = source.OpenEntry(entry))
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
                details: localizer.Format("gui.preview.binaryHead", FormatBytes(entry.Length)));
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
            PackageFileSource source,
            PackageEntry entry,
            long maxBytes,
            long maxDecodeBytes,
            ILocalizer localizer,
            CancellationToken cancellationToken)
        {
            var extension = Path.GetExtension(entry.FullPath);

            if (!string.Equals(extension, ".tex", StringComparison.OrdinalIgnoreCase))
            {
                if (entry.Length > maxBytes)
                    return TooLarge(entry.Length, maxBytes, localizer);

                using var memory = new MemoryStream();
                using (var stream = source.OpenEntry(entry))
                    stream.CopyTo(memory);

                return new PreviewData(imageBytes: memory.ToArray());
            }

            return LoadTex(source, entry, maxBytes, maxDecodeBytes, localizer, cancellationToken);
        }

        private static PreviewData LoadTex(
            PackageFileSource source,
            PackageEntry entry,
            long maxBytes,
            long maxDecodeBytes,
            ILocalizer localizer,
            CancellationToken cancellationToken)
        {
            ITex probe;

            using (var probeStream = source.OpenEntry(entry))
                probe = TexReader.Create(long.MaxValue, decompressMipmaps: false, maxDecodeBytes: 0,
                    mipmapLevel: null, readMipmapBytes: false).ReadFrom(probeStream, leaveOpen: true);

            cancellationToken.ThrowIfCancellationRequested();

            if (probe.IsVideoTexture)
                return new PreviewData(
                    note: localizer.Get("gui.preview.videoTexture"),
                    details: DescribeTex(probe, null, localizer));

            var choice = SelectMipmap(probe, maxBytes, maxDecodeBytes);

            if (choice == null)
                return NoFittingMipmap(probe, maxBytes, maxDecodeBytes, localizer);

            cancellationToken.ThrowIfCancellationRequested();

            ITex tex;

            try
            {
                using var texStream = source.OpenEntry(entry);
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

            if (choice.Value.Level > 0)
                details = details + Environment.NewLine + localizer.Format(
                    "gui.preview.texDowngraded", choice.Value.Level, choice.Value.Width, choice.Value.Height);

            if (tex.IsGif)
                details = details + Environment.NewLine + localizer.Get("gui.preview.gifInfo");

            return new PreviewData(imageBytes: output.ToArray(), details: details);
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

        private static MipmapChoice? SelectMipmap(ITex tex, long maxBytes, long maxDecodeBytes)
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
            PackageFileSource source,
            PackageEntry entry,
            ILocalizer localizer,
            CancellationToken cancellationToken)
        {
            MediaPreviewResult result;

            using (var stream = source.OpenEntry(entry))
                result = MediaPreview.Load(stream, Path.GetExtension(entry.FullPath), cancellationToken);

            if (!result.NativeAvailable)
                return new PreviewData(note: localizer.Format(
                    "gui.preview.nativeUnavailable", result.Error ?? string.Empty));

            var hasFrame = result.FrameBgra is {Length: > 0} && result.FrameWidth > 0 && result.FrameHeight > 0;
            var hasWaveform = result.Waveform is {Length: > 0};

            if (!hasFrame && !hasWaveform)
                return new PreviewData(note: localizer.Format(
                    "gui.preview.mediaFailed", result.Error ?? localizer.Get("gui.preview.mediaNoFrame")));

            byte[]? image = null;

            if (hasFrame)
                image = EncodeBgra(result.FrameBgra!, result.FrameWidth, result.FrameHeight);
            else if (hasWaveform)
                image = EncodeWaveform(result.Waveform!);

            return new PreviewData(imageBytes: image, details: DescribeMedia(result, localizer));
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

            return duration.TotalHours >= 1
                ? duration.ToString(@"h:mm:ss", CultureInfo.InvariantCulture)
                : duration.ToString(@"m:ss", CultureInfo.InvariantCulture);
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
