// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 转换模式的图像读取/写盘入口：把 PNG/JPG 解码成 RGBA8888，把 RGBA 写成 JPG，
// 或逐帧交给 GIF 量化器。GifWriter/ColorQuantizer 仍是 internal，只通过这里暴露。

using System;
using System.IO;
using SkiaSharp;

namespace RePKG.Application.Texture.Gif
{
    /// <summary>图片尺寸与容器格式（不解码像素）。</summary>
    public readonly record struct ImageFrameInfo(int Width, int Height, string Format);

    /// <summary>一帧 RGBA8888 像素；转换内核按帧流式处理，不缓存整段序列。</summary>
    public sealed class ImageFrame
    {
        public ImageFrame(int width, int height, byte[] rgba)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), "图片宽高必须大于 0。");

            if (rgba == null || rgba.Length != width * height * 4)
                throw new ArgumentException("RGBA 像素长度与宽高不匹配。", nameof(rgba));

            Width = width;
            Height = height;
            Rgba = rgba;
        }

        public int Width { get; }

        public int Height { get; }

        public byte[] Rgba { get; }
    }

    /// <summary>PNG/JPG 解码与 JPG 编码；只依赖项目已有的 SkiaSharp。</summary>
    public static class ImageFrameCodec
    {
        /// <summary>读取尺寸；不是 PNG/JPG 时抛出带文件名的异常。</summary>
        public static ImageFrameInfo Probe(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("图片路径不能为空。", nameof(path));

            using var codec = SKCodec.Create(path)
                ?? throw new InvalidDataException("无法读取图片：" + path);

            var format = codec.EncodedFormat switch
            {
                SKEncodedImageFormat.Png => "PNG",
                SKEncodedImageFormat.Jpeg => "JPG",
                _ => null
            };

            if (format == null)
                throw new InvalidDataException("不是 PNG/JPG 图片：" + path);

            return new ImageFrameInfo(codec.Info.Width, codec.Info.Height, format);
        }

        /// <summary>解码为 RGBA8888（非预乘，透明像素保持 0）。</summary>
        public static ImageFrame Decode(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("图片路径不能为空。", nameof(path));

            using var codec = SKCodec.Create(path)
                ?? throw new InvalidDataException("无法读取图片：" + path);

            var info = new SKImageInfo(
                codec.Info.Width,
                codec.Info.Height,
                SKColorType.Rgba8888,
                SKAlphaType.Unpremul);

            // 性能优化：直接让 SKCodec 写进最终 byte[]，省掉“SKBitmap 解码 → 再拷一份 RGBA”的整帧拷贝。
            var rgba = new byte[checked(info.Width * info.Height * 4)];
            SKCodecResult result;
            unsafe
            {
                fixed (byte* destination = rgba)
                    result = codec.GetPixels(info, (IntPtr) destination);
            }

            if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
                throw new InvalidDataException("图片解码失败（" + result + "）：" + path);

            return new ImageFrame(codec.Info.Width, codec.Info.Height, rgba);
        }

        /// <summary>
        /// 把一帧缩放/补齐到目标画布：<paramref name="crop"/> 为 false 时等比缩放后居中补黑边，
        /// 为 true 时等比放大后居中裁剪填满。尺寸已一致时原样返回，不做多余拷贝。
        /// </summary>
        public static ImageFrame Fit(ImageFrame frame, int width, int height, bool crop)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));

            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), "画布宽高必须大于 0。");

            if (frame.Width == width && frame.Height == height)
                return frame;

            var sourceInfo = new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);

            using var source = new SKBitmap(sourceInfo);
            frame.Rgba.CopyTo(source.GetPixelSpan());

            var targetInfo = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);

            using var target = new SKBitmap(targetInfo);

            using (var canvas = new SKCanvas(target))
            {
                canvas.Clear(SKColors.Black);

                // crop：取较大的比例，保证两边都盖满画布；否则取较小的比例，保证整图放得下。
                var scale = crop
                    ? Math.Max((float)width / frame.Width, (float)height / frame.Height)
                    : Math.Min((float)width / frame.Width, (float)height / frame.Height);

                var drawWidth = frame.Width * scale;
                var drawHeight = frame.Height * scale;
                var left = (width - drawWidth) / 2f;
                var top = (height - drawHeight) / 2f;

                using var image = SKImage.FromBitmap(source);
                // 采样方式由 SKSamplingOptions 指定；SKFilterQuality 已标记过时，别再用。
                using var paint = new SKPaint { IsAntialias = true };

                canvas.DrawImage(
                    image,
                    new SKRect(left, top, left + drawWidth, top + drawHeight),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear),
                    paint);
            }

            var pixels = target.GetPixelSpan();
            var rgba = new byte[pixels.Length];
            pixels.CopyTo(rgba);

            return new ImageFrame(width, height, rgba);
        }

        /// <summary>把一帧 RGBA 编码成 JPG 写入流（供 AtomicFileWriter 使用，不自己开文件）。</summary>
        public static void WriteJpeg(Stream stream, ImageFrame frame, int quality)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (frame == null) throw new ArgumentNullException(nameof(frame));

            var info = new SKImageInfo(
                frame.Width,
                frame.Height,
                SKColorType.Rgba8888,
                SKAlphaType.Unpremul);

            // 性能优化：把帧 RGBA 固定在内存上直接交给 Skia 编码，不再复制一份 SKBitmap。
            using var data = EncodeJpeg(frame, info, quality)
                ?? throw new InvalidDataException("JPG 编码失败");

            data.SaveTo(stream);
        }

        /// <summary>把一帧 RGBA 写成 JPG；quality 直接传给 Skia（0-100）。</summary>
        public static void WriteJpeg(string path, ImageFrame frame, int quality)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("输出路径不能为空。", nameof(path));

            var info = new SKImageInfo(
                frame.Width,
                frame.Height,
                SKColorType.Rgba8888,
                SKAlphaType.Unpremul);

            using var data = EncodeJpeg(frame, info, quality)
                ?? throw new InvalidDataException("JPG 编码失败：" + path);

            var directory = Path.GetDirectoryName(path);

            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            data.SaveTo(stream);
        }

        private static SKData EncodeJpeg(ImageFrame frame, SKImageInfo info, int quality)
        {
            unsafe
            {
                fixed (byte* pixels = frame.Rgba)
                {
                    using var image = SKImage.FromPixels(info, (IntPtr) pixels);
                    return image?.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 0, 100));
                }
            }
        }
    }

    /// <summary>
    /// 逐帧 GIF 编码器：一帧进、一帧出，内存里只保留当前帧的索引图与调色板。
    /// LZW 变长编码只在 GifWriter 内实现一处，本类只做量化与帧调度（T7 DoD）。
    /// 帧延时以毫秒传入（20-500），写盘时按 GIF 的 10 ms 粒度四舍五入。
    /// </summary>
    public sealed class GifSequenceWriter : IDisposable
    {
        private readonly GifWriter _writer;
        private readonly int _width;
        private readonly int _height;
        private readonly int _delayCentiseconds;

        public GifSequenceWriter(Stream destination, int width, int height, int delayMilliseconds, int loopCount = 0)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (delayMilliseconds < 20 || delayMilliseconds > 500)
                throw new ArgumentOutOfRangeException(nameof(delayMilliseconds), "GIF 帧延时必须在 20-500 毫秒之间。");

            _width = width;
            _height = height;
            _delayCentiseconds = Math.Clamp(
                (int)Math.Round(delayMilliseconds / 10.0, MidpointRounding.AwayFromZero),
                2,
                50);
            _writer = new GifWriter(destination, width, height, loopCount);
        }

        /// <summary>写入一帧 RGBA8888；同一批帧必须与构造时尺寸一致。</summary>
        public void WriteFrame(ReadOnlySpan<byte> rgba)
        {
            if (rgba.Length != _width * _height * 4)
                throw new ArgumentException("RGBA 像素长度与 GIF 尺寸不匹配。", nameof(rgba));

            var quantized = ColorQuantizer.Quantize(rgba, _width * _height, allowTransparency: true);

            _writer.WriteFrame(
                quantized.Indices,
                _width,
                _height,
                quantized.Palette,
                quantized.ColorCount,
                _delayCentiseconds,
                quantized.TransparentIndex);
        }

        public void Dispose() => _writer.Dispose();
    }
}
