// 错误报告落盘与回落（T7 7.4）：报告必须带模式、版本、异常本体。
using System;
using System.IO;
using RePKG.Shared;
using RePKG.Shared.Diagnostics;
using Xunit;

namespace RePKG.Tests.Shared.Diagnostics
{
    public sealed class ErrorReportWriterTests : IDisposable
    {
        private readonly string _root;

        public ErrorReportWriterTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "repkg-err-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (Exception)
            {
            }
        }

        [Fact]
        public void WriteReport_WritesUnderErrorsFolderWithModeAndStackTrace()
        {
            var path = ErrorReportWriter.WriteReport(_root, Path.Combine(_root, "fallback"), "gui", "boom");

            Assert.StartsWith(Path.Combine(_root, "errors"), path);
            Assert.EndsWith("-gui.log", path);

            Assert.Contains("boom", File.ReadAllText(path));
        }

        [Fact]
        public void WriteReport_WhenPrimaryIsNotWritable_FallsBack()
        {
            // 让 <base>/errors 的父级是一个普通文件，CreateDirectory 必然失败
            var blocked = Path.Combine(_root, "blocked");
            File.WriteAllText(blocked, "not a directory");

            var fallback = Path.Combine(_root, "fallback");

            var path = ErrorReportWriter.WriteReport(blocked, fallback, "cli", "fallback-text");

            Assert.StartsWith(fallback, path);
            Assert.True(File.Exists(path));
            Assert.Contains("fallback-text", File.ReadAllText(path));
        }
    }
}
