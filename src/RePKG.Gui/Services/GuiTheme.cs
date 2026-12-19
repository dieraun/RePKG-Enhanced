// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 仅两套主题：dark=石墨深廊、light=纸素画廊。绝不回落到 ThemeVariant.Default 跟随系统。
// 无 Application 实例时（单元测试、无头环境）什么都不做，绝不抛。

using System;
using Avalonia;
using Avalonia.Styling;
using RePKG.Shared.Settings;

namespace RePKG.Gui.Services
{
    public static class GuiTheme
    {
        /// <summary>把 dark / light 应用到当前应用；旧值或非法值按石墨深廊 dark 处理。</summary>
        public static void Apply(string? mode)
        {
            var variant = ToVariant(mode);

            try
            {
                if (Avalonia.Application.Current is { } app)
                    app.RequestedThemeVariant = variant;
            }
            catch (Exception)
            {
                // 主题切换失败不影响任何功能，坏值也不会写进设置（保存前会先 NormalizeTheme）。
            }
        }

        public static ThemeVariant ToVariant(string? mode)
            => AppSettings.NormalizeTheme(mode) switch
            {
                "light" => ThemeVariant.Light,
                _ => ThemeVariant.Dark
            };
    }
}
