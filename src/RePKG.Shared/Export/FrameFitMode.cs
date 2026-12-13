// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 图片序列尺寸不一致时的画布策略：补边 / 裁剪 / 直接报错。

namespace RePKG.Shared.Conversion
{
    /// <summary>一次图片序列转换里，帧尺寸与基准画布不一致时的处理方式。</summary>
    public enum FrameFitMode
    {
        /// <summary>等比缩放后居中补黑边，画布取第一张图的尺寸（默认，不丢内容）。</summary>
        Pad = 0,

        /// <summary>等比放大后居中裁剪填满画布，画布取第一张图的尺寸（会裁掉边缘）。</summary>
        Crop = 1,

        /// <summary>尺寸不一致直接报错，不做任何缩放（旧行为）。</summary>
        Reject = 2
    }
}
