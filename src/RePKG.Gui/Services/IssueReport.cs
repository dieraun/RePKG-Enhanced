// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 错误输出的导出文本：LOG（纯文本，方便贴给 AI）与 Markdown（带标题和列表）。

using System;
using System.Collections.Generic;
using System.Text;
using RePKG.Shared;

namespace RePKG.Gui.Services
{
    public static class IssueReport
    {
        public static string Build(string kind, string title, IReadOnlyList<string> lines, string? context = null)
        {
            var builder = new StringBuilder();
            var markdown = string.Equals(kind, "md", StringComparison.OrdinalIgnoreCase);
            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            if (markdown)
            {
                builder.AppendLine("# " + title + " · 错误报告");
                builder.AppendLine();
                builder.AppendLine("- 时间：" + stamp);
                builder.AppendLine("- 版本：" + AppInfo.Version + "（" + AppInfo.InformationalVersion + "）");
                builder.AppendLine("- 环境：" + AppInfo.OperatingSystem + " · " + AppInfo.Architecture);

                if (!string.IsNullOrWhiteSpace(context))
                    builder.AppendLine("- 上下文：" + context);

                builder.AppendLine();
                builder.AppendLine("## 明细");
                builder.AppendLine();

                foreach (var line in lines)
                    builder.AppendLine("- " + line);
            }
            else
            {
                builder.AppendLine("RePKG-Enhanced " + AppInfo.Version + " · " + title);
                builder.AppendLine("时间：" + stamp);
                builder.AppendLine("环境：" + AppInfo.OperatingSystem + " · " + AppInfo.Architecture);

                if (!string.IsNullOrWhiteSpace(context))
                    builder.AppendLine("上下文：" + context);

                builder.AppendLine(new string('-', 60));

                if (lines.Count == 0)
                    builder.AppendLine("（没有错误信息）");

                foreach (var line in lines)
                    builder.AppendLine(line);
            }

            return builder.ToString();
        }

        public static string SuggestFileName(string prefix, string extension)
            => prefix + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "." + extension;
    }
}
