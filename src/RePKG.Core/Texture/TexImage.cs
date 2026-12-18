using System.Collections.Generic;
using System.Linq;

namespace RePKG.Core.Texture
{
    public class TexImage : ITexImage
    {
        public IList<ITexMipmap> Mipmaps { get; } = new List<ITexMipmap>();

        /// <summary>
        /// TEX 文件声明的 mipmap 总级数。按需只读取/解压第 0 级时，<see cref="Mipmaps"/> 只含被保留的级别，
        /// 但导出生成的材质 JSON 仍要用原始总级数判断 nomip，不能把它误报成 true。
        /// </summary>
        public int TotalMipmapCount { get; set; }

        public ITexMipmap FirstMipmap => Mipmaps.FirstOrDefault();
    }
}