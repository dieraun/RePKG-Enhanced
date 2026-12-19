using System;
using System.IO;

namespace RePKG.Shared.IO
{
    /// <summary>
    /// 原子写入：先写同目录下的临时文件，成功后一次性改名替换目标文件。
    ///
    /// 保证：
    /// <list type="bullet">
    /// <item>进程被中途杀掉、磁盘写满、解码抛异常 → 目标文件**不存在或仍是旧内容**，不会出现半截文件</item>
    /// <item>临时文件与目标同目录（同卷），改名是原子操作</item>
    /// <item><see cref="Commit"/> 前显式 <c>FlushToDisk</c>，避免掉电后留下长度为 0 的"成功"文件</item>
    /// <item>未提交就 <see cref="Dispose"/> → 删除临时文件，不留垃圾</item>
    /// </list>
    /// </summary>
    public sealed class AtomicFileWriter : IDisposable
    {
        /// <summary>新建或已知小于 256 KiB 的目标默认使用的小缓冲（64 KiB）：批量小文件不再每次分配 1 MiB。</summary>
        public const int SmallBufferSize = 64 * 1024;

        /// <summary>已知较大的目标或流式大文件显式使用的缓冲（1 MiB）。</summary>
        public const int LargeBufferSize = 1 << 20;

        /// <summary>目标已有内容达到此大小时按大文件选 1 MiB 缓冲；新文件与更小的文件用 64 KiB。</summary>
        public const long SmallFileThresholdBytes = 256 * 1024;

        private readonly string _targetPath;
        private readonly string _tempPath;
        private readonly bool _flushToDisk;
        private long _committedLength;
        private FileStream? _stream;
        private bool _committed;
        private bool _disposed;

        private AtomicFileWriter(string targetPath, string tempPath, FileStream stream, bool flushToDisk, int bufferSize)
        {
            _targetPath = targetPath;
            _tempPath = tempPath;
            _stream = stream;
            _flushToDisk = flushToDisk;
            BufferSize = bufferSize;
        }

        /// <summary>
        /// 按目标已知大小挑缓冲：已存在且 ≥ 256 KiB 用 1 MiB；新建目标或更小的目标用 64 KiB。
        /// 对即将覆盖的大文件保留大缓冲；小文件/逐帧输出显著降低 LOH/GC 压力。
        /// </summary>
        public static int SelectBufferSize(string targetPath)
        {
            try
            {
                var info = new FileInfo(Path.GetFullPath(targetPath));
                return info.Exists && info.Length >= SmallFileThresholdBytes ? LargeBufferSize : SmallBufferSize;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return SmallBufferSize;
            }
        }


        /// <summary>写入目标数据的流。只写不读，顺序写。</summary>
        public Stream Stream => _stream ?? throw new ObjectDisposedException(nameof(AtomicFileWriter));

        /// <summary>已写入的字节数；提交释放流后仍保留真实长度，供导出统计与进度使用。</summary>
        public long BytesWritten => _stream?.Length ?? _committedLength;

        /// <summary>临时文件绝对路径（诊断用）。</summary>
        public string TempPath => _tempPath;

        /// <summary>目标文件绝对路径。</summary>
        public string TargetPath => _targetPath;

        /// <summary>本次实际使用的 FileStream 缓冲字节数（诊断/测试用）。</summary>
        public int BufferSize { get; }

        /// <summary>
        /// 在 <paramref name="targetPath"/> 旁创建临时文件并返回写入器。
        /// 目标目录不存在时会创建。
        /// bufferSize 传 0（默认）时自动选择：已存在的大文件 1 MiB，新文件/小文件 64 KiB；
        /// 调用方也可显式传 <see cref="LargeBufferSize"/> 或 <see cref="SmallBufferSize"/>。
        /// flushToDisk 默认 true，保持设置/单文件等路径的强耐久保证；批量导出/逐帧输出可显式传 false，
        /// 只做 Flush 到操作系统缓存（原子写入仍然成立），由调用方按场景权衡掉电耐久。
        /// </summary>
        public static AtomicFileWriter Create(string targetPath, int bufferSize = 0, bool flushToDisk = true)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
                throw new ArgumentException("目标路径为空", nameof(targetPath));

            var target = Path.GetFullPath(targetPath);
            var directory = Path.GetDirectoryName(target);

            if (string.IsNullOrEmpty(directory))
                throw new ArgumentException($"目标路径没有父目录：'{targetPath}'", nameof(targetPath));

            if (bufferSize < 0)
                throw new ArgumentOutOfRangeException(nameof(bufferSize), bufferSize, "缓冲区不能为负");
            if (bufferSize == 0)
                bufferSize = SelectBufferSize(target);

            Directory.CreateDirectory(directory);

            // 同目录 + 随机后缀：既能原子改名，也不会与并发任务互相覆盖
            var temp = Path.Combine(
                directory,
                "." + Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N").Substring(0, 12) + ".tmp");

            var stream = new FileStream(
                temp,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize,
                FileOptions.SequentialScan);

            return new AtomicFileWriter(target, temp, stream, flushToDisk, bufferSize);
        }

        /// <summary>
        /// 落盘并原子替换目标文件。调用后写入器不可再用（Dispose 只清理状态）。
        /// </summary>
        public void Commit()
        {
            ThrowIfDisposed();

            if (_committed)
                throw new InvalidOperationException("已经提交过了");

            var stream = _stream!;

            // 默认先把数据刷到磁盘再改名，避免掉电留下 0 字节的"最终文件"；
            // 批量导出显式选择 flushToDisk:false 时仍先把用户态缓冲刷给操作系统，再原子改名。
            stream.Flush(flushToDisk: _flushToDisk);
            _committedLength = stream.Length;
            stream.Dispose();
            _stream = null;

            try
            {
                File.Move(_tempPath, _targetPath, overwrite: true);
                _committed = true;
            }
            catch
            {
                TryDelete(_tempPath);
                throw;
            }
        }

        /// <summary>放弃写入：关闭并删除临时文件，目标文件保持原样。</summary>
        public void Abort()
        {
            if (_disposed)
                return;

            _stream?.Dispose();
            _stream = null;
            TryDelete(_tempPath);
            _disposed = true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            if (!_committed)
            {
                _stream?.Dispose();
                _stream = null;
                TryDelete(_tempPath);
            }

            _disposed = true;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(AtomicFileWriter));
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException)
            {
                // 清理失败不该掩盖原始异常
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
