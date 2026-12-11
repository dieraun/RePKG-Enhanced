// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 预览模式：维护自己的包/条目标签与预览图，不参与导出。
// 快速模式开启时挂起预览（与解包模式的开关同步，由主视图模型转发）。

using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using RePKG.Gui.Services;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class PreviewModeViewModel : PackageModeViewModel
    {
        private readonly SettingsStore _settings;
        private bool _suspendSettingsSave = true;
        private Bitmap? _previewImage;

        public PreviewModeViewModel(IDialogService dialogs, ILocalizer localizer, Action<Action> post)
            : this(dialogs, localizer, SettingsStore.InMemory(), post)
        {
        }

        public PreviewModeViewModel(
            IDialogService dialogs,
            ILocalizer localizer,
            SettingsStore settings,
            Action<Action> post)
            : base(dialogs, localizer, post)
        {
            _settings = settings ?? SettingsStore.InMemory();

            PreviewMaxMegabytes = TexLimits.NormalizeMegabytes(
                _settings.Load().PreviewMaxMegabytes,
                TexLimits.GuiMaximumMegabytes);

            _suspendSettingsSave = false;
        }

        /// <summary>预览解码上限（MB）：与解包的单条 TEX 上限独立，默认 300，硬顶 2048。</summary>
        [ObservableProperty]
        private int _previewMaxMegabytes = TexLimits.DefaultMegabytes;

        partial void OnPreviewMaxMegabytesChanged(int value) => PersistSettings();

        private void PersistSettings()
        {
            if (_suspendSettingsSave)
                return;

            var settings = _settings.Load().Clone();
            settings.PreviewMaxMegabytes = TexLimits.NormalizeMegabytes(PreviewMaxMegabytes, TexLimits.GuiMaximumMegabytes);
            _settings.Save(settings);
        }

        [ObservableProperty]
        private string? _previewText;

        [ObservableProperty]
        private string? _previewNote;

        [ObservableProperty]
        private bool _fastMode;

        public Bitmap? PreviewImage
        {
            get => _previewImage;
            private set
            {
                var old = _previewImage;

                if (SetProperty(ref _previewImage, value))
                    old?.Dispose();
            }
        }

        protected override void OnEntrySelected(EntryViewModel? entry) => _ = LoadPreviewAsync(entry);

        partial void OnFastModeChanged(bool value)
        {
            if (value)
            {
                PreviewImage = null;
                PreviewText = null;
                PreviewNote = Localizer.Get("gui.preview.fastModeSuspended");
            }
            else if (SelectedEntry != null)
            {
                _ = LoadPreviewAsync(SelectedEntry);
            }
        }

        public async Task LoadPreviewAsync(EntryViewModel? entry)
        {
            PreviewImage = null;
            PreviewText = null;
            PreviewNote = null;

            if (FastMode)
            {
                PreviewNote = Localizer.Get("gui.preview.fastModeSuspended");
                return;
            }

            if (entry == null || SelectedPackage == null)
                return;

            var packagePath = SelectedPackage.Path;

            try
            {
                var data = await Task.Run(() => PreviewService.Load(packagePath, entry.FullPath, entry.Kind, Localizer))
                    .ConfigureAwait(true);

                PreviewText = data.Text;
                PreviewNote = data.Note;

                if (data.ImageBytes is {Length: > 0})
                {
                    using var stream = new MemoryStream(data.ImageBytes);
                    PreviewImage = new Bitmap(stream);
                }
            }
            catch (Exception ex)
            {
                PreviewNote = Localizer.Format("gui.preview.failed", ex.Message);
            }
        }

        public override void RefreshLanguage()
        {
            base.RefreshLanguage();

            OnPropertyChanged(nameof(PreviewText));
            OnPropertyChanged(nameof(PreviewNote));
        }

        public override void Dispose()
        {
            PreviewImage = null;
            base.Dispose();
        }
    }
}
