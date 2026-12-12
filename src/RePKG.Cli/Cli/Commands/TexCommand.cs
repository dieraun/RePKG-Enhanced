// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// tex 子命令：把独立的 .tex 文件转成 png/gif/mp4（复用同一个 TexEntryConverter，
// 不在这里重新实现解码）。2.0.0：文案走本地化表。
// P1-1（4.1.0）：上限 / PNG 等级 / settings / 环境变量与 extract 共用同一装配工厂；
// 超限跳过不再伪装成功——跳过计入汇总并让退出码非 0；--json 输出汇总对象。

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;

namespace RePKG.Cli
{
    internal static class TexCommand
    {
        public static ExitCode Run(
            CliOptions options,
            TextWriter output,
            CancellationToken cancellationToken,
            ILocalizer localizer,
            SettingsStore settingsStore)
        {
            var files = InputResolver.CollectTexFiles(options.Inputs, options.Recursive, localizer);
            var outputRoot = Path.GetFullPath(options.Output ?? "output");
            var jsonMode = options.Json;

            Directory.CreateDirectory(outputRoot);

            var settings = settingsStore.Exists ? settingsStore.Load() : null;
            var texMaxMegabytes = CliExportOptionsFactory.ResolveTexMaxMegabytes(options, settings);
            var exportOptions = CliExportOptionsFactory.Build(options, settings, jsonMode);
            var converter = new TexEntryConverter();
            // --json 时 stdout 只放一个 JSON 对象，人类可读行全部丢弃。
            var log = jsonMode ? TextWriter.Null : output;

            if (texMaxMegabytes > TexLimits.GuiMaximumMegabytes)
            {
                log.WriteLine(localizer.Format(
                    "cli.texMax.aboveGuiLimit",
                    texMaxMegabytes,
                    TexLimits.GuiMaximumMegabytes));
            }

            var succeeded = 0;
            var failed = 0;
            var skipped = 0;

            foreach (var file in files)
            {
                if (cancellationToken.IsCancellationRequested)
                    return ExitCode.Canceled;

                try
                {
                    var target = Path.Combine(outputRoot, Path.GetFileName(file));
                    var result = converter.ConvertFile(file, target, exportOptions, cancellationToken);

                    // 超限降级（SkippedByLimit）与「目标已存在」是两种跳过，分别给出可读原因。
                    if (result.SkippedByLimit)
                    {
                        skipped++;
                        log.WriteLine(localizer.Format(
                            "cli.tex.skippedByLimit", Path.GetFileName(file), texMaxMegabytes));
                    }
                    else if (result.Skipped)
                    {
                        skipped++;
                        log.WriteLine(localizer.Format("cli.tex.skipped", Path.GetFileName(file)));
                    }
                    else
                    {
                        succeeded++;
                        log.WriteLine(localizer.Format(
                            "cli.tex.done",
                            Path.GetFileName(file),
                            Path.GetFileName(result.PrimaryPath),
                            ConsoleReporter.FormatBytes(result.BytesWritten)));
                    }
                }
                catch (OperationCanceledException)
                {
                    return ExitCode.Canceled;
                }
                catch (Exception ex)
                {
                    failed++;
                    log.WriteLine(localizer.Format("cli.tex.failed", Path.GetFileName(file), ex.Message));
                }
            }

            if (jsonMode)
                WriteJsonSummary(output, succeeded, skipped, failed);
            else
                output.WriteLine(localizer.Format("cli.texSummary", succeeded, skipped, failed));

            // P1-1：跳过不能再算成功，否则脚本会把「未转换」当成功继续跑。
            return failed > 0 || skipped > 0 ? ExitCode.PartialFailure : ExitCode.Success;
        }

        /// <summary>--json：与 extract 一样用 Utf8JsonWriter，保持 AOT 友好且字段可预测。</summary>
        private static void WriteJsonSummary(TextWriter output, int succeeded, int skipped, int failed)
        {
            using var stream = new MemoryStream();

            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("succeeded", succeeded);
                writer.WriteNumber("skipped", skipped);
                writer.WriteNumber("failed", failed);
                writer.WriteBoolean("isSuccess", failed == 0 && skipped == 0);
                writer.WriteEndObject();
            }

            output.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));
        }
    }
}
