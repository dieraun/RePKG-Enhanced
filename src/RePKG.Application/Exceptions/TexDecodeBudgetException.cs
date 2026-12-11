using System;

namespace RePKG.Application.Exceptions
{
    /// <summary>
    /// 解码 TEX 的累计估算内存超过预算时抛出。
    /// 调用方据此把"预算不够"与"数据损坏"区分开，并降级为原样导出 .tex。
    /// </summary>
    public sealed class TexDecodeBudgetException : UnsafeTexException
    {
        /// <summary>累计估算的解码后字节数（含当前 mipmap）。</summary>
        public long EstimatedBytes { get; }

        /// <summary>当前生效的解码内存预算（字节）。</summary>
        public long BudgetBytes { get; }

        public TexDecodeBudgetException(long estimatedBytes, long budgetBytes)
            : base($"解码后超出内存预算（估算 {ToMegabytes(estimatedBytes)} MB，预算 {ToMegabytes(budgetBytes)} MB）", true)
        {
            EstimatedBytes = estimatedBytes;
            BudgetBytes = budgetBytes;
        }

        private static long ToMegabytes(long bytes)
        {
            const long megabyte = 1024L * 1024L;

            return bytes <= 0 ? 0 : bytes / megabyte + (bytes % megabyte == 0 ? 0 : 1);
        }
    }
}
