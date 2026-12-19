// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 解包模式：六档默认选中、勾选/筛选、输出目录与导出选项、暂停/继续/取消。
// 导出仍然只调用 RePKG.Shared 的 ExportQueue，本类没有条目复制循环。
// T7：默认档与「用户是否手动改过」解耦，只有用户操作档位控件才写回 defaultSelection。

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Gui.Services;
using RePKG.Shared.Catalog;
using RePKG.Shared.Diagnostics;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;
using RePKG.Shared.Logging;
using RePKG.Shared.Paths;
using RePKG.Shared.Settings;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class UnpackModeViewModel : PackageModeViewModel
    {
        private readonly SettingsStore _settings;
        private readonly bool _isNewUser;
        private CancellationTokenSource? _exportCancellation;
        private ExportQueue? _queue;
        private bool _suspendSettingsSave = true;
        private bool _defaultSelectionTouchedByUser;
        private readonly List<ExportEntryResult> _preflightFailures = new();
        private int _exportRunSequence;
        private int _activeProgressRunId;

        public UnpackModeViewModel(
            IDialogService dialogs,
            ILocalizer localizer,
            SettingsStore settings,
            bool isNewUser,
            Action<Action> post)
            : base(dialogs, localizer, post)
        {
            _settings = settings ?? SettingsStore.InMemory();
            _isNewUser = isNewUser;

            ConcurrencyMax = Math.Max(1, Environment.ProcessorCount / 2);
            PngCompressionLevels = new[] { 1, 6, 9 };

            var saved = _settings.Load();

            DefaultSelectionOptions = new ObservableCollection<DefaultSelectionOption>();
            BuildDefaultSelectionOptions(isNewUser ? DefaultSelectionMode.Recommended : saved.DefaultSelection);

            IncludeMaterialJson = saved.IncludeMaterialJson;
            TexMaxMegabytes = TexLimits.NormalizeMegabytes(saved.TexMaxEntryMegabytes, TexLimits.GuiMaximumMegabytes);
            PngCompressionLevel = saved.PngCompressionLevel;
            FastMode = saved.FastMode;
            Concurrency = Math.Clamp(saved.Concurrency, 1, ConcurrencyMax);
            EntryConcurrency = Math.Clamp(saved.EntryConcurrency, 1, EntryConcurrencyMax);

            OutputDirectory = saved.RecentDirectories.Count > 0
                ? saved.RecentDirectories[0]
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "RePKG-Enhanced");

            _suspendSettingsSave = false;

            RefreshTexMaxWarning();
            RenderStatus();
        }

        /// <summary>单包内条目并行的硬上限。</summary>
        public const int EntryConcurrencyMax = 4;

        public int ConcurrencyMax { get; }

        public IReadOnlyList<int> PngCompressionLevels { get; }

        public ObservableCollection<DefaultSelectionOption> DefaultSelectionOptions { get; }

        [ObservableProperty]
        private DefaultSelectionOption _selectedDefaultSelection = null!;

        [ObservableProperty]
        private string _outputDirectory = string.Empty;

        [ObservableProperty]
        private bool _overwrite;

        [ObservableProperty]
        private bool _convertTex = true;

        [ObservableProperty]
        private bool _writeTexInfo = true;

        [ObservableProperty]
        private bool _writeManifest = true;

        [ObservableProperty]
        private int _concurrency = 1;

        [ObservableProperty]
        private int _entryConcurrency = 1;

        [ObservableProperty]
        private bool _includeMaterialJson;

        [ObservableProperty]
        private int _texMaxMegabytes = TexLimits.DefaultMegabytes;

        [ObservableProperty]
        private int _pngCompressionLevel = 1;

        [ObservableProperty]
        private bool _fastMode;

        [ObservableProperty]
        private bool _isExporting;

        [ObservableProperty]
        private bool _isPaused;

        [ObservableProperty]
        private double _progressValue;

        [ObservableProperty]
        private string _progressText = string.Empty;

        [ObservableProperty]
        private int _skippedTexLimit;

        [ObservableProperty]
        private bool _hasTexMaxWarning;

        [ObservableProperty]
        private string _texMaxWarningText = string.Empty;

        [ObservableProperty]
        private bool _hasFailedEntries;

        /// <summary>底部导出设置抽屉是否展开（默认收起，低频选项不占主工作区）。</summary>
        [ObservableProperty]
        private bool _isExportTrayOpen;

        public string SelectedSummaryText
        {
            get
            {
                var selected = 0;
                var total = 0;
                foreach (var package in Packages)
                {
                    selected += package.SelectedCount;
                    total += package.Entries.Count;
                }
                return Localizer.Format("gui.unpack.selectedSummary", selected, total);
            }
        }

        public string OptionsSummaryText => Localizer.Format(
            "gui.unpack.optionsSummary", PngCompressionLevel, Concurrency, EntryConcurrency);

        partial void OnIsExportTrayOpenChanged(bool value) => OnPropertyChanged(nameof(TrayChevronText));

        public string TrayChevronText => IsExportTrayOpen ? "▴" : "▾";

        [RelayCommand]
        private void ToggleExportTray() => IsExportTrayOpen = !IsExportTrayOpen;

        public bool ShowErrorSection => HasFailedEntries;

        /// <summary>错误区文本：路径 + 原因，整块可选中复制、可导出。</summary>
        public string IssuesText
        {
            get
            {
                var lines = BuildIssueLines();

                return lines.Count == 0 ? Localizer.Get("gui.error.empty") : string.Join(Environment.NewLine, lines);
            }
        }

        /// <summary>逐条错误（导出也走这里，不再对 IssuesText 做 Split，避免原因里的换行被拆散）。</summary>
        private List<string> BuildIssueLines()
        {
            var lines = new List<string>();

            foreach (var entry in FailedEntries)
            {
                lines.Add(entry.FullPath + "  —  " + (entry.Error ?? string.Empty));

                // 原始报错后面补一行「→ 人话」，原生异常/权限/磁盘满这类最常见。
                var reason = ErrorExplainer.Classify(entry.Error);

                if (reason != null)
                    lines.Add("    → " + Localizer.Get("gui.why." + ErrorExplainer.ToKey(reason.Value)));
            }

            return lines;
        }

        /// <summary>把失败条目交给统一错误窗口；关掉后仍可用状态栏的「查看错误」重开。</summary>
        [RelayCommand]
        private async Task ShowIssuesAsync()
        {
            if (!HasFailedEntries)
                return;

            await ShowErrorDialogAsync().ConfigureAwait(true);
        }

        private async Task ShowErrorDialogAsync()
        {
            var content = ErrorDialogContent.FromDetails(Localizer, IssuesText, ErrorReportWriter.EnsureDirectory());

            await Dialogs.ShowErrorAsync(content).ConfigureAwait(true);
        }

        /// <summary>本次导出失败条目（路径 + 原因）；错误区不自动消失。</summary>
        public ObservableCollection<ExportEntryResult> FailedEntries { get; } = new();

        public bool HasSkippedTexLimit => SkippedTexLimit > 0;

        public string SkippedTexLimitText => Localizer.Format("gui.export.skippedTexLimit", SkippedTexLimit);

        protected override DefaultSelectionMode SelectionMode => SelectedDefaultSelection?.Mode ?? DefaultSelectionMode.All;

        protected override bool IncludeMaterialJsonForSelection => IncludeMaterialJson;

        public void Initialize()
        {
            if (!Directory.Exists(OutputDirectory))
            {
                try
                {
                    Directory.CreateDirectory(OutputDirectory);
                }
                catch (Exception ex)
                {
                    SetStatus("gui.status.outputMissing", ex.Message);
                }
            }
        }

        private void PersistSettings()
        {
            if (_suspendSettingsSave)
                return;

            var settings = _settings.Load().Clone();

            settings.Language = Localizer.Setting;

            // 只有用户亲自改过档位才写回；新用户首启的「推荐」不落盘。
            if (_defaultSelectionTouchedByUser)
                settings.DefaultSelection = SelectedDefaultSelection?.Mode ?? DefaultSelectionMode.All;

            settings.IncludeMaterialJson = IncludeMaterialJson;
            settings.TexMaxEntryMegabytes = TexLimits.NormalizeMegabytes(TexMaxMegabytes, TexLimits.GuiMaximumMegabytes);
            settings.Concurrency = Math.Clamp(Concurrency, 1, ConcurrencyMax);
            settings.EntryConcurrency = Math.Clamp(EntryConcurrency, 1, EntryConcurrencyMax);
            settings.PngCompressionLevel = PngCompressionLevel is 1 or 6 or 9 ? PngCompressionLevel : 1;
            settings.FastMode = FastMode;

            _settings.Save(settings);
        }

        private void BuildDefaultSelectionOptions(DefaultSelectionMode selected)
        {
            DefaultSelectionOptions.Clear();
            DefaultSelectionOptions.Add(new DefaultSelectionOption(Localizer.Get("gui.defaultSelection.all"), DefaultSelectionMode.All));
            DefaultSelectionOptions.Add(new DefaultSelectionOption(Localizer.Get("gui.defaultSelection.media"), DefaultSelectionMode.Media));
            DefaultSelectionOptions.Add(new DefaultSelectionOption(Localizer.Get("gui.defaultSelection.recommended"), DefaultSelectionMode.Recommended));
            DefaultSelectionOptions.Add(new DefaultSelectionOption(Localizer.Get("gui.defaultSelection.text"), DefaultSelectionMode.Text));
            DefaultSelectionOptions.Add(new DefaultSelectionOption(Localizer.Get("gui.defaultSelection.audio"), DefaultSelectionMode.Audio));
            DefaultSelectionOptions.Add(new DefaultSelectionOption(Localizer.Get("gui.defaultSelection.other"), DefaultSelectionMode.Other));
            DefaultSelectionOptions.Add(new DefaultSelectionOption(Localizer.Get("gui.defaultSelection.none"), DefaultSelectionMode.None));

            SelectedDefaultSelection = DefaultSelectionOptions.FirstOrDefault(option => option.Mode == selected)
                                       ?? DefaultSelectionOptions[0];
        }

        partial void OnSelectedDefaultSelectionChanged(DefaultSelectionOption value)
        {
            if (_suspendSettingsSave)
                return;

            _defaultSelectionTouchedByUser = true;
            PersistSettings();
            OnPackagesChanged();
        }

        partial void OnIncludeMaterialJsonChanged(bool value)
        {
            // 勾上就把材质 JSON 一起选上，取消勾选必须反向取消，
            // 否则用户取消后条目仍然是选中状态，导出依旧会带出 JSON。
            SetMaterialJsonEntriesSelected(value);

            PersistSettings();
        }

        partial void OnTexMaxMegabytesChanged(int value)
        {
            RefreshTexMaxWarning();
            PersistSettings();
        }

        partial void OnPngCompressionLevelChanged(int value)
        {
            OnPropertyChanged(nameof(OptionsSummaryText));
            PersistSettings();
        }

        partial void OnConcurrencyChanged(int value)
        {
            OnPropertyChanged(nameof(OptionsSummaryText));
            if (_suspendSettingsSave)
                return;

            PersistSettings();
        }

        partial void OnEntryConcurrencyChanged(int value)
        {
            OnPropertyChanged(nameof(OptionsSummaryText));
            if (_suspendSettingsSave)
                return;

            PersistSettings();
        }

        partial void OnFastModeChanged(bool value)
        {
            if (value)
            {
                ConvertTex = false;
            }

            PersistSettings();
        }

        partial void OnSkippedTexLimitChanged(int value)
        {
            OnPropertyChanged(nameof(HasSkippedTexLimit));
            OnPropertyChanged(nameof(SkippedTexLimitText));
        }

        partial void OnIsExportingChanged(bool value)
        {
            ExportCommand.NotifyCanExecuteChanged();
            PauseCommand.NotifyCanExecuteChanged();
            ResumeCommand.NotifyCanExecuteChanged();
            CancelCommand.NotifyCanExecuteChanged();
        }

        protected override void OnPackagesChanged()
        {
            ExportCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(SelectedSummaryText));
            OnPropertyChanged(nameof(OptionsSummaryText));
        }

        // B4：条目逐个勾选 / 包级三态 / 全选反选都会冒泡到这里，摘要胶囊与导出按钮随之即时刷新。
        protected override void OnSelectionChanged(PackageViewModel package)
        {
            ExportCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(SelectedSummaryText));
        }

        /// <summary>
        /// 「随贴图导出材质 JSON」开关的联动：勾选时把 materials/**/*.json 一并选上，
        /// 取消勾选时把这类条目一并取消，避免开关关掉了、条目却还选着。
        /// </summary>
        private void SetMaterialJsonEntriesSelected(bool selected)
        {
            foreach (var package in Packages)
            {
                // 每个包只做一次批量更新/汇总，不再让每个材质 JSON 条目各触发一次全表重算。
                package.ApplySelectionBatch(package.Entries, entry =>
                {
                    if (EntrySelectionRules.IsMaterialJson(entry.FullPath))
                        entry.IsSelected = selected;
                });
            }

            ExportCommand.NotifyCanExecuteChanged();
        }

        private void RefreshTexMaxWarning()
        {
            var budget = MemoryBudgetMegabytes();

            HasTexMaxWarning = TexMaxMegabytes > budget;
            TexMaxWarningText = Localizer.Format("gui.texLimit.memoryWarning", TexMaxMegabytes, budget);
        }

        private static int MemoryBudgetMegabytes()
        {
            var available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

            if (available <= 0)
                return TexLimits.GuiMaximumMegabytes;

            return (int) Math.Clamp(available / 4 / (1024L * 1024L), 1, TexLimits.GuiMaximumMegabytes);
        }

        public override void RefreshLanguage()
        {
            base.RefreshLanguage();

            BuildDefaultSelectionOptions(SelectedDefaultSelection?.Mode ?? DefaultSelectionMode.All);
            RefreshTexMaxWarning();

            OnPropertyChanged(nameof(SelectedSummaryText));
            OnPropertyChanged(nameof(OptionsSummaryText));
            OnPropertyChanged(nameof(SkippedTexLimitText));
        }

        private bool CanExport() => !IsExporting && Packages.Any(package => package.SelectedCount > 0);

        [RelayCommand(CanExecute = nameof(CanExport))]
        private async Task ExportAsync()
        {
            if (string.IsNullOrWhiteSpace(OutputDirectory))
            {
                SetStatus("gui.status.selectOutput");

                return;
            }

            var targets = Packages.Where(package => package.SelectedCount > 0).ToList();

            if (targets.Count == 0)
                return;

            IsExporting = true;
            IsBusy = true;
            IsPaused = false;
            ProgressValue = 0;
            ProgressText = string.Empty;
            SkippedTexLimit = 0;
            _preflightFailures.Clear();
            FailedEntries.Clear();
            HasFailedEntries = false;
            SetStatus("gui.status.exporting", targets.Count);

            _exportCancellation = new CancellationTokenSource();
            var runId = ++_exportRunSequence;
            _activeProgressRunId = runId;

            var options = new ExportOptions
            {
                OutputDirectory = OutputDirectory,
                Overwrite = Overwrite,
                Concurrency = Math.Clamp(Concurrency, 1, ConcurrencyMax),
                EntryConcurrency = Math.Clamp(EntryConcurrency, 1, EntryConcurrencyMax),
                QueueCapacity = 16,
                WriteLog = true,
                WriteTexInfo = WriteTexInfo,
                WriteManifest = WriteManifest,
                RollbackOnCancel = false,
                FlushWritesToDisk = false,
                PngCompressionLevel = PngCompressionLevel,
                CollectStats = true,
                FastMode = FastMode
            };

            options.SetTexMaxMegabytes(TexMaxMegabytes, TexLimits.GuiMaximumMegabytes);

            IEntryConverter? converter = ConvertTex && !FastMode ? new TexEntryConverter() : null;

            try
            {
                var queue = new ExportQueue(options, NullExportLog.Instance, converter);
                _queue = queue;

                // B7：实时回调只负责“进行中”的展示；最终失败明细/进度/文案由 CompleteAsync 后在 UI 线程同步结算。
                // 每次导出带 runId，结算后清空 _activeProgressRunId，迟到的 Post 回调自动失效，不会覆盖完成态。
                queue.ProgressChanged += progress => Post(() =>
                {
                    if (_activeProgressRunId == runId && IsExporting)
                        ApplyProgress(progress);
                });
                queue.JobCompleted += result => Post(() =>
                {
                    if (_activeProgressRunId == runId && IsExporting)
                        ApplyJobResult(result);
                });

                ExportCommand.NotifyCanExecuteChanged();

                // 先把所有包都塞进队列，再统一等待：逐个 await 会让 GUI 实际串行导出。
                var jobs = new List<Task<ExportJobResult>>(targets.Count);

                // 本次运行里已经占用的目录。两个包标题相同、目录都还不存在时，
                // 规划器会双双给出同一个路径——必须在这里就落盘占位，后一个才会看到并加序号。
                var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var package in targets)
                {
                    var selected = new HashSet<string>(
                        package.SelectedEntries().Select(entry => entry.FullPath),
                        StringComparer.Ordinal);

                    var preferredName = package.Title ?? package.Name;

                    // B5：标题来自不可信 pkg。冲突判断、弹窗与覆盖赋值统一使用经 SafePath 净化的规划路径，
                    // 不再直接 Path.Combine(OutputDirectory, preferredName)，否则 ..\..\ 或保留设备名会逃逸/中断。
                    var resolvedBase = PackageOutputPlanner.ResolvePackageBaseDirectory(
                        package.Path, OutputDirectory, preferredName);
                    var packageOutput = PackageOutputPlanner.ResolvePackageDirectory(
                        package.Path,
                        OutputDirectory,
                        preferredName,
                        PackageDirectoryMode.Auto,
                        out var reusedExisting);

                    // 同一次运行内部撞名，直接换一个空目录，不再弹窗打扰：
                    // 用户一次放进来两个包，本来就不可能想让它俩写进同一个文件夹。
                    if (reserved.Contains(packageOutput))
                    {
                        packageOutput = PackageOutputPlanner.ResolvePackageDirectory(
                            package.Path,
                            OutputDirectory,
                            preferredName,
                            PackageDirectoryMode.Suffix,
                            out _);
                    }

                    // 验收矩阵第 6 行要求导出前有预检提示：同名目录已存在且不是同一个包时先问用户。
                    // 但「本次运行刚占下的目录」不算冲突，那是我们自己的占位。
                    if (!reusedExisting && Directory.Exists(resolvedBase) && !reserved.Contains(resolvedBase))
                    {
                        var displayName = Path.GetFileName(Path.TrimEndingDirectorySeparator(resolvedBase));
                        var choice = await Dialogs.ResolvePackageConflictAsync(displayName, resolvedBase);

                        if (choice == PackageConflictChoice.Cancel)
                        {
                            _preflightFailures.Add(new ExportEntryResult(
                                package.Path,
                                null,
                                0,
                                ExportStatus.Skipped,
                                Localizer.Format("gui.unpack.conflict.title", displayName)));

                            continue;
                        }

                        if (choice == PackageConflictChoice.Overwrite)
                        {
                            // 覆盖也只能覆盖「本来就在盘上的」目录，不能顶掉同批次另一个包刚占的目录。
                            packageOutput = reserved.Contains(resolvedBase)
                                ? PackageOutputPlanner.ResolvePackageDirectory(
                                    package.Path,
                                    OutputDirectory,
                                    preferredName,
                                    PackageDirectoryMode.Suffix,
                                    out _)
                                : resolvedBase;
                        }
                    }

                    // 先把目录建出来，再记入本次运行的占位表。
                    Directory.CreateDirectory(packageOutput);
                    reserved.Add(packageOutput);

                    // 指纹落在实际使用的目录里，下次解同一个包时规划器才能直接复用。
                    PackageOutputPlanner.WriteFingerprint(package.Path, packageOutput);

                    jobs.Add(queue.EnqueueAsync(
                        package.Path,
                        packageOutput,
                        jobLogPath: null,
                        entrySelector: entry => selected.Contains(entry.FullPath),
                        cancellationToken: _exportCancellation.Token));
                }

                var jobResults = await Task.WhenAll(jobs);

                var summary = await queue.CompleteAsync();
                _activeProgressRunId = 0;

                if (summary.Canceled > 0)
                    SetStatus("gui.status.canceled", summary.Succeeded, summary.Skipped, summary.Failed, summary.Canceled);
                else if (summary.IsSuccess)
                    SetStatus("gui.status.exportDone", summary.Succeeded, ByteSize.Format(summary.BytesWritten), summary.Duration.TotalSeconds);
                else
                    SetStatus("gui.status.exportDoneWithFailures", summary.Succeeded, summary.Skipped, summary.Failed, ByteSize.Format(summary.BytesWritten), summary.Duration.TotalSeconds);

                SkippedTexLimit = summary.SkippedTexLimit;

                // 直接从每个 job 的最终返回值汇总失败明细（另有预检阶段被用户取消的包），
                // 不依赖可能尚未入队的 JobCompleted Post 回调；多包并发/取消时明细也完整。
                var finalFailures = new List<ExportEntryResult>(_preflightFailures);
                foreach (var jobResult in jobResults)
                    finalFailures.AddRange(jobResult.FailedEntries);

                ApplyFailedEntries(finalFailures);

                // 有失败条目就统一弹一次错误窗口；状态栏仍保留「查看错误」可重开。
                if (HasFailedEntries)
                    await ShowErrorDialogAsync().ConfigureAwait(true);

                if (summary.Failed > 0)
                    ProgressText = Localizer.Format("gui.status.exportFailedHint", summary.Failed);
                else
                    ProgressText = StatusText;

                ProgressValue = 100;
            }
            catch (OperationCanceledException)
            {
                SetStatus("gui.status.canceledPlain");
            }
            catch (Exception ex)
            {
                SetStatus("gui.status.exportFailed", ex.Message);

                // 不再往 errors/ 写 .log：把失败本身变成一条可见条目，原因交给统一的错误区。
                ApplyFailedEntries(new[]
                {
                    new ExportEntryResult(OutputDirectory, null, 0, ExportStatus.Failed, ex.Message)
                });

                await ShowErrorDialogAsync().ConfigureAwait(true);
            }
            finally
            {
                if (_activeProgressRunId == runId)
                    _activeProgressRunId = 0;

                if (_queue != null)
                {
                    await _queue.DisposeAsync();
                    _queue = null;
                }

                _exportCancellation?.Dispose();
                _exportCancellation = null;

                IsExporting = false;
                IsBusy = false;
                IsPaused = false;
                ExportCommand.NotifyCanExecuteChanged();
            }
        }

        private void ApplyFailedEntries(IReadOnlyList<ExportEntryResult> results)
        {
            FailedEntries.Clear();

            foreach (var result in results)
                FailedEntries.Add(result);

            HasFailedEntries = FailedEntries.Count > 0;

            OnPropertyChanged(nameof(ShowErrorSection));
            OnPropertyChanged(nameof(IssuesText));
        }

        private void ApplyProgress(ExportProgress progress)
        {
            if (progress.PackagesTotal <= 0)
            {
                ProgressText = Localizer.Get("gui.progress.preparing");
                ProgressValue = 0;

                return;
            }

            if (FastMode)
            {
                ProgressText = Localizer.Format("gui.progress.fastMode",
                    Math.Min(progress.PackagesDone + 1, progress.PackagesTotal),
                    progress.PackagesTotal);

                ProgressValue = progress.PackagesDone * 100.0 / progress.PackagesTotal;

                return;
            }

            var current = progress.CurrentEntry ?? Localizer.Get("gui.progress.preparing");

            ProgressText = Localizer.Format("gui.progress.package",
                Math.Min(progress.PackagesDone + 1, progress.PackagesTotal),
                progress.PackagesTotal,
                current);

            ProgressValue = (progress.PackagesDone + progress.EntryFraction) * 100.0 / progress.PackagesTotal;
        }

        private void ApplyJobResult(ExportJobResult result)
        {
            var name = Path.GetFileName(result.PackagePath);

            ProgressText = Localizer.Format("gui.progress.job", name, result.Succeeded, result.Skipped, result.Failed);
        }

        [RelayCommand(CanExecute = nameof(IsExporting))]
        private void Pause()
        {
            _queue?.Control.Pause();
            IsPaused = true;
            SetStatus("gui.status.paused");
        }

        [RelayCommand(CanExecute = nameof(IsExporting))]
        private void Resume()
        {
            _queue?.Control.Resume();
            IsPaused = false;
            SetStatus("gui.status.resumed");
        }

        [RelayCommand(CanExecute = nameof(IsExporting))]
        private void Cancel()
        {
            _queue?.Control.Cancel();
            SetStatus("gui.status.canceling");
        }

        [RelayCommand]
        private async Task ChooseOutputAsync()
        {
            var folder = await Dialogs.PickFolderAsync(Localizer.Get("gui.dialog.pickOutputFolder"));

            if (folder != null)
            {
                OutputDirectory = folder;
                SetStatus("gui.status.outputSet", folder);
            }
        }

        [RelayCommand]
        private void RevealOutput()
        {
            if (Directory.Exists(OutputDirectory))
                Dialogs.RevealInFileManager(OutputDirectory);
            else
                SetStatus("gui.status.outputNotCreated");
        }

        public override void Dispose()
        {
            _exportCancellation?.Cancel();
            _exportCancellation?.Dispose();
            _exportCancellation = null;

            PersistSettings();
            base.Dispose();
        }
    }
}
