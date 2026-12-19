// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 转换模式：不读 pkg，也不依赖解包结果。输入列表的顺序就是 PNG 帧顺序；
// 五种动作都调用 ConversionEngine，输出重名覆盖并在结果区记一条说明。

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Application.Texture;
using RePKG.Gui.Services;
using RePKG.Muxing;
using RePKG.Shared.Conversion;
using RePKG.Shared.Diagnostics;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;
using AudioFormats = RePKG.Shared.Export.AudioFormats;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class ConvertModeViewModel : ObservableObject, IDisposable
    {
        private readonly IDialogService _dialogs;
        private readonly SettingsStore _settings;
        private readonly Action<Action> _post;
        private bool _suspendPersist;
        private bool _compatibilityConfirmationPending;
        private CancellationTokenSource? _cancellation;

        public ConvertModeViewModel(
            IDialogService dialogs,
            ILocalizer localizer,
            SettingsStore settings,
            Action<Action> post)
        {
            _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            Localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _settings = settings ?? SettingsStore.InMemory();
            _post = post ?? (action => Avalonia.Threading.Dispatcher.UIThread.Post(action));

            var saved = _settings.Load();
            _suspendPersist = true;
            _outputDirectory = saved.ConversionOutputDirectory ?? string.Empty;
            _qualityIndex = Math.Clamp(saved.ConversionQuality, 0, 8);
            _frameRate = Math.Clamp(saved.ConversionFrameRate, 1, 120);
            _gifDelay = Math.Clamp(saved.ConversionGifDelayMilliseconds, 20, 500);
            _imageHoldMilliseconds = Math.Clamp(saved.ConversionImageHoldMilliseconds, 20, 10000);
            _loopCount = Math.Clamp(saved.ConversionLoopCount, 1, 10);
            _videoEncoder = saved.ConversionVideoEncoder ?? string.Empty;
            _compatibilityMode = saved.ConversionCompatibilityMode;
            _frameFitIndex = AppSettings.NormalizeFrameFitMode(saved.ConversionFrameFitMode) switch
            {
                "crop" => 1,
                "reject" => 2,
                _ => 0
            };
            _suspendPersist = false;

            Items.CollectionChanged += OnItemsChanged;
            _statusText = Localizer.Get("gui.convert.idle");
        }

        public ILocalizer Localizer { get; }

        public ObservableCollection<ConvertItemViewModel> Items { get; } = new();

        public ObservableCollection<string> Issues { get; } = new();

        [ObservableProperty]
        private ConvertItemViewModel? _selectedItem;

        [ObservableProperty]
        private string _outputDirectory = string.Empty;

        /// <summary>0 最低 … 8 最高，与 Mp4EncodeQuality 的数值一致。</summary>
        [ObservableProperty]
        private int _qualityIndex = 4;

        /// <summary>尺寸不一致时的画布策略：0 补边 / 1 裁剪 / 2 报错。</summary>
        [ObservableProperty]
        private int _frameFitIndex;

        [ObservableProperty]
        private int _frameRate = 30;

        [ObservableProperty]
        private int _gifDelay = 100;

        /// <summary>MP4 每帧停留（毫秒，20-10000）。</summary>
        [ObservableProperty]
        private int _imageHoldMilliseconds = 1000;

        /// <summary>MP4 循环次数（1-10）。</summary>
        [ObservableProperty]
        private int _loopCount = 1;

        private string _videoEncoder = string.Empty;

        /// <summary>Windows 播放器兼容模式（默认关；打开前必须二次确认）。</summary>
        [ObservableProperty]
        private bool _compatibilityMode;

        /// <summary>输出格式卡：0=JPG(frames) 1=GIF(frames) 2=MP4(图片帧) 3=MP4(内嵌视频+音频) 4=整目录合成 MP4。</summary>
        [ObservableProperty]
        private int _selectedFormatIndex = 2;

        public string QualityText => Localizer.Get(QualityIndex switch { 0 => "gui.convert.quality.min", 1 => "gui.convert.quality.veryLow", 2 => "gui.convert.quality.low", 3 => "gui.convert.quality.belowMedium", 4 => "gui.convert.quality.balanced", 5 => "gui.convert.quality.aboveMedium", 6 => "gui.convert.quality.high", 7 => "gui.convert.quality.veryHigh", _ => "gui.convert.quality.max" });

        public string RunButtonText => SelectedFormatIndex switch
        {
            0 => Localizer.Get("gui.convert.action.jpg"),
            1 => Localizer.Get("gui.convert.action.gif"),
            2 => Localizer.Get("gui.convert.action.mp4"),
            3 => Localizer.Get("gui.convert.action.mp4Audio"),
            4 => Localizer.Get("gui.convert.action.compose"),
            _ => Localizer.Get("gui.convert.action.mp4")
        };

        public string SelectedFormatHint => SelectedFormatIndex switch
        {
            0 => Localizer.IsChinese ? "把图片帧写成逐帧 JPG 序列到 -frames-jpg 目录" : "Write image frames as a JPG sequence into -frames-jpg",
            1 => Localizer.IsChinese ? "把图片帧编码为循环 GIF 动图到 -frames-gif 目录" : "Encode image frames as an animated GIF into -frames-gif",
            2 => Localizer.IsChinese ? "把图片帧编码为 H.264 优先的 MP4 视频到 -frames-mp4 目录" : "Encode image frames as an MP4 video into -frames-mp4",
            3 => Localizer.IsChinese ? "把队列中的视频轨与音频混流为一个 MP4" : "Mux the queued video and audio tracks into one MP4",
            _ => Localizer.IsChinese ? "扫描整个输入目录并合成为单个视频" : "Scan the input directory and compose one video",
        };

        partial void OnSelectedFormatIndexChanged(int value)
        {
            OnPropertyChanged(nameof(RunButtonText));
            OnPropertyChanged(nameof(SelectedFormatHint));
            RunSelectedCommand.NotifyCanExecuteChanged();
        }

        private bool CanRunSelected() => !IsBusy && SelectedFormatIndex switch
        {
            0 or 1 or 2 => ImageCount > 0,
            3 => VideoCount == 1 && AudioCount > 0,
            4 => true,
            _ => false
        };

        [RelayCommand(CanExecute = nameof(CanRunSelected))]
        private async Task RunSelectedAsync()
        {
            switch (SelectedFormatIndex)
            {
                case 0: await ImagesToJpegAsync(); break;
                case 1: await ImagesToGifAsync(); break;
                case 2: await ImagesToMp4Async(); break;
                case 3: await Mp4WithAudioAsync(); break;
                case 4: await ComposeDirectoryAsync(); break;
            }
        }

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private string _statusText = string.Empty;

        [ObservableProperty]
        private string _resultText = string.Empty;

        [ObservableProperty]
        private bool _hasResult;

        [ObservableProperty]
        private bool _hasIssues;

        /// <summary>本轮是用户主动取消：错误仍可查看，但不自动弹错误窗口。</summary>
        private bool _cancelledByUser;

        public int ImageCount => Items.Count(item => item.Kind == ConvertItemKind.Image);

        public int VideoCount => Items.Count(item => item.Kind == ConvertItemKind.Video);

        public int AudioCount => Items.Count(item => item.Kind == ConvertItemKind.Audio);

        public int ItemCount => Items.Count;

        public bool HasItems => Items.Count > 0;

        public bool CanConvertImages => !IsBusy && ImageCount > 0;

        public bool CanMp4WithAudio => !IsBusy && VideoCount == 1 && AudioCount > 0;

        public bool CanComposeDirectory => !IsBusy;

        public bool CanRemoveSelected => !IsBusy && SelectedItem != null;

        public string ItemCountText => Localizer.Format("gui.convert.itemCount", ItemCount);

        public Mp4EncodeQuality Quality => (Mp4EncodeQuality)Math.Clamp(QualityIndex, 0, 8);

        /// <summary>界面索引 → 内核策略（Reject 必须显式选中，默认是补边）。</summary>
        public FrameFitMode FrameFit => FrameFitIndex switch
        {
            1 => FrameFitMode.Crop,
            2 => FrameFitMode.Reject,
            _ => FrameFitMode.Pad
        };

        /// <summary>错误区文本：整块可选中、可复制，也能一键导出。</summary>
        public string IssuesText => Issues.Count == 0
            ? Localizer.Get("gui.error.empty")
            : string.Join(Environment.NewLine, Issues);

        /// <summary>拖放入口：按扩展名分类，未知类型进入错误区。</summary>
        public Task HandleDroppedAsync(IReadOnlyList<string> paths)
        {
            AddPaths(paths);
            return Task.CompletedTask;
        }

        public int AddPaths(IEnumerable<string> paths)
        {
            ArgumentNullException.ThrowIfNull(paths);
            ClearIssues();
            var added = 0;

            foreach (var raw in paths)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;

                var path = raw.Trim();

                if (Directory.Exists(path))
                {
                    AddIssue(new ConversionMessage("gui.convert.error.unsupported", path));
                    continue;
                }

                if (!File.Exists(path))
                {
                    AddIssue(new ConversionMessage("gui.convert.error.missingFile", path));
                    continue;
                }

                var kind = Classify(path);

                if (kind == null)
                {
                    AddIssue(new ConversionMessage("gui.convert.error.unsupported", path));
                    continue;
                }

                Items.Add(new ConvertItemViewModel(path, kind.Value, Localizer, Items.Count + 1));
                added++;
            }

            if (added > 0)
                StatusText = Localizer.Format("gui.convert.added", added);

            return added;
        }

        /// <summary>拖拽排序：把 path 移到 targetIndex（0 起）。</summary>
        public void MoveItem(string path, int targetIndex)
        {
            var from = Items.ToList().FindIndex(item =>
                string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));

            if (from < 0)
                return;

            targetIndex = Math.Clamp(targetIndex, 0, Items.Count - 1);

            if (targetIndex == from)
                return;

            Items.Move(from, targetIndex);
        }

        /// <summary>把拖放命令边界的失败写进状态栏（随当前语言格式化）。</summary>
        public void ReportReadFailure(string detail) => StatusText = Localizer.Format("gui.status.readFailed", detail);

        public void RefreshLanguage()
        {
            foreach (var item in Items)
                item.RefreshLanguage();

            OnPropertyChanged(nameof(ItemCountText));
            // 真实桌面验收发现：这些是随语言变化的计算属性，必须在切换语言时显式通知绑定刷新。
            OnPropertyChanged(nameof(QualityText));
            OnPropertyChanged(nameof(RunButtonText));
            OnPropertyChanged(nameof(SelectedFormatHint));

            if (!IsBusy)
                StatusText = Localizer.Get("gui.convert.idle");
        }

        public void Dispose()
        {
            _cancellation?.Cancel();
            _cancellation?.Dispose();
            _cancellation = null;
            Items.CollectionChanged -= OnItemsChanged;
        }

        [RelayCommand]
        private async Task AddImagesAsync()
        {
            var files = await _dialogs.PickFilesAsync(
                Localizer.Get("gui.convert.pickImages"),
                new[] { "*.png", "*.jpg", "*.jpeg" });

            AddPaths(files);
        }

        [RelayCommand]
        private async Task AddVideoAsync()
        {
            var files = await _dialogs.PickFilesAsync(
                Localizer.Get("gui.convert.pickVideo"),
                new[] { "*.mp4" });

            AddPaths(files);
        }

        [RelayCommand]
        private async Task AddAudioAsync()
        {
            var files = await _dialogs.PickFilesAsync(
                Localizer.Get("gui.convert.pickAudio"),
                AudioFormats.Supported.Select(extension => "*" + extension).ToArray());

            AddPaths(files);
        }

        [RelayCommand]
        private async Task ChooseOutputAsync()
        {
            var folder = await _dialogs.PickFolderAsync(Localizer.Get("gui.convert.pickOutput"));

            if (string.IsNullOrWhiteSpace(folder))
                return;

            OutputDirectory = folder;
        }

        [RelayCommand]
        private void OpenOutput()
        {
            if (!string.IsNullOrWhiteSpace(OutputDirectory))
                _dialogs.RevealInFileManager(OutputDirectory);
        }

        [RelayCommand]
        private void Clear()
        {
            if (IsBusy)
                return;

            Items.Clear();
            ClearIssues();
            HasResult = false;
            ResultText = string.Empty;
            StatusText = Localizer.Get("gui.convert.idle");
        }

        [RelayCommand(CanExecute = nameof(CanRemoveSelected))]
        private void RemoveSelected()
        {
            if (SelectedItem == null)
                return;

            Items.Remove(SelectedItem);
            SelectedItem = null;
        }

        [RelayCommand(CanExecute = nameof(CanRemoveSelected))]
        private void MoveSelectedUp()
        {
            var index = SelectedItem == null ? -1 : Items.IndexOf(SelectedItem);

            if (index > 0)
                Items.Move(index, index - 1);
        }

        [RelayCommand(CanExecute = nameof(CanRemoveSelected))]
        private void MoveSelectedDown()
        {
            var index = SelectedItem == null ? -1 : Items.IndexOf(SelectedItem);

            if (index >= 0 && index < Items.Count - 1)
                Items.Move(index, index + 1);
        }

        [RelayCommand(CanExecute = nameof(CanConvertImages))]
        private async Task ImagesToJpegAsync()
        {
            await RunAsync(
                "gui.convert.working.jpg",
                ct => ConversionEngine.ImagesToJpeg(ImagePaths(), OutputDirectory, ct, FrameFit));
        }

        [RelayCommand(CanExecute = nameof(CanConvertImages))]
        private async Task ImagesToGifAsync()
        {
            await RunAsync(
                "gui.convert.working.gif",
                ct => ConversionEngine.ImagesToGif(ImagePaths(), OutputDirectory, GifDelay, ct, FrameFit));
        }

        [RelayCommand(CanExecute = nameof(CanConvertImages))]
        private async Task ImagesToMp4Async()
        {
            await RunAsync(
                "gui.convert.working.mp4",
                ct => ConversionEngine.ImagesToMp4(
                    ImagePaths(),
                    AudioPaths(),
                    OutputDirectory,
                    FrameRate,
                    Quality,
                    ImageHoldMilliseconds,
                    LoopCount,
                    _videoEncoder,
                    CompatibilityMode,
                    ct,
                    FrameFit));
        }

        [RelayCommand(CanExecute = nameof(CanMp4WithAudio))]
        private async Task Mp4WithAudioAsync()
        {
            var video = Items.FirstOrDefault(item => item.Kind == ConvertItemKind.Video);

            if (video == null)
                return;

            await RunAsync(
                "gui.convert.working.audioMp4",
                ct => ConversionEngine.Mp4WithAudio(
                    video.Path,
                    AudioPaths(),
                    OutputDirectory,
                    Quality,
                    CompatibilityMode,
                    ct));
        }

        [RelayCommand(CanExecute = nameof(CanComposeDirectory))]
        private async Task ComposeDirectoryAsync()
        {
            if (IsBusy)
                return;

            var input = await _dialogs.PickFolderAsync(Localizer.Get("gui.convert.pickInputFolder"));

            if (string.IsNullOrWhiteSpace(input))
                return;

            if (string.IsNullOrWhiteSpace(OutputDirectory))
            {
                var output = await _dialogs.PickFolderAsync(Localizer.Get("gui.convert.pickOutput"));

                if (string.IsNullOrWhiteSpace(output))
                {
                    AddIssue(new ConversionMessage("gui.convert.error.invalidOutput"));
                    await ShowIssuesAsync().ConfigureAwait(true);
                    return;
                }

                OutputDirectory = output;
            }

            await RunAsync(
                "gui.convert.working.compose",
                ct => ConversionEngine.ComposeDirectory(input, OutputDirectory, Quality, ct));
        }

        private async Task RunAsync(
            string workingKey,
            Func<CancellationToken, ConversionOutcome> operation)
        {
            if (IsBusy)
                return;

            if (string.IsNullOrWhiteSpace(OutputDirectory))
            {
                ClearIssues();
                AddIssue(new ConversionMessage("gui.convert.error.invalidOutput"));
                await ShowIssuesAsync().ConfigureAwait(true);
                return;
            }

            ClearIssues();
            HasResult = false;
            ResultText = string.Empty;
            IsBusy = true;
            StatusText = Localizer.Get(workingKey);
            NotifyActions();

            _cancelledByUser = false;
            var cancellation = new CancellationTokenSource();
            _cancellation?.Dispose();
            _cancellation = cancellation;

            try
            {
                var outcome = await Task.Run(() => operation(cancellation.Token), cancellation.Token);
                ApplyOutcome(outcome);
            }
            catch (OperationCanceledException)
            {
                AddIssue(new ConversionMessage("gui.convert.error.cancelled"));
                StatusText = Localizer.Get("gui.convert.failed");

                // 用户主动取消不算错误：保留「查看错误」可达，但不主动弹窗打扰。
                _cancelledByUser = true;
            }
            catch (Exception ex)
            {
                AddIssue(new ConversionMessage("gui.convert.error.failed", ex.Message));
                StatusText = Localizer.Get("gui.convert.failed");
            }
            finally
            {
                if (ReferenceEquals(_cancellation, cancellation))
                    _cancellation = null;

                cancellation.Dispose();
                IsBusy = false;
                NotifyActions();
            }

            // 失败后统一弹一次错误窗口；用户关掉后仍可点状态栏的「查看错误」重新打开。
            if (Issues.Count > 0 && !_cancelledByUser)
                await ShowIssuesAsync().ConfigureAwait(true);

            _cancelledByUser = false;
        }

        private void ApplyOutcome(ConversionOutcome outcome)
        {
            if (outcome.Success)
            {
                var lines = new List<string>
                {
                    Localizer.Format(
                        "gui.convert.result",
                        outcome.FileCount,
                        PreviewService.FormatBytes(outcome.BytesWritten))
                };

                if (!string.IsNullOrEmpty(outcome.OutputPath))
                    lines.Add(Localizer.Format("gui.convert.resultPath", outcome.OutputPath));

                foreach (var note in outcome.Notes)
                    lines.Add(Format(note));

                ResultText = string.Join(Environment.NewLine, lines);
                HasResult = true;
                StatusText = Localizer.Get("gui.convert.done");
            }
            else
            {
                if (outcome.Errors.Count == 0)
                    AddIssue(new ConversionMessage("gui.convert.error.failed", outcome.Detail ?? string.Empty));
                else
                    foreach (var error in outcome.Errors)
                        AddIssue(error);

                StatusText = Localizer.Get("gui.convert.failed");
            }
        }

        private string Format(ConversionMessage message)
        {
            var text = Localizer.Format(message.Key, message.Arguments.Cast<object?>().ToArray());

            // 参数里常常夹着异常原文（FFmpeg / 文件系统），认出类型就再补一行「→ 人话」。
            var reason = ErrorExplainer.Classify(string.Join(" | ", message.Arguments));

            return reason == null
                ? text
                : text + Environment.NewLine + "    → " + Localizer.Get("gui.why." + ErrorExplainer.ToKey(reason.Value));
        }

        private void AddIssue(ConversionMessage message)
        {
            Issues.Add(Format(message));
            HasIssues = true;
            OnPropertyChanged(nameof(IssuesText));
        }

        private void ClearIssues()
        {
            Issues.Clear();
            HasIssues = false;
            OnPropertyChanged(nameof(IssuesText));
        }

        /// <summary>把这次运行的错误交给统一错误窗口（常见错误给人话，未知错误给错误文件夹）。</summary>
        [RelayCommand]
        private async Task ShowLastErrorAsync()
        {
            if (Issues.Count == 0)
                return;

            await ShowIssuesAsync().ConfigureAwait(true);
        }

        /// <summary>组装错误内容并打开窗口；写盘失败等业务错误也会被归类成人话。</summary>
        private async Task ShowIssuesAsync()
        {
            var content = ErrorDialogContent.FromDetails(Localizer, IssuesText, ErrorReportWriter.EnsureDirectory());

            await _dialogs.ShowErrorAsync(content).ConfigureAwait(true);
        }

        /// <summary>配置检测小窗口：只读本次运行，不写设置。</summary>
        [RelayCommand]
        private Task ShowHardwareCheckAsync() => _dialogs.ShowHardwareCheckAsync(OutputDirectory);

        private IReadOnlyList<string> ImagePaths()
            => Items.Where(item => item.Kind == ConvertItemKind.Image).Select(item => item.Path).ToArray();

        private IReadOnlyList<string> AudioPaths()
            => Items.Where(item => item.Kind == ConvertItemKind.Audio).Select(item => item.Path).ToArray();

        private static ConvertItemKind? ClassifyTex(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);

                return VideoTextureProbe.TryRead(stream, out var isVideoTexture) && isVideoTexture
                    ? ConvertItemKind.Video
                    : null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static ConvertItemKind? Classify(string path)
        {
            var extension = Path.GetExtension(path);

            if (string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase))
            {
                return ConvertItemKind.Image;
            }

            if (string.Equals(extension, ".mp4", StringComparison.OrdinalIgnoreCase))
                return ConvertItemKind.Video;

            // G1：视频贴图 TEX 不得归成图片序列；按视频素材归类，交给转换引擎明确报错。
            // 待确认：转换引擎目前只接受 .mp4 作为视频源，若后续支持 TEX 内嵌 MP4 需在此改为解包后输入。
            if (string.Equals(extension, ".tex", StringComparison.OrdinalIgnoreCase))
                return ClassifyTex(path);

            // P1-3：与导出/合成共用 AudioFormats，wav/flac/aac/m4a 同样可参与转换。
            if (AudioFormats.IsSupported(extension))
            {
                return ConvertItemKind.Audio;
            }

            return null;
        }

        private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            for (var i = 0; i < Items.Count; i++)
                Items[i].Index = i + 1;

            OnPropertyChanged(nameof(ImageCount));
            OnPropertyChanged(nameof(VideoCount));
            OnPropertyChanged(nameof(AudioCount));
            OnPropertyChanged(nameof(ItemCount));
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(ItemCountText));
            NotifyActions();
        }

        private void NotifyActions()
        {
            OnPropertyChanged(nameof(CanConvertImages));
            OnPropertyChanged(nameof(CanMp4WithAudio));
            OnPropertyChanged(nameof(CanComposeDirectory));
            OnPropertyChanged(nameof(CanRemoveSelected));

            ImagesToJpegCommand.NotifyCanExecuteChanged();
            ImagesToGifCommand.NotifyCanExecuteChanged();
            ImagesToMp4Command.NotifyCanExecuteChanged();
            Mp4WithAudioCommand.NotifyCanExecuteChanged();
            ComposeDirectoryCommand.NotifyCanExecuteChanged();
            RunSelectedCommand.NotifyCanExecuteChanged();
            RemoveSelectedCommand.NotifyCanExecuteChanged();
            MoveSelectedUpCommand.NotifyCanExecuteChanged();
            MoveSelectedDownCommand.NotifyCanExecuteChanged();
        }

        partial void OnSelectedItemChanged(ConvertItemViewModel? value) => NotifyActions();

        partial void OnIsBusyChanged(bool value) => NotifyActions();

        partial void OnQualityIndexChanged(int value)
        {
            OnPropertyChanged(nameof(Quality));
            OnPropertyChanged(nameof(QualityText));
            PersistSettings();
        }

        partial void OnFrameFitIndexChanged(int value)
        {
            OnPropertyChanged(nameof(FrameFit));
            PersistSettings();
        }

        partial void OnFrameRateChanged(int value) => PersistSettings();

        partial void OnGifDelayChanged(int value) => PersistSettings();

        partial void OnImageHoldMillisecondsChanged(int value) => PersistSettings();

        partial void OnLoopCountChanged(int value) => PersistSettings();

        partial void OnOutputDirectoryChanged(string value) => PersistSettings();

        partial void OnCompatibilityModeChanged(bool value)
        {
            if (_suspendPersist)
                return;

            if (!value)
            {
                PersistSettings();

                return;
            }

            // B16：同一时间只允许一个确认流程。确认期间再次拨开开关直接回退到 false，不叠弹第二个对话框。
            if (_compatibilityConfirmationPending)
            {
                _suspendPersist = true;
                try
                {
                    CompatibilityMode = false;
                }
                finally
                {
                    _suspendPersist = false;
                }

                return;
            }

            // 打开是危险动作：先确认，用户选「是」才真正生效并落盘。
            // A2：不能在 ToggleSwitch 自身的点击回调栈里同步回弹——控件收尾时会把 IsChecked
            // 写回 true，表现为「选否后开关仍显示为开」。延后到切换完成之后再跑确认流程。
            _compatibilityConfirmationPending = true;
            _post(() => _ = ConfirmCompatibilityModeAsync());
        }

        private async Task ConfirmCompatibilityModeAsync()
        {
            // 排队期间用户可能已经把开关拨回 false：取消这次待处理的确认。
            if (!CompatibilityMode)
            {
                _compatibilityConfirmationPending = false;
                return;
            }

            _suspendPersist = true;
            try
            {
                CompatibilityMode = false;
            }
            finally
            {
                _suspendPersist = false;
            }

            try
            {
                if (!await _dialogs.ConfirmCompatibilityModeAsync().ConfigureAwait(true))
                    return;

                _suspendPersist = true;
                try
                {
                    CompatibilityMode = true;
                }
                finally
                {
                    _suspendPersist = false;
                }

                PersistSettings();
            }
            catch (Exception ex)
            {
                // 对话框/落盘异常不能让开关停在半开状态，也不能变成未观察的异步异常。
                _suspendPersist = true;
                try
                {
                    CompatibilityMode = false;
                }
                finally
                {
                    _suspendPersist = false;
                }

                StatusText = Localizer.Format("gui.convert.compatConfirmFailed", ex.Message);
            }
            finally
            {
                _compatibilityConfirmationPending = false;
            }
        }

        private void PersistSettings()
        {
            if (_suspendPersist)
                return;

            var settings = _settings.Load().Clone();
            settings.Language = Localizer.Setting;
            settings.ConversionQuality = Math.Clamp(QualityIndex, 0, 8);
            settings.ConversionFrameFitMode = FrameFitIndex switch
            {
                1 => "crop",
                2 => "reject",
                _ => "pad"
            };
            settings.ConversionFrameRate = Math.Clamp(FrameRate, 1, 120);
            settings.ConversionGifDelayMilliseconds = Math.Clamp(GifDelay, 20, 500);
            settings.ConversionImageHoldMilliseconds = Math.Clamp(ImageHoldMilliseconds, 20, 10000);
            settings.ConversionLoopCount = Math.Clamp(LoopCount, 1, 10);
            settings.ConversionVideoEncoder = _videoEncoder;
            settings.ConversionCompatibilityMode = CompatibilityMode;
            settings.ConversionOutputDirectory = OutputDirectory;
            _settings.Save(settings);
        }
    }
}
