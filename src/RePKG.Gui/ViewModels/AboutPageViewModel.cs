// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 「关于」页：版本 / 作者 / 仓库 / 许可 / 构建信息、第三方组件清单，
// 以及原来独立标签页的「环境检测」表格（组件是否在本机就绪 + 官方仓库链接）。

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Shared;
using RePKG.Shared.Localization;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class AboutPageViewModel : ObservableObject, IDisposable
    {
        private readonly ILocalizer _localizer;
        private readonly Func<string, Task> _openExternal;

        public AboutPageViewModel(
            ILocalizer localizer,
            Func<string, Task>? openExternal = null,
            EnvironmentCheckViewModel? environment = null)
        {
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _openExternal = openExternal ?? (_ => Task.CompletedTask);

            Environment = environment ?? new EnvironmentCheckViewModel(_localizer, _openExternal);

            ThirdPartyComponents = new[]
            {
                new ThirdPartyComponentViewModel("Avalonia", "MIT", "https://github.com/AvaloniaUI/Avalonia"),
                new ThirdPartyComponentViewModel("CommunityToolkit.Mvvm", "MIT", "https://github.com/CommunityToolkit/dotnet"),
                new ThirdPartyComponentViewModel("SkiaSharp", "MIT", "https://github.com/mono/SkiaSharp"),
                new ThirdPartyComponentViewModel("K4os.Compression.LZ4", "MIT", "https://github.com/MiloszKrajewski/K4os.Compression.LZ4"),
                new ThirdPartyComponentViewModel("FFmpeg.AutoGen", "LGPL-3.0", "https://github.com/Ruslan-B/FFmpeg.AutoGen"),
                new ThirdPartyComponentViewModel("FFmpeg shared libraries (av*.dll)", "LGPL-3.0-or-later", AppInfo.FfmpegSourceUrl),
                new ThirdPartyComponentViewModel("Inter", "OFL-1.1", "https://github.com/rsms/inter"),
                new ThirdPartyComponentViewModel("Source Han Sans / Noto Sans CJK", "OFL-1.1", "https://github.com/adobe-fonts/source-han-sans")
            };

            _localizer.LanguageChanged += OnLanguageChanged;
        }

        /// <summary>嵌入在页尾的环境检测表格。</summary>
        public EnvironmentCheckViewModel Environment { get; }

        public string Title => _localizer.Get("about.title");
        public string ProductName => AppInfo.ProductName;
        public string Tagline => _localizer.Get("app.tagline");
        public string Description => _localizer.Get("about.description");

        public string VersionLabel => _localizer.Get("about.version");
        public string VersionValue => AppInfo.Version;
        public string InformationalLabel => _localizer.Get("about.informational");
        public string InformationalValue => AppInfo.InformationalVersion;
        public string AuthorLabel => _localizer.Get("about.author");
        public string AuthorValue => AppInfo.Author;
        public string RepositoryLabel => _localizer.Get("about.repository");
        public string RepositoryValue => AppInfo.RepositoryUrl;
        public string LicenseLabel => _localizer.Get("about.license");
        public string LicenseValue => _localizer.Get("about.license.value");
        public string BuildLabel => _localizer.Get("about.build");
        public string BuildValue => _localizer.Format("about.build.value", AppInfo.OperatingSystem, AppInfo.Architecture);
        public string RuntimeLabel => _localizer.Get("about.runtime");
        public string RuntimeValue => AppInfo.RuntimeDescription;
        public string NetworkLabel => _localizer.Get("about.offline");
        public string NetworkValue => _localizer.Get("about.offline.value");

        public IReadOnlyList<ThirdPartyComponentViewModel> ThirdPartyComponents { get; }

        public string ThirdPartyLabel => _localizer.Get("about.thirdParty");
        public string ThirdPartyNote => _localizer.Get("about.thirdParty.note");
        public string FfmpegSourceText => _localizer.Get("about.thirdParty.ffmpegSource");
        public string OpenRepositoryText => _localizer.Get("about.repository");

        [RelayCommand]
        private Task OpenRepositoryAsync() => _openExternal(AppInfo.RepositoryUrl);

        [RelayCommand]
        private Task OpenFfmpegSourceAsync() => _openExternal(AppInfo.FfmpegSourceUrl);

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Tagline));
            OnPropertyChanged(nameof(Description));
            OnPropertyChanged(nameof(VersionLabel));
            OnPropertyChanged(nameof(InformationalLabel));
            OnPropertyChanged(nameof(AuthorLabel));
            OnPropertyChanged(nameof(RepositoryLabel));
            OnPropertyChanged(nameof(LicenseLabel));
            OnPropertyChanged(nameof(LicenseValue));
            OnPropertyChanged(nameof(BuildLabel));
            OnPropertyChanged(nameof(RuntimeLabel));
            OnPropertyChanged(nameof(NetworkLabel));
            OnPropertyChanged(nameof(NetworkValue));
            OnPropertyChanged(nameof(ThirdPartyLabel));
            OnPropertyChanged(nameof(ThirdPartyNote));
            OnPropertyChanged(nameof(FfmpegSourceText));
            OnPropertyChanged(nameof(OpenRepositoryText));
        }

        public void Dispose()
        {
            _localizer.LanguageChanged -= OnLanguageChanged;
            Environment.Dispose();
        }
    }
}
