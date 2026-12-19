using System;
using System.IO;
using RePKG.Shared.IO;
using Xunit;

namespace RePKG.Tests.Shared.IO
{
    /// <summary>O6：按目标大小选择缓冲，小文件不再每次分配 1 MiB；显式缓冲覆盖仍然生效。</summary>
    public sealed class AtomicFileWriterReviewV5Tests : IDisposable
    {
        private readonly string _dir;

        public AtomicFileWriterReviewV5Tests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "repkg-atomic-v5-" + Guid.NewGuid().ToString("N"));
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

        [Fact]
        public void Create_SelectsSmallBufferForNewOrSmallTargets_AndLargeForLargeExistingTarget()
        {
            var fresh = Path.Combine(_dir, "fresh.bin");
            using (var writer = AtomicFileWriter.Create(fresh))
            {
                Assert.Equal(AtomicFileWriter.SmallBufferSize, writer.BufferSize);
                Assert.Equal(64 * 1024, writer.BufferSize);
                writer.Stream.Write(new byte[128], 0, 128);
                writer.Commit();
            }

            var small = Path.Combine(_dir, "small-existing.bin");
            File.WriteAllBytes(small, new byte[AtomicFileWriter.SmallFileThresholdBytes - 1]);
            using (var writer = AtomicFileWriter.Create(small, flushToDisk: false))
            {
                Assert.Equal(AtomicFileWriter.SmallBufferSize, writer.BufferSize);
                writer.Stream.WriteByte(42);
                writer.Commit();
            }

            var large = Path.Combine(_dir, "large-existing.bin");
            File.WriteAllBytes(large, new byte[AtomicFileWriter.SmallFileThresholdBytes]);
            using (var writer = AtomicFileWriter.Create(large, flushToDisk: false))
            {
                Assert.Equal(AtomicFileWriter.LargeBufferSize, writer.BufferSize);
                Assert.Equal(1 << 20, writer.BufferSize);
                writer.Stream.Write(new byte[] { 1, 2, 3 }, 0, 3);
                writer.Commit();
            }
        }

        [Fact]
        public void ExplicitBufferSize_OverridesAutomaticSelection()
        {
            var target = Path.Combine(_dir, "explicit.bin");
            File.WriteAllBytes(target, new byte[AtomicFileWriter.SmallFileThresholdBytes * 2]);

            using (var writer = AtomicFileWriter.Create(target, bufferSize: AtomicFileWriter.SmallBufferSize, flushToDisk: false))
            {
                Assert.Equal(AtomicFileWriter.SmallBufferSize, writer.BufferSize);
                writer.Stream.Write(new byte[] { 9 }, 0, 1);
                writer.Commit();
            }

            Assert.Equal(new byte[] { 9 }, File.ReadAllBytes(target));
            Assert.Throws<ArgumentOutOfRangeException>(() => AtomicFileWriter.Create(target, bufferSize: -1));
        }
    }
}
