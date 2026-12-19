using System.Collections.Generic;
using System.Linq;

namespace RePKG.Core.Texture
{
    /// <summary>
    /// TEX 只读探测结果：头、全部 image/mipmap 元数据、帧信息与容器版本。
    /// Mipmaps 是按 Images 顺序平铺的全部 mipmap 元数据；第一张 image 的级数见 TotalMipmapCount。
    /// </summary>
    public sealed record TexInfo(
        TexHeaderInfo Header,
        IReadOnlyList<TexMipmapInfo> Mipmaps,
        int TotalMipmapCount,
        IReadOnlyList<TexFrameInfoInfo> Frames,
        int GifWidth,
        int GifHeight,
        bool IsVideoTexture,
        string Magic)
    {
        public string Magic2 { get; init; } = "TEXI0001";
        public FreeImageFormat ImageFormat { get; init; } = FreeImageFormat.FIF_UNKNOWN;
        public TexImageContainerVersion ContainerVersion { get; init; } = TexImageContainerVersion.Version1;
        public int ImageCount { get; init; }
        public bool HasFrameInfo { get; init; }
        public IReadOnlyList<TexImageInfo> Images { get; init; } = new List<TexImageInfo>();

        public bool IsGif => Header.IsGif;
        public bool HasFlag(TexFlags flag) => Header.HasFlag(flag);

        /// <summary>第一张 image 的 mipmap 元数据；没有 Images 明细时退回按 ImageIndex==0 过滤。</summary>
        public IReadOnlyList<TexMipmapInfo> FirstImageMipmaps
            => Images.Count > 0 ? Images[0].Mipmaps : Mipmaps.Where(mipmap => mipmap.ImageIndex == 0).ToArray();
    }
}
