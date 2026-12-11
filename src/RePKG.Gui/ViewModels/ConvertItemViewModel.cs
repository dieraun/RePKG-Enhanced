// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 转换模式输入列表的一行：序号（拖动后重排）、文件名、类型。顺序就是帧顺序。

using System;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using RePKG.Shared.Localization;

namespace RePKG.Gui.ViewModels
{
    public enum ConvertItemKind
    {
        Image,
        Video,
        Audio
    }

    public sealed partial class ConvertItemViewModel : ObservableObject
    {
        private readonly ILocalizer _localizer;

        public ConvertItemViewModel(string path, ConvertItemKind kind, ILocalizer localizer, int index)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Kind = kind;
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _index = index;
        }

        public string Path { get; }

        public ConvertItemKind Kind { get; }

        public bool IsImage => Kind == ConvertItemKind.Image;

        public bool IsVideo => Kind == ConvertItemKind.Video;

        public bool IsAudio => Kind == ConvertItemKind.Audio;

        public string FileName => System.IO.Path.GetFileName(Path);

        public string KindKey => Kind switch
        {
            ConvertItemKind.Image => "gui.convert.kind.image",
            ConvertItemKind.Video => "gui.convert.kind.video",
            _ => "gui.convert.kind.audio"
        };

        public string KindText => _localizer.Get(KindKey);

        /// <summary>1 起的显示序号；集合变化时由父视图模型重排。</summary>
        [ObservableProperty]
        private int _index;

        public void RefreshLanguage()
        {
            OnPropertyChanged(nameof(KindText));
        }
    }
}
