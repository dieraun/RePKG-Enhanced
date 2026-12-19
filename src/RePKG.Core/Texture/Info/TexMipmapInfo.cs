namespace RePKG.Core.Texture
{
    /// <summary>单个 image 内一级 mipmap 的只读元数据；不含像素字节。</summary>
    public readonly record struct TexMipmapInfo(
        int Index,
        int Width,
        int Height,
        int DecompressedBytes,
        long StoredBytes,
        MipmapFormat Format)
    {
        /// <summary>所属 image 下标（GIF 可含多张 spritesheet）。</summary>
        public int ImageIndex { get; init; }

        /// <summary>存储数据在原 TEX 流内的起始偏移；TexDecoder 可据此只 seek 读取选中层。</summary>
        public long DataOffset { get; init; }

        /// <summary>该层存储数据是否为 LZ4 压缩（解压后大小见 DecompressedBytes）。</summary>
        public bool IsLz4Compressed { get; init; }
    }

    /// <summary>一个 image 的元数据（TotalMipmapCount 为 TEX 声明的原始级数）。</summary>
    public sealed record TexImageInfo(int Index, int TotalMipmapCount, System.Collections.Generic.IReadOnlyList<TexMipmapInfo> Mipmaps);
}
