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

        private const int FingerprintSchema = 2;

        /// <summary>schema 1 没有记录路径，只在没有 path 字段时按旧口径兼容。</summary>
        private const int LegacyFingerprintSchema = 1;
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

        /// <summary>
        /// 只规划“未加序号的首选目录”，返回经过净化并已通过 <see cref="SafePath"/> 校验的绝对路径。
        /// 冲突提示、覆盖目标与 <see cref="ResolvePackageDirectory"/> 必须共用这一结果，不能直接拼接不可信的标题。
        /// </summary>
        public static string ResolvePackageBaseDirectory(string packagePath, string outputRoot, string? preferredName)
        {
            var name = string.IsNullOrWhiteSpace(preferredName)
                ? Path.GetFileNameWithoutExtension(packagePath)
                : preferredName!;

            return ResolveName(outputRoot, name);
        }

        /// <summary>
        /// 解析转换批次目录：同名目录里如果只有本程序自己生成的产物，就直接复用（覆盖），
        /// 否则追加 " (2)"、" (3)"…——避免同一批图每转一次就多一个 "-frames (2)" 目录。
        /// </summary>
        public static string ResolveBatchDirectory(string outputRoot, string batchBaseName)
        {
            var name = string.IsNullOrWhiteSpace(batchBaseName) ? "output" : batchBaseName;
            var baseDirectory = ResolveName(outputRoot, name);

            if (!Directory.Exists(baseDirectory))
                return baseDirectory;

            return IsOwnBatchDirectory(baseDirectory) ? baseDirectory : NextFreeDirectory(outputRoot, name);
        }

        /// <summary>复用批次目录前清掉上一轮留下的产物，避免旧的 0007.jpg 混进新一批。</summary>
        public static void CleanBatchDirectory(string batchDirectory)
        {
            if (!Directory.Exists(batchDirectory))
                return;

            var directoryName = Path.GetFileName(Path.TrimEndingDirectorySeparator(batchDirectory));

            foreach (var path in Directory.EnumerateFileSystemEntries(batchDirectory))
            {
                if (Directory.Exists(path))
                    continue;

                if (!IsBatchArtifact(directoryName, Path.GetFileName(path)))
                    continue;

                try
                {
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 删不掉就让后面的覆盖写兜底，不因此中断转换。
                }
            }
        }

        private static bool IsOwnBatchDirectory(string directory)
        {
            try
            {
                var directoryName = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));

                foreach (var path in Directory.EnumerateFileSystemEntries(directory))
                {
                    if (Directory.Exists(path))
                        return false;

                    if (!IsBatchArtifact(directoryName, Path.GetFileName(path)))
                        return false;
                }

                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// 本程序在批次目录里可能产出的文件名：source.gif / source.mp4 / 0001.jpg|png / manifest.json；
        /// 另有按目录名派生的两种：音频合流写 &lt;目录名&gt;.mp4（如 clip-audio/clip-audio.mp4），
        /// 目录合成写 &lt;去掉 -compose 的名字&gt;.mp4（如 scene-compose/scene.mp4）。
        /// </summary>
        private static bool IsBatchArtifact(string directoryName, string fileName)
        {
            if (string.Equals(fileName, "source.gif", StringComparison.OrdinalIgnoreCase)
                || string.Equals(fileName, "source.mp4", StringComparison.OrdinalIgnoreCase)
                || string.Equals(fileName, "manifest.json", StringComparison.OrdinalIgnoreCase))
                return true;

            var extension = Path.GetExtension(fileName);

            var stemName = Path.GetFileNameWithoutExtension(fileName);

            if (string.Equals(extension, ".mp4", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(stemName, directoryName, StringComparison.OrdinalIgnoreCase)
                    || (directoryName.EndsWith("-compose", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(stemName, directoryName[..^"-compose".Length], StringComparison.OrdinalIgnoreCase))))
                return true;

            if (!string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase))
                return false;

            var stem = Path.GetFileNameWithoutExtension(fileName);

            if (stem.Length != 4)
                return false;

            foreach (var c in stem)
            {
                if (!char.IsAsciiDigit(c))
                    return false;
            }

            return true;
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
                json.WriteString("path", Path.GetFullPath(packagePath));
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

            // 不可信的标题（..\..\、盘符、ADS、保留设备名…）先压平改名，再交给 SafePath 复核。
            var flattened = FileNameSanitizer.Flatten(name);
            if (SafePath.TryResolve(outputRoot, flattened, out var sanitized, out _))
                return sanitized;

            // 极端情况下连净化结果也不合法：退回固定目录名，绝不把未经校验的路径交给文件系统。
            return SafePath.TryResolve(outputRoot, "package", out var fixedName, out _)
                ? fixedName
                : Path.Combine(Path.GetFullPath(outputRoot), "package");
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

                if (!schema.TryGetInt32(out var schemaVersion))
                    return false;

                // schema 1 → 2 加了 path：老目录仍可按「文件名 + 大小 + 时间」复用，
                // 新写的目录必须路径也一致，否则 Wallpaper 包里两个同名 scene.pkg 会被认成同一个。
                if (schemaVersion != FingerprintSchema && schemaVersion != LegacyFingerprintSchema)
                    return false;

                if (schemaVersion == FingerprintSchema)
                {
                    if (!root.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String)
                        return false;

                    if (!string.Equals(
                            path.GetString(),
                            Path.GetFullPath(packagePath),
                            StringComparison.OrdinalIgnoreCase))
                        return false;
                }

                if (!root.TryGetProperty("source", out var source) || source.ValueKind != JsonValueKind.String)
                    return false;

                if (!string.Equals(source.GetString(), Path.GetFileName(packagePath), StringComparison.Ordinal))
                    return false;

                var info = new FileInfo(packagePath);

                if (!root.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number)
                    return false;

                if (!size.TryGetInt64(out var recordedSize) || recordedSize != info.Length)
                    return false;

                if (!root.TryGetProperty("mtimeUtcTicks", out var ticks) || ticks.ValueKind != JsonValueKind.Number)
                    return false;

                return ticks.TryGetInt64(out var recordedTicks) && recordedTicks == info.LastWriteTimeUtc.Ticks;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException
                                           || ex is InvalidOperationException || ex is FormatException || ex is OverflowException)
            {
                // 指纹损坏按「不是同一个包」处理，宁可多建一个目录也不误删用户已有产出。
                return false;
            }
        }
    }
}
