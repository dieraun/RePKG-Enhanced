#nullable enable
using System;
using System.IO;
using System.Threading;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture.Decoding
{
    public interface ITexImageEncoder
    {
        /// <summary>把 DecodedTex 写成 PNG/GIF/MP4/原样图片字节，返回实际输出格式。</summary>
        MipmapFormat Write(DecodedTex tex, Stream destination, TexImageWriteOptions options,
            CancellationToken cancellationToken = default, IProgress<long>? progress = null);
    }
}
