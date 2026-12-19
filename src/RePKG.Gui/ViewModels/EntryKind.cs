// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// Phase 1：GUI 只保留界面枚举与本地化映射；扩展名/TEX 视频标记分类统一委托 Application.EntryClassifier。

using System;
using RePKG.Application.Texture;

namespace RePKG.Gui.ViewModels
{
    public enum EntryKind
    {
        Image,
        Text,
        Video,
        Audio,
        Other
    }

    public static class EntryKinds
    {
        public static bool IsTexExtension(string? fullPath) => EntryClassifier.IsTexExtension(fullPath);

        public static EntryKind Classify(string fullPath) => FromContent(EntryClassifier.Classify(fullPath));

        public static EntryKind FromContent(EntryContentKind content) => content switch
        {
            EntryContentKind.Image => EntryKind.Image,
            EntryContentKind.Text => EntryKind.Text,
            EntryContentKind.Video => EntryKind.Video,
            EntryContentKind.Audio => EntryKind.Audio,
            _ => EntryKind.Other
        };
    }
}
