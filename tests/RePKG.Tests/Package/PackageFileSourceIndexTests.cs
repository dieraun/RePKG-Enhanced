using System;
using System.IO;
using System.Linq;
using System.Text;
using RePKG.Application.Package;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Package
{
    /// <summary>Phase 1：PackageFileSource 打开时建 O(1) 路径索引，重复路径保留首次条目并单独计数。</summary>
    public sealed class PackageFileSourceIndexTests : IDisposable
    {
        private readonly string _dir;

        public PackageFileSourceIndexTests()
        {
            _dir = SyntheticPkgFactory.CreateWorkDirectory("source-index");
        }

        public void Dispose() => SyntheticPkgFactory.TryDeleteDirectory(_dir);

        [Fact]
        public void DuplicateAndNonAsciiPaths_FindReturnsFirstOccurrence()
        {
            var path = Path.Combine(_dir, "index.pkg");
            var header = SyntheticPkgFactory.BuildHeader(SyntheticPkgFactory.DefaultMagic, new[]
            {
                new SyntheticPkgFactory.EntrySpec("dup.txt", 3),
                new SyntheticPkgFactory.EntrySpec("预览/场景 图.jpg", 2),
                new SyntheticPkgFactory.EntrySpec("dup.txt", 4)
            });
            var data = Encoding.ASCII.GetBytes("AAA").Concat(Encoding.ASCII.GetBytes("CC")).Concat(Encoding.ASCII.GetBytes("BBBB")).ToArray();
            File.WriteAllBytes(path, header.Concat(data).ToArray());

            using var source = PackageFileSource.Open(path);

            Assert.Equal(3, source.Entries.Count);
            Assert.Equal(1, source.DuplicatePathCount);

            var first = source.FindEntry("dup.txt");
            Assert.NotNull(first);
            Assert.Equal(3, first.Length);
            Assert.Same(source.Entries[0], first);

            var unicode = source.FindEntry("预览/场景 图.jpg");
            Assert.NotNull(unicode);
            Assert.Equal(2, unicode.Length);
            using (var stream = source.OpenEntry(unicode))
            {
                var bytes = new byte[2];
                Assert.Equal(2, stream.Read(bytes, 0, 2));
                Assert.Equal("CC", Encoding.ASCII.GetString(bytes));
            }

            // 查找语义保持上游：Ordinal 区分大小写、缺失/空值返回 null。
            Assert.Null(source.FindEntry("DUP.TXT"));
            Assert.Null(source.FindEntry("missing"));
            Assert.Null(source.FindEntry(null));
        }
    }
}
