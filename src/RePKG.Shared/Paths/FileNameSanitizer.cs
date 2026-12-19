using System;
using System.Collections.Generic;
using System.Text;

namespace RePKG.Shared.Paths
{
    /// <summary>
    /// 把 pkg 条目名压平成"单层目录"下可用的文件名（<c>--singledir</c> 模式）。
    ///
    /// 与 <see cref="SafePath"/> 的分工：这里只做**改名**，不做安全判定；
    /// 结果仍必须交给 <see cref="SafePath.TryResolve"/> 复核。
    /// </summary>
    public static class FileNameSanitizer
    {
        private static readonly char[] Illegal = { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };

        // Windows 设备名不区分大小写，且 "CON.任意后缀" 仍是设备名；Flatten 的产物必须改名成普通文件。
        private static readonly HashSet<string> ReservedDeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        /// <summary>
        /// 把路径里的目录分隔符替换成 <paramref name="separator"/>，并去掉非法字符。
        /// 空结果回退为 <c>entry</c>。
        /// </summary>
        public static string Flatten(string fullPath, char separator = '_')
        {
            if (string.IsNullOrWhiteSpace(fullPath))
                return "entry";

            var sb = new StringBuilder(fullPath.Length);

            foreach (var ch in fullPath)
            {
                if (ch == '/' || ch == '\\')
                {
                    sb.Append(separator);
                    continue;
                }

                if (Array.IndexOf(Illegal, ch) >= 0 || char.IsControl(ch))
                {
                    sb.Append(separator);
                    continue;
                }

                sb.Append(ch);
            }

            var result = sb.ToString().Trim();

            // Windows 不允许文件名以点或空格结尾
            result = result.TrimEnd('.', ' ');

            if (result.Length == 0)
                result = "entry";

            // 保留设备名（含 CON.xxx / NUL.tar.gz 形式）统一加下划线前缀，避免创建目录/写文件失败。
            var dot = result.IndexOf('.');
            var stem = (dot >= 0 ? result.Substring(0, dot) : result).TrimEnd(' ');
            if (ReservedDeviceNames.Contains(stem))
                result = "_" + result;

            // 极长路径保护（与 SafePath 的上限口径一致）
            if (result.Length > 200)
            {
                var extension = System.IO.Path.GetExtension(result);
                var keep = 200 - extension.Length;

                if (keep < 1)
                {
                    result = result.Substring(0, 200);
                }
                else
                {
                    result = result.Substring(0, keep) + extension;
                }
            }

            return result;
        }
    }
}
