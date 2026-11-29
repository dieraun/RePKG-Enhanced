using System;

namespace RePKG.Application.Exceptions
{
    /// <summary>
    /// 单条 mipmap 的字节数超过上限时抛出。
    /// 调用方可以据此把"上限太小"和"数据损坏"区分开，并把实际上限写进错误信息。
    /// </summary>
    public sealed class TexEntryLimitException : UnsafeTexException
    {
        /// <summary>实际读到的字节数。</summary>
        public long ByteCount { get; }

        /// <summary>当前生效的上限。</summary>
        public long Limit { get; }

        public TexEntryLimitException(long byteCount, long limit)
            : base($"Mipmap byte count exceeds maximum size: {byteCount}/{limit}", true)
        {
            ByteCount = byteCount;
            Limit = limit;
        }
    }
}
