using System;
using System.IO;
using System.Text.Json.Nodes;
using RePKG.Shared.Paths;
using Xunit;

namespace RePKG.Tests.Shared.Paths
{
    /// <summary>v5.0.0 审查修复回归：保留设备名、不可信标题的冲突路径净化、损坏指纹不抛异常。</summary>
    public sealed class PathReviewV5Tests : IDisposable
    {
        private readonly string _dir;

        public PathReviewV5Tests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "repkg-paths-v5-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_dir))
                    Directory.Delete(_dir, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        [Theory]
        [InlineData("CON", "_CON")]
        [InlineData("con", "_con")]
        [InlineData("PRN", "_PRN")]
        [InlineData("AUX", "_AUX")]
        [InlineData("NUL", "_NUL")]
        [InlineData("COM1", "_COM1")]
        [InlineData("LPT9", "_LPT9")]
        [InlineData("CON.txt", "_CON.txt")]
        [InlineData("nul.tar.gz", "_nul.tar.gz")]
        [InlineData("CON.", "_CON")]
        [InlineData("materials/CON.tex", "materials_CON.tex")]
        [InlineData("materials/CON", "materials_CON")]
        [InlineData("COM0.bin", "COM0.bin")]
        [InlineData("console.txt", "console.txt")]
        public void Flatten_PrefixesOnlyWindowsReservedDeviceNames(string input, string expected)
        {
            Assert.Equal(expected, FileNameSanitizer.Flatten(input));
        }

        [Theory]
        [InlineData("..\\..\\escape")]
        [InlineData("..\\..\\..\\escape")]
        [InlineData("CON")]
        [InlineData("CON.txt")]
        [InlineData("NUL.tar.gz")]
        [InlineData("bad:name")]
        [InlineData("COM1")]
        [InlineData("\\\\server\\share\\evil")]
        [InlineData("sub/../../escape")]
        public void ResolvePackageBaseDirectory_UntrustedTitle_IsAlwaysUnderOutputRoot(string title)
        {
            var outputRoot = Path.Combine(_dir, "out-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outputRoot);
            var pkg = Path.Combine(_dir, "scene.pkg");
            File.WriteAllBytes(pkg, new byte[] { 1 });

            var resolved = PackageOutputPlanner.ResolvePackageBaseDirectory(pkg, outputRoot, title);

            var rootFull = Path.GetFullPath(outputRoot);
            Assert.True(Path.IsPathFullyQualified(resolved), "应返回已规范的绝对路径：" + resolved);
            Assert.Equal(rootFull, Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(resolved)));
            Assert.StartsWith(rootFull + Path.DirectorySeparatorChar, resolved, StringComparison.OrdinalIgnoreCase);

            // 能真正建出目录（保留设备名/非法字符已被改名，而不是创建时抛 DirectoryNotFoundException）。
            Directory.CreateDirectory(resolved);
            Assert.True(Directory.Exists(resolved));
        }

        [Fact]
        public void ResolvePackageBaseDirectory_DotDotTitle_DoesNotPointOutsideRoot()
        {
            var outputRoot = Path.Combine(_dir, "malicious", "out");
            Directory.CreateDirectory(outputRoot);
            var pkg = Path.Combine(_dir, "scene.pkg");
            File.WriteAllBytes(pkg, new byte[] { 1 });

            var resolved = PackageOutputPlanner.ResolvePackageBaseDirectory(pkg, outputRoot, "..\\..\\escape");

            Assert.Equal(Path.Combine(Path.GetFullPath(outputRoot), ".._.._escape"), resolved);
            Assert.False(resolved.Contains("\\escape", StringComparison.OrdinalIgnoreCase)
                         && !resolved.StartsWith(Path.GetFullPath(outputRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void ResolvePackageDirectory_CorruptFingerprintShapes_DoNotThrow_AndChooseNewSuffix()
        {
            var pkg = Path.Combine(_dir, "fingerprint.pkg");
            File.WriteAllBytes(pkg, new byte[] { 1, 2, 3, 4 });
            var fullPath = Path.GetFullPath(pkg).Replace("\\", "\\\\");
            var source = Path.GetFileName(pkg);
            var info = new FileInfo(pkg);

            var templates = new[]
            {
                "{\"schema\":1.5}",
                "{\"schema\":999999999999999999999999999}",
                "{\"schema\":\"2\"}",
                "{\"schema\":2,\"path\":\"__PATH__\",\"source\":\"__SOURCE__\",\"size\":1.5,\"mtimeUtcTicks\":1}",
                "{\"schema\":2,\"path\":\"__PATH__\",\"source\":\"__SOURCE__\",\"size\":999999999999999999999999,\"mtimeUtcTicks\":1}",
                "{\"schema\":2,\"path\":\"__PATH__\",\"source\":\"__SOURCE__\",\"size\":\"large\",\"mtimeUtcTicks\":1}",
                "{\"schema\":2,\"path\":\"__PATH__\",\"source\":\"__SOURCE__\",\"size\":" + info.Length + ",\"mtimeUtcTicks\":1.5}",
                "{\"schema\":2,\"path\":\"__PATH__\",\"source\":\"__SOURCE__\",\"size\":" + info.Length + ",\"mtimeUtcTicks\":999999999999999999999999}",
                "{\"schema\":2,\"path\":\"__PATH__\",\"source\":\"__SOURCE__\",\"size\":" + info.Length + ",\"mtimeUtcTicks\":\"ticks\"}"
            };

            var index = 0;
            foreach (var template in templates)
            {
                var root = Path.Combine(_dir, "case-" + index++);
                var existing = Path.Combine(root, "scene");
                Directory.CreateDirectory(existing);
                var json = template.Replace("__PATH__", fullPath).Replace("__SOURCE__", source);
                // 先确认模板本身是合法 JSON（损坏的是字段类型/数值，而不是文本语法）。
                JsonNode.Parse(json);
                File.WriteAllText(Path.Combine(existing, PackageOutputPlanner.FingerprintFileName), json);

                var resolved = PackageOutputPlanner.ResolvePackageDirectory(
                    pkg, root, "scene", PackageDirectoryMode.Auto, out var reusedExisting);

                Assert.False(reusedExisting, "损坏指纹不能当作同一个包：" + template);
                Assert.Equal(Path.Combine(root, "scene (2)"), resolved);
                Assert.True(Directory.Exists(existing), "原有目录必须保留");
            }
        }
    }
}
