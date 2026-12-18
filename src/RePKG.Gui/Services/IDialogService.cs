// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 对话框抽象：ViewModel 不直接碰 Avalonia 的 StorageProvider，便于无 UI 单测。

using System.Collections.Generic;
using System.Threading.Tasks;

namespace RePKG.Gui.Services
{
    /// <summary>同名输出目录已存在时，用户对单个包的处理方式。</summary>
    public enum PackageConflictChoice
    {
        /// <summary>仍写入原目录（覆盖内容）。</summary>
        Overwrite,

        /// <summary>改用规划器给出的带序号目录（默认选项）。</summary>
        NewFolder,

        /// <summary>跳过该包。</summary>
        Cancel
    }

    public interface IDialogService
    {
        /// <summary>选一个或多个 pkg 文件；取消返回空列表。</summary>
        Task<IReadOnlyList<string>> PickPackagesAsync();

        /// <summary>按扩展名挑选文件（转换模式的输入）；取消时返回空列表。</summary>
        Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> patterns, bool allowMultiple = true);

        /// <summary>选一个目录（用于批量递归扫描或选择输出目录）；取消返回 null。</summary>
        Task<string?> PickFolderAsync(string title);

        /// <summary>在文件管理器里定位文件/目录（失败静默）。</summary>
        void RevealInFileManager(string path);

        /// <summary>用系统默认浏览器打开 URL（失败静默）。</summary>
        Task OpenExternalAsync(string url);

        /// <summary>
        /// 同名输出目录已存在时询问用户怎么处理（模态，默认按钮为「新建文件夹」）。
        /// </summary>
        /// <param name="proposedName">期望的输出目录名（用于提示文案）。</param>
        /// <param name="existingDirectory">已存在的目录完整路径。</param>
        Task<PackageConflictChoice> ResolvePackageConflictAsync(string proposedName, string existingDirectory);

        /// <summary>
        /// 开启「Windows 播放器兼容模式」前的模态确认；默认焦点在「否」，Esc 等同「否」。
        /// </summary>
        Task<bool> ConfirmCompatibilityModeAsync();

        /// <summary>
        /// 选择保存文件的位置（错误输出导出用）；取消返回 null。
        /// 默认实现返回 null，老测试里的假对话框无需改动。
        /// </summary>
        Task<string?> PickSaveFileAsync(string suggestedFileName, string extension)
            => Task.FromResult<string?>(null);

        /// <summary>把文本放进系统剪贴板（错误输出「复制全部」）。默认实现什么都不做。</summary>
        Task SetClipboardTextAsync(string text) => Task.CompletedTask;

        /// <summary>
        /// 用文本编辑器打开文件（设置文件用）。返回 true 表示编辑器已启动。
        /// Windows 上 .json 常常没有默认关联，不能依赖 shell 打开；默认实现返回 false。
        /// </summary>
        Task<bool> OpenTextFileAsync(string path) => Task.FromResult(false);

        /// <summary>
        /// 打开「配置检测」小窗口。默认实现什么都不做（无 UI 测试环境）。
        /// <paramref name="outputDirectory"/> 只用来算输出盘剩余空间，不写任何设置。
        /// </summary>
        Task ShowHardwareCheckAsync(string? outputDirectory = null) => Task.CompletedTask;

        /// <summary>
        /// 打开统一错误窗口（常见错误给人话原因与解决办法，非常见错误引导打开错误文件夹）。
        /// 默认实现什么都不做（无 UI 测试环境）。
        /// </summary>
        Task ShowErrorAsync(ErrorDialogContent content) => Task.CompletedTask;
    }
}
