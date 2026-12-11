// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 错误报告写入器（T7）：GUI 全局异常钩子与 CLI 未捕获异常共用。
// 规范路径：<exe 目录>/errors/yyyyMMdd-HHmmss-<模式>.log；
// exe 目录不可写时回落到 %APPDATA%/RePKG-Enhanced/errors/。

using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace RePKG.Shared.Diagnostics
{
    public static class ErrorReportWriter
    {
        private const string FolderName = "errors";

        /// <summary>%APPDATA%/RePKG-Enhanced/errors 的完整路径。</summary>
        public static string FallbackDirectory { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RePKG-Enhanced",
            FolderName);

        /// <summary>写一份错误报告；返回实际写入的文件路径，全部失败时返回空字符串。</summary>
        public static string Write(string mode, Exception exception, string? context = null)
        {
            if (exception == null) throw new ArgumentNullException(nameof(exception));

            var text = Format(mode, exception, context);

            return WriteReport(AppContext.BaseDirectory, FallbackDirectory, mode, text);
        }

        /// <summary>
        /// 在指定根目录写报告；根目录不可写时回落到 <paramref name="fallbackDirectory"/>。
        /// 参数化是为了单测能验证回落，不接触真实 APPDATA。
        /// </summary>
        public static string WriteReport(string baseDirectory, string fallbackDirectory, string mode, string content)
        {
            var name = BuildFileName(mode);

            var primary = TryWrite(Path.Combine(baseDirectory, FolderName), name, content);

            if (primary != null)
                return primary;

            return TryWrite(fallbackDirectory, name, content) ?? string.Empty;
        }

        private static string? TryWrite(string directory, string fileName, string content)
        {
            try
            {
                Directory.CreateDirectory(directory);

                var path = Path.Combine(directory, fileName);

                // 同一秒内多次异常追加到同一份报告，避免覆盖前一次现场。
                File.AppendAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                return path;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string BuildFileName(string mode)
        {
            var safeMode = string.IsNullOrWhiteSpace(mode) ? "app" : mode.Trim();

            foreach (var invalid in Path.GetInvalidFileNameChars())
                safeMode = safeMode.Replace(invalid, '_');

            return DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + safeMode + ".log";
        }

        private static string Format(string mode, Exception exception, string? context)
        {
            var builder = new StringBuilder();

            builder.AppendLine("RePKG-Enhanced error report");
            builder.AppendLine("Time: " + DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture));
            builder.AppendLine("Mode: " + (mode ?? string.Empty));
            builder.AppendLine("Version: " + AppInfo.Version);
            builder.AppendLine("OS: " + Environment.OSVersion);
            builder.AppendLine("Runtime: " + Environment.Version);

            if (!string.IsNullOrWhiteSpace(context))
                builder.AppendLine("Context: " + context);

            builder.AppendLine();
            builder.AppendLine("Exception: " + exception.GetType().FullName);
            builder.AppendLine("Message: " + exception.Message);
            builder.AppendLine();
            builder.AppendLine(exception.ToString());
            builder.AppendLine();

            return builder.ToString();
        }
    }
}
