// 基于 notscuffed/RePKG (MIT) 二次修改：本文件为 RePKG-Enhanced 新增，不来自原版。

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using RePKG.Shared.IO;
using System.Text.Json.Nodes;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;

namespace RePKG.Shared.Settings;

/// <summary>可持久化的用户设置（纯本地，不上传）。</summary>
public sealed class AppSettings
{
    /// <summary>界面语言；默认跟随系统。</summary>
    public AppLanguage Language { get; set; } = AppLanguage.System;

    /// <summary>载入 pkg 时的默认勾选模式：all（默认，保持旧行为）/ media / none。</summary>
    public DefaultSelectionMode DefaultSelection { get; set; } = DefaultSelectionMode.All;

    /// <summary>"随贴图导出材质 JSON"：开启后 materials/**/*.json 跟随同目录贴图一起默认勾选。</summary>
    public bool IncludeMaterialJson { get; set; }

    /// <summary>单条 TEX 转换上限（MB）；0 回退默认 300，不表示无限制。</summary>
    public int TexMaxEntryMegabytes { get; set; } = TexLimits.DefaultMegabytes;

    /// <summary>预览单条 TEX 原始数据上限（MB）；0 回退默认 300，硬顶 2048。</summary>
    public int PreviewMaxMegabytes { get; set; } = TexLimits.DefaultMegabytes;

    /// <summary>预览画质档位：high（高质量，默认）/ auto / medium / fast。</summary>
    // 新增键不升 CurrentVersion（ADR-038）：缺键走默认值。旧键 previewQuality（int 三档）已在 4.1.0 被本键取代，读取时忽略。
    public string PreviewQualityMode { get; set; } = "high";

    /// <summary>导出并发度（GUI 默认 2，上限取核数一半）。</summary>
    public int Concurrency { get; set; } = 2;

    /// <summary>单个包内的条目并发（1 = 关闭）；不足 4 核时队列自动降为 1。</summary>
    public int EntryConcurrency { get; set; } = 1;

    /// <summary>流式复制分块大小（MB），只能取 1 / 4 / 8。</summary>
    public int CopyBufferMegabytes { get; set; } = 1;

    /// <summary>PNG zlib 等级（1 快 / 6 / 9 小）。</summary>
    public int PngCompressionLevel { get; set; } = 1;

    /// <summary>
    /// 转换模式质量（0-8，与 <c>Mp4EncodeQuality</c> 的取值一致）：
    /// 0 最低 / 1 极低 / 2 低 / 3 中等偏下 / 4 均衡 / 5 中等偏上 / 6 高 / 7 极高 / 8 最高。
    /// 默认 4（均衡）。v6 之前的 0 高 / 1 中 / 2 低 由迁移链改写。
    /// </summary>
    public int ConversionQuality { get; set; } = 4;

    /// <summary>图片序列尺寸不一致时的画布策略：pad（补边，默认）/ crop（裁剪）/ reject（报错）。</summary>
    public string ConversionFrameFitMode { get; set; } = "pad";

    /// <summary>转换模式帧率（默认 30）。</summary>
    public int ConversionFrameRate { get; set; } = 30;

    /// <summary>转换模式 GIF 帧延时（毫秒，20-500，默认 100）。</summary>
    public int ConversionGifDelayMilliseconds { get; set; } = 100;

        /// <summary>转换模式 MP4 每帧停留（毫秒，20-10000，默认 1000）。</summary>
        public int ConversionImageHoldMilliseconds { get; set; } = 1000;

        /// <summary>转换模式 MP4 循环次数（1-10，默认 1）。</summary>
        public int ConversionLoopCount { get; set; } = 1;

        /// <summary>转换模式首选视频编码器名（空表示自动优选 h264_mf → libopenh264 → 硬件编码器）。</summary>
        public string ConversionVideoEncoder { get; set; } = string.Empty;

        /// <summary>Windows 播放器兼容模式：强制 H.264/yuv420p/BT.709、AAC-LC 128 kbps、moov 前置。</summary>
        // 新增键不升 CurrentVersion（ADR-038）：缺键默认关闭。
        public bool ConversionCompatibilityMode { get; set; }

    /// <summary>转换模式上次使用的输出目录（空表示未选）。</summary>
    public string ConversionOutputDirectory { get; set; } = string.Empty;

    /// <summary>启动时自动检查一次更新（默认开启；只检查一次）。</summary>
    public bool AutoCheckUpdate { get; set; } = true;

    /// <summary>首启自动检查是否已尝试（内部标记，避免每次启动都联网）。</summary>
    public bool AutoCheckUpdateDone { get; set; }

    /// <summary>快速模式：关闭预览与逐条进度，只保留总进度与吞吐。</summary>
    public bool FastMode { get; set; }

    /// <summary>导出后把 pkg 里的成品 mp4 视频轨与 sounds/*.ogg 混成 mp4（需要本机 av*.dll）。</summary>
    public bool ComposeMp4 { get; set; }

    /// <summary>左栏（包列表）宽度。</summary>
    public double PackagePaneWidth { get; set; } = 280;

    /// <summary>中栏（条目列表）宽度。</summary>
    public double EntryPaneWidth { get; set; } = 620;

    /// <summary>右栏（预览）宽度。</summary>
    public double PreviewPaneWidth { get; set; } = 340;

    /// <summary>最近使用过的输出/输入目录（最多 8 条，新的在前）。</summary>
    public List<string> RecentDirectories { get; set; } = new();

        // 空表示自动优选；其余必须是任务卡 T2 / 13.3 列出的编码器名，非法值一律回落到自动。
        private static string NormalizeVideoEncoder(string? value)
        {
            var normalized = (value ?? string.Empty).Trim().ToLowerInvariant();

            return normalized switch
            {
                "h264_mf" or "libopenh264" or "h264_qsv" or "h264_nvenc" or "h264_amf" or "mpeg4" => normalized,
                _ => string.Empty
            };
        }

    /// <summary>
    /// 界面主题：只有 dark（石墨深廊，默认）与 light（纸素画廊）两项；旧 system / 非法值统一回落 dark。
    /// 只在 GUI 使用；CLI 忽略。
    /// </summary>
    // v8：旧皮肤时代的主题值在迁移时统一写回 dark；缺键走默认 dark，v8 之后显式保存的 light 原样保留。
    public string Theme { get; set; } = "dark";

    /// <summary>帧尺寸策略归一化：只接受 pad/crop/reject，非法值回落 pad。</summary>
    public static string NormalizeFrameFitMode(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "crop" => "crop",
        "reject" => "reject",
        _ => "pad"
    };

    /// <summary>预览画质档位归一化：只接受 auto/high/medium/fast，缺失或非法一律 high（默认高质量）。</summary>
    public static string NormalizePreviewQualityMode(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "high" => "high",
        "medium" => "medium",
        "fast" => "fast",
        "auto" => "auto",
        _ => "high"
    };

    /// <summary>主题归一化：仅两套主题——dark=石墨深廊，light=纸素画廊；旧 system 或非法值统一回落石墨深廊。</summary>
    public static string NormalizeTheme(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() == "light" ? "light" : "dark";

    /// <summary>克隆一份，避免外部改到已保存的实例。</summary>
    public AppSettings Clone()
    {
        var clone = new AppSettings
        {
            Language = Language,
            Theme = Theme,
            DefaultSelection = DefaultSelection,
            IncludeMaterialJson = IncludeMaterialJson,
            TexMaxEntryMegabytes = TexMaxEntryMegabytes,
            PreviewMaxMegabytes = PreviewMaxMegabytes,
            PreviewQualityMode = PreviewQualityMode,
            Concurrency = Concurrency,
            EntryConcurrency = EntryConcurrency,
            CopyBufferMegabytes = CopyBufferMegabytes,
            PngCompressionLevel = PngCompressionLevel,
            ConversionQuality = ConversionQuality,
            ConversionFrameFitMode = ConversionFrameFitMode,
            ConversionFrameRate = ConversionFrameRate,
            ConversionGifDelayMilliseconds = ConversionGifDelayMilliseconds,
            ConversionImageHoldMilliseconds = ConversionImageHoldMilliseconds,
            ConversionLoopCount = ConversionLoopCount,
            ConversionVideoEncoder = ConversionVideoEncoder,
            ConversionCompatibilityMode = ConversionCompatibilityMode,
            ConversionOutputDirectory = ConversionOutputDirectory,
            AutoCheckUpdate = AutoCheckUpdate,
            AutoCheckUpdateDone = AutoCheckUpdateDone,
            FastMode = FastMode,
            ComposeMp4 = ComposeMp4,
            PackagePaneWidth = PackagePaneWidth,
            EntryPaneWidth = EntryPaneWidth,
            PreviewPaneWidth = PreviewPaneWidth
        };

        clone.RecentDirectories.AddRange(RecentDirectories);

        return clone;
    }

    /// <summary>把所有取值归一化到合法范围（读文件后调用，防止手改坏值）。</summary>
    public AppSettings Normalize()
    {
        // 设置文件层保留 CLI 的 8192 上限；GUI 载入时再按 TexLimits.GuiMaximumMegabytes 夹到 2048 并写回。
        TexMaxEntryMegabytes = TexLimits.NormalizeMegabytes(TexMaxEntryMegabytes);
        PreviewMaxMegabytes = TexLimits.NormalizeMegabytes(PreviewMaxMegabytes, TexLimits.GuiMaximumMegabytes);
        PreviewQualityMode = NormalizePreviewQualityMode(PreviewQualityMode);
        Theme = NormalizeTheme(Theme);
        Concurrency = Math.Clamp(Concurrency, 1, Math.Max(1, Environment.ProcessorCount));
        EntryConcurrency = Math.Clamp(EntryConcurrency, 1, 4);
        CopyBufferMegabytes = CopyBufferMegabytes is 1 or 4 or 8 ? CopyBufferMegabytes : 1;
        PngCompressionLevel = PngCompressionLevel is 1 or 6 or 9 ? PngCompressionLevel : 1;
        ConversionQuality = Math.Clamp(ConversionQuality, 0, 8);
        ConversionFrameFitMode = NormalizeFrameFitMode(ConversionFrameFitMode);
        ConversionFrameRate = Math.Clamp(ConversionFrameRate, 1, 120);
        ConversionGifDelayMilliseconds = Math.Clamp(ConversionGifDelayMilliseconds, 20, 500);
        ConversionImageHoldMilliseconds = Math.Clamp(ConversionImageHoldMilliseconds, 20, 10000);
        ConversionLoopCount = Math.Clamp(ConversionLoopCount, 1, 10);
        ConversionVideoEncoder = NormalizeVideoEncoder(ConversionVideoEncoder);
        ConversionOutputDirectory ??= string.Empty;
        PackagePaneWidth = Math.Clamp(PackagePaneWidth, 160, 2000);
        EntryPaneWidth = Math.Clamp(EntryPaneWidth, 240, 4000);
        PreviewPaneWidth = Math.Clamp(PreviewPaneWidth, 200, 2000);

        if (RecentDirectories.Count > 8)
            RecentDirectories.RemoveRange(8, RecentDirectories.Count - 8);

        return this;
    }
}

/// <summary>
/// <c>settings.json</c> 读写：默认放在程序目录（便携式），旧版本的
/// <c>%APPDATA%RePKG-Enhanced\settings.json</c> 会在首次启动时自动搬过来。
/// 读失败（文件损坏、权限不足）一律退回默认值——设置永远不能阻止程序启动。
/// </summary>
public sealed class SettingsStore
{
    /// <summary>设置目录名。</summary>
    public const string FolderName = "RePKG-Enhanced";

    /// <summary>设置文件名。</summary>
    public const string FileName = "settings.json";

    /// <summary>当前写出的设置版本（读取兼容更早的版本）。</summary>
    // ADR-038：只有语义变化才升版本。v7 → v8：旧皮肤时代的 theme（system/light）一次性统一回石墨深廊 dark，
    // 只有 v8 之后用户在设置页主动选择 light 才保留浅色。
    public const int CurrentVersion = 8;

    /// <summary>旧版本的设置目录（<c>%APPDATA%RePKG-Enhanced</c>），只用于一次性搬迁。</summary>
    public static string LegacyDirectory
        => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FolderName);

    /// <summary>旧版本的设置文件路径。</summary>
    public static string DefaultPath => System.IO.Path.Combine(LegacyDirectory, FileName);

    /// <summary>便携设置文件路径：和 exe 放在同一目录。</summary>
    public static string PortablePath => System.IO.Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>
    /// 决定本次运行使用哪份设置文件，并把旧位置的文件搬过来（只搬一次）：
    /// 1. 程序目录可写且已有 settings.json → 直接用；
    /// 2. 程序目录可写、没有 settings.json，但 <c>%APPDATA%</c> 里有旧文件 → 复制到程序目录后再用（旧文件保留，不删除）；
    /// 3. 程序目录可写、两处都没有 → 仍然用程序目录路径，首次保存时自动创建；
    /// 4. 程序目录不可写（只读安装盘等）→ 回落到 <c>%APPDATA%</c> 的旧路径，设置仍可读取和保存。
    /// 搬迁过程吞掉异常：旧文件损坏等搬不动时继续用程序目录（大不了重新生成）。
    /// </summary>
    public static string ResolvePortablePath()
        => ResolvePortable(PortablePath, DefaultPath);

    /// <summary>搬迁与只读回落规则本体（参数化以便单测，不碰真实的 %APPDATA%）。</summary>
    public static string ResolvePortable(string portablePath, string legacyPath)
    {
        var portableDirectory = System.IO.Path.GetDirectoryName(portablePath);

        // 只读安装盘：程序目录里连探针文件都建不出来，设置改写 %APPDATA% 的回落路径。
        if (string.IsNullOrEmpty(portableDirectory) || !CanWriteDirectory(portableDirectory))
            return legacyPath;

        try
        {
            if (File.Exists(portablePath))
                return portablePath;

            if (File.Exists(legacyPath))
            {
                Directory.CreateDirectory(portableDirectory);
                File.Copy(legacyPath, portablePath, overwrite: false);
            }
        }
        catch (Exception)
        {
            // 旧文件损坏等：直接用程序目录路径，保存失败由 Save 决定。
        }

        return portablePath;
    }

    /// <summary>目录不存在时先建出来，再写入并立刻删除探针文件，确认目录真的可写（已存在但只读的目录也能识别）。</summary>
    private static bool CanWriteDirectory(string directory)
    {
        string? probe = null;

        try
        {
            Directory.CreateDirectory(directory);
            probe = System.IO.Path.Combine(directory, ".repkg-write-probe-" + Guid.NewGuid().ToString("N"));

            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (probe != null)
            {
                try
                {
                    if (File.Exists(probe))
                        File.Delete(probe);
                }
                catch (Exception)
                {
                    // 清理探针失败不影响判定。
                }
            }
        }
    }

    private readonly string _filePath;
    private readonly bool _persist;

    /// <summary>创建实例。</summary>
    /// <param name="path">设置文件路径；为空则用 <see cref="DefaultPath"/>。</param>
    public SettingsStore(string? path = null)
        : this(path, persist: true)
    {
    }

    private SettingsStore(string? path, bool persist)
    {
        _filePath = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        _persist = persist;
    }

    /// <summary>
    /// 只在内存里用的设置（不落盘）。测试与无头环境用；显示路径仍按便携位置，界面上不会指回 %APPDATA%。
    /// </summary>
    public static SettingsStore InMemory() => new(PortablePath, persist: false);

    /// <summary>设置文件路径（命名为 FilePath 以免遮蔽 <see cref="System.IO.Path"/>）。</summary>
    public string FilePath => _filePath;

    /// <summary>是否已经存在设置文件。</summary>
    public bool Exists => _persist && File.Exists(_filePath);

    /// <summary>读取设置；任何异常都返回默认值。</summary>
    public AppSettings Load()
    {
        try
        {
            if (!_persist || !File.Exists(_filePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(_filePath);
            var migrated = false;

            // 旧文件缺 version 时按 0 处理；只有低于当前版本才走迁移链，更高版本（用户降级）原样读取。
            // 设置文件带 // 注释（便于用户手改），所以解析要跳过注释并容忍尾逗号。
            if (JsonNode.Parse(json, nodeOptions: null, DocumentOptions) is JsonObject rootNode)
            {
                var savedVersion = ReadVersion(rootNode);

                if (savedVersion < CurrentVersion)
                {
                    Migrate(rootNode, savedVersion, CurrentVersion);
                    rootNode["version"] = CurrentVersion;
                    json = rootNode.ToJsonString();
                    migrated = true;
                }
            }

            using var document = JsonDocument.Parse(json, DocumentOptions);
            var root = document.RootElement;

            // B3：合法 JSON 但不是对象（[]、null、"x"、123）同样按“配置损坏”退回默认值，
            // 不能让 TryGetProperty 抛 InvalidOperationException 冒到启动路径。
            if (root.ValueKind != JsonValueKind.Object)
                return new AppSettings();

            var settings = new AppSettings();

            if (root.TryGetProperty("language", out var language) && language.ValueKind == JsonValueKind.String)
            {
                settings.Language = AppLanguages.FromSettingValue(language.GetString());
            }

            settings.Theme = AppSettings.NormalizeTheme(ReadString(root, "theme") ?? settings.Theme);

            if (root.TryGetProperty("defaultSelection", out var selection) && selection.ValueKind == JsonValueKind.String)
            {
                settings.DefaultSelection = EntrySelectionRules.ParseMode(selection.GetString());
            }

            settings.IncludeMaterialJson = ReadBool(root, "includeMaterialJson", settings.IncludeMaterialJson);
            settings.TexMaxEntryMegabytes = ReadInt(root, "texMaxEntryMegabytes", settings.TexMaxEntryMegabytes);
            settings.PreviewMaxMegabytes = ReadInt(root, "previewMaxMegabytes", settings.PreviewMaxMegabytes);
            settings.PreviewQualityMode = AppSettings.NormalizePreviewQualityMode(
                ReadString(root, "previewQualityMode") ?? settings.PreviewQualityMode);
            settings.Concurrency = ReadInt(root, "concurrency", settings.Concurrency);
            settings.EntryConcurrency = ReadInt(root, "entryConcurrency", settings.EntryConcurrency);
            settings.CopyBufferMegabytes = ReadInt(root, "copyBufferMegabytes", settings.CopyBufferMegabytes);
            settings.PngCompressionLevel = ReadInt(root, "pngCompressionLevel", settings.PngCompressionLevel);
            settings.ConversionQuality = ReadInt(root, "conversionQuality", settings.ConversionQuality);
            settings.ConversionFrameFitMode = AppSettings.NormalizeFrameFitMode(
                ReadString(root, "conversionFrameFitMode") ?? settings.ConversionFrameFitMode);
            settings.ConversionFrameRate = ReadInt(root, "conversionFrameRate", settings.ConversionFrameRate);
            settings.ConversionGifDelayMilliseconds = ReadInt(root, "conversionGifDelayMilliseconds", settings.ConversionGifDelayMilliseconds);
            settings.ConversionImageHoldMilliseconds = ReadInt(root, "conversionImageHoldMilliseconds", settings.ConversionImageHoldMilliseconds);
            settings.ConversionLoopCount = ReadInt(root, "conversionLoopCount", settings.ConversionLoopCount);

            if (root.TryGetProperty("conversionVideoEncoder", out var conversionVideoEncoder) && conversionVideoEncoder.ValueKind == JsonValueKind.String)
                settings.ConversionVideoEncoder = conversionVideoEncoder.GetString() ?? string.Empty;

            settings.ConversionCompatibilityMode = ReadBool(root, "conversionCompatibilityMode", settings.ConversionCompatibilityMode);

            if (root.TryGetProperty("conversionOutputDirectory", out var conversionOutput) && conversionOutput.ValueKind == JsonValueKind.String)
                settings.ConversionOutputDirectory = conversionOutput.GetString() ?? string.Empty;
            settings.AutoCheckUpdate = ReadBool(root, "autoCheckUpdate", settings.AutoCheckUpdate);
            settings.AutoCheckUpdateDone = ReadBool(root, "autoCheckUpdateDone", settings.AutoCheckUpdateDone);
            settings.FastMode = ReadBool(root, "fastMode", settings.FastMode);
            settings.ComposeMp4 = ReadBool(root, "composeMp4", settings.ComposeMp4);
            settings.PackagePaneWidth = ReadDouble(root, "packagePaneWidth", settings.PackagePaneWidth);
            settings.EntryPaneWidth = ReadDouble(root, "entryPaneWidth", settings.EntryPaneWidth);
            settings.PreviewPaneWidth = ReadDouble(root, "previewPaneWidth", settings.PreviewPaneWidth);

            if (root.TryGetProperty("recentDirectories", out var recent) && recent.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in recent.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var value = item.GetString();

                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            settings.RecentDirectories.Add(value!);
                        }
                    }
                }
            }

            var normalized = settings.Normalize();

            // 迁移结果写回磁盘（原子写、失败不打断启动），版本号已升到当前值，不会重复迁移。
            if (migrated)
                Save(normalized);

            return normalized;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException
                                   or InvalidOperationException or ArgumentException or FormatException or OverflowException)
        {
            return new AppSettings();
        }
    }

    /// <summary>读取配置里保存的版本；缺失或不是非负整数时按 0（最早）处理。</summary>
    private static int ReadVersion(JsonObject root)
    {
        return root.TryGetPropertyValue("version", out var node) &&
               node is JsonValue value &&
               value.TryGetValue<int>(out var version) &&
               version >= 0
            ? version
            : 0;
    }

    /// <summary>把旧版本设置就地升级到 <paramref name="toVersion"/>；当前各版本差异都是新增键，迁移分支为空。</summary>
    /// <remarks>
    /// 只改写 JSON，不补默认值：缺键在读取时落默认值，越界值由 <see cref="AppSettings.Normalize"/> 夹紧。
    /// 未来出现键改名、枚举重定义或路径格式变化时，在对应 version 的 case 里就地改写 <paramref name="root"/>，
    /// 并同步提高 <see cref="CurrentVersion"/>（见 docs/DECISIONS.md 的 ADR-038）。
    /// </remarks>
    private static void Migrate(JsonObject root, int fromVersion, int toVersion)
    {
        ArgumentNullException.ThrowIfNull(root);

        for (var version = fromVersion; version < toVersion; version++)
        {
            switch (version)
            {
                // v6 → v7：质量档从 3 档扩到 9 档，旧的 0 高 / 1 中 / 2 低 必须重映射，
                // 否则老用户的「高」会变成新的「最低」。其余键缺省即默认值。
                case 6:
                    RemapLegacyQuality(root);
                    break;
                // v7 → v8：v3 及更早的主题字段属于旧皮肤时代，旧配置（含旧版浅色/system）一律迁回石墨深廊。
                // v8 之后用户主动选择的 light 不会被改写。
                case 7:
                    root["theme"] = "dark";
                    break;
                default:
                    break;
            }
        }
    }

    /// <summary>v6 的 3 档质量（0 高 / 1 中 / 2 低）→ v7 的 9 档下标（6 高 / 4 均衡 / 2 低）。</summary>
    private static void RemapLegacyQuality(JsonObject root)
    {
        if (!root.TryGetPropertyValue("conversionQuality", out var node) ||
            node is not JsonValue value ||
            !value.TryGetValue<int>(out var legacy))
            return;

        var mapped = legacy switch
        {
            0 => 6,
            1 => 4,
            2 => 2,
            _ => -1
        };

        if (mapped >= 0)
            root["conversionQuality"] = mapped;
    }

    /// <summary>写入设置（先写临时文件再替换，避免半截文件）。返回是否成功。</summary>
    public bool Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!_persist)
        {
            // 内存模式：什么都没写，如实返回 false（调用方据此可以判断"没有落盘"）
            return false;
        }

        try
        {
            var directory = System.IO.Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var normalized = settings.Normalize();
            var text = BuildDocument(normalized);

            // 走项目统一的原子写：先写同目录临时文件、显式 flushToDisk，再原子改名。
            // 之前这里是自己 WriteAllBytes + Move，掉电时 settings.json 可能变 0 字节。
            using (var writer = AtomicFileWriter.Create(_filePath))
            {
                writer.Stream.Write(new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text));
                writer.Commit();
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>
    /// 生成带注释的设置文件：每个键上面一行 // 说明，用户可以直接照着改。
    /// 注释是 JSONC 风格，程序自己读的时候会跳过（见 <see cref="DocumentOptions"/>）。
    /// </summary>
    private static string BuildDocument(AppSettings settings)
    {
        var entries = new List<(string? Comment, string Text)>();

        void Add(string? comment, string key, string rawJson)
            => entries.Add((comment, "  \"" + key + "\": " + rawJson));

        Add("设置版本，程序自动维护，不建议手改。 / Settings schema version, maintained by the app; do not edit.", "version", CurrentVersion.ToString(CultureInfo.InvariantCulture));
        Add("界面语言 system / zh / en。 / UI language: system / zh / en.",
            "language", Quote(AppLanguages.ToSettingValue(settings.Language)));
        Add("界面主题 dark（石墨深廊）/ light（纸素画廊）。 / UI theme: dark Graphite Gallery / light Paper Gallery.",
            "theme", Quote(AppSettings.NormalizeTheme(settings.Theme)));
        Add("解包默认勾选 media / recommended / text / audio / other / all / none。 / Default selection for unpacking.",
            "defaultSelection", Quote(EntrySelectionRules.ToSettingValue(settings.DefaultSelection)));
        Add("解包时是否导出材质 JSON。 / Export material JSON together with textures.",
            "includeMaterialJson", Json(settings.IncludeMaterialJson));
        Add("单条 TEX 转换上限 MB（32–8192），超过就原样导出 .tex。 / Per-TEX conversion limit in MB.",
            "texMaxEntryMegabytes", Json(settings.TexMaxEntryMegabytes));
        Add("预览上限 MB（32–2048）。 / Preview size limit in MB.",
            "previewMaxMegabytes", Json(settings.PreviewMaxMegabytes));
        Add("预览画质 auto / high / medium / fast。 / Preview quality.",
            "previewQualityMode", Quote(settings.PreviewQualityMode));
        Add("同时导出的包数量（1–8）。 / Packages exported in parallel.",
            "concurrency", Json(settings.Concurrency));
        Add("包内条目并行数（1–4）。 / Entry parallelism inside a package.",
            "entryConcurrency", Json(settings.EntryConcurrency));
        Add("拷贝缓冲 MB：1 / 4 / 8。 / Copy buffer size in MB.",
            "copyBufferMegabytes", Json(settings.CopyBufferMegabytes));
        Add("PNG 压缩等级 1 快 / 6 / 9 小。 / PNG compression level.",
            "pngCompressionLevel", Json(settings.PngCompressionLevel));
        Add("转换质量 0 最低 … 4 均衡 … 8 最高。 / Conversion quality: 0 lowest … 8 maximum.",
            "conversionQuality", Json(settings.ConversionQuality));
        Add("尺寸不一致时 pad 补黑边 / crop 裁剪填满 / reject 报错。 / Frame fit mode when sizes differ.",
            "conversionFrameFitMode", Quote(settings.ConversionFrameFitMode));
        Add("转换帧率（1–120）。 / Conversion frame rate.",
            "conversionFrameRate", Json(settings.ConversionFrameRate));
        Add("GIF 每帧延时毫秒（20–500）。 / GIF frame delay in ms.",
            "conversionGifDelayMilliseconds", Json(settings.ConversionGifDelayMilliseconds));
        Add("图片序列每帧停留毫秒（20–10000）。 / Hold time per image in ms.",
            "conversionImageHoldMilliseconds", Json(settings.ConversionImageHoldMilliseconds));
        Add("循环次数（1–10）。 / Loop count.",
            "conversionLoopCount", Json(settings.ConversionLoopCount));
        Add("指定视频编码器，留空自动挑选。 / Preferred video encoder; empty = auto.",
            "conversionVideoEncoder", Quote(settings.ConversionVideoEncoder));
        Add("Windows 播放器兼容模式（已知不稳定，验收看 VLC / MPC-BE）。 / Windows player compatibility mode.",
            "conversionCompatibilityMode", Json(settings.ConversionCompatibilityMode));
        Add("转换页输出目录，留空表示每次手选。 / Output folder for conversion; empty = ask every time.",
            "conversionOutputDirectory", Quote(settings.ConversionOutputDirectory));
        Add("启动时自动检查更新。 / Check for updates on startup.",
            "autoCheckUpdate", Json(settings.AutoCheckUpdate));
        Add("是否已完成首启检查，程序自动维护。 / First-run update check flag, managed by the app.",
            "autoCheckUpdateDone", Json(settings.AutoCheckUpdateDone));
        Add("快速模式。 / Fast mode.",
            "fastMode", Json(settings.FastMode));
        Add("解包后是否合成 MP4。 / Compose MP4 after unpacking.",
            "composeMp4", Json(settings.ComposeMp4));
        Add("三栏宽度像素，拖动分隔条自动写回。 / Pane widths in px, saved when you drag the splitters.",
            "packagePaneWidth", Json(Math.Round(settings.PackagePaneWidth, 1)));
        Add("中栏（条目列表）宽度像素。 / Entry list pane width in px.",
            "entryPaneWidth", Json(Math.Round(settings.EntryPaneWidth, 1)));
        Add("右栏（预览）宽度像素。 / Preview pane width in px.",
            "previewPaneWidth", Json(Math.Round(settings.PreviewPaneWidth, 1)));
        Add("最近打开的目录，程序自动维护。 / Recent folders, managed by the app.",
            "recentDirectories", BuildStringArray(settings.RecentDirectories));

        var builder = new StringBuilder();
        builder.AppendLine("// RePKG-Enhanced 设置文件 / Settings (UTF-8)");
        builder.AppendLine("// 可以直接用记事本修改；以 // 开头的行是注释，程序读写时会忽略。");
        builder.AppendLine("// Edit with Notepad if you like: lines starting with // are comments and ignored by the app.");
        builder.AppendLine("// 删掉某个键 = 使用默认值，越界数值会被自动夹紧。 / Delete a key to fall back to its default; out-of-range values are clamped.");
        builder.AppendLine("// 改坏了删掉整个文件即可，下次启动会重新生成。 / If it breaks, delete the file and a fresh one is generated.");
        builder.AppendLine("{");

        for (var i = 0; i < entries.Count; i++)
        {
            var (comment, text) = entries[i];

            if (!string.IsNullOrEmpty(comment))
                builder.Append("  // ").AppendLine(comment);

            builder.Append(text).AppendLine(i == entries.Count - 1 ? string.Empty : ",");
        }

        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string Json(bool value) => value ? "true" : "false";

    private static string Json(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Json(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Quote(string? value) => "\"" + Escape(value ?? string.Empty) + "\"";

    /// <summary>字符串数组；自己拼是为了不触发 JsonSerializer 的裁剪/AOT 警告。</summary>
    private static string BuildStringArray(IEnumerable<string> values)
    {
        var builder = new StringBuilder("[");
        var first = true;

        foreach (var value in values)
        {
            if (!first)
                builder.Append(", ");

            builder.Append(Quote(value));
            first = false;
        }

        return builder.Append(']').ToString();
    }

    /// <summary>最小 JSON 转义：引号、反斜杠、换行、制表符与控制字符。</summary>
    private static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length + 8);

        foreach (var c in value)
        {
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (c < ' ')
                        builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        builder.Append(c);
                    break;
            }
        }

        return builder.ToString();
    }

    private static bool ReadBool(JsonElement root, string name, bool fallback)
        => root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;

    private static int ReadInt(JsonElement root, string name, int fallback)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : fallback;

    private static string? ReadString(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static double ReadDouble(JsonElement root, string name, double fallback)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : fallback;
}
