using System;

namespace RePKG.Application.Texture
{
    /// <summary>
    /// TEX 解码内存预算：按 mipmap 尺寸估算（width * height * 4），累计超过预算时降级为原始 .tex。
    /// 默认取"1 GB 与可用物理内存 50% 的较小值"，宁可提前降级，也不等 OutOfMemoryException。
    /// </summary>
    public static class TexDecodeBudget
    {
        /// <summary>预算上限（1 GB）。</summary>
        public const long MaximumBytes = 1024L * 1024L * 1024L;

        /// <summary>当前机器的默认预算（字节）。</summary>
        public static long DefaultBytes
        {
            get
            {
                var available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

                if (available <= 0)
                    return MaximumBytes;

                return Math.Min(MaximumBytes, available / 2);
            }
        }
    }
}
