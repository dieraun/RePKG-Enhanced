namespace RePKG.Core.Texture
{
    /// <summary>GIF 帧矩形（整数视图）；需要浮点语义的编码器可读取 Exact* 保留值。</summary>
    public readonly record struct TexFrameInfoInfo(int X, int Y, int Width, int Height)
    {
        public int ImageId { get; init; }
        public float Frametime { get; init; }
        public float ExactX { get; init; }
        public float ExactY { get; init; }
        public float ExactWidth { get; init; }
        public float ExactHeight { get; init; }
        public float WidthY { get; init; }
        public float HeightX { get; init; }
    }
}
