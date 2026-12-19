#nullable enable
using System;
using System.Buffers;
using System.Collections.Generic;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture.Decoding
{
    /// <summary>解码后的一个 image（GIF 多图时有多项）；Buffer 来自 ArrayPool，由所属 DecodedTex 统一归还。</summary>
    internal sealed class DecodedImage
    {
        public DecodedImage(byte[] buffer, int length, int width, int height, MipmapFormat format, int index)
        {
            Buffer = buffer;
            Length = length;
            Width = width;
            Height = height;
            Format = format;
            Index = index;
        }

        public byte[] Buffer { get; }
        public int Length { get; }
        public int Width { get; }
        public int Height { get; }
        public MipmapFormat Format { get; }
        public int Index { get; }
        public ReadOnlyMemory<byte> Pixels => new ReadOnlyMemory<byte>(Buffer, 0, Length);
    }

    /// <summary>
    /// 解码结果：拥有 ArrayPool 租用的像素缓冲，Dispose 负责全部归还（含异常路径）。
    /// Pixels 指向第一张 image；内部 ImagesInternal 保留 GIF 多图全部结果供编码器惰性取帧。
    /// </summary>
    public sealed class DecodedTex : IDisposable
    {
        private readonly List<byte[]> _owners;
        private bool _disposed;

        internal DecodedTex(TexInfo info, int level, IReadOnlyList<DecodedImage> images, List<byte[]> owners)
        {
            Info = info;
            Level = level;
            ImagesInternal = images;
            _owners = owners;
        }

        public TexInfo Info { get; }
        public int Level { get; }
        public int Width => First.Width;
        public int Height => First.Height;
        public MipmapFormat Format => First.Format;
        public ReadOnlyMemory<byte> Pixels => First.Pixels;
        internal IReadOnlyList<DecodedImage> ImagesInternal { get; }
        private DecodedImage First => ImagesInternal[0];

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var owner in _owners)
                ArrayPool<byte>.Shared.Return(owner);
            _owners.Clear();
        }
    }
}
