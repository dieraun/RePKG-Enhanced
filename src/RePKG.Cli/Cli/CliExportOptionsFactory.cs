// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// extract 与 tex 共用的 ExportOptions 装配：把「CLI 参数 > 环境变量 > settings > 默认值」
// 的优先级链收在一处，避免两个子命令各写一套导致上限 / PNG 等级 / 覆盖 / JSON 行为漂移。
// P1-1（4.1.0）：tex 之前硬编码 ExportOptions，完全忽略这些参数。

using System;
using System.IO;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using RePKG.Shared.Settings;

namespace RePKG.Cli
{
    internal static class CliExportOptionsFactory
    {
        /// <summary>
        /// 单条 TEX 上限（MB）。优先级：--tex-max-entry-mb（0 视为未指定）> REPKG_TEX_MAX_* 环境变量
        /// > settings.json > 300 MB；CLI 允许到 8192 MB，超过 GUI 硬顶只提示，不改变本次执行。
        /// </summary>
        public static int ResolveTexMaxMegabytes(CliOptions options, AppSettings? settings)
        {
            // 待确认：P1-1 验收要求 `--tex-max-entry-mb 1` 生效（1 MB 也能触发超限），
            // 而 TexLimits.MinimumMegabytes = 32、docs/04 又写明 CLI 生效范围 32–8192。
            // 按 13.4 任务卡优先：显式参数保留用户给的值（1–8192），不再向上夹到 32；
            // 环境变量与 settings.json 仍走 NormalizeMegabytes（32–8192）。
            if (options.TexMaxEntryMb is int megabytes && megabytes > 0)
                return Math.Min(megabytes, TexLimits.MaximumMegabytes);

            var fallback = settings?.TexMaxEntryMegabytes ?? TexLimits.DefaultMegabytes;
            return TexLimits.NormalizeMegabytes(TexLimits.FromEnvironment() ?? fallback);
        }

        /// <summary>
        /// 构造 ExportOptions。settings 传 null 表示本地没有 settings.json：这时并发与 PNG 等级
        /// 沿用旧默认值 1、选择模式不过滤（All），保持 1.x 的旧行为。
        /// </summary>
        public static ExportOptions Build(CliOptions options, AppSettings? settings, bool jsonMode)
        {
            var effective = settings ?? new AppSettings();
            var hasSettings = settings != null;
            var selection = options.DefaultSelection != null
                ? EntrySelectionRules.ParseMode(options.DefaultSelection)
                : hasSettings ? effective.DefaultSelection : DefaultSelectionMode.All;
            // ResolveTexMaxMegabytes 已按优先级归一过；这里直接换算字节，避免
            // TexLimits.BytesFromMegabytes 再把显式的 1 MB 夹回 32 MB。
            var texMaxMegabytes = ResolveTexMaxMegabytes(options, settings);

            return new ExportOptions
            {
                OutputDirectory = Path.GetFullPath(options.Output ?? "output"),
                OnlyExtensions = options.OnlyExtensions,
                IgnoreExtensions = options.IgnoreExtensions,
                SingleDirectory = options.SingleDirectory,
                Overwrite = options.Overwrite,
                Concurrency = options.Concurrency ?? (hasSettings ? Math.Max(1, effective.Concurrency) : 1),
                QueueCapacity = options.QueueCapacity ?? 64,
                WriteLog = !options.NoLog,
                WriteManifest = options.Manifest,
                PngCompressionLevel = options.PngLevel ?? (hasSettings ? effective.PngCompressionLevel : 1),
                MaxTexEntryBytes = (long) texMaxMegabytes * 1024L * 1024L,
                FastMode = options.Fast,
                // JSON 汇总里要带分段计时，所以 --json 隐式开启统计。
                CollectStats = options.Stats || jsonMode,
                DefaultSelection = selection,
                IncludeMaterialJson = effective.IncludeMaterialJson
            };
        }
    }
}
