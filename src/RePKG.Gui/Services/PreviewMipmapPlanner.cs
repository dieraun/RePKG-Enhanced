// 基于 notscuffed/RePKG (MIT) 二次修改 —— 重写文件（RePKG-Enhanced）
// 预览画质档位与 mipmap 选择策略（G2）：
// Auto 按预览区实际像素尺寸挑「解码后尺寸最接近且不超过预览区 1.5 倍」的级别，
// 避免默认总是选第 0 级超大贴图（5504×2752 这类尺寸在部分 GPU/软件光栅化路径上只能画出局部，
// 用户反馈的「原画只剩天空」即由此产生：预览没有裁剪逻辑，问题出在超大位图的选择与光栅化）。

using System;
using System.Collections.Generic;

namespace RePKG.Gui.Services
{
    /// <summary>预览画质档位。</summary>
    public enum PreviewQualityMode
    {
        Auto,
        High,
        Medium,
        Fast
    }

    /// <summary>候选 mipmap 的尺寸（只用于挑级别，不持有像素）。</summary>
    public readonly record struct PreviewMipmapSize(int Width, int Height);

    public static class PreviewMipmapPlanner
    {
        /// <summary>把设置里的字符串归一化为枚举；非法值按 Auto。</summary>
        public static PreviewQualityMode Parse(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "high" => PreviewQualityMode.High,
            "medium" => PreviewQualityMode.Medium,
            "fast" => PreviewQualityMode.Fast,
            _ => PreviewQualityMode.Auto
        };

        /// <summary>写回 settings.json 的字符串值。</summary>
        public static string ToSettingValue(PreviewQualityMode mode) => mode switch
        {
            PreviewQualityMode.High => "high",
            PreviewQualityMode.Medium => "medium",
            PreviewQualityMode.Fast => "fast",
            _ => "auto"
        };

        /// <summary>
        /// 在已通过字节/内存预算过滤的候选里挑一个级别下标。
        /// Auto：不超过预览区 1.5 倍的最大候选；没有候选足够小则退到最小候选（保证仍能预览）。
        /// High：最大候选（下标 0）；Medium：中间候选；Fast：最小候选。
        /// </summary>
        public static int ChooseIndex(
            IReadOnlyList<PreviewMipmapSize> levels,
            PreviewQualityMode mode,
            int viewportWidth,
            int viewportHeight)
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

            var limitWidth = viewportWidth * 1.5d;
            var limitHeight = viewportHeight * 1.5d;
            var best = -1;
            var bestPixels = -1L;

            for (var i = 0; i < levels.Count; i++)
            {
                var level = levels[i];

                if (level.Width > limitWidth || level.Height > limitHeight)
                    continue;

                var pixels = (long) level.Width * level.Height;

                if (pixels <= bestPixels)
                    continue;

                best = i;
                bestPixels = pixels;
            }

            return best >= 0 ? best : levels.Count - 1;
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
