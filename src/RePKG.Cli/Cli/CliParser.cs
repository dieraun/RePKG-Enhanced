// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 手写参数解析器（无反射、无第三方依赖、AOT 安全）。
// 兼容原版参数语义：-o/--output、-e/--onlyexts、-i/--ignoreexts、-s/--singledir、
// -r/--recursive、-n/--usename、-c/--copyproject、--no-tex-convert、--overwrite。
// 2.0.0 起错误信息走本地化表，并新增 --lang / --check-update。

using System;
using System.Collections.Generic;
using System.Globalization;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;

namespace RePKG.Cli
{
    /// <summary>参数错误：由 Program 转成退出码 2。</summary>
    public sealed class CliUsageException : Exception
    {
        public CliUsageException(string message) : base(message)
        {
        }
    }

    public static class CliParser
    {
        /// <summary>
        /// 预扫描 <c>--lang</c>：必须在真正解析前拿到语言，
        /// 否则连"未知参数"这样的错误都会用错语言。
        /// </summary>
        public static string? TryPeekLanguage(IReadOnlyList<string> args)
        {
            if (args == null)
            {
                return null;
            }

            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];

                if (arg.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase))
                {
                    return arg.Substring("--lang=".Length);
                }

                if (string.Equals(arg, "--lang", StringComparison.OrdinalIgnoreCase))
                {
                    return i + 1 < args.Count ? args[i + 1] : null;
                }
            }

            return null;
        }

        public static CliOptions Parse(IReadOnlyList<string> args, ILocalizer localizer)
        {
            if (args == null) throw new ArgumentNullException(nameof(args));
            if (localizer == null) throw new ArgumentNullException(nameof(localizer));

            var options = new CliOptions();
            var positionals = new List<string>();

            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];

                if (arg == "--")
                {
                    for (i++; i < args.Count; i++) positionals.Add(args[i]);

                    break;
                }

                if (arg.Length == 0 || arg[0] != '-' || arg == "-")
                {
                    positionals.Add(arg);
                    continue;
                }

                var (name, inlineValue) = SplitName(arg);

                switch (name)
                {
                    case "-h":
                    case "--help":
                        options.Command = CliCommand.Help;
                        return options;

                    case "--version":
                        options.Command = CliCommand.Version;
                        return options;

                    case "--check-update":
                        options.CheckUpdate = true;
                        break;

                    case "--lang":
                        // 语言已经由 TryPeekLanguage 解析过；这里只要消费掉值，避免被当成位置参数。
                        RequireValue(name, inlineValue, args, ref i, localizer);
                        break;

                    case "-o":
                    case "--output":
                        options.Output = RequireValue(name, inlineValue, args, ref i, localizer);
                        break;

                    case "-e":
                    case "--onlyexts":
                        options.OnlyExtensions = ParseExtensions(RequireValue(name, inlineValue, args, ref i, localizer), name, localizer);
                        break;

                    case "-i":
                    case "--ignoreexts":
                        options.IgnoreExtensions = ParseExtensions(RequireValue(name, inlineValue, args, ref i, localizer), name, localizer);
                        break;

                    case "-s":
                    case "--singledir":
                        options.SingleDirectory = true;
                        break;

                    case "-r":
                    case "--recursive":
                        options.Recursive = true;
                        break;

                    case "-n":
                    case "--usename":
                        options.UseName = true;
                        break;

                    case "-c":
                    case "--copyproject":
                        options.CopyProject = true;
                        break;

                    case "--no-tex-convert":
                        options.NoTexConvert = true;
                        break;

                    case "--overwrite":
                        options.Overwrite = true;
                        break;

                    case "--no-log":
                        options.NoLog = true;
                        break;

                    case "--manifest":
                        options.Manifest = true;
                        break;

                    case "--json":
                        options.Json = true;
                        break;

                    case "--verbose":
                        options.Verbose = true;
                        break;

                    case "--concurrency":
                        options.Concurrency = ParsePositiveInt(name, RequireValue(name, inlineValue, args, ref i, localizer), localizer);
                        break;

                    case "--default-select":
                        options.DefaultSelection = ParseDefaultSelection(
                            name, RequireValue(name, inlineValue, args, ref i, localizer), localizer);
                        break;

                    case "--tex-max-entry-mb":
                        options.TexMaxEntryMb = ParseTexMaxEntryMb(
                            name, RequireValue(name, inlineValue, args, ref i, localizer), localizer);
                        break;

                    case "--png-level":
                        options.PngLevel = ParsePngLevel(
                            name, RequireValue(name, inlineValue, args, ref i, localizer), localizer);
                        break;

                    case "--stats":
                        options.Stats = true;
                        break;

                    case "--compose-mp4":
                        // 导出后再做一次进程内 MP4 合成（需要 av*.dll，缺了就跳过）。
                        options.ComposeMp4 = true;
                        break;

                    case "--fast":
                        // --fast 蕴含不转 TEX；FastMode 在 ExtractCommand 里映射到 ExportOptions。
                        options.Fast = true;
                        options.NoTexConvert = true;
                        break;

                    case "--queue-capacity":
                        options.QueueCapacity = ParsePositiveInt(name, RequireValue(name, inlineValue, args, ref i, localizer), localizer);
                        break;

                    case "--compat-mode":
                        options.CompatibilityMode = true;
                        break;

                    case "--package-dir":
                        options.PackageDirectory = ParsePackageDirectory(
                            name, RequireValue(name, inlineValue, args, ref i, localizer), localizer);
                        break;

                    case "--image-hold-ms":
                        options.ImageHoldMilliseconds = ParseImageHoldMs(
                            name, RequireValue(name, inlineValue, args, ref i, localizer), localizer);
                        break;

                    case "--loops":
                        options.LoopCount = ParseLoops(
                            name, RequireValue(name, inlineValue, args, ref i, localizer), localizer);
                        break;

                    case "--video-codec":
                        options.VideoCodec = ParseVideoCodec(
                            name, RequireValue(name, inlineValue, args, ref i, localizer), localizer);
                        break;

                    default:
                        throw new CliUsageException(localizer.Format("cli.error.unknownOption", name));
                }
            }

            if (options.CheckUpdate)
            {
                options.Command = CliCommand.Update;
            }

            // 第一个位置参数若是子命令名，则作为命令；否则默认 extract
            if (positionals.Count > 0)
            {
                switch (positionals[0].ToLowerInvariant())
                {
                    case "extract":
                    case "info":
                    case "tex":
                        if (!options.CheckUpdate)
                        {
                            options.Command = positionals[0].ToLowerInvariant() switch
                            {
                                "info" => CliCommand.Info,
                                "tex" => CliCommand.Tex,
                                _ => CliCommand.Extract
                            };
                        }

                        positionals.RemoveAt(0);
                        break;
                }
            }

            options.Inputs.AddRange(positionals);

            return options;
        }

        private static (string Name, string? Value) SplitName(string arg)
        {
            var equals = arg.IndexOf('=');

            if (equals < 0)
                return (arg, null);

            return (arg.Substring(0, equals), arg.Substring(equals + 1));
        }

        private static string RequireValue(string name, string? inlineValue, IReadOnlyList<string> args, ref int index, ILocalizer localizer)
        {
            if (inlineValue != null)
            {
                if (inlineValue.Length == 0)
                    throw new CliUsageException(localizer.Format("cli.error.optionNeedsValue", name));

                return inlineValue;
            }

            if (index + 1 >= args.Count)
                throw new CliUsageException(localizer.Format("cli.error.optionNeedsValue", name));

            index++;
            return args[index];
        }

        private static int ParsePositiveInt(string name, string value, ILocalizer localizer)
        {
            if (!int.TryParse(value, out var parsed) || parsed < 1)
                throw new CliUsageException(localizer.Format("cli.error.optionPositiveInt", name));

            return parsed;
        }

        private static string ParseDefaultSelection(string name, string value, ILocalizer localizer)
        {
            var normalized = (value ?? string.Empty).Trim().ToLowerInvariant();

            if (normalized is "media" or "media-only" or "recommended" or "all" or "none" or "text" or "audio" or "other")
                return normalized;

            throw new CliUsageException(InvalidValueMessage(name, value ?? string.Empty,
                "all|media|media-only|recommended|text|audio|other|none", localizer));
        }

        private static string ParsePackageDirectory(string name, string value, ILocalizer localizer)
        {
            var normalized = (value ?? string.Empty).Trim().ToLowerInvariant();

            if (normalized is "auto" or "suffix")
                return normalized;

            throw new CliUsageException(InvalidValueMessage(name, value ?? string.Empty, "auto|suffix", localizer));
        }

        private static int ParseTexMaxEntryMb(string name, string value, ILocalizer localizer)
        {
            // 0 表示"回退默认"（环境变量 → settings → 300 MB），由 ExtractCommand 处理；
            // 上限直接用 TexLimits 的常量，避免与 Shared 的规定脱节。
            if (!int.TryParse(value, out var parsed) || parsed < 0 || parsed > TexLimits.MaximumMegabytes)
                throw new CliUsageException(InvalidValueMessage(name, value, "0-" + TexLimits.MaximumMegabytes, localizer));

            return parsed;
        }

        private static int ParseImageHoldMs(string name, string value, ILocalizer localizer)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed is >= 20 and <= 10000)
            return parsed;

        throw new CliUsageException(InvalidValueMessage(name, value, "20-10000", localizer));
    }

    private static int ParseLoops(string name, string value, ILocalizer localizer)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed is >= 1 and <= 10)
            return parsed;

        throw new CliUsageException(InvalidValueMessage(name, value, "1-10", localizer));
    }

    private static string ParseVideoCodec(string name, string value, ILocalizer localizer)
    {
        var normalized = value.Trim().ToLowerInvariant();

        if (normalized.Length == 0 || normalized == "auto")
            return string.Empty;

        if (normalized is "h264_mf" or "libopenh264" or "h264_qsv" or "h264_nvenc" or "h264_amf" or "mpeg4")
            return normalized;

        throw new CliUsageException(InvalidValueMessage(
            name, value, "h264_mf|libopenh264|h264_qsv|h264_nvenc|h264_amf|mpeg4|auto", localizer));
    }

    private static int ParsePngLevel(string name, string value, ILocalizer localizer)
        {
            if (!int.TryParse(value, out var parsed) || parsed is not (1 or 6 or 9))
                throw new CliUsageException(InvalidValueMessage(name, value, "1|6|9", localizer));

            return parsed;
        }

        /// <summary>
        /// 取值非法时的提示。Shared 的文案表没有对应键，CLI 又不允许改 Shared，
        /// 所以沿用"参数错误：…"的整体风格，在这里按语言拼一句话。
        /// </summary>
        private static string InvalidValueMessage(string name, string? value, string allowed, ILocalizer localizer)
            => localizer.IsChinese
                ? $"参数 {name} 的取值无效：{value ?? string.Empty}（可选 {allowed}）"
                : $"Invalid value for {name}: {value ?? string.Empty} (expected {allowed})";

        private static string[] ParseExtensions(string value, string optionName, ILocalizer localizer)
        {
            var normalized = PackageEntryFilter.Normalize(new[] { value });

            if (normalized.Length == 0)
                throw new CliUsageException(localizer.Format("cli.error.extListEmpty", optionName));

            return normalized;
        }
    }
}
