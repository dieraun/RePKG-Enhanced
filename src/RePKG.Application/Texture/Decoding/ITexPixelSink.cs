#nullable enable
using System;
using System.Threading;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture.Decoding
{
    /// <summary>Phase 3 像素接收器：DecodeTo 在解码完成后同步交付原始（已解压/解码）像素视图。</summary>
    public interface ITexPixelSink
    {
        void Begin(int imageIndex, int width, int height, MipmapFormat format);
        void WritePixels(ReadOnlySpan<byte> pixels);
    }

    public interface ITexDecoder
    {
        DecodedTex Decode(System.IO.Stream stream, TexInfo info, TexDecodeOptions options, CancellationToken ct = default);
        void DecodeTo(System.IO.Stream stream, TexInfo info, TexDecodeOptions options, ITexPixelSink sink, CancellationToken ct = default);
    }

    public interface ITexProbe
    {
        TexInfo Read(System.IO.Stream stream);
    }
}
