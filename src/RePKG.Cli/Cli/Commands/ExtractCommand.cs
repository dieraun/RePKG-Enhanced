// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// extract 子命令：解析输入 → 构造 ExportOptions → 全部交给同一个 ExportQueue。
// 入口层在这里只做"发现输入 + 打印结果"，条目循环一行都没有。
// 2.0.0：文案走本地化表。
// 3.0.0：新增 --default-select / --tex-max-entry-mb / --png-level / --stats / --fast。

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RePKG.Application.Package;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;
using RePKG.Shared.Logging;
using RePKG.Shared.Paths;
using RePKG.Shared.Settings;

namespace RePKG.Cli
{
    internal static class ExtractCommand
    {
        public static async Task<ExitCode> RunAsync(
            CliOptions options,
            TextWriter output,
            CancellationToken cancellationToken,
            ILocalizer localizer,
            SettingsStore settingsStore)
        {
            // --json 时 stdout 只放一个 JSON 对象，人类可读输出全部丢弃（进度条也关掉）。
            var jsonMode = options.Json;
            var reporter = new ConsoleReporter(
                jsonMode ? TextWriter.Null : output,
                interactive: !jsonMode && !Console.IsOutputRedirected,
                localizer);
            var packages = InputResolver.CollectPackages(options.Inputs, options.Recursive, localizer);
            var outputRoot = Path.GetFullPath(options.Output ?? "output");

            var hasSettings = settingsStore.Exists;
            var settings = settingsStore.Load();

            // --default-select 未给出时：有 settings.json 就用里面的值；没有则不过滤（All），
            // 保持 1.x 的旧行为。
            var selection = options.DefaultSelection != null
                ? EntrySelectionRules.ParseMode(options.DefaultSelection)
                : hasSettings ? settings.DefaultSelection : DefaultSelectionMode.All;

            // 优先级：--tex-max-entry-mb（0 视为未指定）> 环境变量 > settings > 300 MB。
            var cliTexMaxMegabytes = options.TexMaxEntryMb is int cliMb && cliMb > 0 ? cliMb : (int?) null;
            var texMaxMegabytes = TexLimits.NormalizeMegabytes(
                cliTexMaxMegabytes ?? TexLimits.FromEnvironment() ?? settings.TexMaxEntryMegabytes);

            // CLI 仍允许到 8192 MB；超过 GUI 硬顶只提示，不改变本次执行。
            if (texMaxMegabytes > TexLimits.GuiMaximumMegabytes)
            {
                reporter.Info(localizer.Format(
                    "cli.texMax.aboveGuiLimit",
                    texMaxMegabytes,
                    TexLimits.GuiMaximumMegabytes));
            }

            var exportOptions = new ExportOptions
            {
                OutputDirectory = outputRoot,
                OnlyExtensions = options.OnlyExtensions,
                IgnoreExtensions = options.IgnoreExtensions,
                SingleDirectory = options.SingleDirectory,
                Overwrite = options.Overwrite,
                // 没有 settings.json 时保留旧的并发默认值 1。
                Concurrency = options.Concurrency ?? (hasSettings ? Math.Max(1, settings.Concurrency) : 1),
                QueueCapacity = options.QueueCapacity ?? 64,
                WriteLog = !options.NoLog,
                WriteManifest = options.Manifest,
                PngCompressionLevel = options.PngLevel ?? (hasSettings ? settings.PngCompressionLevel : 1),
                MaxTexEntryBytes = TexLimits.BytesFromMegabytes(texMaxMegabytes),
                FastMode = options.Fast,
                // JSON 汇总里要带分段计时，所以 --json 隐式开启统计。
                CollectStats = options.Stats || jsonMode,
                DefaultSelection = selection,
                IncludeMaterialJson = settings.IncludeMaterialJson
            };

            PersistOverrides(settingsStore, settings, options);

            var converter = options.NoTexConvert ? null : new TexEntryConverter();
            var problems = new List<string>();
            var packageDirectories = new List<string>();

            await using (var queue = new ExportQueue(exportOptions, NullExportLog.Instance, converter))
            {
                queue.ProgressChanged += reporter.Progress;
                queue.JobCompleted += reporter.JobCompleted;

                using (cancellationToken.Register(state => ((ExportQueue) state!).Control.Cancel(), queue))
                {
                    reporter.Info(
                        localizer.Format("cli.extracting", packages.Count, outputRoot) +
                        localizer.Get(converter == null ? "cli.extract.noConvert" : "cli.extract.convert"));

                    var jobs = new List<Task<ExportJobResult>>(packages.Count);

                    // 同名输出目录的处理策略（--package-dir）在启动时解析一次。
                    var directoryMode = string.Equals(options.PackageDirectory, "suffix", StringComparison.OrdinalIgnoreCase)
                        ? PackageDirectoryMode.Suffix
                        : PackageDirectoryMode.Auto;

                    foreach (var package in packages)
                    {
                        if (cancellationToken.IsCancellationRequested)
                            break;

                        string packageDirectory;

                        try
                        {
                            var name = Path.GetFileNameWithoutExtension(package);

                            if (options.UseName)
                            {
                                using (var source = PackageFileSource.Open(package))
                                {
                                    var title = ProjectJson.TryReadTitle(source);

                                    if (!string.IsNullOrWhiteSpace(title))
                                        name = title!;
                                }
                            }

                            packageDirectory = PackageOutputPlanner.ResolvePackageDirectory(
                                package, outputRoot, name, directoryMode, out _);

                            PreparePackageDirectory(package, packageDirectory, options);
                        }
                        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                        {
                            var message = localizer.Format("cli.extract.skipped", Path.GetFileName(package), ex.Message);

                            if (jsonMode)
                                problems.Add(message);
                            else
                                reporter.Error(message);

                            continue;
                        }

                        packageDirectories.Add(packageDirectory);
                        jobs.Add(queue.EnqueueAsync(package, packageDirectory));
                    }

                    var jobResults = new List<ExportJobResult>(jobs.Count);

                    foreach (var job in jobs)
                        jobResults.Add(await job.ConfigureAwait(false));

                    var summary = await queue.CompleteAsync().ConfigureAwait(false);

                    // 导出已全部落盘：需要混流时逐包做一次进程内 MP4 合成。
                    // 合成失败只记录，不影响导出结果与退出码。
                    var composeSummary = options.ComposeMp4
                        ? Mp4Composition.ComposeExported(jobResults, cancellationToken)
                        : null;

                    if (jsonMode)
                    {
                        WriteJsonSummary(output, summary, problems, packageDirectories, options.VideoCodec);
                    }
                    else
                    {
                        reporter.Summary(summary);

                        if (composeSummary != null && composeSummary.Total > 0)
                            reporter.Mp4Composition(composeSummary);

                        if (options.Stats)
                            reporter.StageTimings(summary);
                    }

                    if (summary.Canceled > 0)
                        return ExitCode.Canceled;

                    return summary.IsSuccess ? ExitCode.Success : ExitCode.PartialFailure;
                }
            }
        }

        /// <summary>
        /// 用户显式给了 --default-select / --tex-max-entry-mb / --png-level 时写回 settings.json：
        /// 先读现有值 → Clone → 只改这几个字段 → Save，其余字段原样保留。
        /// </summary>
        private static void PersistOverrides(SettingsStore store, AppSettings settings, CliOptions options)
        {
            var hasOverride = options.DefaultSelection != null ||
                              options.TexMaxEntryMb is int megabytes && megabytes > 0 ||
                              options.PngLevel != null;

            if (!hasOverride)
                return;

            var updated = settings.Clone();

            if (options.DefaultSelection != null)
                updated.DefaultSelection = EntrySelectionRules.ParseMode(options.DefaultSelection);

            if (options.TexMaxEntryMb is int texMaxMegabytes && texMaxMegabytes > 0)
                updated.TexMaxEntryMegabytes = TexLimits.NormalizeMegabytes(texMaxMegabytes);

            if (options.PngLevel is int pngLevel)
                updated.PngCompressionLevel = pngLevel;

            store.Save(updated);
        }

        /// <summary>
        /// --json：stdout 上只写这一个汇总对象（含 tex 超限数与分段计时）。
        /// 用 Utf8JsonWriter 而不是反射序列化，保持 AOT 友好。
        /// </summary>
        private static void WriteJsonSummary(
            TextWriter output,
            ExportSummary summary,
            List<string> problems,
            List<string> packageDirectories,
            string videoCodec)
        {
            var buffer = new ArrayBufferWriter<byte>(512);

            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("packages", summary.Packages);
                writer.WriteNumber("succeeded", summary.Succeeded);
                writer.WriteNumber("skipped", summary.Skipped);
                writer.WriteNumber("failed", summary.Failed);
                writer.WriteNumber("canceled", summary.Canceled);
                writer.WriteNumber("skippedTexLimit", summary.SkippedTexLimit);
                writer.WriteNumber("bytesWritten", summary.BytesWritten);
                writer.WriteNumber("durationSeconds", Math.Round(summary.Duration.TotalSeconds, 3));
                writer.WriteBoolean("isSuccess", summary.IsSuccess);

                // 每个来源包的输出目录（与 packages 同序，便于脚本定位产物）。
                writer.WriteStartArray("packageDir");

                foreach (var packageDirectory in packageDirectories)
                    writer.WriteStringValue(packageDirectory);

                writer.WriteEndArray();

                // 空字符串表示自动优选编码器；durationMs 目前没有 CLI 视频编码入口，恒为 0。
                // 待确认：待 CLI 具备图片序列转 MP4 命令后再填真实值。
                writer.WriteString("videoCodec", videoCodec);
                writer.WriteNumber("durationMs", 0);

                writer.WriteStartArray("stageTimings");

                foreach (var timing in summary.StageTimings)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", timing.Name);
                    writer.WriteNumber("milliseconds", Math.Round(timing.Elapsed.TotalMilliseconds, 3));
                    writer.WriteNumber("count", timing.Count);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();

                writer.WriteStartArray("errors");

                foreach (var problem in problems)
                    writer.WriteStringValue(problem);

                writer.WriteEndArray();

                writer.WriteEndObject();
            }

            output.WriteLine(Encoding.UTF8.GetString(buffer.WrittenSpan));
        }

        /// <summary>建目录并落盘来源包指纹，供下次同名导出判断能否复用。</summary>
        private static void PreparePackageDirectory(string packagePath, string packageDirectory, CliOptions options)
        {
            Directory.CreateDirectory(packageDirectory);
            PackageOutputPlanner.WriteFingerprint(packagePath, packageDirectory);

            if (!options.CopyProject)
                return;

            using (var source = PackageFileSource.Open(packagePath))
                ProjectJson.TryCopy(source, packageDirectory, options.Overwrite);
        }
    }
}
