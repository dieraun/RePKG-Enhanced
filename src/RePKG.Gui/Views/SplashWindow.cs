// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 第六轮：启动封面（splash）。只在 GUI 使用，CLI 不加载；不依赖任何业务状态。
// 所有文案都走本地化，中英同步。
//
// 显示策略：
//   · 原生 Window 自身从显示到关闭始终保持完全不透明，不动画 Window.Opacity；
//   · 只对窗口内部的 ContentRoot 内容层做淡入 / 淡出，背后是恒定的纯黑底，任何时刻都不会整窗透明；
//   · 淡入淡出由 App 显式 await：让出一轮消息循环并预热渲染管线后，用 Stopwatch 计时、按帧写入内容层透明度，
//     采用两端导数为 0 的 smoothstep 曲线，因此冷启动首帧再慢也不会吞掉动画，也不会在开头或结尾突跳。

using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using RePKG.Shared;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;

namespace RePKG.Gui.Views
{
    public sealed partial class SplashWindow : Window
    {
        /// <summary>封面内容淡入时长：S 形平滑曲线，从纯黑缓慢浮现，不在开头突跳。</summary>
        internal static readonly TimeSpan IntroDuration = TimeSpan.FromMilliseconds(300);

        /// <summary>封面内容淡出时长：同一 S 形平滑曲线，缓慢沉入纯黑底，结尾不突兀。</summary>
        internal static readonly TimeSpan OutroDuration = TimeSpan.FromMilliseconds(260);

        /// <summary>内容完全显现后的最短保持时间，确保封面看得清、不是一闪而过。</summary>
        internal static readonly TimeSpan MinimumOpaqueHold = TimeSpan.FromMilliseconds(520);

        private const int FadeFrameIntervalMilliseconds = 15;

        // 原生窗口首次显示时系统要做第一次合成与绘制，这段预热不计入淡入时长，避免开场帧被吞掉。
        internal static readonly TimeSpan FadeInWarmup = TimeSpan.FromMilliseconds(320);

        private readonly Grid _contentRoot;

        /// <summary>给 XAML 运行时加载器用的无参构造；正常启动走带 localizer 的版本。</summary>
        public SplashWindow()
            : this(new Localizer(language: LanguageResolver.Resolve(null, new SettingsStore())))
        {
        }

        public SplashWindow(ILocalizer localizer)
        {
            InitializeComponent();

            _contentRoot = this.FindControl<Grid>("ContentRoot")
                ?? throw new InvalidOperationException("SplashWindow 缺少 ContentRoot。");

            var version = this.FindControl<TextBlock>("VersionText")!;
            var copyright = this.FindControl<TextBlock>("CopyrightText")!;
            var repository = this.FindControl<TextBlock>("RepositoryText")!;

            version.Text = "v" + AppInfo.Version;
            copyright.Text = localizer.Format("splash.copyright", DateTime.Now.Year);
            repository.Text = AppInfo.RepositoryUrl;

            // 整窗从第一帧就是不透明的纯黑底，图片与文字默认完整可见；动画只改内容层透明度。
            Opacity = 1;
            _contentRoot.Opacity = 1;
        }

        /// <summary>内容层当前不透明度；整窗 Opacity 始终为 1，供回归测试检查动画作用对象。</summary>
        internal double ContentOpacity => _contentRoot.Opacity;

        /// <summary>从纯黑底淡入整张封面（不透明整窗后面的内容层 0 → 1）。</summary>
        internal Task PlayIntroAsync()
            => RunFadeAsync(from: 0d, to: 1d, IntroDuration, SmoothStep, FadeInWarmup);

        /// <summary>把封面内容平滑淡出到纯黑底（内容层 1 → 0），完成后由 App 原子切换主窗。</summary>
        internal Task PlayOutroAsync()
            => RunFadeAsync(from: 1d, to: 0d, OutroDuration, SmoothStep, TimeSpan.Zero);

        /// <summary>三次 Hermite 平滑阶跃（smoothstep）：两端导数都为 0，淡入淡出开头与结束都不会突跳。</summary>
        private static double SmoothStep(double t) => t * t * (3d - 2d * t);

        private async Task RunFadeAsync(double from, double to, TimeSpan duration, Func<double, double> ease, TimeSpan warmup)
        {
            _contentRoot.Opacity = from;

            // 关键：先交还消息循环，让原生窗口完成首次显示；淡入前再留出一次合成预热。
            // 否则冷启动创建窗口的耗时会被算进动画，用户只看到黑底停一会然后突然整张出现。
            await Task.Delay(FadeFrameIntervalMilliseconds).ConfigureAwait(true);

            if (warmup > TimeSpan.Zero)
                await Task.Delay(warmup).ConfigureAwait(true);

            var clock = System.Diagnostics.Stopwatch.StartNew();
            var totalMilliseconds = duration.TotalMilliseconds;

            while (true)
            {
                var progress = Math.Clamp(clock.Elapsed.TotalMilliseconds / totalMilliseconds, 0d, 1d);
                _contentRoot.Opacity = from + (to - from) * ease(progress);

                if (progress >= 1d)
                    break;

                await Task.Delay(FadeFrameIntervalMilliseconds).ConfigureAwait(true);
            }

            // 最后一帧与终态严格对齐，下一段动画或切换主窗时不会残留中间值。
            _contentRoot.Opacity = to;
        }
    }
}