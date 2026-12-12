// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// T1：输出路径规划。每个 pkg 独占一个目录，每次转换独占一个批次目录，避免同名产物互相覆盖。
// 目录指纹 .repkg-package.json 记录来源包的三项特征，用来判断已有目录是不是同一个包解出来的。

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using RePKG.Shared.IO;

namespace RePKG.Shared.Paths
{
    /// <summary>同名输出目录已存在时的命名策略。</summary>
    public enum PackageDirectoryMode
    {
        /// <summary>指纹三项全等则复用已有目录，否则追加 " (2)"、" (3)"…</summary>
        Auto,

        /// <summary>目录已存在时一律追加 " (2)"、" (3)"…，不复用。</summary>
        Suffix
    }

    /// <summary>输出目录规划器：pkg 目录与转换批次目录的唯一出口。</summary>
    public static class PackageOutputPlanner
    {
        /// <summary>目录指纹文件名（记录解出该目录的 pkg 特征）。</summary>
        public const string FingerprintFileName = ".repkg-package.json";

        private const int FingerprintSchema = 1;
        private const int MaximumSuffixAttempts = 1000;

        /// <summary>
        /// 解析单个包的输出目录。目录不存在时直接用；已存在时按 <paramref name="mode"/> 决定复用还是追加序号。
        /// </summary>
        /// <param name="packagePath">来源 pkg 路径（用于计算指纹）。</param>
        /// <param name="outputRoot">导出根目录。</param>
        /// <param name="preferredName">期望目录名（通常是标题），为空时取 pkg 文件名。</param>
        /// <param name="mode">同名目录已存在时的策略。</param>
        /// <param name="reusedExisting">为 true 表示复用了一个指纹相同的已有目录。</param>
        public static string ResolvePackageDirectory(
            string packagePath,
            string outputRoot,
            string? preferredName,
            PackageDirectoryMode mode,
            out bool reusedExisting)
        {
            reusedExisting = false;

            var name = string.IsNullOrWhiteSpace(preferredName)
                ? Path.GetFileNameWithoutExtension(packagePath)
                : preferredName!;

            var baseDirectory = ResolveName(outputRoot, name);

            if (!Directory.Exists(baseDirectory))
                return baseDirectory;

            // Suffix 模式一律不复用；Auto 模式只有指纹三项全等才复用，避免把别的包的成果当成自己的。
            if (mode == PackageDirectoryMode.Auto && MatchesFingerprint(baseDirectory, packagePath))
            {
                reusedExisting = true;
                return baseDirectory;
            }

            return NextFreeDirectory(outputRoot, name);
        }

        /// <summary>解析转换批次目录：目录已存在时追加 " (2)"、" (3)"…</summary>
        public static string ResolveBatchDirectory(string outputRoot, string batchBaseName)
        {
            var name = string.IsNullOrWhiteSpace(batchBaseName) ? "output" : batchBaseName;
            var baseDirectory = ResolveName(outputRoot, name);

            if (!Directory.Exists(baseDirectory))
                return baseDirectory;

            // 待确认：T1 任务卡要求批次名重复得 "名称 (2)"，而 P0-4 验收里另有「同一批次重复执行只覆盖自身子目录」的
            // 说法；两处要求互相冲突，此处先按任务卡给出的测试用例实现（只追加序号，不复用已有批次目录）。
            return NextFreeDirectory(outputRoot, name);
        }

        /// <summary>把来源 pkg 的特征写入 <paramref name="packageDirectory"/> 下的指纹文件（原子写）。</summary>
        public static void WriteFingerprint(string packagePath, string packageDirectory)
        {
            var info = new FileInfo(packagePath);
            var target = Path.Combine(packageDirectory, FingerprintFileName);

            using var writer = AtomicFileWriter.Create(target);
            using (var json = new Utf8JsonWriter(writer.Stream, new JsonWriterOptions { Indented = false }))
            {
                json.WriteStartObject();
                json.WriteNumber("schema", FingerprintSchema);
                json.WriteString("source", info.Name);
                json.WriteNumber("size", info.Length);
                json.WriteNumber("mtimeUtcTicks", info.LastWriteTimeUtc.Ticks);
                json.WriteEndObject();
                json.Flush();
            }

            writer.Commit();
        }

        private static string ResolveName(string outputRoot, string name)
        {
            if (SafePath.TryResolve(outputRoot, name, out var resolved, out _))
                return resolved;

            return Path.Combine(outputRoot, FileNameSanitizer.Flatten(name));
        }

        private static string NextFreeDirectory(string outputRoot, string name)
        {
            for (var index = 2; index < MaximumSuffixAttempts; index++)
            {
                var candidate = ResolveName(outputRoot, name + " (" + index + ")");

                if (!Directory.Exists(candidate))
                    return candidate;
            }

            throw new IOException(
                "输出目录名已被占用且无法分配序号：'" + name + "'（候选上限 " + (MaximumSuffixAttempts - 1) + "）");
        }

        private static bool MatchesFingerprint(string directory, string packagePath)
        {
            var target = Path.Combine(directory, FingerprintFileName);

            if (!File.Exists(target))
                return false;

            try
            {
                using var stream = File.OpenRead(target);
                using var document = JsonDocument.Parse(stream);
                var root = document.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                    return false;

                if (!root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.Number)
                    return false;

                if (schema.GetInt32() != FingerprintSchema)
                    return false;

                if (!root.TryGetProperty("source", out var source) || source.ValueKind != JsonValueKind.String)
                    return false;

                if (!string.Equals(source.GetString(), Path.GetFileName(packagePath), StringComparison.Ordinal))
                    return false;

                var info = new FileInfo(packagePath);

                if (!root.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number)
                    return false;

                if (size.GetInt64() != info.Length)
                    return false;

                if (!root.TryGetProperty("mtimeUtcTicks", out var ticks) || ticks.ValueKind != JsonValueKind.Number)
                    return false;

                return ticks.GetInt64() == info.LastWriteTimeUtc.Ticks;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                // 指纹损坏按「不是同一个包」处理，宁可多建一个目录也不误删用户已有产出。
                return false;
            }
        }
    }
}
