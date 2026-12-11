// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// App 只做装配：读设置 → 决定语言 → 创建主窗口 + 视图模型，并把 StorageProvider 包成对话框服务。
// 2.0.0：语言在启动时按「命令行 > 环境变量 REPKG_LANG > settings.json > 系统 UI 语言」解析，
// 之后由视图模型的语言菜单即时切换，本类只负责把资源字典换成新语言。

using System;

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
                var settings = new SettingsStore();
                var language = LanguageResolver.Resolve(null, settings);
                var localizer = new Localizer(language: language);

                LocalizationResources.Apply(this, localizer);

                // 换语言时只刷新资源字典；视图模型自己订阅同一个事件刷新状态文案
                localizer.LanguageChanged += (_, _) => LocalizationResources.Apply(this, localizer);

                var window = new MainWindow();
                var dialogs = new StorageDialogService(window, localizer, settings);
                var viewModel = new MainWindowViewModel(dialogs, localizer, settings);

                window.DataContext = viewModel;
                HookGlobalExceptions(window, localizer);

                window.Opened += async (_, _) =>
                {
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

                var message = string.IsNullOrEmpty(path)
                    ? localizer.Get("gui.crash.messageNoPath")
                    : localizer.Format("gui.crash.message", path);

                _ = NoticeWindow.ShowAsync(
                    window,
                    localizer.Get("gui.crash.title"),
                    message,
                    localizer.Get("gui.notice.ok"));
            });
        }
    }
}
