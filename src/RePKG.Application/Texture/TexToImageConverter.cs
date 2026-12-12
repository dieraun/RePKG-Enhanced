// 基于 notscuffed/RePKG (MIT) 二次修改 —— 重写文件（RePKG-Enhanced）
// 改动点：
//  1. 图片编码栈由 SixLabors.ImageSharp 换成 SkiaSharp（MIT，Avalonia 已依赖，AOT 实测可裁剪）。
//  2. 新增 WriteTo(ITex, Stream)：直接写目标流，不再强制把结果整份塞进 byte[]。
//  3. GIF 走自研 GifWriter + 惰性 GifFrameEnumerator，逐帧量化/写出，不物化全部帧。
//  4. GetConvertedFormat 修正为对 GIF 返回 ImageGIF（原版误报 PNG）。

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using RePKG.Application.Texture.Gif;
using RePKG.Core.Texture;
using SkiaSharp;

namespace RePKG.Application.Texture
{
    public class TexToImageConverter
    {
        // 最近邻采样：避免裁剪路径引入插值颜色。
        // 说明：SkiaSharp 3.119.4 只有 DrawImage 有 SKSamplingOptions 重载，DrawBitmap 仍走 SKPaint，
        //       因此这里保留 FilterQuality 并局部屏蔽 CS0618。
#pragma warning disable CS0618
        private static readonly SKPaint NearestPaint = new SKPaint
        {
            IsAntialias = false,
            FilterQuality = SKFilterQuality.None
        };
#pragma warning restore CS0618

        /// <summary>
        /// 转换纹理并把结果写进 <paramref name="destination"/>，返回实际写出的格式。
        /// 等价于传入默认的 <see cref="TexImageWriteOptions"/>（PNG 等级 1、不计时）。
        /// </summary>
        public MipmapFormat WriteTo(ITex tex, Stream destination)
            => WriteTo(tex, destination, new TexImageWriteOptions());

        /// <summary>
        /// 转换纹理并把结果写进 <paramref name="destination"/>，返回实际写出的格式。
        /// 全程不把整个纹理重新物化进内存（GIF 逐帧处理）。
        /// </summary>
        public MipmapFormat WriteTo(ITex tex, Stream destination, TexImageWriteOptions options)
        {
            if (tex == null) throw new ArgumentNullException(nameof(tex));
            if (destination == null) throw new ArgumentNullException(nameof(destination));

            if (tex.IsVideoTexture)
            {
                WriteVideoTexture(tex, destination, options);
                return MipmapFormat.VideoMp4;
            }

            if (tex.IsGif)
            {
                WriteGif(tex, destination, options);
                return MipmapFormat.ImageGIF;
            }

            var mipmap = tex.FirstImage.FirstMipmap;
            var format = mipmap.Format;

            if (format.IsCompressed())
                throw new InvalidOperationException("Raw mipmap format must be uncompressed");

            if (format.IsRawFormat())
            {
                WritePng(tex, mipmap, destination, options);
                return MipmapFormat.ImagePNG;
            }

            // 已经是图片/视频容器格式（>= 1000 的枚举），原样写出
            var writeStart = Stopwatch.GetTimestamp();

            try
            {
                destination.Write(mipmap.Bytes, 0, mipmap.Bytes.Length);
            }
            finally
            {
                Measure(options.Timer, "write", writeStart);
            }

            return format;
        }

        /// <summary>把某个阶段的耗时交给调用方的计时器（没有计时器时是空操作）。</summary>
        private static void Measure(IConversionStageTimer timer, string stage, long startedAt)
        {
            if (timer == null)
                return;

            timer.Add(stage, Stopwatch.GetElapsedTime(startedAt));
        }

        public ImageResult ConvertToImage(ITex tex)
        {
            using (var memoryStream = new MemoryStream())
            {
                var format = WriteTo(tex, memoryStream);

                return new ImageResult
                {
                    Bytes = memoryStream.ToArray(),
                    Format = format
                };
            }
        }

        public MipmapFormat GetConvertedFormat(ITex tex)
        {
            if (tex == null) throw new ArgumentNullException(nameof(tex));

            if (tex.IsVideoTexture)
                return MipmapFormat.VideoMp4;

            if (tex.IsGif)
                return MipmapFormat.ImageGIF;

            var format = tex.FirstImage.FirstMipmap.Format;

            if (format.IsCompressed())
                throw new InvalidOperationException("Raw mipmap format must be uncompressed");

            return format.IsRawFormat() ? MipmapFormat.ImagePNG : format;
        }

        private static void WriteVideoTexture(ITex tex, Stream destination, TexImageWriteOptions options)
        {
            var mipmap = tex.FirstImage.FirstMipmap;

            // A5：导出是「搬运」，不是「校验」。Wallpaper Engine 里 ftyp 品牌可能是
            // isom/msnv/mp42，也可能是 mp41/iso5/iso6/avc1/qt 等；枚举白名单只会漏，
            // 一律以 ftyp 盒存在为准原样写出，能否解码交给预览与播放器判断。
            if (mipmap.Bytes == null || !HasFtypBox(mipmap.Bytes))
                throw new InvalidOperationException("Expected mp4 magic header");

            var writeStart = Stopwatch.GetTimestamp();

            try
            {
                destination.Write(mipmap.Bytes, 0, mipmap.Bytes.Length);
            }
            finally
            {
                Measure(options.Timer, "write", writeStart);
            }
        }

        /// <summary>MP4 文件第 4–7 字节必须是 ftyp 盒类型（大小字段之后的 box type）。</summary>
        private static bool HasFtypBox(byte[] bytes)
            => bytes.Length >= 8
               && bytes[4] == (byte) 'f'
               && bytes[5] == (byte) 't'
               && bytes[6] == (byte) 'y'
               && bytes[7] == (byte) 'p';

        private static void WritePng(ITex tex, ITexMipmap mipmap, Stream destination, TexImageWriteOptions options)
        {
            using (var source = SkiaPixels.Create(mipmap.Format, mipmap.Bytes, mipmap.Width, mipmap.Height))
            {
                var targetWidth = tex.Header.ImageWidth;
                var targetHeight = tex.Header.ImageHeight;

                var needsCrop = targetWidth > 0 && targetHeight > 0
                    && (targetWidth != source.Width || targetHeight != source.Height);

                if (!needsCrop)
                {
                    EncodePng(source, destination, options);
                    return;
                }

                // 与原版一致：按左上角裁剪到 Header 声明的图像尺寸
                var width = Math.Min(targetWidth, source.Width);
                var height = Math.Min(targetHeight, source.Height);

                using (var cropped = SkiaPixels.CreateTransparent(width, height))
                {
                    using (var canvas = new SKCanvas(cropped))
                        canvas.DrawBitmap(source, new SKRect(0, 0, width, height), new SKRect(0, 0, width, height), NearestPaint);

                    EncodePng(cropped, destination, options);
                }
            }
        }

        /// <summary>
        /// 用 SkiaSharp 的 PNG 编码器写出位图；压缩等级取自 <paramref name="options"/>。
        /// </summary>
        private static void EncodePng(SKBitmap bitmap, Stream destination, TexImageWriteOptions options)
        {
            var stageStart = Stopwatch.GetTimestamp();

            try
            {
                using (var pixmap = bitmap.PeekPixels())
                {
                    if (pixmap == null)
                        throw new InvalidOperationException("Failed to encode texture as PNG");

                    // SkiaSharp 3.x 的 SKPngEncoderOptions 是 struct，不实现 IDisposable
                    var encoderOptions = new SKPngEncoderOptions(
                        SKPngEncoderFilterFlags.AllFilters,
                        options.PngCompressionLevel);

                    if (!pixmap.Encode(destination, encoderOptions))
                        throw new InvalidOperationException("Failed to encode texture as PNG");
                }
            }
            finally
            {
                Measure(options.Timer, "png-encode", stageStart);
            }
        }

        private static void WriteGif(ITex tex, Stream destination, TexImageWriteOptions options)
        {
            var frameFormat = tex.FirstImage.FirstMipmap.Format;

            if (!frameFormat.IsRawFormat())
                throw new InvalidOperationException(
                    "Only raw mipmap formats are supported right now while converting gif");

            using (var frames = new GifFrameEnumerator(tex, options.MaxGifFrames))
            using (var writer = new GifWriter(destination, frames.Width, frames.Height))
            {
                while (frames.TryNext(out var frame, out var delayCentiseconds))
                {
                    using (frame)
                    {
                        var rgba = SkiaPixels.CopyRgba(frame);

                        ColorQuantizer.Result quantized;
                        var quantizeStart = Stopwatch.GetTimestamp();

                        try
                        {
                            quantized = ColorQuantizer.Quantize(
                                rgba, frame.Width * frame.Height, allowTransparency: true);
                        }
                        finally
                        {
                            Measure(options.Timer, "gif-quantize", quantizeStart);
                        }

                        var lzwStart = Stopwatch.GetTimestamp();

                        try
                        {
                            writer.WriteFrame(
                                quantized.Indices,
                                frame.Width,
                                frame.Height,
                                quantized.Palette,
                                quantized.ColorCount,
                                delayCentiseconds,
                                quantized.TransparentIndex);
                        }
                        finally
                        {
                            Measure(options.Timer, "gif-lzw", lzwStart);
                        }
                    }
                }
            }
        }
    }

    public class ImageResult
    {
        public byte[] Bytes { get; set; }
        public MipmapFormat Format { get; set; }
    }

    /// <summary>
    /// 转换过程的阶段计时接收器。
    /// 阶段名目前固定为："png-encode"、"write"、"gif-quantize"、"gif-lzw"。
    /// </summary>
    public interface IConversionStageTimer
    {
        void Add(string stage, TimeSpan elapsed);
    }

#nullable enable
    /// <summary>
    /// <see cref="TexToImageConverter.WriteTo(ITex, Stream, TexImageWriteOptions)"/> 的写出选项。
    /// </summary>
    public readonly struct TexImageWriteOptions
    {
        /// <summary>未显式指定 PNG 压缩等级时使用的等级。</summary>
        public const int DefaultPngCompressionLevel = 1;

        // 存 level + 1：default(TexImageWriteOptions) 全零 → 0 表示"未设置"，
        // 而调用方显式传入的 0 仍然是合法的 zlib 等级。
        private readonly int _pngCompressionLevelPlusOne;

        /// <summary>
        /// PNG 的 zlib 压缩等级。只接受 0/1/6/9，其他值（以及默认构造）回落为 1。
        /// </summary>
        public int PngCompressionLevel
        {
            get
            {
                var stored = _pngCompressionLevelPlusOne;

                if (stored == 0)
                    return DefaultPngCompressionLevel;

                var level = stored - 1;

                return IsValidLevel(level) ? level : DefaultPngCompressionLevel;
            }
            init => _pngCompressionLevelPlusOne =
                IsValidLevel(value) ? value + 1 : DefaultPngCompressionLevel + 1;
        }

        /// <summary>可选的阶段计时接收器。</summary>
        public IConversionStageTimer? Timer { get; init; }

        /// <summary>GIF 最多产出的帧数；0 = 不限制（预览用 16）。</summary>
        public int MaxGifFrames { get; init; }

        private static bool IsValidLevel(int level)
            => level == 0 || level == 1 || level == 6 || level == 9;
    }
#nullable restore
}
