// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// App 只做装配：读设置 → 决定语言 → 创建主窗口 + 视图模型，并把 StorageProvider 包成对话框服务。
// 2.0.0：语言在启动时按「命令行 > 环境变量 REPKG_LANG > settings.json > 系统 UI 语言」解析，
// 之后由视图模型的语言菜单即时切换，本类只负责把资源字典换成新语言。

using System;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Gui.ViewModels;
using RePKG.Gui.Views;
using RePKG.Shared.Diagnostics;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;

namespace RePKG.Gui
{
    // 注意：`RePKG.Application` 是个命名空间，这里必须写全 `Avalonia.Application`
    public sealed partial class App : Avalonia.Application
    {
        private bool _errorNoticeShown;

        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                // 便携式设置：和 exe 同目录；旧版本留在 %APPDATA% 的文件在首次启动时自动搬过来。
                var settings = new SettingsStore(SettingsStore.ResolvePortablePath());
                var language = LanguageResolver.Resolve(null, settings);
                var localizer = new Localizer(language: language);

                // 主题在装配任何窗口之前落地，避免先亮白底再闪成深色。
                var current = settings.Load();
                GuiTheme.Apply(current.Theme);

                // 首次启动就落下 settings.json 与 errors（正常在程序目录；只读安装盘回落到 %APPDATA%）。
                try
                {
                    if (!settings.Exists)
                        settings.Save(current);

                    ErrorReportWriter.EnsureDirectory();
                }
                catch (Exception)
                {
                    // 写盘失败不打断启动：本次用已读到的设置继续跑。
                }

                LocalizationResources.Apply(this, localizer);

                // 换语言时只刷新资源字典；视图模型自己订阅同一个事件刷新状态文案
                localizer.LanguageChanged += (_, _) => LocalizationResources.Apply(this, localizer);

                // 第六轮：先亮启动封面，再装配主窗口。主窗口以透明、不进任务栏的方式先创建，
                // 等启动封面停留够最短时长后一起切换，避免「封面一闪而过」或白屏。
                var splash = new SplashWindow(localizer);
                splash.Show();

                MainWindow window;

                try
                {
                    window = new MainWindow { Opacity = 0, ShowInTaskbar = false };
                }
                catch
                {
                    splash.Close();
                    throw;
                }

                var dialogs = new StorageDialogService(window, localizer, settings);
                var viewModel = new MainWindowViewModel(dialogs, localizer, settings);

                window.DataContext = viewModel;
                HookGlobalExceptions(window, localizer);

                const int splashMinimumMilliseconds = 800;
                var startupClock = System.Diagnostics.Stopwatch.StartNew();

                window.Opened += async (_, _) =>
                {
                    try
                    {
                        var remaining = splashMinimumMilliseconds - (int)startupClock.ElapsedMilliseconds;

                        if (remaining > 0)
                            await Task.Delay(remaining);

                        window.Opacity = 1;
                        window.ShowInTaskbar = true;
                        window.Activate();
                    }
                    finally
                    {
                        splash.Close();
                    }

                    viewModel.Initialize();

                    // 启动自检（7.1-5）：原生库未加载或缺 MPEG-4/AAC 编码器时先给一次可见提示。
                    // 置灰由视图模型的能力模型负责；这里只提示一次，失败也不能影响主流程。
                    try
                    {
                        var notice = viewModel.BuildStartupNotice();

                        if (!string.IsNullOrEmpty(notice))
                        {
                            await NoticeWindow.ShowAsync(
                                window,
                                localizer.Get("gui.startupCheck.title"),
                                notice,
                                localizer.Get("gui.notice.ok"));
                        }
                    }
                    catch (Exception)
                    {
                        // 提示失败不影响主流程；全局异常钩子由 T7 补。
                    }
                };

                desktop.MainWindow = window;
                desktop.ShutdownRequested += (_, _) => viewModel.Dispose();
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>
        /// 7.4：命令边界之外的异常也要留下现场。写 errors/ 报告并提示一次「建议重启」；
        /// 不承诺恢复，UI 线程异常标记为已处理只为避免进程立刻消失。
        /// </summary>
        private void HookGlobalExceptions(MainWindow window, ILocalizer localizer)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                ReportAndNotify(e.ExceptionObject as Exception, window, localizer);

            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                ReportAndNotify(e.Exception, window, localizer);
                e.Handled = true;
            };
        }

        private void ReportAndNotify(Exception? exception, Window window, ILocalizer localizer)
        {
            if (exception == null)
                return;

            var path = ErrorReportWriter.Write("gui", exception);

            Dispatcher.UIThread.Post(() =>
            {
                if (_errorNoticeShown)
                    return;

                _errorNoticeShown = true;

                // 崩溃/未知异常走统一错误窗口的「非常见」形态：说明没预料到 + 指出日志在那里。
                var content = ErrorDialogContent.Unknown(
                    localizer,
                    exception.ToString(),
                    string.IsNullOrEmpty(path) ? null : path,
                    ErrorReportWriter.EnsureDirectory());

                _ = ErrorWindow.ShowAsync(window, localizer, content);
            });
        }
    }
}
