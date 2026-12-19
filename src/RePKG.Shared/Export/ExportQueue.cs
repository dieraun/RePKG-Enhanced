using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using RePKG.Application.Package;
using RePKG.Shared.Catalog;
using RePKG.Core.Package;
using RePKG.Shared.IO;
using RePKG.Shared.Logging;
using RePKG.Shared.Paths;

namespace RePKG.Shared.Export
{
    /// <summary>
    /// 唯一的导出队列。CLI 与 GUI 都只能通过它导出——这是"禁止入口层各写一套循环"的落点。
    ///
    /// 约束（对应规格 §四）：
    /// <list type="bullet">
    /// <item>有界队列：<see cref="ExportOptions.QueueCapacity"/>，满则 <see cref="EnqueueAsync"/> 等待</item>
    /// <item>有限并发：默认 1，任一时刻每个 worker 只持有一个 pkg 句柄</item>
    /// <item>条目级失败隔离：单条失败记日志并继续，最后汇总到 <see cref="ExportJobResult"/></item>
    /// <item>暂停/取消在条目边界生效；取消时清理当前临时文件，已完成条目默认保留</item>
    /// <item>所有条目都经 <see cref="EntryExtractor"/> 分块复制，不整条载入内存</item>
    /// </list>
    /// </summary>
    public sealed class ExportQueue : IAsyncDisposable
    {
        private readonly ExportOptions _options;
        private readonly PackageEntryFilter _filter;
        private readonly IExportLog _log;
        private readonly IEntryConverter? _converter;
        private readonly ExportMetrics? _metrics;
        private readonly Channel<WorkItem> _channel;
        private readonly List<Task> _workers = new List<Task>();
        private readonly ConcurrentBag<ExportJobResult> _results = new ConcurrentBag<ExportJobResult>();
        private readonly ConcurrentDictionary<string, JsonlExportLog> _sharedLogs =
            new ConcurrentDictionary<string, JsonlExportLog>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        private readonly object _startGate = new object();
        private readonly object _progressGate = new object();

        // 已入队但还没被 worker 取走的任务：取消/关闭时必须逐个结算，否则 EnqueueAsync 会永远挂着。
        private readonly ConcurrentDictionary<WorkItem, byte> _pending = new ConcurrentDictionary<WorkItem, byte>();

        private int _started;
        private int _completed;
        private int _packagesEnqueued;
        private long _bytesWrittenTotal;
        private long _runStartedTicks;
        private long _runFinishedTicks;
        private bool _disposed;

        public ExportQueue(ExportOptions options, IExportLog? log = null, IEntryConverter? converter = null)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _options.Validate();

            _filter = new PackageEntryFilter(_options.OnlyExtensions, _options.IgnoreExtensions);
            _log = log ?? NullExportLog.Instance;
            _converter = converter;
            _metrics = _options.CollectStats ? _options.Metrics ?? new ExportMetrics() : null;
            if (_metrics != null) _options.Metrics = _metrics;
            Control = new ExportControl();

            _channel = Channel.CreateBounded<WorkItem>(new BoundedChannelOptions(_options.QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = false,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });
        }

        public ExportControl Control { get; }

        /// <summary>本次运行实际生效的条目并发（含 <see cref="ExportOptions.EffectiveEntryConcurrency"/> 注入与 CPU 核数自动回退）。</summary>
        public int EffectiveEntryConcurrency => ResolveEntryConcurrency();

        public ExportQueueState State
        {
            get
            {
                if (Control.IsCancellationRequested) return ExportQueueState.Canceling;
                if (Control.IsPaused) return ExportQueueState.Paused;
                if (Volatile.Read(ref _started) == 0) return ExportQueueState.Idle;
                if (_channel.Reader.Completion.IsCompleted && Volatile.Read(ref _completed) > 0) return ExportQueueState.Completed;
                return ExportQueueState.Running;
            }
        }

        /// <summary>每处理完一个条目边界或每 16 MiB 触发一次（高频，调用方需自行节流渲染）。</summary>
        public event Action<ExportProgress>? ProgressChanged;

        /// <summary>单个 pkg 完成时触发（失败也会触发）。</summary>
        public event Action<ExportJobResult>? JobCompleted;

        /// <summary>
        /// 入队一个 pkg。队列满时等待；取消时返回已取消的 job 结果而不是抛异常。
        /// </summary>
        /// <param name="packagePath">pkg 绝对/相对路径。</param>
        /// <param name="outputDirectoryOverride">可选：覆盖 <see cref="ExportOptions.OutputDirectory"/>。</param>
        /// <param name="jobLogPath">可选：本次导出单独写一份 JSONL 日志。</param>
        /// <param name="entrySelector">可选：逐条目筛选（GUI 的勾选状态）；null 表示只按扩展名过滤。</param>
        /// <param name="cancellationToken">入队等待的取消令牌（不影响已入队任务）。</param>
        public async Task<ExportJobResult> EnqueueAsync(
            string packagePath,
            string? outputDirectoryOverride = null,
            string? jobLogPath = null,
            Func<PackageEntry, bool>? entrySelector = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(packagePath))
                throw new ArgumentException("pkg 路径为空", nameof(packagePath));

            EnsureStarted();

            var completion = new TaskCompletionSource<ExportJobResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var item = new WorkItem(Path.GetFullPath(packagePath), outputDirectoryOverride, jobLogPath, entrySelector, completion);

            Interlocked.Increment(ref _packagesEnqueued);
            _pending[item] = 0;

            try
            {
                await _channel.Writer.WriteAsync(item, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _pending.TryRemove(item, out _);
                // B15：从未被 channel 接受的任务不能留在“包总数”里，否则进度条/文案的分母会偏大。
                Interlocked.Decrement(ref _packagesEnqueued);

                var canceled = CreateCanceledResult(item, "任务在入队前被取消");
                completion.TrySetResult(canceled);
                return canceled;
            }
            catch (ChannelClosedException)
            {
                Interlocked.Decrement(ref _packagesEnqueued);

                // 关闭与结算可能同时发生：若结算方已经接管，就等它的取消结果，避免同一个任务被记两次。
                if (!_pending.TryRemove(item, out _))
                {
                    try
                    {
                        return await completion.Task.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return CreateCanceledResult(item, "队列已关闭，任务未被接受");
                    }
                }

                return CreateCanceledResult(item, "队列已关闭，任务未被接受");
            }

            try
            {
                return await completion.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 取消时统一返回"已取消"的 job 结果：调用方（CLI/GUI）不用把 await 包在 try 里。
                return CreateCanceledResult(item, "已取消（队列未处理）");
            }
        }

        /// <summary>批量入队并等待全部完成（顺序无关）。</summary>
        public async Task<IReadOnlyList<ExportJobResult>> EnqueueManyAsync(
            IEnumerable<string> packagePaths,
            string? outputDirectoryOverride = null,
            Func<PackageEntry, bool>? entrySelector = null,
            CancellationToken cancellationToken = default)
        {
            var tasks = new List<Task<ExportJobResult>>();

            foreach (var path in packagePaths)
                tasks.Add(EnqueueAsync(path, outputDirectoryOverride, null, entrySelector, cancellationToken));

            return await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        /// <summary>关闭入队口并等待所有已入队任务完成，返回汇总。</summary>
        public async Task<ExportSummary> CompleteAsync()
        {
            _channel.Writer.TryComplete();

            if (Volatile.Read(ref _started) != 0)
            {
                Task[] snapshot;

                lock (_startGate)
                {
                    snapshot = _workers.ToArray();
                }

                await Task.WhenAll(snapshot).ConfigureAwait(false);
            }

            MarkFinished();
            SettleUnprocessed();
            return BuildSummary();
        }

        /// <summary>请求取消，并等待当前条目收尾，同时结算所有排队中的任务。</summary>
        public async Task CancelAsync()
        {
            Control.Cancel();
            _channel.Writer.TryComplete();

            Task[] snapshot;

            lock (_startGate)
            {
                snapshot = _workers.ToArray();
            }

            if (snapshot.Length == 0)
            {
                SettleUnprocessed();
                return;
            }

            try
            {
                await Task.WhenAll(snapshot).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            MarkFinished();
            SettleUnprocessed();
        }

        public ExportSummary BuildSummary()
        {
            var packages = _results.Count;
            var succeeded = 0;
            var skipped = 0;
            var failed = 0;
            var canceled = 0;
            var skippedTexLimit = 0;
            var bytes = 0L;

            foreach (var result in _results)
            {
                succeeded += result.Succeeded;
                skipped += result.Skipped;
                failed += result.Failed + (result.FatalError != null ? 1 : 0);
                canceled += result.Canceled;
                skippedTexLimit += result.SkippedTexLimit;
                bytes += result.BytesWritten;
            }

            // B9：汇总耗时必须是整个队列的实际墙钟时间（并发/串行都可比），不是最慢单包耗时。
            return new ExportSummary(
                packages, succeeded, skipped, failed, canceled, bytes, GetElapsedDuration(),
                skippedTexLimit, _metrics?.Snapshot());
        }

        private void EnsureStarted()
        {
            if (Volatile.Read(ref _started) != 0) return;

            lock (_startGate)
            {
                if (Volatile.Read(ref _started) != 0) return;

                var concurrency = Math.Max(1, _options.Concurrency);
                Interlocked.CompareExchange(ref _runStartedTicks, System.Diagnostics.Stopwatch.GetTimestamp(), 0);

                for (var i = 0; i < concurrency; i++)
                {
                    var worker = Task.Run(RunWorkerAsync);
                    _workers.Add(worker);
                }

                Volatile.Write(ref _started, 1);
            }
        }

        private async Task RunWorkerAsync()
        {
            try
            {
                while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
                {
                    while (_channel.Reader.TryRead(out var item))
                    {
                        ExportJobResult result;

                        try
                        {
                            result = await ProcessJobAsync(item).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            result = CreateCanceledResult(item, "已取消");
                        }
                        catch (Exception ex)
                        {
                            // 单个 job 的意外异常只影响它自己，worker 继续处理后面的包。
                            _log.Error("queue.job-failed", item.PackagePath, message: Describe(ex));
                            result = new ExportJobResult(
                                item.PackagePath,
                                item.OutputDirectoryOverride ?? _options.OutputDirectory,
                                0, 0, 0, 0, 0, TimeSpan.Zero,
                                Describe(ex),
                                null);
                        }

                        CompleteItem(item, result);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                // WaitToReadAsync 本身异常（例如 channel 被释放）：记录后退出，剩余任务由 CompleteAsync/CancelAsync 结算。
                _log.Error("queue.worker-failed", message: Describe(ex));
            }
        }

        /// <summary>把完成结果交给等待方，再通知订阅者；订阅者抛异常不得杀死 worker。</summary>
        private void CompleteItem(WorkItem item, ExportJobResult result)
        {
            _pending.TryRemove(item, out _);
            Interlocked.Increment(ref _completed);
            _results.Add(result);

            // 先唤醒等待方，再触发 UI/日志回调：回调里再 await 队列也不会自我死锁。
            item.Completion.TrySetResult(result);

            var handler = JobCompleted;
            if (handler == null) return;

            try
            {
                handler(result);
            }
            catch (Exception ex)
            {
                _log.Warn("queue.job-completed-failed", item.PackagePath, message: Describe(ex));
            }
        }

        /// <summary>取消/关闭后结算所有没被 worker 取走的任务；全部以取消结果返回，绝不留下未完成的 Task。</summary>
        private void SettleUnprocessed()
        {
            while (_channel.Reader.TryRead(out var item))
            {
                SettleItem(item);
            }

            foreach (var item in _pending.Keys)
            {
                SettleItem(item);
            }
        }

        private void SettleItem(WorkItem item)
        {
            if (!_pending.TryRemove(item, out _)) return;

            item.Completion.TrySetCanceled();
            _results.Add(CreateCanceledResult(item, "已取消（队列未处理）"));
            Interlocked.Increment(ref _completed);
        }

        private ExportJobResult CreateCanceledResult(WorkItem item, string reason)
        {
            return new ExportJobResult(
                item.PackagePath,
                item.OutputDirectoryOverride ?? _options.OutputDirectory,
                0, 0, 0, 1, 0, TimeSpan.Zero,
                reason,
                null);
        }

        private async Task<ExportJobResult> ProcessJobAsync(WorkItem item)
        {
            var started = DateTime.UtcNow;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var outputDirectory = Path.GetFullPath(item.OutputDirectoryOverride ?? _options.OutputDirectory);

            var succeeded = 0;
            var skipped = 0;
            var skippedTexLimit = 0;
            var failed = 0;
            var canceled = 0;
            var bytesWritten = 0L;
            var failedEntries = new List<ExportEntryResult>();

            if (_metrics != null)
                _metrics.Add(ConversionStage.QueueWait, System.Diagnostics.Stopwatch.GetElapsedTime(item.EnqueuedTicks));
            var writtenFiles = new List<string>();

            JsonlExportLog? jobLog = null;
            var jobLogOwned = false;

            try
            {
                jobLog = CreateJobLog(item, outputDirectory, out jobLogOwned);

                Directory.CreateDirectory(outputDirectory);

                _log.Info("package.start", item.PackagePath, message: outputDirectory);
                jobLog?.Info("package.start", item.PackagePath, message: outputDirectory);

                var stageWatch = System.Diagnostics.Stopwatch.StartNew();
                using var source = PackageFileSource.Open(item.PackagePath);
                _metrics?.Measure(ConversionStage.PackageOpen, stageWatch);
                stageWatch.Restart();

                var plannedEntries = new List<(PackageEntry Entry, string Target)>();
                var collisions = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

                foreach (var entry in source.Entries)
                {
                    if (!_filter.Matches(entry))
                        continue;

                    // 默认选中规则（media/none）在 Shared 层统一生效，CLI 与 GUI 共用同一份判定
                    if (_options.DefaultSelection != RePKG.Shared.Catalog.DefaultSelectionMode.All &&
                        !RePKG.Shared.Catalog.EntrySelectionRules.IsSelectedByDefault(
                            entry.FullPath, _options.DefaultSelection, _options.IncludeMaterialJson))
                        continue;

                    // GUI 的逐条目勾选：选中集合随 job 一起进来，避免队列知道任何 UI 概念
                    var selector = item.EntrySelector;
                    if (selector != null && !selector(entry))
                        continue;

                    var relative = _options.SingleDirectory
                        ? FileNameSanitizer.Flatten(entry.FullPath)
                        : entry.FullPath;

                    if (!SafePath.TryResolve(outputDirectory, relative, out var target, out var pathError))
                    {
                        skipped++;
                        _log.Warn("entry.unsafe-path", item.PackagePath, entry.FullPath, pathError);
                        jobLog?.Warn("entry.unsafe-path", item.PackagePath, entry.FullPath, pathError);
                        continue;
                    }

                    if (_options.SingleDirectory && !collisions.Add(target))
                    {
                        skipped++;
                        _log.Warn("entry.name-collision", item.PackagePath, entry.FullPath, "压平后与其他条目同名，已跳过");
                        jobLog?.Warn("entry.name-collision", item.PackagePath, entry.FullPath, "压平后与其他条目同名，已跳过");
                        continue;
                    }

                    plannedEntries.Add((entry, target));
                }

                // O2：在计划阶段就算出每条可能写出的目标集合，同一目标（含 TEX 的图片/JSON 派生目标）共用一把锁。
                var targets = BuildTargetPlan(plannedEntries);

                _metrics?.Measure(ConversionStage.PackageIndex, stageWatch);

                var total = targets.Count;
                var done = 0;
                var canceledRest = false;
                var entryConcurrency = ResolveEntryConcurrency();
                var byteBudget = (int)Math.Min(int.MaxValue, _options.EntryConcurrencyByteLimit);
                WeightedByteGate? byteGate = null;

                if (entryConcurrency > 1 && byteBudget > 0)
                {
                    // 在途字节闸门：并发条目按原始长度预占额度，避免同时解多个大 TEX 把内存打爆。
                    // 注意：SemaphoreSlim.WaitAsync(int, CancellationToken) 的第一个参数是超时毫秒而不是扣减额度，
                    // 因此这里使用按字节权重的异步闸门，保证 Acquire(cost) / Release(cost) 严格配对。
                    byteGate = new WeightedByteGate(byteBudget);
                }

                try
                {
                    if (entryConcurrency <= 1 || total <= 1)
                    {
                        foreach (var (entry, target, targetLocks) in targets)
                        {
                            if (canceledRest)
                            {
                                canceled++;
                                continue;
                            }

                            Action<long>? copyProgress = _options.FastMode
                                ? null
                                : copied => ReportProgress(item, entry.FullPath, copied, entry.Length, done, total, bytesWritten + copied);

                            var outcome = await ProcessEntryAsync(
                                source, item, jobLog, entry, target, targetLocks, copyProgress, byteGate, byteBudget).ConfigureAwait(false);

                            ApplyOutcome(
                                outcome, target, ref succeeded, ref skipped, ref skippedTexLimit, ref failed, ref canceled,
                                ref canceledRest, ref bytesWritten, writtenFiles, failedEntries);

                            done++;

                            if (_options.FastMode)
                                ReportProgress(item, null, outcome.Bytes, entry.Length, done, total, bytesWritten);
                            else
                                ReportProgress(item, entry.FullPath, outcome.Bytes, entry.Length, done, total, bytesWritten);
                        }
                    }
                    else
                    {
                        var stateGate = new object();

                        // 用 Parallel.ForEachAsync 只限制调度；取消统一落成 Canceled 结果，不向外抛。
                        await Parallel.ForEachAsync(targets, new ParallelOptions { MaxDegreeOfParallelism = entryConcurrency }, async (pair, _) =>
                        {
                            if (Volatile.Read(ref canceledRest))
                            {
                                lock (stateGate) canceled++;
                                return;
                            }

                            var entry = pair.Entry;
                            var target = pair.Target;
                            Action<long>? copyProgress = _options.FastMode
                                ? null
                                : copied =>
                                {
                                    int doneSnapshot;
                                    long bytesSnapshot;

                                    lock (stateGate)
                                    {
                                        doneSnapshot = done;
                                        bytesSnapshot = bytesWritten;
                                    }

                                    ReportProgress(item, entry.FullPath, copied, entry.Length, doneSnapshot, total, bytesSnapshot + copied);
                                };

                            var outcome = await ProcessEntryAsync(
                                source, item, jobLog, entry, target, pair.Locks, copyProgress, byteGate, byteBudget).ConfigureAwait(false);

                            int completedSnapshot;
                            long writtenSnapshot;

                            lock (stateGate)
                            {
                                ApplyOutcome(
                                    outcome, target, ref succeeded, ref skipped, ref skippedTexLimit, ref failed, ref canceled,
                                    ref canceledRest, ref bytesWritten, writtenFiles, failedEntries);

                                done++;
                                completedSnapshot = done;
                                writtenSnapshot = bytesWritten;
                            }

                            if (_options.FastMode)
                                ReportProgress(item, null, outcome.Bytes, entry.Length, completedSnapshot, total, writtenSnapshot);
                            else
                                ReportProgress(item, entry.FullPath, outcome.Bytes, entry.Length, completedSnapshot, total, writtenSnapshot);
                        }).ConfigureAwait(false);
                    }
                }
                finally
                {
                    var disposed = new HashSet<SemaphoreSlim>();
                    foreach (var planned in targets)
                    foreach (var targetGate in planned.Locks)
                    {
                        if (disposed.Add(targetGate))
                            targetGate.Dispose();
                    }
                }

                if (canceledRest && _options.RollbackOnCancel)
                {
                    foreach (var file in writtenFiles)
                    {
                        try
                        {
                            File.Delete(file);
                        }
                        catch (IOException)
                        {
                        }
                        catch (UnauthorizedAccessException)
                        {
                        }
                    }

                    bytesWritten = 0;
                }

                stopwatch.Stop();

                if (_options.WriteManifest)
                    WriteManifest(source, item, outputDirectory, jobLog);

                var result = new ExportJobResult(
                    item.PackagePath,
                    outputDirectory,
                    succeeded,
                    skipped,
                    failed,
                    canceled,
                    bytesWritten,
                    stopwatch.Elapsed,
                    null,
                    jobLog?.FilePath,
                    skippedTexLimit,
                    failedEntries);

                var summaryLine = $"ok={succeeded} skipped={skipped} tex-limit={skippedTexLimit} failed={failed} canceled={canceled}";
                _log.Info("package.done", item.PackagePath, message: summaryLine);
                jobLog?.Info("package.done", item.PackagePath, message: summaryLine);

                Interlocked.Add(ref _bytesWrittenTotal, bytesWritten);
                return result;
            }
            catch (OperationCanceledException)
            {
                stopwatch.Stop();
                return new ExportJobResult(item.PackagePath, outputDirectory, succeeded, skipped, failed, canceled + 1, bytesWritten,
                    stopwatch.Elapsed, "已取消", jobLog?.FilePath);
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                var reason = Describe(ex);

                _log.Error("package.failed", item.PackagePath, message: reason);
                jobLog?.Error("package.failed", item.PackagePath, message: reason);

                return new ExportJobResult(item.PackagePath, outputDirectory, succeeded, skipped, failed, canceled, bytesWritten,
                    stopwatch.Elapsed, reason, jobLog?.FilePath, 0, failedEntries);
            }
            finally
            {
                if (jobLogOwned) jobLog?.Dispose();
                _ = started;
            }
        }

        private int ResolveEntryConcurrency()
        {
            // 可注入的生效值让少核 CI 也能真正跑进并发字节门；未注入时保持原核数策略不变。
            if (_options.EffectiveEntryConcurrency is int forced)
                return Math.Clamp(forced, 1, 4);

            if (_options.EntryConcurrency <= 1) return 1;
            if (Environment.ProcessorCount < 4) return 1;
            return Math.Min(_options.EntryConcurrency, 4);
        }

        private TimeSpan GetElapsedDuration()
        {
            var started = Volatile.Read(ref _runStartedTicks);
            if (started == 0)
                return TimeSpan.Zero;

            var finished = Volatile.Read(ref _runFinishedTicks);
            var end = finished != 0 ? finished : System.Diagnostics.Stopwatch.GetTimestamp();
            return System.Diagnostics.Stopwatch.GetElapsedTime(started, end);
        }

        private void MarkFinished()
        {
            if (Volatile.Read(ref _runStartedTicks) == 0)
                return;

            Interlocked.CompareExchange(ref _runFinishedTicks, System.Diagnostics.Stopwatch.GetTimestamp(), 0);
        }

        private List<(PackageEntry Entry, string Target, SemaphoreSlim[] Locks)> BuildTargetPlan(
            IReadOnlyList<(PackageEntry Entry, string Target)> entries)
        {
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var gateTable = new Dictionary<string, SemaphoreSlim>(comparer);
            var plan = new List<(PackageEntry Entry, string Target, SemaphoreSlim[] Locks)>(entries.Count);

            foreach (var (entry, target) in entries)
            {
                IEnumerable<string> outputs;

                if (_converter != null && _converter is IEntryOutputPlanner planner && _converter.CanConvert(entry))
                    outputs = planner.GetPlannedOutputPaths(entry, target, _options);
                else
                    outputs = new[] { target };

                var unique = new HashSet<string>(comparer);
                var ordered = new List<string>();

                foreach (var output in outputs)
                {
                    var full = Path.GetFullPath(output);
                    if (unique.Add(full))
                        ordered.Add(full);
                }

                // 所有条目按相同顺序申请锁，避免一条 TEX 同时等待图片与 JSON 时形成环路。
                ordered.Sort(comparer);
                var gates = new SemaphoreSlim[ordered.Count];

                for (var i = 0; i < ordered.Count; i++)
                {
                    if (!gateTable.TryGetValue(ordered[i], out var gate))
                    {
                        gate = new SemaphoreSlim(1, 1);
                        gateTable[ordered[i]] = gate;
                    }

                    gates[i] = gate;
                }

                plan.Add((entry, target, gates));
            }

            return plan;
        }

        /// <summary>
        /// 处理一个条目。调用方负责汇总计数；这里只做「边界检查 → 字节预算 → 转换/复制 → 结果分类」。
        /// 并发路径由调用方加锁汇总，本方法本身不碰 job 级计数器。
        /// </summary>
        private async Task<EntryOutcome> ProcessEntryAsync(
            PackageFileSource source,
            WorkItem item,
            JsonlExportLog? jobLog,
            PackageEntry entry,
            string target,
            SemaphoreSlim[] targetLocks,
            Action<long>? copyProgress,
            WeightedByteGate? byteGate,
            int byteBudget)
        {
            try
            {
                await Control.WaitIfPausedAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _log.Warn("entry.canceled", item.PackagePath, entry.FullPath, "已取消，临时文件已清理");
                jobLog?.Warn("entry.canceled", item.PackagePath, entry.FullPath, "已取消，临时文件已清理");
                return EntryOutcome.CanceledEntry();
            }

            if (Control.IsCancellationRequested)
            {
                _log.Warn("entry.canceled", item.PackagePath, entry.FullPath, "已取消，临时文件已清理");
                jobLog?.Warn("entry.canceled", item.PackagePath, entry.FullPath, "已取消，临时文件已清理");
                return EntryOutcome.CanceledEntry();
            }

            var convertible = _converter != null && _converter.CanConvert(entry);
            var acquired = false;
            var cost = 0;
            var acquiredLocks = new List<SemaphoreSlim>(targetLocks.Length);

            try
            {
                // 同一目标（含 TEX 派生出的 .png/.json 等）串行：先拿目标锁再检查覆盖，最后才占字节预算。
                foreach (var targetGate in targetLocks)
                {
                    await targetGate.WaitAsync(Control.Token).ConfigureAwait(false);
                    acquiredLocks.Add(targetGate);
                }

                // 需要转换的条目由转换器自己判断目标是否已存在（目标扩展名要到解析 tex 头之后才知道）。
                // 非转换条目也必须在拿到目标锁之后判断，否则并发下会绕过“不覆盖”语义。
                if (!convertible && !_options.Overwrite && File.Exists(target))
                    return EntryOutcome.SkippedEntry();

                if (byteGate != null)
                {
                    cost = (int)Math.Min(Math.Max(1L, entry.Length), Math.Max(1, byteBudget));
                    await byteGate.AcquireAsync(cost, Control.Token).ConfigureAwait(false);
                    acquired = true;
                }

                if (convertible)
                {
                    var conversion = _converter!.Convert(source, entry, target, _options, Control.Token);

                    if (conversion.SkippedByLimit)
                    {
                        var reason = string.IsNullOrWhiteSpace(conversion.Reason)
                            ? "超过单条 TEX 转换上限，已导出原始 .tex"
                            : conversion.Reason!;

                        _log.Warn("entry.skipped-tex-limit", item.PackagePath, entry.FullPath, reason);
                        jobLog?.Warn("entry.skipped-tex-limit", item.PackagePath, entry.FullPath, reason);

                        return EntryOutcome.Limited(conversion.PrimaryPath ?? target, conversion.BytesWritten, reason);
                    }

                    if (conversion.Skipped)
                        return EntryOutcome.SkippedEntry();

                    _log.Info("entry.ok", item.PackagePath, entry.FullPath, conversion.BytesWritten);
                    jobLog?.Info("entry.ok", item.PackagePath, entry.FullPath, conversion.BytesWritten);

                    return EntryOutcome.Ok(conversion.PrimaryPath ?? target, conversion.BytesWritten);
                }

                // 同步回调（不用 Progress<T>）：后者会把回调甩到线程池，既乱序又多分配
                var progress = new ThrottledProgress(copied => copyProgress?.Invoke(copied));

                var writer = AtomicFileWriter.Create(target, flushToDisk: _options.FlushWritesToDisk);
                var copyWatch = System.Diagnostics.Stopwatch.StartNew();
                long entryBytes;

                try
                {
                    entryBytes = EntryExtractor.CopyEntry(
                        source,
                        entry,
                        writer.Stream,
                        _options.CopyBufferSize,
                        progress,
                        Control.Token);

                    _metrics?.Measure(ConversionStage.Copy, copyWatch);
                    copyWatch.Restart();
                    writer.Commit();
                    _metrics?.Measure(ConversionStage.Write, copyWatch);
                }
                finally
                {
                    writer.Dispose();
                }

                _log.Info("entry.ok", item.PackagePath, entry.FullPath, entryBytes);
                jobLog?.Info("entry.ok", item.PackagePath, entry.FullPath, entryBytes);

                return EntryOutcome.Ok(target, entryBytes);
            }
            catch (OperationCanceledException)
            {
                _log.Warn("entry.canceled", item.PackagePath, entry.FullPath, "已取消，临时文件已清理");
                jobLog?.Warn("entry.canceled", item.PackagePath, entry.FullPath, "已取消，临时文件已清理");
                return EntryOutcome.CanceledEntry();
            }
            catch (Exception ex)
            {
                var failure = new ExportEntryResult(entry.FullPath, target, entry.Length, ExportStatus.Failed, Describe(ex));

                _log.Error("entry.failed", item.PackagePath, entry.FullPath, Describe(ex));
                jobLog?.Error("entry.failed", item.PackagePath, entry.FullPath, Describe(ex));

                return EntryOutcome.FailedEntry(failure);
            }
            finally
            {
                if (acquired) byteGate!.Release(cost);

                for (var i = acquiredLocks.Count - 1; i >= 0; i--)
                    acquiredLocks[i].Release();
            }
        }

        private static void ApplyOutcome(
            EntryOutcome outcome,
            string target,
            ref int succeeded,
            ref int skipped,
            ref int skippedTexLimit,
            ref int failed,
            ref int canceled,
            ref bool canceledRest,
            ref long bytesWritten,
            List<string> writtenFiles,
            List<ExportEntryResult> failedEntries)
        {
            switch (outcome.Kind)
            {
                case EntryOutcomeKind.Succeeded:
                    succeeded++;
                    bytesWritten += outcome.Bytes;
                    writtenFiles.Add(outcome.WrittenPath ?? target);
                    break;

                case EntryOutcomeKind.Skipped:
                    skipped++;
                    break;

                case EntryOutcomeKind.SkippedTexLimit:
                    skippedTexLimit++;
                    bytesWritten += outcome.Bytes;
                    writtenFiles.Add(outcome.WrittenPath ?? target);
                    break;

                case EntryOutcomeKind.Canceled:
                    canceled++;
                    canceledRest = true;
                    break;

                case EntryOutcomeKind.Failed:
                    failed++;

                    if (outcome.Failure != null)
                        failedEntries.Add(outcome.Failure);

                    break;
            }
        }

        private enum EntryOutcomeKind
        {
            Succeeded,
            Skipped,
            SkippedTexLimit,
            Canceled,
            Failed
        }

        private readonly struct EntryOutcome
        {
            private EntryOutcome(EntryOutcomeKind kind, long bytes, string? writtenPath, ExportEntryResult? failure, string? reason)
            {
                Kind = kind;
                Bytes = bytes;
                WrittenPath = writtenPath;
                Failure = failure;
                Reason = reason;
            }

            public EntryOutcomeKind Kind { get; }
            public long Bytes { get; }
            public string? WrittenPath { get; }
            public ExportEntryResult? Failure { get; }
            public string? Reason { get; }

            public static EntryOutcome Ok(string writtenPath, long bytes)
                => new EntryOutcome(EntryOutcomeKind.Succeeded, bytes, writtenPath, null, null);

            public static EntryOutcome SkippedEntry()
                => new EntryOutcome(EntryOutcomeKind.Skipped, 0, null, null, null);

            public static EntryOutcome Limited(string writtenPath, long bytes, string? reason)
                => new EntryOutcome(EntryOutcomeKind.SkippedTexLimit, bytes, writtenPath, null, reason);

            public static EntryOutcome CanceledEntry()
                => new EntryOutcome(EntryOutcomeKind.Canceled, 0, null, null, null);

            public static EntryOutcome FailedEntry(ExportEntryResult failure)
                => new EntryOutcome(EntryOutcomeKind.Failed, 0, null, failure, failure.Error);
        }

        /// <summary>
        /// 写资源清单。清单是「包内容的快照」，不是「导出结果」——
        /// 因此写失败只记警告，不把整个 job 判失败。
        /// </summary>
        private void WriteManifest(PackageFileSource source, WorkItem item, string outputDirectory, JsonlExportLog? jobLog)
        {
            var path = Path.Combine(outputDirectory, PackageManifest.FileName);

            try
            {
                var writer = AtomicFileWriter.Create(path);

                try
                {
                    PackageManifest.Write(source, writer.Stream);
                    writer.Commit();
                }
                finally
                {
                    writer.Dispose();
                }

                _log.Info("manifest.written", item.PackagePath, path);
                jobLog?.Info("manifest.written", item.PackagePath, path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _log.Warn("manifest.failed", item.PackagePath, path, Describe(ex));
                jobLog?.Warn("manifest.failed", item.PackagePath, path, Describe(ex));
            }
        }

        private JsonlExportLog? CreateJobLog(WorkItem item, string outputDirectory, out bool owned)        {
            if (!string.IsNullOrWhiteSpace(item.JobLogPath))
            {
                owned = true;
                return new JsonlExportLog(item.JobLogPath!);
            }

            if (!_options.WriteLog)
            {
                owned = false;
                return null;
            }

            // 同一输出目录共享一个日志实例：多个 worker 并发追加也不会因 FileShare 冲突失败
            owned = false;
            var path = Path.GetFullPath(Path.Combine(outputDirectory, _options.LogFileName));

            return _sharedLogs.GetOrAdd(path, static p => new JsonlExportLog(p, append: true));
        }

        private void ReportProgress(WorkItem item, string? entryPath, long done, long total, int entriesDone, int entriesTotal, long bytesSoFar)
        {
            var handler = ProgressChanged;
            if (handler == null) return;

            // 条目并发时进度可能从多个线程同时到达；串行回调避免 GUI 收到乱序快照。
            lock (_progressGate)
            {
                try
                {
                    handler(new ExportProgress(
                        item.PackagePath,
                        entryPath,
                        done,
                        total,
                        entriesDone,
                        entriesTotal,
                        Volatile.Read(ref _completed),
                        Volatile.Read(ref _packagesEnqueued),
                        bytesSoFar));
                }
                catch
                {
                    // 订阅者异常不得影响导出
                }
            }
        }

        private static string Describe(Exception ex)
        {
            var message = ex.Message;
            return ex.GetType().Name + ": " + message;
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;

            _disposed = true;
            Control.Cancel();
            _channel.Writer.TryComplete();

            Task[] snapshot;

            lock (_startGate)
            {
                snapshot = _workers.ToArray();
            }

            if (snapshot.Length > 0)
            {
                try
                {
                    await Task.WhenAll(snapshot).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            MarkFinished();
            SettleUnprocessed();
            Control.Dispose();

            // 按输出目录共享的日志句柄也要在这里关闭，否则日志文件会一直被本进程占用
            foreach (var pair in _sharedLogs) pair.Value.Dispose();
            _sharedLogs.Clear();

            _log.Dispose();
        }

        /// <summary>
        /// 按权重的异步字节闸门：一次获取整个 <paramref name="cost"/> 的额度，释放同一额度。
        /// 额度不足时等待释放信号并重新检查（可能被其它等待者先取得），取消只影响尚未取得额度的等待者。
        /// </summary>
        private sealed class WeightedByteGate
        {
            private readonly object _sync = new object();
            private readonly int _capacity;
            private long _used;
            private TaskCompletionSource<bool>? _available;

            public WeightedByteGate(int capacity)
            {
                if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
                _capacity = capacity;
            }

            public async Task AcquireAsync(int cost, CancellationToken cancellationToken)
            {
                var amount = Math.Clamp(cost, 1, _capacity);
                cancellationToken.ThrowIfCancellationRequested();

                while (true)
                {
                    Task wait;

                    lock (_sync)
                    {
                        if (_used + amount <= _capacity)
                        {
                            _used += amount;
                            return;
                        }

                        _available ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        wait = _available.Task;
                    }

                    await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            /// <summary>归还与 Acquire 相同的额度；唤醒所有等待者重新竞争，不改变尚未取得的额度。</summary>
            public void Release(int cost)
            {
                TaskCompletionSource<bool>? signal;

                lock (_sync)
                {
                    var amount = Math.Clamp(cost, 1, _capacity);
                    _used = Math.Max(0, _used - amount);
                    signal = _available;
                    _available = null;
                }

                signal?.TrySetResult(true);
            }
        }

        /// <summary>把 16 MiB 粒度的回调再抽稀到 8 MiB，且同步执行（不上线程池）。</summary>
        private sealed class ThrottledProgress : IProgress<long>
        {
            private const long Step = 8L * 1024 * 1024;

            private readonly Action<long> _callback;
            private long _last;

            public ThrottledProgress(Action<long> callback) => _callback = callback;

            public void Report(long value)
            {
                if (value - _last < Step) return;
                _last = value;
                _callback(value);
            }
        }

        private sealed class WorkItem
        {
            public WorkItem(string packagePath, string? outputDirectoryOverride, string? jobLogPath,
                Func<PackageEntry, bool>? entrySelector, TaskCompletionSource<ExportJobResult> completion)
            {
                PackagePath = packagePath;
                OutputDirectoryOverride = outputDirectoryOverride;
                JobLogPath = jobLogPath;
                EntrySelector = entrySelector;
                Completion = completion;
            }

            public string PackagePath { get; }
            public string? OutputDirectoryOverride { get; }
            public string? JobLogPath { get; }

            /// <summary>GUI 的逐条目勾选：返回 false 的条目直接不参与本次导出（CLI 传 null）。</summary>
            public Func<PackageEntry, bool>? EntrySelector { get; }

            public TaskCompletionSource<ExportJobResult> Completion { get; }

            public long EnqueuedTicks { get; } = System.Diagnostics.Stopwatch.GetTimestamp();
        }
    }
}
