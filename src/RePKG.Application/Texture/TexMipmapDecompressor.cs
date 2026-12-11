using System;
using K4os.Compression.LZ4;
using RePKG.Application.Exceptions;
using RePKG.Application.Texture.Helpers;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture
{
    public class TexMipmapDecompressor : ITexMipmapDecompressor
    {
        public void DecompressMipmap(ITexMipmap mipmap, long maxDecompressedBytes = long.MaxValue)
        {
            if (mipmap == null) throw new ArgumentNullException(nameof(mipmap));

            if (mipmap.IsLZ4Compressed)
            {
                mipmap.Bytes = Lz4Decompress(mipmap.Bytes, mipmap.DecompressedBytesCount, maxDecompressedBytes);
                mipmap.IsLZ4Compressed = false;
            }

            if (mipmap.Format.IsImage())
                return;

            switch (mipmap.Format)
            {
                case MipmapFormat.CompressedDXT5:
                    mipmap.Bytes = DXT.DecompressImage(mipmap.Width, mipmap.Height, mipmap.Bytes, DXTFlags.DXT5);
                    mipmap.Format = MipmapFormat.RGBA8888;
                    break;
                case MipmapFormat.CompressedDXT3:
                    mipmap.Bytes = DXT.DecompressImage(mipmap.Width, mipmap.Height, mipmap.Bytes, DXTFlags.DXT3);
                    mipmap.Format = MipmapFormat.RGBA8888;
                    break;
                case MipmapFormat.CompressedDXT1:
                    mipmap.Bytes = DXT.DecompressImage(mipmap.Width, mipmap.Height, mipmap.Bytes, DXTFlags.DXT1);
                    mipmap.Format = MipmapFormat.RGBA8888;
                    break;
            }
        }

        private byte[] Lz4Decompress(byte[] bytes, int knownLength, long maxDecompressedBytes)
        {
            if (knownLength < 0)
                throw new UnsafeTexException($"LZ4 解压长度非法：{knownLength}");

            if (knownLength > maxDecompressedBytes)
                throw new UnsafeTexException(
                    $"LZ4 解压长度超过上限：{knownLength} 字节超过 {maxDecompressedBytes} 字节");

            var buffer = new byte[knownLength];
            int decoded;

            try
            {
                decoded = LZ4Codec.Decode(
                    bytes, 0, bytes.Length,
                    buffer, 0, buffer.Length);
            }
            catch (Exception ex) when (ex is not UnsafeTexException)
            {
                throw new UnsafeTexException($"LZ4 解压失败：{ex.Message}");
            }

            if (decoded != knownLength)
                throw new UnsafeTexException(
                    $"LZ4 解压数据无效：期望 {knownLength} 字节，实际 {decoded} 字节");

            return buffer;
        }
    }
}