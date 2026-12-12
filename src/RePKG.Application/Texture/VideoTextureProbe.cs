// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// TEX 视频贴图判定：只读容器头部（TEXV0005 / TEXI0001 / format / flags），
// 统一供预览服务、预览筛选与转换分类复用，避免各处再写一套判定。
// 头部布局与 TexReader/TexHeaderReader 一致：两个以 \0 结尾的魔数各 10 字节，随后 format 与 flags 各 4 字节。

using System;
using System.IO;
using System.Text;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture
{
    public static class VideoTextureProbe
    {
        /// <summary>判定视频贴图所需的头部字节数（9 + 9 + 4 + 4）：两个魔数各 8 字符 + NUL。</summary>
        public const int HeaderByteCount = 26;

        /// <summary>读取 TEX 头部并判定是否带 IsVideoTexture 标记；头部不合法时返回 false。</summary>
        public static bool TryRead(Stream stream, out bool isVideoTexture)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));

            isVideoTexture = false;
            var header = new byte[HeaderByteCount];
            var read = 0;

            while (read < header.Length)
            {
                var count = stream.Read(header, read, header.Length - read);

                if (count <= 0)
                    return false;

                read += count;
            }

            if (Encoding.ASCII.GetString(header, 0, 8) != "TEXV0005")
                return false;

            if (Encoding.ASCII.GetString(header, 9, 8) != "TEXI0001")
                return false;

            var flags = (TexFlags)BitConverter.ToInt32(header, 22);
            isVideoTexture = (flags & TexFlags.IsVideoTexture) != 0;
            return true;
        }
    }
}
