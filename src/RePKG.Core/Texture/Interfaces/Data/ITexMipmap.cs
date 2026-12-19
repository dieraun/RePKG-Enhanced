using System.IO;

namespace RePKG.Core.Texture
{
    public interface ITexMipmap
    {
        byte[] Bytes { get; set; }
        int Width { get; set; }
        int Height { get; set; }
        int DecompressedBytesCount { get; set; }
        bool IsLZ4Compressed { get; set; }
        MipmapFormat Format { get; set; }

        /// <summary>压缩数据在 pkg 内的原始字节数（读元数据时记录，不读数据也能得到）。</summary>
        long StoredByteCount { get; set; }

        /// <summary>该层存储字节在输入流中的起始位置（只读探测元数据时记录）。</summary>
        long DataOffset { get; set; }

        Stream GetBytesStream();
    }
}