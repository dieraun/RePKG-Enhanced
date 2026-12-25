// Phase 0 金样本对拍：先记录 v5.0.0 重构前的逐字节输出基线，之后每个 Phase 必须保持一致。
// 生成/更新基线：设置环境变量 REPKG_UPDATE_GOLDEN=1 运行本测试（只在明确要更新基线时使用）。

#pragma warning disable xUnit1051 // 这些用例显式注入/取消 CancellationToken，不使用 TestContext 默认令牌
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SkiaSharp;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using RePKG.Application.Texture;
using RePKG.Application.Texture.Decoding;
using RePKG.Core.Texture;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Golden
{
    public sealed class GoldenOutputTests
    {
        private const int ManifestSchema = 1;
        private static readonly JsonSerializerOptions ManifestJsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private sealed class GoldenManifest
        {
            public int Schema { get; set; } = ManifestSchema;
            public string Platform { get; set; } = string.Empty;
            public string Description { get; set; } = string.Empty;
            public Dictionary<string, GoldenFile> Files { get; set; } = new Dictionary<string, GoldenFile>(StringComparer.Ordinal);
        }

        private sealed class GoldenFile
        {
            public string Sha256 { get; set; } = string.Empty;
            public long Bytes { get; set; }

            /// <summary>PNG 输出按“解码后 RGBA 像素”记录的哈希：无损语义一致即可，不绑定具体压缩/过滤器实现的字节。</summary>
            public string? PixelSha256 { get; set; }
        }

        [Fact]
        public async Task AllGoldenOutputs_MatchByteForByteBaseline()
        {
            var root = FindRepositoryRoot();
            var manifestPath = Path.Combine(root, "tests", "golden", "manifest.json");
            var actual = await BuildActualAsync();

            foreach (var prefix in new[]
                     {
                         "rgba8888_single/", "rgba8888_multi/", "dxt1_boundary/", "dxt3_boundary/", "dxt5_boundary/",
                         "rg88/", "r8/", "lz4_multi/", "gif_crop_multi_image/", "video_tex/", "pkg_media/"
                     })
            {
                Assert.Contains(actual.Keys, key => key.StartsWith(prefix, StringComparison.Ordinal));
            }

            if (Environment.GetEnvironmentVariable("REPKG_UPDATE_GOLDEN") == "1")
            {
                var generated = new GoldenManifest
                {
                    Platform = RuntimeInformation.RuntimeIdentifier,
                    Description = "v5.0.0 pre-refactor byte-for-byte output baseline; manifest.json packagePath is normalized to <golden-package>"
                };
                foreach (var pair in actual.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    generated.Files[pair.Key] = new GoldenFile
                    {
                        Sha256 = Sha256(pair.Value),
                        Bytes = pair.Value.LongLength,
                        PixelSha256 = pair.Key.EndsWith(".png", StringComparison.Ordinal)
                            ? PngPixelSha256(pair.Value)
                            : null
                    };
                }

                Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);
                File.WriteAllText(manifestPath, JsonSerializer.Serialize(generated, ManifestJsonOptions) + "\n", new UTF8Encoding(false));
                return;
            }

            Assert.True(File.Exists(manifestPath), "缺少金样本基线：" + manifestPath);
            var expected = JsonSerializer.Deserialize<GoldenManifest>(File.ReadAllText(manifestPath), ManifestJsonOptions);
            Assert.NotNull(expected);
            Assert.Equal(ManifestSchema, expected!.Schema);

            var differences = new List<string>();
            foreach (var key in expected.Files.Keys.Union(actual.Keys).OrderBy(x => x, StringComparer.Ordinal))
            {
                if (!expected.Files.TryGetValue(key, out var want))
                {
                    differences.Add("unexpected new output: " + key);
                    continue;
                }

                if (!actual.TryGetValue(key, out var bytes))
                {
                    differences.Add("missing expected output: " + key);
                    continue;
                }

                if (key.EndsWith(".png", StringComparison.Ordinal) && !string.IsNullOrEmpty(want.PixelSha256))
                {
                    // PNG 走像素哈希：编码器过滤/压缩策略调整只改变压缩字节，无损像素必须完全一致。
                    var pixelHash = PngPixelSha256(bytes);
                    if (!string.Equals(pixelHash, want.PixelSha256, StringComparison.Ordinal))
                        differences.Add(key + ": pixel expected " + want.PixelSha256 + ", actual " + pixelHash);
                    continue;
                }

                var hash = Sha256(bytes);
                if (bytes.LongLength != want.Bytes || !string.Equals(hash, want.Sha256, StringComparison.Ordinal))
                    differences.Add(key + ": expected " + want.Bytes + "B/" + want.Sha256 + ", actual " + bytes.LongLength + "B/" + hash);
            }

            Assert.True(differences.Count == 0, "金样本输出相对 Phase 0 基线发生变化：\n" + string.Join("\n", differences));
        }

        private static async Task<Dictionary<string, byte[]>> BuildActualAsync()
        {
            var actual = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            ITexImageEncoder encoder = new TexToImageConverter();
            var json = new TexJsonInfoGenerator();

            void AddDirect(string name, byte[] texBytes)
            {
                // Phase 2 起直接金样本也走新管线：TexProbe 只读元数据 → TexDecoder(ArrayPool) → 新 encoder。
                using var input = new MemoryStream(texBytes, writable: false);
                var info = new TexProbe().Read(input);
                input.Position = 0;
                using var decoded = new TexDecoder().Decode(input, info,
                    new TexDecodeOptions(long.MaxValue, TexDecodeBudget.DefaultBytes, MipmapLevel: 0, Decompress: true));
                using var output = new MemoryStream();
                var format = encoder.Write(decoded, output, new TexImageWriteOptions());
                actual[name + "/output." + format.GetFileExtension()] = output.ToArray();
                actual[name + "/metadata.json"] = Encoding.UTF8.GetBytes(json.GenerateInfo(info));
            }

            AddDirect("rgba8888_single", SyntheticTexFactory.CreateRaw(8, 8, ColorPixels(8, 8, seed: 3, varyingAlpha: true)));
            AddDirect("rgba8888_multi", SyntheticTexFactory.CreateMultiMipmapRaw(new[]
            {
                new SyntheticTexFactory.MipmapSpec(16, 16, ColorPixels(16, 16, seed: 5, varyingAlpha: true)),
                new SyntheticTexFactory.MipmapSpec(8, 8, ColorPixels(8, 8, seed: 6, varyingAlpha: true))
            }));
            AddDirect("dxt1_boundary", SyntheticTexFactory.CreateDxt(5, 3, TexFormat.DXT1, seed: 11));
            AddDirect("dxt3_boundary", SyntheticTexFactory.CreateDxt(6, 5, TexFormat.DXT3, seed: 12));
            AddDirect("dxt5_boundary", SyntheticTexFactory.CreateDxt(7, 9, TexFormat.DXT5, seed: 13));

            var rg88 = new byte[5 * 3 * 2];
            for (var i = 0; i < rg88.Length; i += 2)
            {
                rg88[i] = (byte)((i * 17 + 40) & 0xFF);
                rg88[i + 1] = (byte)((i * 23 + 90) & 0xFF);
            }
            AddDirect("rg88", SyntheticTexFactory.CreateRg88(5, 3, rg88));

            var r8 = new byte[7 * 2];
            for (var i = 0; i < r8.Length; i++) r8[i] = (byte)(i * 19);
            AddDirect("r8", SyntheticTexFactory.CreateR8(7, 2, r8));

            AddDirect("lz4_multi", SyntheticTexFactory.CreateLz4MultiMipmapRaw(new[]
            {
                new SyntheticTexFactory.MipmapSpec(16, 16, ColorPixels(16, 16, seed: 21, varyingAlpha: true)),
                new SyntheticTexFactory.MipmapSpec(8, 8, ColorPixels(8, 8, seed: 22, varyingAlpha: true))
            }));

            var sheet0 = OpaqueColorPixels(8, 8, seed: 31);
            var sheet1 = OpaqueColorPixels(8, 8, seed: 37);
            var gifTex = SyntheticTexFactory.CreateGifMultiImage(
                new[]
                {
                    new SyntheticTexFactory.MipmapSpec(8, 8, sheet0),
                    new SyntheticTexFactory.MipmapSpec(8, 8, sheet1)
                },
                new[]
                {
                    new SyntheticTexFactory.GifFrameSpec(0, 0.05f, 0, 0, 4, 4),
                    new SyntheticTexFactory.GifFrameSpec(0, 0.12f, 4, 0, 4, 4),
                    new SyntheticTexFactory.GifFrameSpec(1, 0.20f, 0, 4, 4, 4),
                    new SyntheticTexFactory.GifFrameSpec(1, 0.25f, 4, 4, 4, 4)
                },
                4, 4);
            AddDirect("gif_crop_multi_image", gifTex);

            var mp4Payload = new byte[64];
            mp4Payload[3] = (byte)mp4Payload.Length;
            Encoding.ASCII.GetBytes("ftypisom").CopyTo(mp4Payload, 4);
            for (var i = 12; i < mp4Payload.Length; i++) mp4Payload[i] = (byte)(i * 7 + 1);
            var videoTex = SyntheticTexFactory.CreateVideoTexture(64, 64, mp4Payload);
            AddDirect("video_tex", videoTex);

            var work = Path.Combine(Path.GetTempPath(), "repkg-golden-" + Guid.NewGuid().ToString("N"));
            var outDir = Path.Combine(work, "out");
            Directory.CreateDirectory(work);
            try
            {
                var pkg = Path.Combine(work, "golden.pkg");
                var singleTex = SyntheticTexFactory.CreateRaw(8, 8, ColorPixels(8, 8, seed: 41, varyingAlpha: true));
                var multiTex = SyntheticTexFactory.CreateMultiMipmapRaw(new[]
                {
                    new SyntheticTexFactory.MipmapSpec(16, 16, ColorPixels(16, 16, seed: 42, varyingAlpha: true)),
                    new SyntheticTexFactory.MipmapSpec(8, 8, ColorPixels(8, 8, seed: 43, varyingAlpha: true))
                });
                SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
                {
                    ["project.json"] = Encoding.UTF8.GetBytes("{\"title\":\"Golden\"}"),
                    ["materials/pack.json"] = Encoding.UTF8.GetBytes("{\"material\":\"golden\"}"),
                    ["materials/tex_single.tex"] = singleTex,
                    ["materials/tex_multi.tex"] = multiTex,
                    ["materials/video.tex"] = videoTex,
                    ["notes/ignored.txt"] = Encoding.UTF8.GetBytes("not selected in media mode")
                });

                var options = new ExportOptions
                {
                    OutputDirectory = outDir,
                    DefaultSelection = DefaultSelectionMode.Media,
                    IncludeMaterialJson = true,
                    WriteLog = false,
                    WriteManifest = true,
                    Overwrite = true,
                    PngCompressionLevel = 1
                };

                await using var queue = new ExportQueue(options, converter: new TexEntryConverter());
                var result = await queue.EnqueueAsync(pkg, outDir);
                var summary = await queue.CompleteAsync();
                Assert.Null(result.FatalError);
                Assert.Equal(0, result.Failed);
                Assert.True(result.Succeeded >= 4, "媒体模式应至少导出 TEX/PNG/GIF/MP4 与材质 JSON，实际 " + result.Succeeded);
                Assert.Empty(result.FailedEntries);

                foreach (var file in Directory.GetFiles(outDir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
                {
                    var relative = Path.GetRelativePath(outDir, file).Replace('\\', '/');
                    var bytes = File.ReadAllBytes(file);
                    if (relative == "manifest.json")
                    {
                        relative = "manifest.normalized.json";
                        bytes = NormalizeManifestPath(bytes, pkg);
                    }

                    actual["pkg_media/" + relative] = bytes;
                }
            }
            finally
            {
                try { Directory.Delete(work, recursive: true); } catch (IOException) { }
            }

            return actual;
        }

        private static byte[] ColorPixels(int width, int height, int seed, bool varyingAlpha)
        {
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var offset = (y * width + x) * 4;
                pixels[offset] = (byte)((x * 31 + y * 17 + seed * 11) & 0xFF);
                pixels[offset + 1] = (byte)((x * 7 + y * 43 + seed * 19) & 0xFF);
                pixels[offset + 2] = (byte)((x * 13 + y * 29 + seed * 5) & 0xFF);
                pixels[offset + 3] = varyingAlpha && ((x + y + seed) % 5 == 0) ? (byte)128 : (byte)255;
            }
            return pixels;
        }

        private static byte[] OpaqueColorPixels(int width, int height, int seed)
        {
            var pixels = ColorPixels(width, height, seed, varyingAlpha: false);
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return pixels;
        }

        /// <summary>解码 PNG 为 RGBA8888 非预乘像素后取 SHA-256（跨平台一致，不受 zlib/过滤器字节差异影响）。</summary>
        private static string PngPixelSha256(byte[] png)
        {
            using var stream = new MemoryStream(png, writable: false);
            using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("无法解码 PNG");
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            var pixels = new byte[checked(info.Width * info.Height * 4)];
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                var result = codec.GetPixels(info, handle.AddrOfPinnedObject());
                if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
                    throw new InvalidDataException("PNG 解码失败：" + result);
            }
            finally
            {
                handle.Free();
            }

            return Convert.ToHexString(SHA256.HashData(pixels)).ToLowerInvariant();
        }

        private static byte[] NormalizeManifestPath(byte[] raw, string packagePath)
        {
            var node = JsonNode.Parse(raw)!.AsObject();
            Assert.Equal(packagePath, node["packagePath"]!.GetValue<string>());
            node["packagePath"] = "<golden-package>";
            var json = node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            return Encoding.UTF8.GetBytes(json.Replace("\r\n", "\n") + "\n");
        }

        private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        private static string FindRepositoryRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "RePKG-Enhanced.slnx"))) return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("找不到仓库根目录");
        }
    }
}
