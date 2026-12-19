// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 应用品牌资源：代码创建的窗口共享同一枚 // 朱橙图标。

using System;
using Avalonia.Controls;
using Avalonia.Platform;

namespace RePKG.Gui.Services
{
    internal static class BrandAssets
    {
        private static readonly Lazy<WindowIcon?> LazyIcon = new(Create);

        /// <summary>与 exe ApplicationIcon 相同的多尺寸 ICO，用于任务栏 / Alt+Tab / 标题栏。</summary>
        public static WindowIcon? Icon => LazyIcon.Value;

        private static WindowIcon? Create()
        {
            try
            {
                using var stream = AssetLoader.Open(new Uri("avares://RePKG-Enhanced/Assets/Images/AppIcon.ico"));
                return new WindowIcon(stream);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
