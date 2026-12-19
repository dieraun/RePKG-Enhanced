namespace RePKG.Core.Texture
{
    /// <summary>不可变 TEX 头信息；数值与 TexHeader/上游读取器保持一致。</summary>
    public readonly record struct TexHeaderInfo(int Width, int Height, TexFormat Format, TexFlags Flags)
    {
        /// <summary>Header 声明的输出图像尺寸（PNG 左上角裁剪用）；默认等于纹理尺寸。</summary>
        public int ImageWidth { get; init; } = Width;
        public int ImageHeight { get; init; } = Height;

        public bool IsGif => (Flags & TexFlags.IsGif) != 0;
        public bool IsVideoTexture => (Flags & TexFlags.IsVideoTexture) != 0;
        public bool HasFlag(TexFlags flag) => (Flags & flag) == flag;
    }
}
