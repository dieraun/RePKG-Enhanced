// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 环境检测：逐个探测随包分发的第三方组件在本机是否就绪。
// 只读本地状态：不联网、不上传。结果只有「就绪 / 缺失」，细节放在 Detail 里给人看。

using System;
using System.Collections.Generic;
using System.Reflection;
using RePKG.Muxing;
using RePKG.Shared.Localization;

namespace RePKG.Gui.Services
{
    /// <summary>一个第三方组件的探测结果。</summary>
    public sealed class ComponentProbeResult
    {
        public ComponentProbeResult(string name, string url, bool present, string detail)
        {
            Name = name;
            Url = url;
            Present = present;
            Detail = detail;
        }

        public string Name { get; }

        /// <summary>官方仓库地址（不是下载地址）。</summary>
        public string Url { get; }

        public bool Present { get; }

        public string Detail { get; }
    }

    /// <summary>第三方组件的本机探测；所有异常都吞掉（探测失败视为缺失，绝不炸界面）。</summary>
    public static class EnvironmentProbe
    {
        private static string Localized(ILocalizer? localizer, string key, string fallback)
            => localizer?.Get(key) is { } value && !string.IsNullOrEmpty(value) ? value : fallback;

        /// <summary>托管程序集 + 原生库（可以在后台线程跑：只碰 CLR 与 DLL 加载）。</summary>
        public static IReadOnlyList<ComponentProbeResult> ProbeComponents(ILocalizer? localizer = null)
        {
            var results = new List<ComponentProbeResult>();

            results.Add(CheckAssembly(
                "Avalonia",
                "https://github.com/AvaloniaUI/Avalonia",
                typeof(Avalonia.Application)));

            results.Add(CheckAssembly(
                "CommunityToolkit.Mvvm",
                "https://github.com/CommunityToolkit/dotnet",
                typeof(CommunityToolkit.Mvvm.ComponentModel.ObservableObject)));

            results.Add(CheckSkia(localizer));

            results.Add(CheckAssembly(
                "K4os.Compression.LZ4",
                "https://github.com/MiloszKrajewski/K4os.Compression.LZ4",
                typeof(K4os.Compression.LZ4.LZ4Codec)));

            results.Add(CheckAssembly(
                "FFmpeg.AutoGen",
                "https://github.com/Ruslan-B/FFmpeg.AutoGen",
                typeof(FFmpeg.AutoGen.ffmpeg)));

            results.Add(CheckFfmpegNative(localizer));

            return results;
        }

        /// <summary>
        /// 字体要在 UI 线程查（FontManager 归 Avalonia 的渲染线程管），所以单独一段，
        /// 不跟原生库探测一起丢后台。
        /// </summary>
        public static IReadOnlyList<ComponentProbeResult> ProbeFonts(Func<string, bool> fontAvailable, ILocalizer? localizer = null)
        {
            return new[]
            {
                CheckFont("Inter", "https://github.com/rsms/inter", fontAvailable, localizer),
                // 实际随包分发的是 Adobe Source Han Sans SC（App.axaml 里的族名），
                // "Noto Sans CJK SC" 是上游同名分支、族名不同，按它探测会误报缺失。
                CheckFont("Source Han Sans SC", "https://github.com/adobe-fonts/source-han-sans", fontAvailable, localizer)
            };
        }

        private static ComponentProbeResult CheckAssembly(string name, string url, Type anchor)
        {
            try
            {
                var assembly = anchor.Assembly;
                var version = assembly.GetName().Version?.ToString(3) ?? "?";

                return new ComponentProbeResult(name, url, true, "v" + version);
            }
            catch (Exception ex)
            {
                return new ComponentProbeResult(name, url, false, ex.GetType().Name);
            }
        }

        private static ComponentProbeResult CheckSkia(ILocalizer? localizer)
        {
            const string name = "SkiaSharp";
            const string url = "https://github.com/mono/SkiaSharp";

            try
            {
                var version = typeof(SkiaSharp.SKBitmap).Assembly.GetName().Version?.ToString(3) ?? "?";

                // 托管程序集在、原生库不在时，构造位图会抛 DllNotFoundException——这才是真正要查的。
                using var bitmap = new SkiaSharp.SKBitmap(1, 1);

                return new ComponentProbeResult(name, url, true, "v" + version + " · libSkiaSharp");
            }
            catch (Exception ex)
            {
                return new ComponentProbeResult(name, url, false,
                    ex.GetType().Name + " (" + Localized(localizer, "env.detail.skiaMissing", "缺少 libSkiaSharp") + ")");
            }
        }

        private static ComponentProbeResult CheckFfmpegNative(ILocalizer? localizer)
        {
            var name = Localized(localizer, "env.component.ffmpegNative", "FFmpeg 共享库（av*.dll）");
            const string url = "https://github.com/FFmpeg/FFmpeg";

            try
            {
                var capabilities = Mp4Capabilities.Probe();

                if (capabilities.NativeReady)
                    return new ComponentProbeResult(name, url, true, "FFmpeg " + (capabilities.NativeVersion ?? "?"));

                return new ComponentProbeResult(name, url, false,
                    capabilities.Error ?? Localized(localizer, "env.detail.ffmpegNotFound", "未找到 av*.dll"));
            }
            catch (Exception ex)
            {
                return new ComponentProbeResult(name, url, false, ex.GetType().Name);
            }
        }

        private static ComponentProbeResult CheckFont(string family, string url, Func<string, bool> fontAvailable, ILocalizer? localizer)
        {
            try
            {
                var present = fontAvailable(family);
                var detail = present
                    ? Localized(localizer, "env.detail.fontRegistered", "字体已注册")
                    : Localized(localizer, "env.detail.fontNotRegistered", "未注册");
                return new ComponentProbeResult(family, url, present, detail);
            }
            catch (Exception ex)
            {
                return new ComponentProbeResult(family, url, false, ex.GetType().Name);
            }
        }
    }
}
