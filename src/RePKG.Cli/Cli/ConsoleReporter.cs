// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 控制台输出：进度行节流（避免每 16 MiB 刷一行把终端拖死），结果与汇总分行输出。
// 2.0.0：文案全部走本地化表，中英各一套。

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;

namespace RePKG.Cli
{
    public sealed class ConsoleReporter
    {
        private readonly TextWriter _out;
        private readonly ILocalizer _localizer;
        private readonly bool _interactive;
        private readonly object _gate = new object();

        private DateTime _lastProgress = DateTime.MinValue;
        private bool _lineOpen;

        public ConsoleReporter(TextWriter output, bool interactive, ILocalizer localizer)
        {
            _out = output ?? throw new ArgumentNullException(nameof(output));
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _interactive = interactive;
        }

        public void Progress(ExportProgress progress)
        {
            if (!_interactive) return;

            var now = DateTime.UtcNow;

            if (now - _lastProgress < TimeSpan.FromMilliseconds(120)) return;

            _lastProgress = now;

            lock (_gate)
            {
                var percent = progress.EntriesTotal == 0
                    ? 0
                    : progress.EntriesDone * 100.0 / progress.EntriesTotal;

                _out.Write('\r');
                _out.Write("  ");
                _out.Write(_localizer.Format(
                    "cli.report.progress",
                    progress.PackagesDone + 1,
                    Math.Max(progress.PackagesTotal, 1),
                    progress.EntriesDone,
                    progress.EntriesTotal,
                    percent));
                _out.Write(' ');
                _out.Write(Truncate(progress.CurrentEntry ?? string.Empty, 48));
                _out.Write("                    ");
                _lineOpen = true;
            }
        }

        public void JobCompleted(ExportJobResult result)
        {
            lock (_gate)
            {
                ClearLine();

                var name = Path.GetFileName(result.PackagePath);
                var status = _localizer.Get(result.FatalError == null ? "cli.report.done" : "cli.report.failed");
                var duration = result.Duration.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture) + "s";

                _out.WriteLine(
                    $"[{status}] {name} → {result.OutputDirectory}  " +
                    _localizer.Format(
                        "cli.report.counts",
                        result.Succeeded,
                        result.Skipped,
                        result.Failed,
                        result.Canceled,
                        FormatBytes(result.BytesWritten),
                        duration));

                if (result.FatalError != null)
                    _out.WriteLine(_localizer.Format("cli.report.reason", result.FatalError));
            }
        }

        public void Summary(ExportSummary summary)
        {
            lock (_gate)
            {
                ClearLine();

                var duration = summary.Duration.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture) + "s";

                _out.WriteLine();
                _out.WriteLine(
                    _localizer.Format(
                        "cli.report.summary",
                        summary.Packages,
                        summary.Succeeded,
                        summary.Skipped,
                        summary.Failed,
                        summary.Canceled,
                        FormatBytes(summary.BytesWritten),
                        duration) +
                    (_localizer.IsChinese
                        ? $"，tex-limit={summary.SkippedTexLimit}"
                        : $", tex-limit={summary.SkippedTexLimit}"));
            }
        }

        /// <summary><c>--compose-mp4</c> 的合成汇总：一行，成功/跳过/失败/产出。</summary>
        public void Mp4Composition(Mp4CompositionSummary summary)
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));

            lock (_gate)
            {
                ClearLine();

                _out.WriteLine(
                    _localizer.Format(
                        "cli.report.compose",
                        summary.Composed,
                        summary.Skipped,
                        summary.Failed,
                        FormatBytes(summary.BytesWritten)));

                var problem = summary.Results.FirstOrDefault(
                    result => !result.Success && !string.IsNullOrWhiteSpace(result.Reason));

                if (problem != null)
                    _out.WriteLine("  " + _localizer.Format("cli.report.compose.reason", problem.Reason!));

                var note = summary.Results.FirstOrDefault(
                    result => result.Success && !string.IsNullOrWhiteSpace(result.Note));

                if (note != null)
                    _out.WriteLine("  " + _localizer.Format("cli.report.compose.note", note.Note!));

                // P1-3：sounds/ 下不受支持的音频被跳过时给出提示，不再静默丢数据。
                var skippedAudio = summary.Results.FirstOrDefault(
                    result => result.SkippedAudioPaths.Count > 0);

                if (skippedAudio != null)
                    _out.WriteLine("  " + _localizer.Format(
                        "cli.report.compose.audioSkipped",
                        string.Join("、", skippedAudio.SkippedAudioPaths.Select(Path.GetFileName))));
            }
        }

        /// <summary>
        /// 分段计时表（<c>--stats</c>）：阶段名、耗时、次数，按耗时降序。
        /// 文案表里没有对应键，这里按语言直接拼。
        /// </summary>
        public void StageTimings(ExportSummary summary)
        {
            var timings = summary.StageTimings;

            if (timings.Count == 0) return;

            lock (_gate)
            {
                ClearLine();

                _out.WriteLine(_localizer.IsChinese
                    ? "分段耗时（降序）："
                    : "Stage timings (slowest first):");

                foreach (var timing in timings.OrderByDescending(static t => t.Elapsed))
                {
                    var milliseconds = timing.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.CurrentCulture);
                    _out.WriteLine($"  {timing.Name,-14} {milliseconds,10} ms {timing.Count,8}");
                }
            }
        }

        public void Info(string message)
        {
            lock (_gate)
            {
                ClearLine();
                _out.WriteLine(message);
            }
        }

        public void Error(string message)
        {
            lock (_gate)
            {
                ClearLine();
                _out.WriteLine(message);
            }
        }

        private void ClearLine()
        {
            if (!_lineOpen) return;

            _out.Write('\r');
            _out.Write(new string(' ', 100));
            _out.Write('\r');
            _lineOpen = false;
        }

        private static string Truncate(string value, int max)
            => value.Length <= max ? value : "..." + value.Substring(value.Length - (max - 3));

        public static string FormatBytes(long bytes)
        {
            string[] units = {"B", "KiB", "MiB", "GiB", "TiB"};
            double value = bytes;
            var unit = 0;

            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return unit == 0 ? $"{bytes} B" : $"{value:0.0} {units[unit]}";
        }
    }
}
