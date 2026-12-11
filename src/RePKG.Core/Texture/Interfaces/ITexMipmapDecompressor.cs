namespace RePKG.Core.Texture
{
    public interface ITexMipmapDecompressor
    {
        /// <param name="mipmap">待解压的 mipmap。</param>
        /// <param name="maxDecompressedBytes">LZ4 解压后允许的最大字节数（防止伪造长度导致超大分配）。</param>
        void DecompressMipmap(ITexMipmap mipmap, long maxDecompressedBytes = long.MaxValue);
    }
}