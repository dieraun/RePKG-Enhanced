// 性能优化（v5.1 后）：预览页共享包源缓存。
// 背景：PreviewService 每次预览都会 PackageFileSource.Open（读完整条目表 + 建路径索引），
//       5 万条目的包一次约 100 ms；用户连续点选不同条目时这笔开销每张图都要付一次。
// 方案：按「路径 + 文件长度 + 最后修改时间」缓存一个只读 PackageFileSource；条目变化或切包时换新；
//       句柄用 FileShare.ReadWrite | FileShare.Delete 打开，不阻止其它程序改写/删除该包；
//       引用计数保证旧包源在正在进行的预览任务结束后才释放，避免切包时把进行中的读取句柄关掉。

using System;
using System.IO;
using System.Threading;
using RePKG.Application.Package;

namespace RePKG.Gui.Services
{
    /// <summary>一次预览持有的包源租约；Dispose 时归还引用，最后一个引用释放且已退休才关闭文件。</summary>
    internal sealed class PreviewPackageLease : IDisposable
    {
        private PreviewPackageSourceCache? _owner;
        private PreviewPackageSourceCache.Slot? _slot;

        internal PreviewPackageLease(PreviewPackageSourceCache owner, PreviewPackageSourceCache.Slot slot)
        {
            _owner = owner;
            _slot = slot;
        }

        public PackageFileSource Source => _slot!.Source;

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);

            if (owner != null)
                owner.Release(_slot!);

            _slot = null;
        }
    }

    /// <summary>单槽包源缓存（只服务预览页，同一时刻只关心当前选中的包）。</summary>
    internal sealed class PreviewPackageSourceCache : IDisposable
    {
        internal sealed class Slot
        {
            public string Path = string.Empty;
            public long Length;
            public long WriteTicks;
            public PackageFileSource Source = null!;
            public int RefCount;
            public bool Retired;
        }

        private readonly object _gate = new();
        private Slot? _current;
        private bool _disposed;

        /// <summary>
        /// 取得与文件戳匹配的包源租约；不匹配则重新打开（与旧行为相同会完整解析条目表）。
        /// 若缓存已释放返回 null，调用方走无缓存的旧路径即可。
        /// </summary>
        public PreviewPackageLease? Acquire(string path, long length, long writeTicks)
        {
            lock (_gate)
            {
                if (_disposed)
                    return null;

                if (_current != null
                    && _current.Path == path
                    && _current.Length == length
                    && _current.WriteTicks == writeTicks)
                {
                    _current.RefCount++;
                    return new PreviewPackageLease(this, _current);
                }

                // 打开失败时不破坏旧槽位，异常交给预览层按既有的“预览失败”提示处理。
                var source = PackageFileSource.Open(path, share: FileShare.ReadWrite | FileShare.Delete);
                var slot = new Slot
                {
                    Path = path,
                    Length = length,
                    WriteTicks = writeTicks,
                    Source = source,
                    RefCount = 1
                };

                var old = _current;
                _current = slot;
                RetireLocked(old);
                return new PreviewPackageLease(this, slot);
            }
        }

        internal void Release(Slot slot)
        {
            lock (_gate)
            {
                if (slot.RefCount > 0)
                    slot.RefCount--;

                if (slot.RefCount == 0 && slot.Retired)
                    slot.Source.Dispose();
            }
        }

        private void RetireLocked(Slot? slot)
        {
            if (slot == null)
                return;

            slot.Retired = true;

            if (slot.RefCount <= 0)
                slot.Source.Dispose();
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                    return;

                _disposed = true;
                var old = _current;
                _current = null;
                RetireLocked(old);
            }
        }
    }
}