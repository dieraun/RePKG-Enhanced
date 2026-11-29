using System;

namespace RePKG.Application.Exceptions
{
    /// <summary>
    /// Thrown on unorganic values.
    /// For example when entry count is way higher than usual
    /// </summary>
    public class UnsafeTexException : Exception
    {
        public UnsafeTexException(string reason) : base($"Unsafe TEX detected, reason: {reason}")
        {}

        /// <summary>
        /// 供子类给出完整、不再追加前缀的 <see cref="Exception.Message"/>。
        /// 只在文案必须逐字固定时使用（例如 <see cref="TexEntryLimitException"/>）。
        /// </summary>
        protected UnsafeTexException(string message, bool messageAlreadyFormatted)
            : base(messageAlreadyFormatted ? message : $"Unsafe TEX detected, reason: {message}")
        {}
    }
}