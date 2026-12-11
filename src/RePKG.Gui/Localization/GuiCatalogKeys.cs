// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// GUI 侧新增文案：Shared 的 CatalogGui 不可在本次改动里修改，所以由 LocalizationResources
// 在挂资源字典前调用 Ensure 一次性补进文案表；无头测试里若没走 Apply，也只会显示键名，不会崩。

using RePKG.Shared.Localization;

namespace RePKG.Gui.Localization
{
    internal static class GuiCatalogKeys
    {
        private static readonly (string Key, string Chinese, string English)[] Entries =
        {
            ("gui.tab.preview", "预览", "Preview"),
            ("gui.tab.unpack", "解包", "Unpack"),
            ("gui.tab.convert", "转换", "Convert"),
            ("gui.tab.about", "关于", "About"),
            ("gui.defaultSelection", "默认选中", "Default selection"),
            ("gui.defaultSelection.media", "成品媒体（MP4/图片/TEX）", "Finished media (MP4/images/TEX)"),
            ("gui.defaultSelection.recommended", "推荐（媒体 + 音频）", "Recommended (media + audio)"),
            ("gui.defaultSelection.text", "文本", "Text"),
            ("gui.defaultSelection.audio", "音频", "Audio"),
            ("gui.defaultSelection.other", "其它", "Other"),
            ("gui.defaultSelection.all", "全部条目", "All entries"),
            ("gui.defaultSelection.none", "不选中", "None"),
            ("gui.filter.audio", "音频", "Audio"),
            ("gui.kind.audio", "音频", "audio"),
            ("gui.unpack.options", "导出选项", "Export options"),
            ("gui.export.failedEntries.title", "失败条目", "Failed entries"),
            ("gui.export.failedEntries.empty", "没有失败条目。", "No failed entries."),
            ("gui.includeMaterialJson", "随贴图导出材质 JSON", "Export material JSON with textures"),
            ("gui.perf.group", "性能", "Performance"),
            ("gui.entryConcurrency", "条目并行", "Entry parallelism"),
            ("gui.texLimit", "单条 TEX 转换上限", "Per-TEX conversion limit"),
            ("gui.previewLimit", "预览上限", "Preview limit"),
            ("gui.errorReport.path", "错误报告：{0}", "Error report: {0}"),
            ("gui.texLimit.unit", "MB", "MB"),
            ("gui.texLimit.memoryWarning",
                "上限 {0} MB 已超过物理内存的 1/4（约 {1} MB），导出大贴图时可能吃紧。",
                "Limit {0} MB exceeds one quarter of the physical memory (~{1} MB); large textures may be tight."),
            ("gui.pngLevel", "PNG 压缩等级", "PNG compression level"),
            ("gui.fastMode", "快速模式", "Fast mode"),
            ("gui.fastMode.hint",
                "快速模式：导出时关闭 TEX 转换与预览，不逐条汇报进度。",
                "Fast mode: TEX conversion and preview are off; per-entry progress is hidden."),
            ("gui.composeMp4", "导出后合成 MP4", "Compose MP4 after export"),
            ("gui.status.composing", "正在合成 MP4 …", "Composing MP4 …"),
            ("gui.status.composeDone", "MP4 合成：成功 {0} / 跳过 {1} / 失败 {2}",
                "MP4 composed: {0} ok / {1} skipped / {2} failed"),
            ("gui.toast.composeFailed", "MP4 合成失败 {0} 个：{1}", "MP4 composition failed for {0}: {1}"),
            ("gui.export.skippedTexLimit", "超限 {0}", "{0} over limit"),
            ("gui.progress.fastMode", "快速模式 · 包 {0}/{1}", "Fast mode · package {0}/{1}"),
            ("gui.preview.fastModeSuspended", "快速模式已开启，预览暂停。", "Fast mode is on; preview is paused."),
            ("gui.toast.exportFailed", "导出结束，但有 {0} 个条目失败，详见导出日志。", "Export finished with {0} failed item(s); see the export log."),
            ("gui.toast.exportError", "导出失败：{0}", "Export failed: {0}"),
            ("gui.startupCheck.title", "启动自检", "Startup check"),
            ("gui.native.missing",
                "原生库未加载：{0}\n解压目录：{1}",
                "Native libraries were not loaded: {0}\nCache directory: {1}"),
            ("gui.ffmpeg.missing",
                "{0}\n程序目录：{1}\n可设置环境变量 REPKG_FFMPEG_PATH 指定共享库目录。",
                "{0}\nApplication directory: {1}\nSet REPKG_FFMPEG_PATH to point at the shared libraries."),
            ("gui.codec.mpeg4Missing",
                "当前原生库不含 MPEG-4 编码器：视频编码与转换不可用。",
                "This native build has no MPEG-4 encoder: video encoding and conversion are unavailable."),
            ("gui.codec.aacMissing",
                "当前原生库不含 AAC 编码器：MP4 合成与音频转码不可用。",
                "This native build has no AAC encoder: MP4 composition and audio transcoding are unavailable."),
            ("gui.compose.unavailable.native",
                "原生库不可用，无法合成 MP4：{0}",
                "Native libraries are unavailable; MP4 composition is disabled: {0}"),
            ("gui.compose.unavailable.aac",
                "当前原生库不含 AAC 编码器，无法合成 MP4。",
                "This native build has no AAC encoder; MP4 composition is disabled."),
            ("gui.crash.title", "发生未预期的错误", "Unexpected error"),
            ("gui.crash.message",
                "程序遇到了未预期的错误，已写入错误报告：\n{0}\n\n建议重启程序。",
                "The application hit an unexpected error. A report was written to:\n{0}\n\nRestarting is recommended."),
            ("gui.crash.messageNoPath",
                "程序遇到了未预期的错误，但错误报告写入失败。\n\n建议重启程序。",
                "The application hit an unexpected error, but the report could not be written.\n\nRestarting is recommended."),
            ("gui.preview.binaryHead", "二进制文件 · {0} · 仅显示前 64 字节", "Binary file · {0} · first 64 bytes only"),
            ("gui.preview.tooLarge", "文件 {0} 超过预览上限 {1} MB，只显示文件信息。", "File {0} exceeds the {1} MB preview limit; only file information is shown."),
            ("gui.preview.texTooLarge", "该 TEX 没有能装进预览上限 {0} MB 的 mipmap，只显示文件信息。", "No mipmap of this TEX fits the {0} MB preview limit; only file information is shown."),
            ("gui.preview.texBudget", "解码后超出预览内存预算（{0} MB），只显示文件信息。", "Decoding would exceed the {0} MB preview memory budget; only file information is shown."),
            ("gui.preview.texInfo", "贴图 {0}×{1} · 显示第 {2} 级 / 共 {3} 级", "Texture {0}×{1} · level {2} of {3}"),
            ("gui.preview.texDowngraded", "已按预览上限降级为第 {0} 级（{1}×{2}）", "Downgraded to level {0} ({1}×{2}) for the preview limit"),
            ("gui.preview.gifInfo", "GIF 最多渲染 16 帧。", "At most 16 GIF frames are rendered."),
            ("gui.preview.nativeUnavailable", "原生库未加载，无法预览视频/音频：{0}", "Native libraries are not loaded; video/audio preview is unavailable: {0}"),
            ("gui.preview.mediaFailed", "媒体预览失败：{0}", "Media preview failed: {0}"),
            ("gui.preview.mediaNoFrame", "没有可解码的图像或音频帧。", "No decodable video frame or audio samples."),
            ("gui.preview.videoInfo", "{0}×{1} · {2} · {3}", "{0}×{1} · {2} · {3}"),
            ("gui.preview.audioInfo", "音频 {0} · {1}", "Audio {0} · {1}"),
            ("gui.preview.unknown", "未知", "unknown"),
            ("gui.preview.videoTexture", "该 TEX 是视频贴图，暂不内联播放；请导出后查看。", "This TEX contains a video texture; export it to view the video."),
            ("gui.preview.entryInfo", "{0} · 偏移 0x{1:X} · {2}", "{0} · offset 0x{1:X} · {2}"),
            ("gui.preview.packageInfo", "{0} · {1} · 作者 {2} · 修改 {3}", "{0} · {1} · author {2} · modified {3}"),
            ("gui.preview.authorUnknown", "未知作者", "unknown author"),
            ("gui.preview.modifiedUnknown", "未知时间", "unknown time"),
            ("gui.preview.allEntries", "全部条目", "All entries"),
            ("gui.preview.tree", "文件树", "File tree"),
            ("gui.notice.ok", "确定", "OK")
        };

        /// <summary>把缺失的 GUI 键补进文案表（幂等；已存在的不覆盖，所以重复 Apply 安全）。</summary>
        internal static void Ensure(LocalizationCatalog catalog)
        {
            foreach (var entry in Entries)
            {
                if (!catalog.Chinese.ContainsKey(entry.Key))
                    catalog.Add(entry.Key, entry.Chinese, entry.English);
            }
        }
    }
}
