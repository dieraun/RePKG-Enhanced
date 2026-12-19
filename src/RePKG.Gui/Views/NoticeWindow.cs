// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 启动自检用的极简提示窗：一段可滚动文本 + 一个「确定」按钮。
// 用代码搭 UI 而不是 XAML，避免为一次性提示再添一份视图资源。

using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace RePKG.Gui.Views
{
    internal sealed class NoticeWindow : Window
    {
        private NoticeWindow(string title, string message, string okText)
        {
            Icon = RePKG.Gui.Services.BrandAssets.Icon;
            Title = title;
            Width = 560;
            Height = 280;
            MinWidth = 420;
            MinHeight = 200;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var text = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16),
                VerticalAlignment = VerticalAlignment.Top
            };

            var scroll = new ScrollViewer
            {
                Content = text,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            var ok = new Button
            {
                Content = okText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 12),
                MinWidth = 96,
                IsDefault = true
            };

            ok.Click += (_, _) => Close();

            var panel = new DockPanel();
            DockPanel.SetDock(ok, Dock.Bottom);
            panel.Children.Add(ok);
            panel.Children.Add(scroll);

            Content = panel;
        }

        internal static Task ShowAsync(Window owner, string title, string message, string okText)
        {
            var window = new NoticeWindow(title, message, okText);

            return window.ShowDialog(owner);
        }
    }
}
