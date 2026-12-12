// 基于 notscuffed/RePKG (MIT) 二次修改：本文件为 RePKG-Enhanced 新增，不来自原版。

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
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

    /// <summary>转换模式质量：0 高 / 1 中 / 2 低（默认中）。</summary>
    public int ConversionQuality { get; set; } = 1;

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

    /// <summary>预览画质档位归一化：只接受 auto/high/medium/fast，缺失或非法一律 high（默认高质量）。</summary>
    public static string NormalizePreviewQualityMode(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "high" => "high",
        "medium" => "medium",
        "fast" => "fast",
        "auto" => "auto",
        _ => "high"
    };

    /// <summary>克隆一份，避免外部改到已保存的实例。</summary>
    public AppSettings Clone()
    {
        var clone = new AppSettings
        {
            Language = Language,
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
        Concurrency = Math.Clamp(Concurrency, 1, Math.Max(1, Environment.ProcessorCount));
        EntryConcurrency = Math.Clamp(EntryConcurrency, 1, 4);
        CopyBufferMegabytes = CopyBufferMegabytes is 1 or 4 or 8 ? CopyBufferMegabytes : 1;
        PngCompressionLevel = PngCompressionLevel is 1 or 6 or 9 ? PngCompressionLevel : 1;
        ConversionQuality = Math.Clamp(ConversionQuality, 0, 2);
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
/// <c>%APPDATA%RePKG-Enhancedsettings.json</c> 读写。
/// 读失败（文件损坏、权限不足）一律退回默认值——设置永远不能阻止程序启动。
/// </summary>
public sealed class SettingsStore
{
    /// <summary>设置目录名。</summary>
    public const string FolderName = "RePKG-Enhanced";

    /// <summary>设置文件名。</summary>
    public const string FileName = "settings.json";

    /// <summary>当前写出的设置版本（读取兼容更早的版本）。</summary>
    // 待确认：P0-2 §1 要求本次升版本并写迁移，13.3 明确「新增键不升 CurrentVersion（缺键走默认值）」；
    // 两者冲突时按 13.3 执行，因此只追加键、不改版本号；该策略已固化为 docs/DECISIONS.md 的 ADR-038。
    public const int CurrentVersion = 6;

    /// <summary>默认设置目录（<c>%APPDATA%RePKG-Enhanced</c>）。</summary>
    public static string DefaultDirectory
        => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FolderName);

    /// <summary>默认设置文件路径。</summary>
    public static string DefaultPath => System.IO.Path.Combine(DefaultDirectory, FileName);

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
    /// 只在内存里用的设置（不落盘）。测试用，避免碰到真实 <c>%APPDATA%</c>。
    /// </summary>
    public static SettingsStore InMemory() => new(null, persist: false);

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

            // 旧文件缺 version 时按 0 处理；只有低于当前版本才走迁移链，更高版本（用户降级）原样读取。
            if (JsonNode.Parse(json) is JsonObject rootNode)
            {
                var savedVersion = ReadVersion(rootNode);

                if (savedVersion < CurrentVersion)
                {
                    Migrate(rootNode, savedVersion, CurrentVersion);
                    json = rootNode.ToJsonString();
                }
            }

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var settings = new AppSettings();

            if (root.TryGetProperty("language", out var language) && language.ValueKind == JsonValueKind.String)
            {
                settings.Language = AppLanguages.FromSettingValue(language.GetString());
            }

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

            return settings.Normalize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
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
                // 占位：case N 负责 vN → vN+1 的改写。v1..v5 → v6 全部是新增键，缺键走默认值，无需改写。
                default:
                    break;
            }
        }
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

        string? temporary = null;

        try
        {
            var directory = System.IO.Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var normalized = settings.Normalize();
            var buffer = new ArrayBufferWriter<byte>(256);

            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", CurrentVersion);
                writer.WriteString("language", AppLanguages.ToSettingValue(normalized.Language));
                writer.WriteString("defaultSelection", EntrySelectionRules.ToSettingValue(normalized.DefaultSelection));
                writer.WriteBoolean("includeMaterialJson", normalized.IncludeMaterialJson);
                writer.WriteNumber("texMaxEntryMegabytes", normalized.TexMaxEntryMegabytes);
                writer.WriteNumber("previewMaxMegabytes", normalized.PreviewMaxMegabytes);
                writer.WriteString("previewQualityMode", normalized.PreviewQualityMode);
                writer.WriteNumber("concurrency", normalized.Concurrency);
                writer.WriteNumber("entryConcurrency", normalized.EntryConcurrency);
                writer.WriteNumber("copyBufferMegabytes", normalized.CopyBufferMegabytes);
                writer.WriteNumber("pngCompressionLevel", normalized.PngCompressionLevel);
                writer.WriteNumber("conversionQuality", normalized.ConversionQuality);
                writer.WriteNumber("conversionFrameRate", normalized.ConversionFrameRate);
                writer.WriteNumber("conversionGifDelayMilliseconds", normalized.ConversionGifDelayMilliseconds);
                writer.WriteNumber("conversionImageHoldMilliseconds", normalized.ConversionImageHoldMilliseconds);
                writer.WriteNumber("conversionLoopCount", normalized.ConversionLoopCount);
                writer.WriteString("conversionVideoEncoder", normalized.ConversionVideoEncoder);
                writer.WriteBoolean("conversionCompatibilityMode", normalized.ConversionCompatibilityMode);
                writer.WriteString("conversionOutputDirectory", normalized.ConversionOutputDirectory);
                writer.WriteBoolean("autoCheckUpdate", normalized.AutoCheckUpdate);
                writer.WriteBoolean("autoCheckUpdateDone", normalized.AutoCheckUpdateDone);
                writer.WriteBoolean("fastMode", normalized.FastMode);
                writer.WriteBoolean("composeMp4", normalized.ComposeMp4);
                writer.WriteNumber("packagePaneWidth", normalized.PackagePaneWidth);
                writer.WriteNumber("entryPaneWidth", normalized.EntryPaneWidth);
                writer.WriteNumber("previewPaneWidth", normalized.PreviewPaneWidth);

                writer.WriteStartArray("recentDirectories");

                foreach (var recent in normalized.RecentDirectories)
                    writer.WriteStringValue(recent);

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            // 走项目统一的原子写：先写同目录临时文件、显式 flushToDisk，再原子改名。
            // 之前这里是自己 WriteAllBytes + Move，掉电时 settings.json 可能变 0 字节。
            using (var writer = AtomicFileWriter.Create(_filePath))
            {
                writer.Stream.Write(buffer.WrittenSpan);
                writer.Commit();
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            if (temporary != null)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 清理临时文件失败不影响主流程。
                }
            }
        }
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
