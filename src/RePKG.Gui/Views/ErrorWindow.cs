// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 统一错误窗口：可拉伸、可选中复制。
//   · 常见错误：一段人话（为什么错 + 怎么办） + 原始报错，只有「复制详情 / 关闭」；
//   · 非常见错误：多一个「打开错误文件夹」，并提示把最新日志发出来。
// 用代码搭 UI，和 NoticeWindow 一样避免为一次性窗口再添 XAML 资源。

using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using RePKG.Gui.Services;
using RePKG.Shared.Localization;

namespace RePKG.Gui.Views
{
    internal sealed class ErrorWindow : Window
    {
        private readonly TextBox _details;
        private readonly Button _copy;
        private readonly ILocalizer _localizer;

        internal ErrorWindow(ILocalizer localizer, ErrorDialogContent content)
        {
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));

            Icon = RePKG.Gui.Services.BrandAssets.Icon;
            Title = content.Title;
            Width = 780;
            Height = 520;
            MinWidth = 560;
            MinHeight = 320;
            CanResize = true;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var headline = new SelectableTextBlock
            {
                Text = content.Headline,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14,
                Margin = new Thickness(20, 0, 20, 0)
            };

            var hint = new TextBlock
            {
                Text = BuildHint(content),
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
                FontSize = 12,
                Margin = new Thickness(20, 8, 20, 0),
                IsVisible = content.IsUnknown
            };

            var detailsLabel = new TextBlock
            {
                Text = _localizer.Get("error.window.details"),
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(20, 14, 20, 6)
            };

            _details = new TextBox
            {
                Text = content.Details,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"),
                FontSize = 12,
                Margin = new Thickness(20, 0, 20, 0)
            };

            _copy = new Button
            {
                Content = _localizer.Get("error.window.copy"),
                MinWidth = 104
            };

            _copy.Click += async (_, _) => await CopyAsync().ConfigureAwait(true);

            var openFolder = new Button
            {
                Content = _localizer.Get("error.window.openFolder"),
                MinWidth = 132,
                IsVisible = content.IsUnknown && !string.IsNullOrEmpty(content.ErrorDirectory)
            };

            openFolder.Click += (_, _) => RevealFolder(content.ErrorDirectory!);

            var close = new Button
            {
                Content = _localizer.Get("gui.common.close"),
                MinWidth = 96,
                IsDefault = true
            };

            close.Click += (_, _) => Close();

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(20, 12, 20, 16)
            };

            buttons.Children.Add(openFolder);
            buttons.Children.Add(_copy);
            buttons.Children.Add(close);

            var header = new StackPanel
            {
                Margin = new Thickness(20, 18, 20, 10),
                Spacing = 4,
                Children =
                {
                    new TextBlock
                    {
                        Text = content.Title,
                        FontSize = 18,
                        FontWeight = FontWeight.SemiBold,
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            };

            var body = new DockPanel();

            DockPanel.SetDock(header, Dock.Top);
            DockPanel.SetDock(headline, Dock.Top);
            DockPanel.SetDock(hint, Dock.Top);
            DockPanel.SetDock(detailsLabel, Dock.Top);
            DockPanel.SetDock(buttons, Dock.Bottom);

            body.Children.Add(header);
            body.Children.Add(headline);
            body.Children.Add(hint);
            body.Children.Add(detailsLabel);
            body.Children.Add(buttons);
            body.Children.Add(_details);

            Content = body;
        }

        private string BuildHint(ErrorDialogContent content)
        {
            var lines = new System.Collections.Generic.List<string>();

            if (!string.IsNullOrEmpty(content.LogPath))
                lines.Add(_localizer.Format("error.window.logPath", content.LogPath));

            if (!string.IsNullOrEmpty(content.ErrorDirectory))
                lines.Add(_localizer.Format("error.window.errorFolder", content.ErrorDirectory));

            lines.Add(_localizer.Get("error.window.unknown.hint"));

            return string.Join(System.Environment.NewLine, lines);
        }

        private async Task CopyAsync()
        {
            try
            {
                var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;

                if (clipboard == null)
                    return;

                await clipboard.SetTextAsync(_details.Text ?? string.Empty).ConfigureAwait(true);
                _copy.Content = _localizer.Get("error.window.copied");
            }
            catch (Exception)
            {
                // 剪贴板被占用等：不弹二次错误。
            }
        }

        private static void RevealFolder(string directory)
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        "explorer.exe", $"\"{directory}\"") { UseShellExecute = true });
                }
                else if (OperatingSystem.IsMacOS())
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("open", $"\"{directory}\"")
                    {
                        UseShellExecute = false
                    });
                }
                else
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("xdg-open", $"\"{directory}\"")
                    {
                        UseShellExecute = false
                    });
                }
            }
            catch (Exception)
            {
                // 打不开资源管理器不影响窗口本身。
            }
        }

        internal static Task ShowAsync(Window owner, ILocalizer localizer, ErrorDialogContent content)
        {
            var window = new ErrorWindow(localizer, content);

            return owner.IsVisible ? window.ShowDialog(owner) : Task.CompletedTask;
        }
    }
}
