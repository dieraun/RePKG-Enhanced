#pragma warning disable xUnit1051 // 这些用例显式注入/取消 CancellationToken，不使用 TestContext 默认令牌
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using RePKG.Application.Texture;
using RePKG.Application.Texture.Decoding;
using RePKG.Core.Texture;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Texture
{
    /// <summary>Phase 2/3：TexDecoder 的预算、LZ4/DXT 错误码、取消响应、多图与池化缓冲生命周期。</summary>
    public sealed class TexDecoderTests
    {
        private static (TexInfo Info, byte[] Bytes) Probe(byte[] tex) => (new TexProbe().Read(new MemoryStream(tex, false)), tex);

        private static TexErrorCode DecodeError(byte[] tex, TexDecodeOptions? options = null, CancellationToken ct = default)
        {
            var (info, bytes) = Probe(tex);
            var ex = Assert.Throws<TexReadException>(() => new TexDecoder().Decode(new MemoryStream(bytes, false), info,
                options ?? new TexDecodeOptions(long.MaxValue, TexDecodeBudget.DefaultBytes, 0, true), ct));
            return ex.Code;
        }

        [Fact]
        public void Decode_RgbaRaw_PreservesEveryByteAndSupportsDecodeToSink()
        {
            var pixels = Enumerable.Range(0, 8 * 6 * 4).Select(i => (byte)(i * 37 + 11)).ToArray();
            var (info, bytes) = Probe(SyntheticTexFactory.CreateRaw(8, 6, pixels));
            var options = new TexDecodeOptions(long.MaxValue, TexDecodeBudget.DefaultBytes, 0, true);

            using (var decoded = new TexDecoder().Decode(new MemoryStream(bytes, false), info, options))
            {
                Assert.Equal(8, decoded.Width);
                Assert.Equal(6, decoded.Height);
                Assert.Equal(0, decoded.Level);
                Assert.Equal(MipmapFormat.RGBA8888, decoded.Format);
                Assert.Equal(pixels, decoded.Pixels.ToArray());
            }

            var sink = new CollectingSink();
            new TexDecoder().DecodeTo(new MemoryStream(bytes, false), info, options, sink);
            Assert.Single(sink.Images);
            Assert.Equal(pixels, sink.Images[0].Bytes);
        }

        private sealed class CollectingSink : ITexPixelSink
        {
            public List<(int ImageIndex, int Width, int Height, MipmapFormat Format, byte[] Bytes)> Images { get; } = new();
            private int _index, _width, _height;
            private MipmapFormat _format;
            public void Begin(int imageIndex, int width, int height, MipmapFormat format)
            { _index = imageIndex; _width = width; _height = height; _format = format; }
            public void WritePixels(ReadOnlySpan<byte> pixels) => Images.Add((_index, _width, _height, _format, pixels.ToArray()));
        }

        [Fact]
        public void Decode_BudgetAndMipmapLimits_UseStableCodes()
        {
            var tex = SyntheticTexFactory.CreateRaw(4, 4, new byte[64]);

            Assert.Equal(TexErrorCode.DecodeBudgetExceeded,
                DecodeError(tex, new TexDecodeOptions(long.MaxValue, 63, 0, true)));
            Assert.Equal(TexErrorCode.MipmapTooLarge,
                DecodeError(tex, new TexDecodeOptions(63, TexDecodeBudget.DefaultBytes, 0, true)));
            Assert.Equal(TexErrorCode.InvalidCount,
                DecodeError(tex, new TexDecodeOptions(long.MaxValue, TexDecodeBudget.DefaultBytes, 7, true)));
        }

        [Fact]
        public void Decode_Lz4CorruptAndLengthMismatch_MapToLz4Corrupt_AndOversizeToMipmapTooLarge()
        {
            var raw = Enumerable.Range(0, 64).Select(i => (byte)(i * 3 + 1)).ToArray();
            var compressed = SyntheticTexFactory.CompressLz4(raw);
            var valid = SyntheticTexFactory.CreateLz4Raw(4, 4, raw.Length, compressed);

            var (info, bytes) = Probe(valid);
            using (var decoded = new TexDecoder().Decode(new MemoryStream(bytes, false), info,
                       new TexDecodeOptions(long.MaxValue, TexDecodeBudget.DefaultBytes, 0, true)))
                Assert.Equal(raw, decoded.Pixels.ToArray());

            var mismatch = SyntheticTexFactory.CreateLz4Raw(4, 4, raw.Length + 8, compressed);
            Assert.Equal(TexErrorCode.Lz4Corrupt, DecodeError(mismatch));

            var junk = SyntheticTexFactory.CreateLz4Raw(4, 4, raw.Length, new byte[] { 1, 2, 3, 4 });
            Assert.Equal(TexErrorCode.Lz4Corrupt, DecodeError(junk));

            Assert.Equal(TexErrorCode.MipmapTooLarge,
                DecodeError(valid, new TexDecodeOptions(32, TexDecodeBudget.DefaultBytes, 0, true)));
        }

        [Fact]
        public void Decode_DxtInvalidDimensions_MapToDxtInvalidDimensions()
        {
            var broken = SyntheticTexFactory.CreateRaw(0, 0, new byte[16], TexFormat.DXT5, TexFlags.None, 0, 0);
            Assert.Equal(TexErrorCode.DxtInvalidDimensions, DecodeError(broken));
        }

        [Fact]
        public void Decode_MultiImageGif_AndVideoPayload_AreExposedToEncoder()
        {
            var sheet0 = Enumerable.Repeat((byte)10, 64).ToArray();
            var sheet1 = Enumerable.Repeat((byte)200, 64).ToArray();
            var gif = SyntheticTexFactory.CreateGifMultiImage(
                new[] { new SyntheticTexFactory.MipmapSpec(4, 4, sheet0), new SyntheticTexFactory.MipmapSpec(4, 4, sheet1) },
                new[] { new SyntheticTexFactory.GifFrameSpec(0, 0.05f, 0, 0, 4, 4), new SyntheticTexFactory.GifFrameSpec(1, 0.10f, 0, 0, 4, 4) },
                4, 4);
            var (gifInfo, gifBytes) = Probe(gif);
            using (var decoded = new TexDecoder().Decode(new MemoryStream(gifBytes, false), gifInfo,
                       new TexDecodeOptions(long.MaxValue, TexDecodeBudget.DefaultBytes, 0, true)))
            {
                Assert.Equal(2, decoded.ImagesInternal.Count);
                Assert.Equal(sheet0, decoded.ImagesInternal[0].Pixels.ToArray());
                Assert.Equal(sheet1, decoded.ImagesInternal[1].Pixels.ToArray());
            }

            var payload = new byte[64];
            payload[3] = 64;
            System.Text.Encoding.ASCII.GetBytes("ftypisom").CopyTo(payload, 4);
            var (videoInfo, videoBytes) = Probe(SyntheticTexFactory.CreateVideoTexture(64, 64, payload));
            using (var decoded = new TexDecoder().Decode(new MemoryStream(videoBytes, false), videoInfo,
                       new TexDecodeOptions(long.MaxValue, 0, 0, true)))
            {
                Assert.True(decoded.Info.IsVideoTexture);
                Assert.Equal(MipmapFormat.VideoMp4, decoded.Format);
                Assert.Equal(payload, decoded.Pixels.ToArray());
            }
        }

        [Fact]
        public void Decode_LargeDxt_RespondsToCancellation()
        {
            var data = SyntheticTexFactory.CreateDxt(4096, 4096, TexFormat.DXT5, seed: 123);
            var (info, bytes) = Probe(data);
            using var cts = new CancellationTokenSource();
            // 独立线程触发，避免 2 核机器上 Timer 回调排在被 Parallel.For 占满的线程池后面。
            var canceller = new Thread(() => { Thread.Sleep(10); cts.Cancel(); });
            canceller.IsBackground = true;
            canceller.Start();
            var watch = Stopwatch.StartNew();

            Assert.ThrowsAny<OperationCanceledException>(() => new TexDecoder().Decode(
                new MemoryStream(bytes, false), info,
                new TexDecodeOptions(long.MaxValue, 0, 0, true), cts.Token));

            watch.Stop();
            canceller.Join();
            Assert.True(watch.ElapsedMilliseconds < 100, 
                "大 DXT 取消应在解码中途响应，实测 " + watch.ElapsedMilliseconds + " ms");
        }

        [Fact]
        public void DecodedTex_DisposeIsIdempotent_AndPooledBuffersSurviveStressLoop()
        {
            var tex = SyntheticTexFactory.CreateRaw(128, 128, new byte[128 * 128 * 4]);
            var (info, bytes) = Probe(tex);
            var decoded = new TexDecoder().Decode(new MemoryStream(bytes, false), info,
                new TexDecodeOptions(long.MaxValue, TexDecodeBudget.DefaultBytes, 0, true));
            Assert.True(decoded.ImagesInternal[0].Buffer.Length >= 128 * 128 * 4);
            decoded.Dispose();
            decoded.Dispose();

            for (var i = 0; i < 200; i++)
            {
                using var item = new TexDecoder().Decode(new MemoryStream(bytes, false), info,
                    new TexDecodeOptions(long.MaxValue, TexDecodeBudget.DefaultBytes, 0, true));
                Assert.Equal(128 * 128 * 4, item.Pixels.Length);
            }
        }
    }
}
