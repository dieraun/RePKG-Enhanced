// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// Avalonia 入口。AOT 要求：XAML 全部编译进程序，不加载运行时 XAML。
//
// 原生库（libSkiaSharp / libHarfBuzzSharp / av_libglesv2）在 Windows AOT 单文件发布时
// 不是 exe 旁边的 DLL，而是内嵌在 exe 里的资源：必须在 Avalonia 初始化之前自解压并预加载，
// 否则 Skia 后端会以“找不到 libSkiaSharp”启动失败。

using System;
using Avalonia;
using Avalonia.Media;
using RePKG.Shared.Native;

namespace RePKG.Gui
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            NativeBootstrap.EnsureLoaded();

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        // Avalonia 的设计器/预览器也用它，签名不能改
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // Windows GUI 性能：Skia 默认 GPU 资源缓存约 28 MB，4K 贴图预览（约 64 MB 纹理）会超过上限，
            // 每帧重新上传纹理导致拖动/缩放/切换时掉帧；提高到 256 MB 以容纳当前预览与相邻大图。
            .With(new SkiaOptions { MaxGpuResourceSizeBytes = 256L * 1024 * 1024 })
            .LogToTrace()
            // P0-1：默认族写具体字体文件 URI（不写目录），避免族名解析失败时静默回退；
            // 中文交给思源黑体 SC 回退，字体资源缺失时由 App.axaml 的 Microsoft YaHei UI / Segoe UI 名称兜底。
            .With(new FontManagerOptions
            {
                DefaultFamilyName = "avares://RePKG.Gui/Assets/Fonts/Inter-Regular.ttf#Inter",
                FontFallbacks = new[]
                {
                    new FontFallback { FontFamily = new FontFamily("avares://RePKG.Gui/Assets/Fonts/SourceHanSansSC-Regular.otf#Source Han Sans SC") }
                }
            });
    }
}
