using System.IO;

namespace RePKG.Core.Texture
{
    public class TexMipmap : ITexMipmap
    {
        public byte[] Bytes { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int DecompressedBytesCount { get; set; }
        public bool IsLZ4Compressed { get; set; }
        public MipmapFormat Format { get; set; }
        public long StoredByteCount { get; set; }

        /// <summary>Phase 2：该层存储字节在输入流中的起始位置；只读探测记录，供新 TexDecoder 直接 seek。</summary>
        public long DataOffset { get; set; }
        
        public Stream GetBytesStream()
        {
            return new MemoryStream(Bytes);
        }
    }
}