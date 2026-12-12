// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 帮助文本：2.0.0 起由本地化表提供中英两份（见 RePKG.Shared/Localization/CatalogCli.cs）。

using RePKG.Shared;
using RePKG.Shared.Localization;

namespace RePKG.Cli
{
    public static class HelpText
    {
        /// <summary>当前版本号（与 AssemblyInformationalVersion 保持一致）。</summary>
        public static string Version => AppInfo.Version;

        /// <summary>渲染当前语言的帮助文本。</summary>
        public static string Render(ILocalizer localizer)
            => localizer.Format("cli.help", AppInfo.Version) + ExtraOptions(localizer);

        /// <summary>
        /// 2.1 新增参数的帮助。帮助正文在 Shared 的文案表里（CLI 不能改 Shared），
        /// 因此这里按当前语言追加在末尾，保持与正文相同的两列风格。
        /// </summary>
        private static string ExtraOptions(ILocalizer localizer)
        {
            if (localizer.IsChinese)
            {
                return
                    "\n附加选项：\n" +
                    "      --default-select <all|media|media-only|recommended|text|audio|other|none>\n" +
                    "                                        默认条目筛选；media = 旧语义（贴图/音频/成品媒体）\n" +
                    "      --tex-max-entry-mb <n>            每条 TEX 条目的字节上限（MB，0 表示回退默认）\n" +
                    "      --png-level <1|6|9>               PNG 压缩等级（默认跟随设置）\n" +
                    "      --stats                          结束后打印分段计时表\n" +
                    "      --fast                           快速模式：不转 TEX、不逐条进度\n" +
                    "      --compose-mp4                    导出后用包内视频（materials 优先，递归兜底）与 ogg/mp3 合成 MP4\n" +
                    "      --package-dir <auto|suffix>      " + localizer.Get("cli.opt.packageDir") + "\n" +
                    "      --image-hold-ms <20-10000>       " + localizer.Get("cli.opt.imageHoldMs") + "（本版本不支持）\n" +
                    "      --loops <1-10>                   " + localizer.Get("cli.opt.loops") + "（本版本不支持）\n" +
                    "      --video-codec <name>             " + localizer.Get("cli.opt.videoCodec") + "（本版本不支持）\n" +
                    "      --compat-mode                    " + localizer.Get("cli.opt.compatMode") + "（本版本不支持）\n";
            }

            return
                "\nAdditional options:\n" +
                "      --default-select <all|media|media-only|recommended|text|audio|other|none>\n" +
                "                                        Default entry selection; media = legacy textures/audio/finished media\n" +
                "      --tex-max-entry-mb <n>            Per-TEX entry byte limit in MB (0 = use default)\n" +
                "      --png-level <1|6|9>              PNG compression level (defaults to settings)\n" +
                "      --stats                          Print the stage timing table after export\n" +
                "      --fast                           Fast mode: no TEX conversion, no per-entry progress\n" +
                "      --compose-mp4                    Compose MP4 from package videos (materials first, recursive fallback) and ogg/mp3\n" +
                "      --package-dir <auto|suffix>      " + localizer.Get("cli.opt.packageDir") + "\n" +
                "      --image-hold-ms <20-10000>      " + localizer.Get("cli.opt.imageHoldMs") + " (not supported in this build)\n" +
                "      --loops <1-10>                  " + localizer.Get("cli.opt.loops") + " (not supported in this build)\n" +
                "      --video-codec <name>            " + localizer.Get("cli.opt.videoCodec") + " (not supported in this build)\n" +
                "      --compat-mode                   " + localizer.Get("cli.opt.compatMode") + " (not supported in this build)\n";
        }
    }
}
