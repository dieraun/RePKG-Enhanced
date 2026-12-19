#nullable enable
using System;
using System.Collections.Generic;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture.Decoding
{
    /// <summary>预览/解码画质档位（从 GUI PreviewMipmapPlanner 迁入 Application）。</summary>
    public enum PreviewQualityMode
    {
        Auto,
        High,
        Medium,
        Fast
    }

    public readonly record struct PreviewMipmapSize(int Width, int Height);

    public enum MipmapSelectionFailure
    {
        None,
        NoFittingMipmap,
        BudgetExceeded,
        TooLarge
    }

    /// <summary>选层结果：成功时 Level 为原始 mipmap 下标；失败时携带原因。</summary>
    public readonly record struct MipmapSelection(
        int Level,
        int Width,
        int Height,
        int Count,
        int CandidateCount,
        MipmapSelectionFailure Failure)
    {
        public bool Succeeded => Failure == MipmapSelectionFailure.None && Level >= 0;
    }

    /// <summary>纯函数的 mipmap 选层策略；不持有像素，不依赖 GUI。</summary>
    public static class MipmapSelectionPolicy
    {
        public static PreviewQualityMode Parse(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "auto" => PreviewQualityMode.Auto,
            "medium" => PreviewQualityMode.Medium,
            "fast" => PreviewQualityMode.Fast,
            _ => PreviewQualityMode.High
        };

        public static string ToSettingValue(PreviewQualityMode mode) => mode switch
        {
            PreviewQualityMode.High => "high",
            PreviewQualityMode.Medium => "medium",
            PreviewQualityMode.Fast => "fast",
            _ => "auto"
        };

        /// <summary>
        /// 在已过滤预算的候选尺寸里挑一个下标：
        /// Auto 取不超过视口且不糊于中质量的最大候选；High 最大；Medium 中间；Fast 最小。
        /// </summary>
        public static int ChooseIndex(IReadOnlyList<PreviewMipmapSize> levels, PreviewQualityMode mode,
            int viewportWidth, int viewportHeight)
        {
            if (levels == null || levels.Count == 0)
                return -1;

            switch (mode)
            {
                case PreviewQualityMode.High:
                    return 0;
                case PreviewQualityMode.Medium:
                    return levels.Count / 2;
                case PreviewQualityMode.Fast:
                    return levels.Count - 1;
            }

            if (viewportWidth <= 0 || viewportHeight <= 0)
                return 0;

            var fit = -1;
            for (var i = 0; i < levels.Count; i++)
            {
                var level = levels[i];
                if (level.Width <= viewportWidth && level.Height <= viewportHeight)
                {
                    fit = i;
                    break;
                }
            }

            if (fit < 0) fit = levels.Count - 1;
            return Math.Min(fit, levels.Count / 2);
        }

        /// <summary>
        /// 从 TexInfo 的第一张 image 里按「存储/估算解码预算 → 画质档位」选择一层。
        /// 失败区分 BudgetExceeded（估算解码全超）与 TooLarge（存储字节超限或其它无候选）。
        /// </summary>
        public static MipmapSelection Choose(TexInfo info, long maxMipmapBytes, long maxDecodeBytes,
            PreviewQualityMode mode, int viewportWidth, int viewportHeight)
        {
            if (info == null) throw new ArgumentNullException(nameof(info));

            var mipmaps = info.FirstImageMipmaps;
            if (mipmaps == null || mipmaps.Count == 0)
                return new MipmapSelection(-1, 0, 0, 0, 0, MipmapSelectionFailure.NoFittingMipmap);

            var sizes = new List<PreviewMipmapSize>(mipmaps.Count);
            var indexes = new List<int>(mipmaps.Count);
            var anyWithinDecodeBudget = false;

            for (var i = 0; i < mipmaps.Count; i++)
            {
                var mipmap = mipmaps[i];
                var decoded = EstimateDecodedBytes(mipmap.Width, mipmap.Height);
                var fitsDecode = maxDecodeBytes <= 0 || decoded <= maxDecodeBytes;
                if (fitsDecode) anyWithinDecodeBudget = true;

                var stored = mipmap.StoredBytes > 0 ? mipmap.StoredBytes : mipmap.DecompressedBytes;
                var fitsStored = maxMipmapBytes <= 0 || stored <= maxMipmapBytes;
                if (!fitsStored || !fitsDecode)
                    continue;

                sizes.Add(new PreviewMipmapSize(mipmap.Width, mipmap.Height));
                indexes.Add(i);
            }

            if (sizes.Count == 0)
            {
                var failure = maxDecodeBytes > 0 && !anyWithinDecodeBudget
                    ? MipmapSelectionFailure.BudgetExceeded
                    : MipmapSelectionFailure.TooLarge;
                return new MipmapSelection(-1, 0, 0, mipmaps.Count, 0, failure);
            }

            var choice = ChooseIndex(sizes, mode, viewportWidth, viewportHeight);
            if (choice < 0 || choice >= indexes.Count)
                choice = 0;

            var selected = mipmaps[indexes[choice]];
            return new MipmapSelection(indexes[choice], selected.Width, selected.Height, mipmaps.Count, sizes.Count,
                MipmapSelectionFailure.None);
        }

        public static long EstimateDecodedBytes(int width, int height)
        {
            if (width <= 0 || height <= 0) return 0;
            var pixels = (long)width * height;
            return pixels > long.MaxValue / 4 ? long.MaxValue : pixels * 4;
        }

        /// <summary>非 TEX 图片（PNG/JPG/视频首帧）在低档位下的最长边上限；Auto/High 不缩放。</summary>
        public static int MaxDimensionForMode(PreviewQualityMode mode, int viewportWidth, int viewportHeight)
        {
            var longest = Math.Max(viewportWidth, viewportHeight);
            return mode switch
            {
                PreviewQualityMode.Medium => longest > 0 ? longest * 2 : 2048,
                PreviewQualityMode.Fast => longest > 0 ? longest : 1024,
                _ => 0
            };
        }
    }
}
