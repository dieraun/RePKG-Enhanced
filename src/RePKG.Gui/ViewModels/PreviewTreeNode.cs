// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 预览模式的文件树节点：只表达真实存在的目录前缀，不伪造空目录。

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class PreviewTreeNode : ObservableObject
    {
        public PreviewTreeNode(string name, string fullPath, bool isDirectory)
        {
            Name = name;
            FullPath = fullPath;
            IsDirectory = isDirectory;
        }

        public string Name { get; }

        /// <summary>相对包根的路径，用 / 分隔；根节点为空串。</summary>
        public string FullPath { get; }

        public bool IsDirectory { get; }

        public PreviewTreeNode? Parent { get; internal set; }

        public ObservableCollection<PreviewTreeNode> Children { get; } = new();

        [ObservableProperty]
        private bool _isExpanded;
    }
}
