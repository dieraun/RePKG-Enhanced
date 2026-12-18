// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 统一错误窗口要展示的内容与归类规则：
//   · 能认出类型（权限、磁盘满、路径过长、原生库缺失……）→ 常见错误：给人话原因 + 解决办法；
//   · 认不出（崩溃、未知异常）→ 非常见错误：引导用户打开错误文件夹，把日志发出来。

using RePKG.Shared.Diagnostics;
using RePKG.Shared.Localization;

namespace RePKG.Gui.Services
{
    public sealed class ErrorDialogContent
    {
        /// <summary>窗口标题（常见错误 / 未预期的错误）。</summary>
        public string Title { get; init; } = string.Empty;

        /// <summary>true = 非常见错误（展示「打开错误文件夹」按钮并提示发日志）。</summary>
        public bool IsUnknown { get; init; }

        /// <summary>人话版说明：为什么错、怎么办。</summary>
        public string Headline { get; init; } = string.Empty;

        /// <summary>原始报错（FFmpeg 输出、异常堆栈、文件路径），可选中复制。</summary>
        public string Details { get; init; } = string.Empty;

        /// <summary>errors 文件夹路径；非常见错误时窗口会给出「打开错误文件夹」按钮。</summary>
        public string? ErrorDirectory { get; init; }

        /// <summary>这次崩溃写下的那份日志；没有（例如导出失败但没崩）时为空。</summary>
        public string? LogPath { get; init; }

        /// <summary>按文本归类：认得出常见原因走「常见」，认不出走「非常见」。</summary>
        public static ErrorDialogContent FromDetails(ILocalizer localizer, string details, string? errorDirectory = null)
        {
            var reason = ErrorExplainer.Classify(details);

            if (reason == null)
                return Unknown(localizer, details, null, errorDirectory);

            return new ErrorDialogContent
            {
                Title = localizer.Get("error.window.title"),
                IsUnknown = false,
                Headline = localizer.Get("gui.why." + ErrorExplainer.ToKey(reason.Value)),
                Details = details
            };
        }

        /// <summary>明确是崩溃/未知异常：文案只说「没预料到」+ 去哪里找日志，不猜原因。</summary>
        public static ErrorDialogContent Unknown(
            ILocalizer localizer,
            string details,
            string? logPath = null,
            string? errorDirectory = null)
            => new()
            {
                Title = localizer.Get("error.window.unknown.title"),
                IsUnknown = true,
                Headline = localizer.Get("error.window.unknown.body"),
                Details = details,
                ErrorDirectory = errorDirectory,
                LogPath = logPath
            };
    }
}
