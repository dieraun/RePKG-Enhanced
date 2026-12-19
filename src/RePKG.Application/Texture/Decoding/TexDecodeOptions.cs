#nullable enable
namespace RePKG.Application.Texture.Decoding
{
    /// <summary>
    /// 解码计划：MaxMipmapBytes 是所选层存储/解压上限；MaxDecodeBytes 是本张 TEX 累计估算解码预算；
    /// MipmapLevel 显式指定只解哪一级（null 按第 0 级）；Decompress=false 时只取存储像素（视频封面原样字节）。
    /// </summary>
    public sealed record TexDecodeOptions(
        long MaxMipmapBytes,
        long MaxDecodeBytes,
        int? MipmapLevel = null,
        bool Decompress = true);
}
