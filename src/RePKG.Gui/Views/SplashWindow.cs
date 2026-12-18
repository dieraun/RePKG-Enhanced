// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 第六轮：启动封面（splash）。只在 GUI 使用，CLI 不加载；不依赖任何业务状态，
// 主窗口准备好后由 App 调用 Close 关闭。所有文案都走本地化，中英同步。

using System;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using RePKG.Shared;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;

namespace RePKG.Gui.Views
{
    public sealed partial class SplashWindow : Window
    {
        /// <summary>给 XAML 运行时加载器用的无参构造；正常启动走带 localizer 的版本。</summary>
        public SplashWindow()
            : this(new Localizer(language: LanguageResolver.Resolve(null, new SettingsStore())))
        {
        }

        public SplashWindow(ILocalizer localizer)
        {
            InitializeComponent();

            var version = this.FindControl<TextBlock>("VersionText")!;
            var copyright = this.FindControl<TextBlock>("CopyrightText")!;
            var repository = this.FindControl<TextBlock>("RepositoryText")!;

            version.Text = "v" + AppInfo.Version;
            copyright.Text = localizer.Format("splash.copyright", DateTime.Now.Year);
            repository.Text = AppInfo.RepositoryUrl;

            // 淡入：老机器（无独显）也能接受，180ms 不占 CPU。
            Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(180)
                }
            };

            Opened += (_, _) => Opacity = 1;
        }
    }
}
