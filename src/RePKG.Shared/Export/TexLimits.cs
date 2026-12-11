// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 单条 TEX 转换上限的唯一来源：GUI / CLI / 设置文件都归一到 MB，再换算成字节。

using System;

namespace RePKG.Shared.Export
{
    /// <summary>
    /// "单条 TEX 转换上限（MB）"的取值范围与换算。
    /// 语义：单条条目原始数据字节上限，不是总内存、也不是整包体积；0 表示回退默认，不表示无限制。
    /// </summary>
    public static class TexLimits
    {
        /// <summary>默认上限（MB）。</summary>
        public const int DefaultMegabytes = 300;

        /// <summary>允许的最小值（MB）。</summary>
        public const int MinimumMegabytes = 32;

        /// <summary>CLI 允许的最大值（MB）；GUI 另有更低的硬顶。</summary>
        public const int MaximumMegabytes = 8192;

        /// <summary>GUI 允许的最大值（MB）：超过此值的旧设置载入时夹到 2048 并写回。</summary>
        public const int GuiMaximumMegabytes = 2048;

        /// <summary>环境变量名：优先级低于命令行、高于 settings.json。</summary>
        public const string EnvironmentVariable = "REPKG_TEX_MAX_ENTRY_MB";

        /// <summary>
        /// 把用户输入归一化到 [32, maximum]；0/负数/无法解析回退默认。
        /// <paramref name="maximum"/> 会先夹到 [32, 8192]，GUI 传 <see cref="GuiMaximumMegabytes"/>，
        /// CLI 传 <see cref="MaximumMegabytes"/>。
        /// </summary>
        public static int NormalizeMegabytes(int megabytes, int maximum = MaximumMegabytes)
        {
            if (megabytes <= 0) return DefaultMegabytes;

            var effectiveMaximum = Math.Clamp(maximum, MinimumMegabytes, MaximumMegabytes);

            return Math.Clamp(megabytes, MinimumMegabytes, effectiveMaximum);
        }

        /// <summary>MB → 字节（1 MB = 1024 * 1024 字节，与界面单位一致）。</summary>
        public static long BytesFromMegabytes(int megabytes, int maximum = MaximumMegabytes)
        {
            return (long) NormalizeMegabytes(megabytes, maximum) * 1024L * 1024L;
        }

        /// <summary>字节 → MB（向上取整，界面上不会显示 0 MB）。</summary>
        public static int MegabytesFromBytes(long bytes)
        {
            if (bytes <= 0) return DefaultMegabytes;

            return (int) Math.Min(int.MaxValue, (bytes + 1024L * 1024L - 1) / (1024L * 1024L));
        }

        /// <summary>从环境变量读取；未设置或非法返回 null。</summary>
        public static int? FromEnvironment()
        {
            var raw = Environment.GetEnvironmentVariable(EnvironmentVariable);

            return int.TryParse(raw, out var value) && value > 0 ? NormalizeMegabytes(value) : null;
        }
    }
}
