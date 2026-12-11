// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 原生 FFmpeg 库的定位：优先程序目录，其次环境变量 REPKG_FFMPEG_PATH。
// 与 NativeBootstrap 的自解压思路一致：这里只负责告诉 FFmpeg.AutoGen "dll 在哪"，
// 加载由 AutoGen 自己做（进程内，不涉及任何子进程）。

using System;
using System.IO;
using FFmpeg.AutoGen;

namespace RePKG.Muxing
{
    internal static class NativeFfmpeg
    {
        /// <summary>覆盖原生库目录的环境变量。</summary>
        internal const string DirectoryVariable = "REPKG_FFMPEG_PATH";

        /// <summary>最小可用集合；缺任何一个都视为不可用。</summary>
        private static readonly string[] RequiredLibraries =
        {
            "avcodec-63.dll",
            "avformat-63.dll",
            "avutil-61.dll",
            "swresample-7.dll",
            "swscale-10.dll"
        };

        private static readonly object Gate = new object();

        private static bool _attempted;
        private static bool _ready;
        private static string? _directory;
        private static string? _version;
        private static string? _configuration;
        private static string? _lastError;

        /// <summary>实际使用的原生库目录；不可用时为 null。</summary>
        internal static string? Directory => _directory;

        /// <summary>原生库版本号（av_version_info），不可用时为 null。</summary>
        internal static string? Version => _version;

        /// <summary>原生库构建配置（avcodec_configuration），不可用时为 null。</summary>
        internal static string? Configuration => _configuration;

        /// <summary>当前原生构建是否包含指定编码器（仅在库已就绪时有意义）。</summary>
        internal static unsafe bool HasEncoder(AVCodecID codecId) => ffmpeg.avcodec_find_encoder(codecId) != null;

        /// <summary>
        /// 幂等初始化。返回 false 时 <paramref name="error"/> 带有可读原因。
        /// 不抛异常：调用方（<see cref="Mp4Composer.IsAvailable"/>）需要的是布尔值。
        /// </summary>
        internal static bool EnsureReady(out string? error)
        {
            lock (Gate)
            {
                if (_attempted)
                {
                    error = _lastError;
                    return _ready;
                }

                _attempted = true;

                try
                {
                    foreach (var candidate in Candidates())
                    {
                        if (candidate == null || !HasRequiredLibraries(candidate))
                            continue;

                        if (TryLoad(candidate))
                        {
                            _ready = true;
                            _directory = candidate;
                            _lastError = null;
                            error = null;
                            return true;
                        }
                    }

                    _lastError = Mp4ComposeUnavailableException.DefaultMessage;
                }
                catch (Exception ex)
                {
                    _lastError = "进程内 FFmpeg 初始化失败：" + ex.GetType().Name + ": " + ex.Message;
                }

                error = _lastError;
                return false;
            }
        }

        private static string?[] Candidates()
        {
            var env = Environment.GetEnvironmentVariable(DirectoryVariable);

            return new[]
            {
                AppContext.BaseDirectory,
                string.IsNullOrWhiteSpace(env) ? null : env
            };
        }

        private static bool HasRequiredLibraries(string directory)
        {
            foreach (var library in RequiredLibraries)
            {
                if (!File.Exists(Path.Combine(directory, library)))
                    return false;
            }

            return true;
        }

        private static bool TryLoad(string directory)
        {
            try
            {
                // AutoGen 会把这个目录和 dll 名拼起来加载；设置一次即对全部函数生效。
                ffmpeg.RootPath = directory;
                ffmpeg.av_log_set_level(ffmpeg.AV_LOG_FATAL);

                var info = ffmpeg.av_version_info();

                if (string.IsNullOrEmpty(info))
                    return false;

                _version = info;
                _configuration = ffmpeg.avcodec_configuration();
                return true;
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is DllNotFoundException || ex is BadImageFormatException || ex is EntryPointNotFoundException)
            {
                // 目录里是别的 FFmpeg 大版本时，AutoGen 的桩会抛 NotSupportedException（错误信息有误导性）。
                _version = null;
                _configuration = null;
                ffmpeg.RootPath = null;
                return false;
            }
        }
    }
}
