// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 转换模式骨架：独立于 pkg 浏览与导出，保存自己的输入列表与输出选项。
// T7 只建立导航与状态边界；具体转换管线在 T8 接入（PNG→JPG → GIF → MP4 …）。

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using RePKG.Gui.Services;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class ConvertModeViewModel : ObservableObject, IDisposable
    {
        private readonly IDialogService _dialogs;
        private readonly SettingsStore _settings;
        private readonly Action<Action> _post;

        public ConvertModeViewModel(
            IDialogService dialogs,
            ILocalizer localizer,
            SettingsStore settings,
            Action<Action> post)
        {
            _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            Localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _settings = settings ?? SettingsStore.InMemory();
            _post = post ?? (action => Avalonia.Threading.Dispatcher.UIThread.Post(action));
        }

        public ILocalizer Localizer { get; }

        [ObservableProperty]
        private string _statusText = string.Empty;

        public void RefreshLanguage()
        {
        }

        public void Dispose()
        {
        }
    }
}
