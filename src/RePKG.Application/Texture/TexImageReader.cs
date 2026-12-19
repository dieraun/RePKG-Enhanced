using System;
using System.IO;
using RePKG.Application.Exceptions;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture
{
    public class TexImageReader : ITexImageReader
    {
        protected readonly ITexMipmapDecompressor _texMipmapDecompressor;
        public bool ReadMipmapBytes { get; set; } = true;
        public bool DecompressMipmapBytes { get; set; } = true;

        /// <summary>
        /// 单条 mipmap 允许的最大字节数，可由 <see cref="TexReader.Create"/> 参数化。
        /// 默认沿用 <see cref="Constants.MaximumMipmapByteCount"/>。
        /// </summary>
        public long MaxMipmapByteCount { get; set; } = Constants.MaximumMipmapByteCount;

        /// <summary>
        /// 单张 TEX 解码后的累计内存预算（字节）。按 width * height * 4 估算；
        /// 超过预算时抛 <see cref="TexDecodeBudgetException"/>，由调用方降级为原始 .tex。
        /// </summary>
        public long MaxDecodeBytes { get; set; } = TexDecodeBudget.DefaultBytes;

        /// <summary>只读取/解压该级 mipmap（其余级别只读元数据并跳过字节）。null = 读取全部。</summary>
        public int? MipmapLevel { get; set; }

        private long _decodedBytes;
        private int _currentMipmapIndex;

        public TexImageReader(ITexMipmapDecompressor texMipmapDecompressor)
        {
            _texMipmapDecompressor = texMipmapDecompressor;
        }

        public ITexImage ReadFrom(
            BinaryReader reader,
            ITexImageContainer container,
            TexFormat texFormat)
        {
            if (reader == null) throw new ArgumentNullException(nameof(reader));
            if (container == null) throw new ArgumentNullException(nameof(container));
            
            if (!texFormat.IsValid())
                throw new EnumNotValidException<TexFormat>(texFormat);

            var mipmapCount = reader.ReadInt32();
            
            if (mipmapCount > Constants.MaximumMipmapCount)
                throw new UnsafeTexException(
                    $"Mipmap count exceeds limit: {mipmapCount}/{Constants.MaximumMipmapCount}");
            
            var readFunction = PickMipmapReader(container.ImageContainerVersion);
            var format = TexMipmapFormatGetter.GetFormatForTex(container.ImageFormat, texFormat);
            var image = new TexImage
            {
                TotalMipmapCount = mipmapCount
            };
            
            for (var i = 0; i < mipmapCount; i++)
            {
                _currentMipmapIndex = i;
                var mipmap = readFunction(reader);
                mipmap.Format = format;

                if (MipmapLevel.HasValue && MipmapLevel.Value != i)
                    continue;

                if (ReadMipmapBytes && DecompressMipmapBytes)
                {
                    ReserveDecodeBudget(mipmap);
                    _texMipmapDecompressor.DecompressMipmap(mipmap, MaxMipmapByteCount);
                }

                image.Mipmaps.Add(mipmap);
            }

            return image;
        }

        private static long EstimateDecodedBytes(ITexMipmap mipmap)
        {
            if (mipmap.Width <= 0 || mipmap.Height <= 0)
                return 0;

            var pixels = (long) mipmap.Width * mipmap.Height;

            return pixels > long.MaxValue / 4 ? long.MaxValue : pixels * 4;
        }

        private void ReserveDecodeBudget(ITexMipmap mipmap)
        {
            var estimated = EstimateDecodedBytes(mipmap);

            if (estimated <= 0)
                return;

            if (MaxDecodeBytes > 0 && estimated > MaxDecodeBytes - _decodedBytes)
            {
                var total = estimated > long.MaxValue - _decodedBytes
                    ? long.MaxValue
                    : _decodedBytes + estimated;

                throw new TexDecodeBudgetException(total, MaxDecodeBytes);
            }

            _decodedBytes = estimated > long.MaxValue - _decodedBytes
                ? long.MaxValue
                : _decodedBytes + estimated;
        }

        private TexMipmap ReadMipmapV1(BinaryReader reader)
        {
            var mipmap = new TexMipmap
            {
                Width = reader.ReadInt32(),
                Height = reader.ReadInt32()
            };

            mipmap.Bytes = ReadBytes(reader, mipmap, out var byteCount);
            mipmap.StoredByteCount = byteCount;

            return mipmap;
        }

        private TexMipmap ReadMipmapV2And3(BinaryReader reader)
        {
            var mipmap = new TexMipmap
            {
                Width = reader.ReadInt32(),
                Height = reader.ReadInt32(),
                IsLZ4Compressed = reader.ReadInt32() == 1,
                DecompressedBytesCount = reader.ReadInt32()
            };

            mipmap.Bytes = ReadBytes(reader, mipmap, out var byteCount);
            mipmap.StoredByteCount = byteCount;

            return mipmap;
        }
        private TexMipmap ReadMipmapV4(BinaryReader reader)
        {
            /**FIXME
             * The role of the following param* parameters cannot be confirmed, 
             * it may be a parameter used in the built-in display of the wallpaper editor and does not need to be processed
             */
            var param1 = reader.ReadInt32();
            if(param1 != 1)
            {
                throw new UnsafeTexException($"ReadMipmapV4 unknow param1 :{param1}");
            }
            var param2= reader.ReadInt32();
            if (param2 != 2)
            {
                throw new UnsafeTexException($"ReadMipmapV4 unknow param2 :{param2}");
            }
            var conditionJson = reader.ReadNString();
            
            var param3 = reader.ReadInt32();
            if (param3 != 1)
            {
                throw new UnsafeTexException($"ReadMipmapV4 unknow param3 :{param3}");
            }
            var mipmap = new TexMipmap
            {
                Width = reader.ReadInt32(),
                Height = reader.ReadInt32(),
                IsLZ4Compressed = reader.ReadInt32() == 1,
                DecompressedBytesCount = reader.ReadInt32()
            };

            mipmap.Bytes = ReadBytes(reader, mipmap, out var byteCount);
            mipmap.StoredByteCount = byteCount;

            return mipmap;
        }
        private byte[] ReadBytes(BinaryReader reader, TexMipmap mipmap, out int byteCount)
        {
            byteCount = reader.ReadInt32();

            if (byteCount < 0)
                throw new UnsafeTexException($"Detected invalid mipmap byte count: {byteCount}");

            var selected = !MipmapLevel.HasValue || MipmapLevel.Value == _currentMipmapIndex;

            if (selected && byteCount > MaxMipmapByteCount)
                throw new TexEntryLimitException(byteCount, MaxMipmapByteCount);

            var stream = reader.BaseStream;
            mipmap.DataOffset = stream.CanSeek ? stream.Position : 0;

            if (stream.CanSeek && stream.Position + byteCount > stream.Length)
                throw new UnsafeTexException("Detected invalid mipmap byte count - exceeds stream length");

            if (!ReadMipmapBytes || !selected)
            {
                SkipBytes(stream, byteCount);
                return null;
            }

            var bytes = new byte[byteCount];
            ReadExactly(stream, bytes);

            return bytes;
        }

        /// <summary>
        /// 上游用单次 Read 读取整块 mipmap：FileStream/NetworkStream 都可能短读，短读被当成错误。
        /// 这里改为循环读满，只有真正读到流末尾才报错。
        /// </summary>
        private static void ReadExactly(Stream stream, byte[] buffer)
        {
            var offset = 0;

            while (offset < buffer.Length)
            {
                var read = stream.Read(buffer, offset, buffer.Length - offset);

                if (read <= 0)
                    throw new EndOfStreamException(
                        $"Failed to read mipmap bytes: stream ended after {offset} of {buffer.Length} bytes");
                
                offset += read;
            }
        }

        private static void SkipBytes(Stream stream, int byteCount)
        {
            if (byteCount == 0) return;

            if (stream.CanSeek)
            {
                stream.Seek(byteCount, SeekOrigin.Current);
                return;
            }

            var buffer = new byte[Math.Min(byteCount, Constants.DefaultCopyBufferSize)];
            var remaining = byteCount;

            while (remaining > 0)
            {
                var read = stream.Read(buffer, 0, Math.Min(buffer.Length, remaining));

                if (read <= 0)
                    throw new EndOfStreamException(
                        $"Failed to skip mipmap bytes: stream ended while skipping {byteCount} bytes");

                remaining -= read;
            }
        }

        private Func<BinaryReader, TexMipmap> PickMipmapReader(TexImageContainerVersion containerVersion)
        {
            switch (containerVersion)
            {
                case TexImageContainerVersion.Version1:
                    return ReadMipmapV1;

                case TexImageContainerVersion.Version2:
                case TexImageContainerVersion.Version3:
                    return ReadMipmapV2And3;
                    
                case TexImageContainerVersion.Version4:
                    return ReadMipmapV4;
                default:
                    throw new InvalidOperationException(
                        $"Tex image container version: {containerVersion} is not supported!");
            }
        }
    }
}
