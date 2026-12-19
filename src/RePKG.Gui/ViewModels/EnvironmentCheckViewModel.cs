// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 「环境检测」页：第三方组件是否在本机就绪。三列：组件 / 状态（✓ 或 ✗）/ 官方仓库（可点开）。

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Gui.Services;
using RePKG.Shared.Localization;

namespace RePKG.Gui.ViewModels
{
    /// <summary>环境检测表格的一行。</summary>
    public sealed class EnvironmentRowViewModel
    {
        public EnvironmentRowViewModel(
            ComponentProbeResult result,
            string readyText,
            string missingText,
            Func<string, Task> open)
        {
            Name = result.Name;
            Url = result.Url;
            Detail = result.Detail;
            StatusGlyph = result.Present ? "✓" : "✗";
            StatusText = result.Present ? readyText : missingText;
            Present = result.Present;

            OpenCommand = new AsyncRelayCommand(() => open(Url));
        }

        public string Name { get; }

        public bool Present { get; }

        /// <summary>只有对号或叉号，不掺别的字符。</summary>
        public string StatusGlyph { get; }

        public string StatusText { get; }

        /// <summary>版本 / 缺失原因，鼠标悬停可见。</summary>
        public string Detail { get; }

        public string Url { get; }

        public IAsyncRelayCommand OpenCommand { get; }
    }

    public sealed partial class EnvironmentCheckViewModel : ObservableObject, IDisposable
    {
        private readonly ILocalizer _localizer;
        private readonly Func<string, Task> _openExternal;

        public EnvironmentCheckViewModel(ILocalizer localizer, Func<string, Task>? openExternal = null)
        {
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _openExternal = openExternal ?? (_ => Task.CompletedTask);

            _localizer.LanguageChanged += OnLanguageChanged;

            // 探测要加载原生库、枚举字体，别在第一帧动画里卡住窗口——丢到后台，回来再填表。
            _refresh = RefreshCoreAsync();
        }

        public ObservableCollection<EnvironmentRowViewModel> Rows { get; } = new();

        public string Title => _localizer.Get("env.title");
        public string Hint => _localizer.Get("env.hint");
        public string ColumnName => _localizer.Get("env.col.name");
        public string ColumnStatus => _localizer.Get("env.col.status");
        public string ColumnRepository => _localizer.Get("env.col.repo");
        public string RefreshText => _localizer.Get("env.refresh");
        public string Footer => _localizer.Get("env.footer");

        private Task _refresh = Task.CompletedTask;

        /// <summary>当前这轮探测的完成信号（测试与「换语言」都要能等它）。</summary>
        internal Task RefreshCompletion => _refresh;

        [ObservableProperty]
        private bool _isRefreshing;

        [RelayCommand]
        private async Task RefreshAsync()
        {
            // 连点「重新检测」不并发跑两份：先等上一轮收尾，再来一轮。
            await _refresh.ConfigureAwait(true);

            _refresh = RefreshCoreAsync();
            await _refresh.ConfigureAwait(true);
        }

        private async Task RefreshCoreAsync()
        {
            IsRefreshing = true;

            try
            {
                var results = new List<ComponentProbeResult>();

                try
                {
                    var localizer = _localizer;
                    results.AddRange(await Task.Run(() => EnvironmentProbe.ProbeComponents(localizer)));
                }
                catch (Exception)
                {
                    // 探测本身失败不该让整页空白：字体行照样列出来，用户仍能看到表头。
                }

                // 字体必须在 UI 线程查，所以放在 await 之后。
                results.AddRange(EnvironmentProbe.ProbeFonts(FontExists, _localizer));

                var ready = _localizer.Get("env.status.ready");
                var missing = _localizer.Get("env.status.missing");

                Rows.Clear();

                foreach (var result in results)
                    Rows.Add(new EnvironmentRowViewModel(result, ready, missing, _openExternal));
            }
            finally
            {
                IsRefreshing = false;
            }
        }

        /// <summary>字体探测要走 Avalonia 的字体管理器；无 GUI 环境下失败按「缺失」处理。</summary>
        private static bool FontExists(string family)
        {
            try
            {
                return FontManager.Current.TryGetGlyphTypeface(new Typeface(family), out _);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Hint));
            OnPropertyChanged(nameof(ColumnName));
            OnPropertyChanged(nameof(ColumnStatus));
            OnPropertyChanged(nameof(ColumnRepository));
            OnPropertyChanged(nameof(RefreshText));
            OnPropertyChanged(nameof(Footer));

            // 状态文字是本地化的，换语言要重建行。
            _ = RefreshAsync();
        }

        public void Dispose() => _localizer.LanguageChanged -= OnLanguageChanged;
    }
}
