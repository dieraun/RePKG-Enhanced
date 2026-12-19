// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 改动点：原版在 Extract.cs 里直接 File.ReadAllBytes + ImageSharp 转码并写盘；
//         这里把 TEX 转换收敛为一个 IEntryConverter，由导出队列统一调度与原子写入。
//         新增：单条上限命中/OOM 时降级为原样导出 .tex（记 skipped-tex-limit），不再让整批失败。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using RePKG.Application.Exceptions;
using RePKG.Application.Package;
using RePKG.Application.Texture;
using RePKG.Application.Texture.Decoding;
using RePKG.Core.Package;
using RePKG.Core.Texture;
using RePKG.Shared.IO;

namespace RePKG.Shared.Export
{
    /// <summary>
    /// 把 pkg 里的 .tex 条目转成 png/gif/mp4，并可选写出同名 .json 元信息。
    ///
    /// 内存说明：TEX 解码必须把 mipmap 字节读入内存（LZ4/DXT 解压后可能进一步放大），
    /// 上限由 <see cref="ExportOptions.MaxTexEntryBytes"/> 给出（默认 300 MB；GUI 可配 32~2048 MB，CLI 可配 32~8192 MB）；
    /// 超过上限时不做转换，改为原样导出 .tex。非 TEX 条目仍然全程流式。
    /// </summary>
    public sealed class TexEntryConverter : IEntryConverter, IEntryOutputPlanner
    {
        private const string TexExtension = ".tex";
        private const string JsonExtension = ".json";

        // TEX 可能解码为 PNG/GIF/MP4，也可能原样搬出内嵌的图片容器；最坏情况还包括超限降级为原始 .tex。
        private static readonly string[] PrimaryOutputExtensions = BuildPrimaryOutputExtensions();

        private static string[] BuildPrimaryOutputExtensions()
        {
            var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var format in Enum.GetValues<MipmapFormat>())
            {
                try
                {
                    var extension = format.GetFileExtension();
                    if (!string.IsNullOrEmpty(extension))
                        extensions.Add(extension.TrimStart('.'));
                }
                catch (ArgumentOutOfRangeException)
                {
                    // 原始/压缩/非法枚举不是可直接写出的文件格式。
                }
            }

            extensions.Add("tex");
            var result = new string[extensions.Count];
            extensions.CopyTo(result);
            Array.Sort(result, StringComparer.OrdinalIgnoreCase);
            return result;
        }

        /// <summary>
        /// O2：队列计划阶段使用的保守输出集合。同一条 TEX 的图片、JSON 与降级 .tex 都源自同一 targetPath；
        /// 实际格式只有解码后才确定，因此把所有可能扩展名都纳入互斥范围。
        /// </summary>
        public IReadOnlyCollection<string> GetPlannedOutputPaths(
            PackageEntry entry,
            string targetPath,
            ExportOptions options)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            if (string.IsNullOrWhiteSpace(targetPath)) throw new ArgumentException("目标路径为空", nameof(targetPath));
            if (options == null) throw new ArgumentNullException(nameof(options));

            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var paths = new HashSet<string>(comparer);

            foreach (var extension in PrimaryOutputExtensions)
            {
                if (string.Equals(extension, "tex", StringComparison.OrdinalIgnoreCase))
                    continue;

                paths.Add(Path.ChangeExtension(targetPath, "." + extension));
            }

            // 超过上限（或 OOM/解码预算命中）时原样写回 .tex，用的是原始 targetPath（若它不是 .tex 则改成 .tex）。
            paths.Add(targetPath.EndsWith(TexExtension, StringComparison.OrdinalIgnoreCase)
                ? targetPath
                : Path.ChangeExtension(targetPath, TexExtension));

            if (options.WriteTexInfo)
                paths.Add(Path.ChangeExtension(targetPath, JsonExtension));

            return paths;
        }

        private readonly TexToImageConverter _imageConverter = new TexToImageConverter();
        private readonly TexJsonInfoGenerator _jsonInfoGenerator = new TexJsonInfoGenerator();
        private readonly TexProbe _texProbe = new TexProbe();
        private readonly TexDecoder _texDecoder = new TexDecoder();

        public bool CanConvert(PackageEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            return entry.FullPath != null &&
                   entry.FullPath.EndsWith(TexExtension, StringComparison.OrdinalIgnoreCase);
        }

        public ConversionResult Convert(
            PackageFileSource source,
            PackageEntry entry,
            string targetPath,
            ExportOptions options,
            CancellationToken cancellationToken)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            if (targetPath == null) throw new ArgumentNullException(nameof(targetPath));
            if (options == null) throw new ArgumentNullException(nameof(options));

            cancellationToken.ThrowIfCancellationRequested();

            var maxBytes = options.MaxTexEntryBytes > 0
                ? options.MaxTexEntryBytes
                : TexLimits.BytesFromMegabytes(TexLimits.DefaultMegabytes);

            // 第一道：条目原始数据本身超过上限，直接降级，不再读入流。
            if (entry.Length > maxBytes)
            {
                return ExportRawTex(
                    source,
                    entry,
                    targetPath,
                    options,
                    $"超过单条 TEX 上限（{entry.Length} 字节 > {maxBytes} 字节）",
                    cancellationToken);
            }

            var timer = options.CollectStats ? options.Metrics as IConversionStageTimer : null;
            var writeOptions = new TexImageWriteOptions
            {
                PngCompressionLevel = options.PngCompressionLevel,
                Timer = timer
            };

            TexInfo info;
            DecodedTex decoded;

            try
            {
                using var stream = source.OpenEntry(entry);
                var readWatch = Stopwatch.StartNew();
                try
                {
                    info = _texProbe.Read(stream);
                }
                finally
                {
                    timer?.Add("tex-read", readWatch.Elapsed);
                }

                var decodeWatch = Stopwatch.StartNew();
                try
                {
                    stream.Position = 0;
                    decoded = _texDecoder.Decode(stream, info, new TexDecodeOptions(
                        maxBytes, TexDecodeBudget.DefaultBytes, MipmapLevel: 0, Decompress: true), cancellationToken);
                }
                finally
                {
                    timer?.Add("decode", decodeWatch.Elapsed);
                }
            }
            catch (TexReadException ex) when (ex.Code is TexErrorCode.MipmapTooLarge
                                                   or TexErrorCode.DecodeBudgetExceeded or TexErrorCode.Lz4Corrupt)
            {
                return ExportRawTex(source, entry, targetPath, options, ex.Message, cancellationToken);
            }
            catch (TexEntryLimitException ex)
            {
                return ExportRawTex(source, entry, targetPath, options, ex.Message, cancellationToken);
            }
            catch (TexDecodeBudgetException ex)
            {
                return ExportRawTex(source, entry, targetPath, options, ex.Message, cancellationToken);
            }
            catch (OutOfMemoryException)
            {
                return ExportRawTex(source, entry, targetPath, options, "解码时内存不足，已降级为原始 .tex", cancellationToken);
            }

            using (decoded)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var format = _imageConverter.GetConvertedFormat(decoded);
                var extension = format.GetFileExtension();
                var imagePath = Path.ChangeExtension(targetPath, "." + extension);
                var jsonPath = Path.ChangeExtension(targetPath, JsonExtension);

                if (!options.Overwrite && File.Exists(imagePath))
                    return ConversionResult.Skip;

                long bytesWritten;
                var writeWatch = Stopwatch.StartNew();

                using (var writer = AtomicFileWriter.Create(imagePath, flushToDisk: options.FlushWritesToDisk))
                {
                    try
                    {
                        _imageConverter.Write(decoded, writer.Stream, writeOptions, cancellationToken);
                    }
                    catch
                    {
                        writer.Abort();
                        throw;
                    }

                    writer.Commit();
                    bytesWritten = writer.BytesWritten;
                }

                timer?.Add("write", writeWatch.Elapsed);

                if (options.WriteTexInfo)
                    WriteJsonInfo(info, jsonPath, options);

                return new ConversionResult(imagePath, bytesWritten);
            }
        }

        /// <summary>超过单条上限（或 OOM）时的降级：原样导出 .tex，标记为 SkippedByLimit。</summary>
        private static ConversionResult ExportRawTex(
            PackageFileSource source,
            PackageEntry entry,
            string targetPath,
            ExportOptions options,
            string? reason,
            CancellationToken cancellationToken)
        {
            var rawPath = targetPath.EndsWith(TexExtension, StringComparison.OrdinalIgnoreCase)
                ? targetPath
                : Path.ChangeExtension(targetPath, TexExtension);

            if (!options.Overwrite && File.Exists(rawPath))
                return ConversionResult.Skip;

            long written;

            using (var writer = AtomicFileWriter.Create(rawPath, flushToDisk: options.FlushWritesToDisk))
            {
                try
                {
                    written = EntryExtractor.CopyEntry(
                        source,
                        entry,
                        writer.Stream,
                        options.CopyBufferSize,
                        null,
                        cancellationToken);

                    writer.Commit();
                }
                catch
                {
                    writer.Abort();
                    throw;
                }
            }

            return ConversionResult.Limit(rawPath, written, reason);
        }

        /// <summary>转换独立的 .tex 文件（`repkg tex` 子命令用），返回主输出路径。</summary>
        public ConversionResult ConvertFile(
            string texPath,
            string targetPath,
            ExportOptions options,
            CancellationToken cancellationToken = default)
        {
            if (texPath == null) throw new ArgumentNullException(nameof(texPath));
            if (options == null) throw new ArgumentNullException(nameof(options));

            cancellationToken.ThrowIfCancellationRequested();

            var maxBytes = options.MaxTexEntryBytes > 0
                ? options.MaxTexEntryBytes
                : TexLimits.BytesFromMegabytes(TexLimits.DefaultMegabytes);

            var fileLength = new FileInfo(texPath).Length;

            if (fileLength > maxBytes)
            {
                return ConversionResult.Limit(
                    texPath,
                    0,
                    $"超过单条 TEX 上限（{fileLength} 字节 > {maxBytes} 字节）");
            }

            var writeOptions = new TexImageWriteOptions
            {
                PngCompressionLevel = options.PngCompressionLevel,
                Timer = options.CollectStats ? options.Metrics as IConversionStageTimer : null
            };

            TexInfo info;
            DecodedTex decoded;
            var timer = writeOptions.Timer;
            var readWatch = Stopwatch.StartNew();

            try
            {
                using var stream = new FileStream(texPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                try
                {
                    info = _texProbe.Read(stream);
                }
                finally
                {
                    timer?.Add("tex-read", readWatch.Elapsed);
                }

                var decodeWatch = Stopwatch.StartNew();
                try
                {
                    stream.Position = 0;
                    decoded = _texDecoder.Decode(stream, info, new TexDecodeOptions(
                        maxBytes, TexDecodeBudget.DefaultBytes, MipmapLevel: 0, Decompress: true), cancellationToken);
                }
                finally
                {
                    timer?.Add("decode", decodeWatch.Elapsed);
                }
            }
            catch (TexReadException ex) when (ex.Code is TexErrorCode.MipmapTooLarge
                                                   or TexErrorCode.DecodeBudgetExceeded or TexErrorCode.Lz4Corrupt)
            {
                return ConversionResult.Limit(texPath, 0, ex.Message);
            }
            catch (TexEntryLimitException ex)
            {
                // 单文件模式下没有"原样导出"的语义，直接跳过并让上层记 skipped-tex-limit
                return ConversionResult.Limit(texPath, 0, ex.Message);
            }
            catch (TexDecodeBudgetException ex)
            {
                return ConversionResult.Limit(texPath, 0, ex.Message);
            }
            catch (OutOfMemoryException)
            {
                return ConversionResult.Limit(texPath, 0, "解码时内存不足，已跳过转换");
            }

            using (decoded)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var format = _imageConverter.GetConvertedFormat(decoded);
                var imagePath = Path.ChangeExtension(targetPath, "." + format.GetFileExtension());
                var jsonPath = Path.ChangeExtension(targetPath, JsonExtension);

                if (!options.Overwrite && File.Exists(imagePath))
                    return ConversionResult.Skip;

                long bytesWritten;

                using (var writer = AtomicFileWriter.Create(imagePath, flushToDisk: options.FlushWritesToDisk))
                {
                    try
                    {
                        _imageConverter.Write(decoded, writer.Stream, writeOptions, cancellationToken);
                    }
                    catch
                    {
                        writer.Abort();
                        throw;
                    }

                    writer.Commit();
                    bytesWritten = writer.BytesWritten;
                }

                if (options.WriteTexInfo)
                    WriteJsonInfo(info, jsonPath, options);

                return new ConversionResult(imagePath, bytesWritten);
            }
        }

        private void WriteJsonInfo(TexInfo tex, string jsonPath, ExportOptions options)
        {
            string json;

            try
            {
                json = _jsonInfoGenerator.GenerateInfo(tex);
            }
            catch (InvalidOperationException)
            {
                // 动画 tex 缺少帧信息时原版也不写 json；不要因此让整条条目失败
                return;
            }

            if (!options.Overwrite && File.Exists(jsonPath))
                return;

            using (var writer = AtomicFileWriter.Create(jsonPath, flushToDisk: options.FlushWritesToDisk))
            {
                try
                {
                    var bytes = System.Text.Encoding.UTF8.GetBytes(json);
                    writer.Stream.Write(bytes, 0, bytes.Length);
                }
                catch
                {
                    writer.Abort();
                    throw;
                }

                writer.Commit();
            }
        }
    }
}
