// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 命令行参数模型。刻意不复用原版的 CommandLineParser（反射式，NativeAOT 不友好），
// 也不保留 interactive 子模式（无法在裁剪/单文件环境里可靠工作）。

using System.Collections.Generic;

namespace RePKG.Cli
{
    public enum CliCommand
    {
        Extract,
        Info,
        Tex,
        Help,
        Version,
        Update
    }

    /// <summary>解析后的命令行参数。</summary>
    public sealed class CliOptions
    {
        public CliCommand Command { get; set; } = CliCommand.Extract;

        /// <summary>位置参数：extract/info 为 pkg 文件或目录；tex 为 .tex 文件或目录。</summary>
        public List<string> Inputs { get; } = new List<string>();

        public string? Output { get; set; }

        public IReadOnlyCollection<string> OnlyExtensions { get; set; } = System.Array.Empty<string>();

        public IReadOnlyCollection<string> IgnoreExtensions { get; set; } = System.Array.Empty<string>();

        /// <summary>不保留 pkg 内的目录结构。</summary>
        public bool SingleDirectory { get; set; }

        /// <summary>目录输入时递归查找。</summary>
        public bool Recursive { get; set; }

        /// <summary>用 project.json 里的 title 作为输出子目录名。</summary>
        public bool UseName { get; set; }

        /// <summary>把 project.json 一并写出。</summary>
        public bool CopyProject { get; set; }

        /// <summary>不做 TEX 转换，原样导出 .tex。</summary>
        public bool NoTexConvert { get; set; }

        public bool Overwrite { get; set; }

        public bool NoLog { get; set; }

        /// <summary>在每个包的输出目录写一份 manifest.json 资源清单。</summary>
        public bool Manifest { get; set; }

        public bool Json { get; set; }

        public int? Concurrency { get; set; }

        public int? QueueCapacity { get; set; }

        /// <summary>默认条目筛选模式（media|all|none）；null 表示未显式指定。</summary>
        public string? DefaultSelection { get; set; }

        /// <summary>单个 .tex 条目大小上限（MB）；null 表示未显式指定，0 表示回退默认。</summary>
        public int? TexMaxEntryMb { get; set; }

        /// <summary>PNG 压缩等级（1|6|9）；null 表示跟随设置。</summary>
        public int? PngLevel { get; set; }

        /// <summary>导出结束后打印分段计时表（<c>--stats</c>）。</summary>
        public bool Stats { get; set; }

        /// <summary>快速模式：等价于 --no-tex-convert + 不逐条进度 + FastMode（<c>--fast</c>）。</summary>
        public bool Fast { get; set; }

        /// <summary>导出后把包内视频（materials 优先，递归兜底）与 ogg/mp3 混成 MP4（<c>--compose-mp4</c>）。</summary>
        public bool ComposeMp4 { get; set; }

        /// <summary>同名输出目录已存在时的处理方式（auto|suffix，<c>--package-dir</c>）。</summary>
        public string PackageDirectory { get; set; } = "auto";

    // 待确认：T2 任务卡要求 CLI 提供这三个参数，但当前 CLI 没有图片序列转 MP4 的命令入口
    // （转换只在 GUI 的 ConversionEngine 路径上）；此处先按 13.3 解析并保留默认值，等有消费者时接线。
    public int ImageHoldMilliseconds { get; set; } = 1000;

    public int LoopCount { get; set; } = 1;

    public string VideoCodec { get; set; } = string.Empty;

    // 待确认：与上面三个参数相同，CLI 暂无转换入口；先解析并写进 --json，等有消费者时接线。
    /// <summary>Windows 播放器兼容模式（<c>--compat-mode</c>）。</summary>
    public bool CompatibilityMode { get; set; }

        public bool Verbose { get; set; }

        /// <summary>只检查更新，不做任何导出（<c>--check-update</c>）。</summary>
        public bool CheckUpdate { get; set; }
    }
}
