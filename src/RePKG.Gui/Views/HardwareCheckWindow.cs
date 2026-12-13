// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 「配置检测」小窗口：打开即自动检测，先给建议档位；明细默认折叠。
// 只给建议，不碰用户选的质量档（窗口里没有任何会回写设置的按钮）。

using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RePKG.Gui.Services;
using RePKG.Shared.Localization;

namespace RePKG.Gui.Views
{
    public sealed class HardwareCheckWindow : Window
    {
        private static readonly string[] TierKeys =
        {
            "gui.convert.quality.min",
            "gui.convert.quality.veryLow",
            "gui.convert.quality.low",
            "gui.convert.quality.belowMedium",
            "gui.convert.quality.balanced",
            "gui.convert.quality.aboveMedium",
            "gui.convert.quality.high",
            "gui.convert.quality.veryHigh",
            "gui.convert.quality.max"
        };

        private readonly ILocalizer _localizer;
        private readonly string? _outputDirectory;
        private readonly TextBlock _status;
        private readonly TextBlock _result;
        private readonly TextBlock _reasons;
        private readonly StackPanel _details;
        private readonly Expander _expander;
        private readonly Button _refresh;

        public HardwareCheckWindow(ILocalizer localizer, string? outputDirectory = null)
        {
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _outputDirectory = outputDirectory;

            Title = _localizer.Get("hw.title");
            Width = 520;
            Height = 460;
            MinWidth = 460;
            MinHeight = 320;
            SizeToContent = SizeToContent.Manual;
            CanResize = true;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _status = new TextBlock
            {
                Text = _localizer.Get("hw.detecting"),
                Opacity = 0.75,
                TextWrapping = TextWrapping.Wrap
            };

            _result = new TextBlock
            {
                FontSize = 18,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            };

            _reasons = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
                Margin = new Thickness(0, 4, 0, 0)
            };

            _details = new StackPanel { Spacing = 2 };

            _expander = new Expander
            {
                Header = _localizer.Get("hw.details"),
                IsExpanded = false,
                Content = _details,
                Margin = new Thickness(0, 8, 0, 0)
            };

            _refresh = new Button
            {
                Content = _localizer.Get("hw.refresh"),
                MinWidth = 96
            };

            _refresh.Click += (_, _) => _ = DetectAsync();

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
                Margin = new Thickness(0, 12, 0, 0),
                Children = { _refresh, close }
            };

            Content = new ScrollViewer
            {
                Padding = new Thickness(16),
                Content = new StackPanel
                {
                    Children =
                    {
                        _status,
                        _result,
                        _reasons,
                        _expander,
                        new TextBlock
                        {
                            Text = _localizer.Get("hw.note"),
                            TextWrapping = TextWrapping.Wrap,
                            Opacity = 0.6,
                            FontSize = 12,
                            Margin = new Thickness(0, 10, 0, 0)
                        },
                        buttons
                    }
                }
            };

            Opened += (_, _) => _ = DetectAsync();
        }

        private async Task DetectAsync()
        {
            _status.Text = _localizer.Get("hw.detecting");
            _result.Text = string.Empty;
            _reasons.Text = string.Empty;
            _details.Children.Clear();
            _refresh.IsEnabled = false;

            HardwareReport report;

            try
            {
                var outputDirectory = _outputDirectory;
                report = await Task.Run(() => HardwareProbe.Probe(outputDirectory)).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                _status.Text = ex.Message;
                _refresh.IsEnabled = true;
                return;
            }

            var tierKey = TierKeys[Math.Clamp(report.SuggestedTier, 0, TierKeys.Length - 1)];

            _status.Text = string.Empty;
            _result.Text = _localizer.Format("hw.result", _localizer.Get(tierKey));
            _reasons.Text = string.Join(Environment.NewLine, report.Reasons);

            foreach (var line in report.Details)
                _details.Children.Add(new SelectableTextBlock { Text = line, TextWrapping = TextWrapping.Wrap });

            _refresh.IsEnabled = true;
        }
    }
}
