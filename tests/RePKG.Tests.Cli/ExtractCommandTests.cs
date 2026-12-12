// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
// 阶段 4 门禁：用合成 pkg 走完整 CLI 链路（参数解析 → ExportQueue → 流式内核 → 落盘），
// 并校验"批量里混入坏包/坏条目"时其余照常完成、退出码正确。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using RePKG.Cli;
using RePKG.Muxing;
using RePKG.Shared.Catalog;
using RePKG.Shared.Paths;
using RePKG.Shared.Settings;
using RePKG.TestSupport;
using SkiaSharp;
using Xunit;

namespace RePKG.Tests.Cli
{
    public sealed class ExtractCommandTests : IDisposable
    {
        private readonly string _root;
        private readonly SettingsStore _settings;

        public ExtractCommandTests()
        {
            _root = SyntheticPkgFactory.CreateWorkDirectory("cli-tests");
            // 2.1.0：extract 会读 settings.json；测试必须钉在临时目录上，不能碰 %APPDATA%。
            // 预置 defaultSelection=all，保持旧测试"不过滤"的行为预期。
            _settings = new SettingsStore(Path.Combine(_root, "settings.json"));
            _settings.Save(new AppSettings { DefaultSelection = DefaultSelectionMode.All });
        }

        public void Dispose() => SyntheticPkgFactory.TryDeleteDirectory(_root);

        [Fact]
        public void ExtractsEntriesAndWritesLog()
        {
            var pkg = Path.Combine(_root, "sample.pkg");
            var blob = new byte[4096];
            new Random(7).NextBytes(blob);

            SyntheticPkgFactory.CreateFromFiles(
                pkg,
                new Dictionary<string, byte[]>
                {
                    ["project.json"] = Encoding.UTF8.GetBytes("{\"title\":\"Sample\"}"),
                    ["a/readme.txt"] = Encoding.UTF8.GetBytes("hello world"),
                    ["a/b/blob.bin"] = blob
                });

            var output = Path.Combine(_root, "out");
            var result = Run("extract", pkg, "-o", output, "--no-tex-convert");

            Assert.Equal(0, result.ExitCode);

            var packageDir = Path.Combine(output, "sample");

            Assert.True(File.Exists(Path.Combine(packageDir, "a", "readme.txt")));
            Assert.Equal("hello world", File.ReadAllText(Path.Combine(packageDir, "a", "readme.txt")));
            Assert.Equal(blob, File.ReadAllBytes(Path.Combine(packageDir, "a", "b", "blob.bin")));
            Assert.True(File.Exists(Path.Combine(packageDir, "export-log.jsonl")));
        }

        [Fact]
        public void ConvertsTexEntryToPngAndJson()
        {
            var pkg = Path.Combine(_root, "tex.pkg");
            var tex = SyntheticTexFactory.CreateRaw(2, 2, new byte[]
            {
                255, 0, 0, 255, 0, 255, 0, 255,
                0, 0, 255, 255, 255, 255, 255, 255
            });

            SyntheticPkgFactory.CreateFromFiles(
                pkg,
                new Dictionary<string, byte[]> {["materials/icon.tex"] = tex});

            var output = Path.Combine(_root, "out-tex");
            var result = Run("extract", pkg, "-o", output);

            Assert.Equal(0, result.ExitCode);

            var packageDir = Path.Combine(output, "tex");
            var png = Path.Combine(packageDir, "materials", "icon.png");

            Assert.True(File.Exists(png));
            Assert.False(File.Exists(Path.Combine(packageDir, "materials", "icon.tex")));
            Assert.True(File.Exists(Path.Combine(packageDir, "materials", "icon.json")));

            var header = new byte[8];
            using (var stream = File.OpenRead(png))
                stream.ReadExactly(header);

            Assert.Equal(new byte[] {0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A}, header);
        }

        [Fact]
        public void RecursiveDirectory_AppliesExtensionFilter()
        {
            var nested = Path.Combine(_root, "wallpapers", "set", "inner");
            Directory.CreateDirectory(nested);

            SyntheticPkgFactory.CreateFromFiles(
                Path.Combine(nested, "one.pkg"),
                new Dictionary<string, byte[]>
                {
                    ["tex/a.tex"] = SyntheticTexFactory.CreateRaw(1, 1, new byte[] {1, 2, 3, 255}),
                    ["notes.txt"] = Encoding.UTF8.GetBytes("hello")
                });

            var output = Path.Combine(_root, "out-recursive");
            var result = Run("extract", Path.Combine(_root, "wallpapers"), "-r", "-o", output, "-e", "tex");

            Assert.Equal(0, result.ExitCode);

            var packageDir = Path.Combine(output, "one");

            Assert.True(File.Exists(Path.Combine(packageDir, "tex", "a.png")));
            Assert.False(File.Exists(Path.Combine(packageDir, "notes.txt")));
        }

        [Fact]
        public void CorruptPackage_FailsButOthersSucceed()
        {
            var good = Path.Combine(_root, "good.pkg");
            var bad = Path.Combine(_root, "bad.pkg");

            SyntheticPkgFactory.CreateFromFiles(
                good, new Dictionary<string, byte[]> {["ok.txt"] = Encoding.UTF8.GetBytes("ok")});

            File.WriteAllBytes(bad, Encoding.ASCII.GetBytes("not a pkg at all"));

            var output = Path.Combine(_root, "out-mixed");
            var result = Run("extract", good, bad, "-o", output, "--no-tex-convert");

            Assert.Equal(1, result.ExitCode);
            Assert.True(File.Exists(Path.Combine(output, "good", "ok.txt")));
            Assert.Contains("失败", result.Output);
        }

        [Fact]
        public void UnsafeEntryPath_IsSkippedAndDoesNotEscape()
        {
            var pkg = Path.Combine(_root, "unsafe.pkg");

            SyntheticPkgFactory.CreateFromFiles(
                pkg,
                new Dictionary<string, byte[]>
                {
                    ["../escape.txt"] = Encoding.UTF8.GetBytes("nope"),
                    ["safe.txt"] = Encoding.UTF8.GetBytes("yes")
                });

            var output = Path.Combine(_root, "out-unsafe");
            var result = Run("extract", pkg, "-o", output, "--no-tex-convert");

            Assert.Equal(0, result.ExitCode);
            Assert.True(File.Exists(Path.Combine(output, "unsafe", "safe.txt")));
            Assert.False(File.Exists(Path.Combine(output, "escape.txt")));
            Assert.False(File.Exists(Path.Combine(_root, "escape.txt")));

            var log = File.ReadAllText(Path.Combine(output, "unsafe", "export-log.jsonl"));
            Assert.Contains("entry.unsafe-path", log);
        }

        [Fact]
        public void OverwriteIsOffByDefault_ThenOn()
        {
            var pkg = Path.Combine(_root, "overwrite.pkg");

            SyntheticPkgFactory.CreateFromFiles(
                pkg, new Dictionary<string, byte[]> {["file.txt"] = Encoding.UTF8.GetBytes("v1")});

            var output = Path.Combine(_root, "out-overwrite");
            var target = Path.Combine(output, "overwrite", "file.txt");

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, "sentinel");

            // 指纹用来模拟「上次就是这个包解出来的」，让 planner 复用该目录，而不是另建 overwrite (2)。
            PackageOutputPlanner.WriteFingerprint(pkg, Path.GetDirectoryName(target)!);

            Assert.Equal(0, Run("extract", pkg, "-o", output, "--no-tex-convert").ExitCode);
            Assert.Equal("sentinel", File.ReadAllText(target));

            Assert.Equal(0, Run("extract", pkg, "-o", output, "--no-tex-convert", "--overwrite").ExitCode);
            Assert.Equal("v1", File.ReadAllText(target));
        }

        [Fact]
        public void CopyProjectAndUseName()
        {
            var pkg = Path.Combine(_root, "named.pkg");
            var projectJson = Encoding.UTF8.GetBytes("{\"title\":\"My Wallpaper\",\"type\":\"web\"}");

            SyntheticPkgFactory.CreateFromFiles(
                pkg,
                new Dictionary<string, byte[]>
                {
                    ["project.json"] = projectJson,
                    ["index.html"] = Encoding.UTF8.GetBytes("<html></html>")
                });

            var output = Path.Combine(_root, "out-named");
            var result = Run("extract", pkg, "-o", output, "-n", "-c", "--no-tex-convert");

            Assert.Equal(0, result.ExitCode);

            var packageDir = Path.Combine(output, "My Wallpaper");

            Assert.True(File.Exists(Path.Combine(packageDir, "project.json")));
            Assert.True(File.Exists(Path.Combine(packageDir, "index.html")));
        }

        [Fact]
        public void ConvertsAnimatedTexToGif()
        {
            var pkg = Path.Combine(_root, "animated.pkg");
            var rgba = new byte[]
            {
                255, 0, 0, 255, 255, 0, 0, 255, 0, 255, 0, 255, 0, 255, 0, 255,
                255, 0, 0, 255, 255, 0, 0, 255, 0, 255, 0, 255, 0, 255, 0, 255
            };

            var tex = SyntheticTexFactory.CreateGif(4, 2, rgba, new[]
            {
                new SyntheticTexFactory.GifFrameSpec(0, 0.10f, 0, 0, 2, 2),
                new SyntheticTexFactory.GifFrameSpec(0, 0.20f, 2, 0, 2, 2)
            }, gifWidth: 2, gifHeight: 2);

            SyntheticPkgFactory.CreateFromFiles(
                pkg, new Dictionary<string, byte[]> {["materials/quad.tex"] = tex});

            var output = Path.Combine(_root, "out-animated");
            var result = Run("extract", pkg, "-o", output);

            Assert.Equal(0, result.ExitCode);

            var gif = Path.Combine(output, "animated", "materials", "quad.gif");
            Assert.True(File.Exists(gif));

            using var stream = File.OpenRead(gif);
            using var codec = SKCodec.Create(stream);

            Assert.NotNull(codec);
            Assert.Equal(2, codec.FrameCount);
            Assert.Equal(2, codec.Info.Width);
            Assert.Equal(2, codec.Info.Height);

            var first = codec.FrameInfo[0].Duration;
            var second = codec.FrameInfo[1].Duration;

            Assert.InRange(first, 90, 110);
            Assert.InRange(second, 190, 210);
        }

        [Fact]
        public void InfoListsEntriesAndEmitsJson()
        {
            var pkg = Path.Combine(_root, "info.pkg");

            SyntheticPkgFactory.CreateFromFiles(
                pkg,
                new Dictionary<string, byte[]>
                {
                    ["one.txt"] = new byte[10],
                    ["two.txt"] = new byte[20]
                });

            var text = Run("info", pkg);
            Assert.Equal(0, text.ExitCode);
            Assert.Contains("one.txt", text.Output);
            Assert.Contains("two.txt", text.Output);

            var json = Run("info", pkg, "--json");
            Assert.Equal(0, json.ExitCode);

            using (var document = JsonDocument.Parse(json.Output))
            {
                Assert.Equal(2, document.RootElement.GetProperty("entryCount").GetInt32());
                Assert.Equal(2, document.RootElement.GetProperty("entries").GetArrayLength());
            }
        }

        [Fact]
        public void TexCommand_ConvertsStandaloneFile()
        {
            var texPath = Path.Combine(_root, "solo.tex");
            File.WriteAllBytes(texPath, SyntheticTexFactory.CreateRaw(2, 2, new byte[]
            {
                1, 2, 3, 255, 4, 5, 6, 255,
                7, 8, 9, 255, 10, 11, 12, 255
            }));

            var output = Path.Combine(_root, "out-tex-cmd");
            var result = Run("tex", texPath, "-o", output);

            Assert.Equal(0, result.ExitCode);
            Assert.True(File.Exists(Path.Combine(output, "solo.png")));
            Assert.True(File.Exists(Path.Combine(output, "solo.json")));
        }

        [Fact]
        public void UsageErrors_ReturnExitCodeTwo()
        {
            Assert.Equal(2, Run("extract").ExitCode);
            Assert.Equal(2, Run("extract", "--nope", "x.pkg").ExitCode);
            Assert.Equal(2, Run("extract", Path.Combine(_root, "missing.pkg")).ExitCode);
            Assert.Equal(0, Run("--help").ExitCode);
        }

        [Fact]
        public void Manifest_WritesResourceListNextToExports()
        {
            var pkg = Path.Combine(_root, "manifest.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["a.bin"] = new byte[] { 1, 2, 3 },
                ["sub/b.bin"] = new byte[] { 4, 5 }
            });

            var output = Path.Combine(_root, "out-manifest");
            var result = Run("extract", pkg, "-o", output, "--manifest", "--no-log");

            Assert.Equal(0, result.ExitCode);

            var manifestPath = Path.Combine(output, "manifest", "manifest.json");
            Assert.True(File.Exists(manifestPath));

            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            Assert.Equal(2, document.RootElement.GetProperty("entryCount").GetInt32());
            Assert.Equal(5, document.RootElement.GetProperty("totalBytes").GetInt64());
        }

        [Fact]
        public void Manifest_IsNotWrittenWithoutTheFlag()
        {
            var pkg = Path.Combine(_root, "nomanifest.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["a.bin"] = new byte[] { 1 }
            });

            var output = Path.Combine(_root, "out-nomanifest");
            var result = Run("extract", pkg, "-o", output, "--no-log");

            Assert.Equal(0, result.ExitCode);
            Assert.False(File.Exists(Path.Combine(output, "nomanifest", "manifest.json")));
        }

        [Fact]
        public void DefaultSelectNoneSkipsFilteredEntries()
        {
            var pkg = Path.Combine(_root, "select.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["readme.txt"] = Encoding.UTF8.GetBytes("hi")
            });

            var output = Path.Combine(_root, "out-select");
            var result = Run("extract", pkg, "-o", output, "--no-log", "--default-select", "none");

            Assert.Equal(0, result.ExitCode);
            Assert.All(
                Directory.GetFiles(output, "*", SearchOption.AllDirectories),
                file => Assert.Equal(PackageOutputPlanner.FingerprintFileName, Path.GetFileName(file)));
        }

        [Fact]
        public void ExplicitOverridesArePersistedToSettings()
        {
            var pkg = Path.Combine(_root, "persist.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["a.txt"] = Encoding.UTF8.GetBytes("x")
            });

            var result = Run(
                "extract", pkg, "-o", Path.Combine(_root, "out-persist"), "--no-log",
                "--tex-max-entry-mb", "64", "--png-level", "9", "--default-select", "all");

            Assert.Equal(0, result.ExitCode);

            var saved = _settings.Load();
            Assert.Equal(64, saved.TexMaxEntryMegabytes);
            Assert.Equal(9, saved.PngCompressionLevel);
            Assert.Equal(DefaultSelectionMode.All, saved.DefaultSelection);
        }

        [Fact]
        public void StatsPrintsStageTimingTable()
        {
            var pkg = Path.Combine(_root, "stats.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["a.txt"] = Encoding.UTF8.GetBytes("x")
            });

            var result = Run(
                "extract", pkg, "-o", Path.Combine(_root, "out-stats"), "--no-log", "--stats");

            Assert.Equal(0, result.ExitCode);
            Assert.Contains("分段耗时", result.Output);
            Assert.Contains("copy", result.Output);
        }

        [Fact]
        public void JsonOutputCarriesTexLimitAndStageTimings()
        {
            var pkg = Path.Combine(_root, "json.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["a.txt"] = Encoding.UTF8.GetBytes("x")
            });

            var result = Run(
                "extract", pkg, "-o", Path.Combine(_root, "out-json"), "--no-log", "--json");

            Assert.Equal(0, result.ExitCode);

            using (var document = JsonDocument.Parse(result.Output.Trim()))
            {
                var root = document.RootElement;

                Assert.True(root.TryGetProperty("skippedTexLimit", out var texLimit));
                Assert.Equal(0, texLimit.GetInt32());
                Assert.True(root.TryGetProperty("stageTimings", out var timings));
                Assert.Equal(10, timings.GetArrayLength());
                Assert.True(root.TryGetProperty("isSuccess", out var success));
                Assert.True(success.GetBoolean());
            }
        }

        [Fact]
        public void TexLimitAboveGuiCap_WarnsAndStillSucceeds()
        {
            var pkg = Path.Combine(_root, "tex-cap.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["a.txt"] = Encoding.UTF8.GetBytes("x")
            });

            var result = Run(
                "extract", pkg, "-o", Path.Combine(_root, "out-tex-cap"), "--no-log",
                "--tex-max-entry-mb", "4096");

            Assert.Equal(0, result.ExitCode);
            Assert.Contains("警告", result.Output);
            Assert.Contains("2048", result.Output);
        }

        [Fact]
        public void ComposeMp4_UsesMaterialsVideoAndSoundsAudio_KeepsPackageName()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 CLI 合成回归。");

            var pkg = Path.Combine(_root, "scene.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["project.json"] = Encoding.UTF8.GetBytes("{\"title\":\"Scene\"}"),
                ["materials/scene.mp4"] = File.ReadAllBytes(Fixture("sample-video.mp4")),
                ["sounds/bgm.ogg"] = File.ReadAllBytes(Fixture("sample-audio.ogg"))
            });

            var output = Path.Combine(_root, "out-compose");
            var result = Run("extract", pkg, "-o", output, "--no-log", "--compose-mp4");

            Assert.Equal(0, result.ExitCode);

            var composed = Path.Combine(output, "scene", "scene.pkg.mp4");

            Assert.True(File.Exists(composed));
            Assert.True(new FileInfo(composed).Length > 0);
            Assert.Contains("MP4 合成：成功 1", result.Output);
        }

        [Fact]
        public void ComposeMp4_WithoutAudio_ProducesSilentMp4()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 CLI 合成回归。");

            var pkg = Path.Combine(_root, "silent.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["materials/movie.mp4"] = File.ReadAllBytes(Fixture("sample-video.mp4"))
            });

            var output = Path.Combine(_root, "out-silent");
            var result = Run("extract", pkg, "-o", output, "--no-log", "--compose-mp4");

            Assert.Equal(0, result.ExitCode);
            Assert.True(File.Exists(Path.Combine(output, "silent", "silent.pkg.mp4")));
            Assert.Contains("MP4 合成：成功 1", result.Output);
        }

        [Fact]
        public void ComposeMp4_AcceptsMp3Suffix()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 CLI 合成回归。");

            var pkg = Path.Combine(_root, "mp3.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["movie.mp4"] = File.ReadAllBytes(Fixture("sample-video.mp4")),
                ["sounds/bgm.mp3"] = File.ReadAllBytes(Fixture("sample-audio.ogg"))
            });

            var output = Path.Combine(_root, "out-mp3");
            var result = Run("extract", pkg, "-o", output, "--no-log", "--compose-mp4");

            Assert.Equal(0, result.ExitCode);
            Assert.True(File.Exists(Path.Combine(output, "mp3", "mp3.pkg.mp4")));
            Assert.Contains("MP4 合成：成功 1", result.Output);
        }

        [Theory]
        [InlineData("--default-select", "weird")]
        [InlineData("--tex-max-entry-mb", "-1")]
        [InlineData("--tex-max-entry-mb", "9000")]
        [InlineData("--png-level", "2")]
        public void InvalidNewOptionValuesAreUsageErrors(string option, string value)
        {
            var pkg = Path.Combine(_root, "bad-option.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["a.txt"] = Encoding.UTF8.GetBytes("x")
            });

            var result = Run(
                "extract", pkg, "-o", Path.Combine(_root, "out-bad-option"), option, value);

            Assert.Equal(2, result.ExitCode);
        }

        [Fact]
        public void FastModeStillPrintsSummary()
        {
            var pkg = Path.Combine(_root, "fast.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["a.txt"] = Encoding.UTF8.GetBytes("x")
            });

            var result = Run(
                "extract", pkg, "-o", Path.Combine(_root, "out-fast"), "--no-log", "--fast");

            Assert.Equal(0, result.ExitCode);
            Assert.Contains("汇总", result.Output);
            Assert.Contains("tex-limit=", result.Output);
        }

        private sealed class RunResult
        {
            public int ExitCode;
            public string Output = string.Empty;
        }

        [Fact]
        public void PackageDirectories_GiveSameNamedPackagesDistinctFolders()
        {
            var first = Path.Combine(_root, "one", "scene.pkg");
            var second = Path.Combine(_root, "two", "scene.pkg");
            Directory.CreateDirectory(Path.GetDirectoryName(first)!);
            Directory.CreateDirectory(Path.GetDirectoryName(second)!);

            SyntheticPkgFactory.CreateFromFiles(
                first, new Dictionary<string, byte[]> {["file.txt"] = Encoding.UTF8.GetBytes("one")});
            SyntheticPkgFactory.CreateFromFiles(
                second, new Dictionary<string, byte[]> {["file.txt"] = Encoding.UTF8.GetBytes("two-two")});

            var output = Path.Combine(_root, "out-same-name");

            Assert.Equal(0, Run("extract", first, "-o", output, "--no-log").ExitCode);
            Assert.Equal(0, Run("extract", second, "-o", output, "--no-log").ExitCode);

            Assert.Equal("one", File.ReadAllText(Path.Combine(output, "scene", "file.txt")));
            Assert.Equal("two-two", File.ReadAllText(Path.Combine(output, "scene (2)", "file.txt")));

            // 同一个包再解一次：指纹相同，仍落 scene，不产生 scene (3)。
            Assert.Equal(0, Run("extract", first, "-o", output, "--no-log").ExitCode);
            Assert.False(Directory.Exists(Path.Combine(output, "scene (3)")));
            Assert.Contains(
                PackageOutputPlanner.FingerprintFileName,
                Directory.GetFiles(Path.Combine(output, "scene")).Select(Path.GetFileName));
        }

        [Fact]
        public void TexOverLimitReturnsNonZeroAndExplainsSkip()
        {
            var tex = WriteLargeTex("big.tex");
            var output = Path.Combine(_root, "tex-out-limit");

            var result = Run("tex", tex, "-o", output, "--tex-max-entry-mb", "1");

            Assert.Equal(1, result.ExitCode);
            Assert.Contains("超过单条上限", result.Output);
            // 单文件模式超限只跳过，不复制原始 .tex；源文件保持原位。
            Assert.True(File.Exists(tex));
            Assert.False(File.Exists(Path.Combine(output, "big.png")));
        }

        [Fact]
        public void TexUsesSettingsLimitWhenNoCliFlag()
        {
            _settings.Save(new AppSettings { DefaultSelection = DefaultSelectionMode.All, TexMaxEntryMegabytes = 1 });

            // settings.json 生效值被 TexLimits 夹到最低 32 MB，所以造一张 4096×2048（32 MiB）的图超过它。
            var tex = WriteLargeTex("settings.tex", 4096, 2048);
            var output = Path.Combine(_root, "tex-out-settings");

            var result = Run("tex", tex, "-o", output);

            Assert.Equal(1, result.ExitCode);
            Assert.False(File.Exists(Path.Combine(output, "settings.png")));
        }

        [Fact]
        public void TexPngLevelAndJsonSummaryStayGreen()
        {
            var tex = Path.Combine(_root, "small.tex");
            File.WriteAllBytes(tex, SyntheticTexFactory.CreateRaw(2, 2, new byte[]
            {
                255, 0, 0, 255, 0, 255, 0, 255,
                0, 0, 255, 255, 255, 255, 255, 255
            }));

            var output = Path.Combine(_root, "tex-out-json");
            var result = Run("tex", tex, "-o", output, "--png-level", "9", "--json");

            Assert.Equal(0, result.ExitCode);

            using var document = JsonDocument.Parse(result.Output);
            Assert.Equal(1, document.RootElement.GetProperty("succeeded").GetInt32());
            Assert.Equal(0, document.RootElement.GetProperty("skipped").GetInt32());
            Assert.True(document.RootElement.GetProperty("isSuccess").GetBoolean());
        }

        [Fact]
        public void SameNamePackagesWithIdenticalSizeAndTimeGetSeparateFolders()
        {
            // 壁纸包里很常见的现场：两个包都叫 scene.pkg、大小一样、同一批复制所以时间戳一样，
            // 只有所在文件夹不同。指纹必须把绝对路径算进去，否则两边会合流到同一个 materials。
            var firstFolder = Path.Combine(_root, "wallpaper-a");
            var secondFolder = Path.Combine(_root, "wallpaper-b");
            Directory.CreateDirectory(firstFolder);
            Directory.CreateDirectory(secondFolder);

            var first = Path.Combine(firstFolder, "scene.pkg");
            var second = Path.Combine(secondFolder, "scene.pkg");

            SyntheticPkgFactory.CreateFromFiles(first, new Dictionary<string, byte[]>
            {
                ["materials/scene/a.txt"] = Encoding.UTF8.GetBytes("a")
            });
            SyntheticPkgFactory.CreateFromFiles(second, new Dictionary<string, byte[]>
            {
                ["materials/scene/b.txt"] = Encoding.UTF8.GetBytes("b")
            });
            File.SetLastWriteTimeUtc(second, File.GetLastWriteTimeUtc(first));

            var output = Path.Combine(_root, "out-multi");
            var result = Run("extract", first, second, "-o", output, "--no-log");

            Assert.Equal(0, result.ExitCode);
            Assert.True(File.Exists(Path.Combine(output, "scene", "materials", "scene", "a.txt")));
            Assert.True(File.Exists(Path.Combine(output, "scene (2)", "materials", "scene", "b.txt")));
            Assert.False(File.Exists(Path.Combine(output, "scene", "materials", "scene", "b.txt")));
        }

        [Fact]
        public void ExtractingSamePackageTwiceReusesItsFolder()
        {
            var pkg = Path.Combine(_root, "reuse.pkg");
            SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
            {
                ["materials/scene/a.txt"] = Encoding.UTF8.GetBytes("a")
            });

            var output = Path.Combine(_root, "out-reuse");

            Assert.Equal(0, Run("extract", pkg, "-o", output, "--no-log", "--overwrite").ExitCode);
            Assert.Equal(0, Run("extract", pkg, "-o", output, "--no-log", "--overwrite").ExitCode);

            Assert.True(File.Exists(Path.Combine(output, "reuse", "materials", "scene", "a.txt")));
            Assert.False(Directory.Exists(Path.Combine(output, "reuse (2)")));
        }

        private string WriteLargeTex(string name, int width = 512, int height = 512)
        {
            // 512×512 RGBA = 1 MiB 像素，加 TEX 头后一定超过 1 MB 上限。
            var pixels = new byte[width * height * 4];
            new Random(11).NextBytes(pixels);
            var path = Path.Combine(_root, name);
            File.WriteAllBytes(path, SyntheticTexFactory.CreateRaw(width, height, pixels));
            return path;
        }

        private static string Fixture(string name)
            => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

        private RunResult Run(params string[] args)
        {
            var writer = new StringWriter();
            var error = new StringWriter();

            // 统一固定中文，避免断言依赖跑测试机器的系统语言（2.0.0 起文案可切换）
            var full = new List<string>(args.Length + 2) { "--lang", "zh" };
            full.AddRange(args);

            var exitCode = CliApp.Run(full.ToArray(), writer, error, _settings);

            return new RunResult
            {
                ExitCode = exitCode,
                Output = writer.ToString() + error.ToString()
            };
        }
    }
}
