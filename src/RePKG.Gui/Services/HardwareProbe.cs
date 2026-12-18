// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 配置检测：读本机 CPU / 内存 / 显卡 / 磁盘，给一个「建议质量档」。
//
// 只读、不联网、不改设置。取不到的项目一律按「未知」处理，绝不弹异常：
// 老机器、虚拟机、没有独显的笔记本都要能正常给出建议。

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using RePKG.Shared.Localization;

namespace RePKG.Gui.Services
{
    /// <summary>本机配置快照 + 建议档位（0-8，与 Mp4EncodeQuality 一致）。</summary>
    public sealed class HardwareReport
    {
        public HardwareReport(
            string cpuName,
            int cores,
            double memoryGigabytes,
            string gpuName,
            double videoMemoryGigabytes,
            double diskFreeGigabytes,
            int suggestedTier,
            IReadOnlyList<string> details,
            IReadOnlyList<string> reasons)
        {
            CpuName = cpuName;
            Cores = cores;
            MemoryGigabytes = memoryGigabytes;
            GpuName = gpuName;
            VideoMemoryGigabytes = videoMemoryGigabytes;
            DiskFreeGigabytes = diskFreeGigabytes;
            SuggestedTier = suggestedTier;
            Details = details;
            Reasons = reasons;
        }

        public string CpuName { get; }

        public int Cores { get; }

        public double MemoryGigabytes { get; }

        public string GpuName { get; }

        /// <summary>显存；0 表示没有独立显卡或读不到。</summary>
        public double VideoMemoryGigabytes { get; }

        public double DiskFreeGigabytes { get; }

        /// <summary>0 最低 … 8 最高。</summary>
        public int SuggestedTier { get; }

        /// <summary>给人看的原始检测项（供折叠区展示）。</summary>
        public IReadOnlyList<string> Details { get; }

        /// <summary>为什么建议这个档位。</summary>
        public IReadOnlyList<string> Reasons { get; }
    }

    public static class HardwareProbe
    {
        /// <param name="outputDirectory">转换输出目录；用来算「输出盘剩余」，为空时退回系统盘。</param>
        /// <param name="localizer">界面语言；为空时用中文文案（测试与无 UI 场景）。</param>
        public static HardwareReport Probe(string? outputDirectory = null, ILocalizer? localizer = null)
        {
            var details = new List<string>();
            var reasons = new List<string>();

            var cpuName = ReadCpuName();
            var cores = Math.Max(1, Environment.ProcessorCount);
            var memoryGb = ReadMemoryGigabytes();
            var (gpuName, vramGb) = ReadGpu();
            var diskFreeGb = ReadDiskFreeGigabytes(outputDirectory);

            var unknown = Text(localizer, "hw.detail.unknown", "未知");

            details.Add(Format(localizer, "hw.detail.cpu", "CPU：{0}（{1} 个逻辑处理器）",
                string.IsNullOrWhiteSpace(cpuName) ? unknown : cpuName, cores));
            details.Add(Format(localizer, "hw.detail.memory", "内存：{0}",
                memoryGb > 0 ? memoryGb.ToString("0.0") + " GB" : unknown));

            string gpuText;

            if (string.IsNullOrWhiteSpace(gpuName))
                gpuText = Text(localizer, "hw.detail.gpuUnknown", "未知（读不到，不影响转换）");
            else if (vramGb > 0)
                gpuText = Format(localizer, "hw.detail.gpuVram", "{0}（显存约 {1} GB）", gpuName, vramGb.ToString("0.0"));
            else
                gpuText = Format(localizer, "hw.detail.gpuIntegrated", "{0}（核显或共享显存）", gpuName);

            details.Add(Format(localizer, "hw.detail.gpuLine", "显卡：{0}", gpuText));

            var root = string.IsNullOrWhiteSpace(outputDirectory)
                ? string.Empty
                : "（" + Path.GetPathRoot(Path.GetFullPath(outputDirectory)) + "）";

            details.Add(Format(localizer, "hw.detail.disk", "输出盘剩余：{0}{1}",
                diskFreeGb > 0 ? diskFreeGb.ToString("0.0") + " GB" : unknown, root));
            details.Add(Format(localizer, "hw.detail.os", "系统：{0}", RuntimeInformation.OSDescription));

            var tier = Recommend(cores, memoryGb, vramGb, reasons, cpuName, diskFreeGb, localizer);

            return new HardwareReport(
                string.IsNullOrWhiteSpace(cpuName) ? unknown : cpuName,
                cores,
                memoryGb,
                string.IsNullOrWhiteSpace(gpuName) ? unknown : gpuName,
                vramGb,
                diskFreeGb,
                tier,
                details,
                reasons);
        }

        private static string Text(ILocalizer? localizer, string key, string fallback)
            => localizer?.Get(key) ?? fallback;

        private static string Format(ILocalizer? localizer, string key, string fallback, params object[] args)
            => localizer?.Format(key, args) ?? string.Format(System.Globalization.CultureInfo.InvariantCulture, fallback, args);

        /// <summary>
        /// 档位建议：编码主要吃 CPU（除了硬件编码器，其余基本都是软件编码），显存只做加分。
        /// 第六轮修正：内存按 0.5 GB 容差判断（8 GB 机器实际报 7.9 GB），并且不再把双核机器
        /// 一律压到「极低」——双核 + 8 GB 给「低」，双核 + 4 GB 才给「极低」。
        /// </summary>
        internal static int Recommend(
            int cores,
            double memoryGb,
            double vramGb,
            List<string> reasons,
            string? cpuName = null,
            double diskFreeGb = 0,
            ILocalizer? localizer = null)
        {
            int tier;

            if (cores >= 16 && AtLeast(memoryGb, 32) && vramGb >= 12)
            {
                tier = 8;
                reasons.Add(Text(localizer, "hw.reason.max", "16 核以上、32 GB 内存、12 GB 以上显存，最高档没有压力。"));
            }
            else if (cores >= 12 && AtLeast(memoryGb, 32) && vramGb >= 8)
            {
                tier = 7;
                reasons.Add(Text(localizer, "hw.reason.veryHigh", "12 核以上、32 GB 内存、8 GB 以上显存，极高或最高都行。"));
            }
            else if (cores >= 8 && AtLeast(memoryGb, 16) && vramGb >= 6)
            {
                tier = 6;
                reasons.Add(Text(localizer, "hw.reason.high", "8 核以上、16 GB 内存、6 GB 以上显存，适合高档。"));
            }
            else if (cores >= 6 && AtLeast(memoryGb, 12) && vramGb >= 4)
            {
                tier = 5;
                reasons.Add(Text(localizer, "hw.reason.aboveMedium", "6 核以上、12 GB 内存、4 GB 级独显，中等偏上比较稳。"));
            }
            else if (cores >= 4 && AtLeast(memoryGb, 8) && vramGb >= 2)
            {
                tier = 4;
                reasons.Add(Text(localizer, "hw.reason.balancedGpu", "4 核以上、8 GB 内存、有入门独显，均衡档最合适。"));
            }
            else if (cores >= 4 && AtLeast(memoryGb, 8))
            {
                tier = 3;
                reasons.Add(Text(localizer, "hw.reason.balancedNoGpu", "4 核 + 8 GB 内存但没有独显，建议中等偏下。"));
            }
            else if (cores >= 2 && AtLeast(memoryGb, 8))
            {
                tier = 2;
                reasons.Add(Text(localizer, "hw.reason.dualCore8Gb", "双核 + 8 GB 内存：低档能稳出片，再往上编码时间会明显变长。"));
            }
            else if (cores >= 2 && AtLeast(memoryGb, 4))
            {
                tier = 1;
                reasons.Add(Text(localizer, "hw.reason.dualCoreLow", "双核且内存不足 8 GB，建议极低档，或先拿几十帧试跑。"));
            }
            else
            {
                tier = 1;
                reasons.Add(Text(localizer, "hw.reason.minimum", "单核或内存不足 4 GB，只能用最低档；帧数多时请耐心等待。"));
            }

            // 入门级 CPU（Pentium / Celeron / Atom 一类）核数够也可能很慢，封顶在中等偏下。
            if (IsEntryLevelCpu(cpuName) && tier > 3)
            {
                tier = 3;
                reasons.Add(Text(localizer, "hw.reason.entryCpu", "这颗 CPU 属于入门型号（Pentium / Celeron / Atom 等），档位封顶在中等偏下。"));
            }

            // 高端桌面型号在上面的核数表之外再给一档余量。
            if (IsHighEndCpu(cpuName) && tier < 8)
            {
                tier += 1;
                reasons.Add(Text(localizer, "hw.reason.highEndCpu", "CPU 属于高端型号，上调一档。"));
            }

            // 已经压到最高档就不再往上加，避免 Math.Min 把 8 变成 9。
            if (vramGb >= 8 && cores >= 12 && tier < 8)
            {
                tier = Math.Min(8, tier + 1);
                reasons.Add(Text(localizer, "hw.reason.vramBoost", "显存 8 GB 以上且核数充足，上调一档。"));
            }

            if (diskFreeGb > 0 && diskFreeGb < 5)
                reasons.Add(Text(localizer, "hw.reason.lowDisk", "输出盘剩余不足 5 GB，高档位生成的文件会更大，留意空间。"));

            // 只有单核或内存真的不够时才压到极低；双核 + 大内存不再被误伤。
            if (cores <= 1 || (memoryGb > 0 && memoryGb < 4))
                tier = 1;

            return Math.Clamp(tier, 1, 8);
        }

        /// <summary>内存/容量判断留 0.5 GB 余量：8 GB 机器通常报 7.9 GB，16 GB 报 15.6～15.9 GB。</summary>
        private static bool AtLeast(double actual, double target) => actual > 0 && actual >= target - 0.5;

        private static bool IsEntryLevelCpu(string? cpuName)
        {
            if (string.IsNullOrWhiteSpace(cpuName))
                return false;

            foreach (var keyword in EntryLevelCpuKeywords)
            {
                if (cpuName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool IsHighEndCpu(string? cpuName)
        {
            if (string.IsNullOrWhiteSpace(cpuName))
                return false;

            foreach (var keyword in HighEndCpuKeywords)
            {
                if (cpuName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static readonly string[] EntryLevelCpuKeywords =
        {
            "Pentium", "Celeron", "Atom", "Athlon", "Sempron", "E1-", "E2-", "N4000", "N5000", "J4000", "J5000"
        };

        private static readonly string[] HighEndCpuKeywords =
        {
            "i9-", "Ryzen 9", "Threadripper", "Ultra 9", "Xeon W"
        };

        private static string ReadCpuName()
        {
            if (!OperatingSystem.IsWindows())
                return ReadCpuNamePosix();

            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(
                    @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");

                return key?.GetValue("ProcessorNameString") as string ?? string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        /// <summary>非 Windows 下尽量读 /proc/cpuinfo 的型号名；读不到就返回空（界面显示「未知」）。</summary>
        private static string ReadCpuNamePosix()
        {
            try
            {
                if (!File.Exists("/proc/cpuinfo"))
                    return string.Empty;

                foreach (var line in File.ReadLines("/proc/cpuinfo"))
                {
                    if (!line.StartsWith("model name", StringComparison.OrdinalIgnoreCase) &&
                        !line.StartsWith("Hardware", StringComparison.OrdinalIgnoreCase) &&
                        !line.StartsWith("cpu model", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var index = line.IndexOf(':');

                    if (index >= 0 && index + 1 < line.Length)
                        return line[(index + 1)..].Trim();
                }
            }
            catch (Exception)
            {
            }

            return string.Empty;
        }

        private static double ReadMemoryGigabytes()
        {
            try
            {
                if (OperatingSystem.IsWindows() && TryGetMemory(out var totalBytes))
                    return totalBytes / 1024d / 1024d / 1024d;

                var info = GC.GetGCMemoryInfo();
                return info.TotalAvailableMemoryBytes / 1024d / 1024d / 1024d;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static (string Name, double VideoMemoryGigabytes) ReadGpu()
        {
            if (!OperatingSystem.IsWindows())
                return (string.Empty, 0);

            var registry = ReadGpuFromRegistry();
            var display = ReadGpuNamesFromDisplayDevices();

            // 注册表里只有「Microsoft 基本显示适配器」这类占位名时，用 EnumDisplayDevices 的
            // 真实适配器名兜底（第六轮：用户机器上显卡显示「未知」，正是只读了注册表）。
            if (string.IsNullOrWhiteSpace(registry.Name) || IsPlaceholderGpu(registry.Name))
            {
                if (!string.IsNullOrWhiteSpace(display))
                    return (display, registry.VideoMemoryGigabytes);

                return (registry.Name ?? string.Empty, registry.VideoMemoryGigabytes);
            }

            return registry;
        }

        private static (string Name, double VideoMemoryGigabytes) ReadGpuFromRegistry()
        {
            var bestName = string.Empty;
            double bestVram = 0;

            // 32/64 位视图都试一遍：有的驱动只写在其中一个视图里。
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using var root = baseKey.OpenSubKey(
                        @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");

                    if (root == null)
                        continue;

                    foreach (var subKeyName in root.GetSubKeyNames())
                    {
                        using var sub = root.OpenSubKey(subKeyName);

                        if (sub == null)
                            continue;

                        var name = sub.GetValue("DriverDesc") as string;

                        if (string.IsNullOrWhiteSpace(name))
                            continue;

                        var vram = ReadVideoMemory(sub);

                        // 多显卡时取显存最大的那块；集显通常读不到 qwMemorySize。
                        if (vram > bestVram || string.IsNullOrEmpty(bestName))
                        {
                            bestName = name;
                            bestVram = Math.Max(bestVram, vram);
                        }
                    }
                }
                catch (Exception)
                {
                }
            }

            return (bestName, bestVram);
        }

        private static bool IsPlaceholderGpu(string name) =>
            name.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Basic Render", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("远程显示", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Remote Display", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 用 EnumDisplayDevices 枚举显示适配器名称（不依赖 WMI / 注册表）。
        /// 只取挂在桌面上的适配器，跳过「Microsoft Basic Render Driver」这类虚拟设备。
        /// </summary>
        private static string ReadGpuNamesFromDisplayDevices()
        {
            try
            {
                var names = new List<string>();

                for (uint index = 0; ; index++)
                {
                    var device = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };

                    if (!EnumDisplayDevices(null, index, ref device, 0))
                        break;

                    if ((device.StateFlags & DisplayDeviceAttachedToDesktop) == 0)
                        continue;

                    var name = device.DeviceString?.Trim();

                    if (string.IsNullOrEmpty(name) || IsPlaceholderGpu(name) || names.Contains(name))
                        continue;

                    names.Add(name);
                }

                return string.Join(" / ", names);
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private const uint DisplayDeviceAttachedToDesktop = 0x1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DisplayDevice
        {
            public int cb;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;

            public uint StateFlags;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayDevices(
            string? device,
            uint deviceIndex,
            ref DisplayDevice displayDevice,
            uint flags);

        /// <summary>
        /// 读显存。同一个值在不同机器上可能是 REG_QWORD（long/ulong）、REG_DWORD（int/uint）
        /// 或 REG_BINARY（4/8 字节），这几种都要认，否则最常见的情况会读到 0。
        /// </summary>
        private static double ReadVideoMemory(RegistryKey key)
        {
            try
            {
                var raw = key.GetValue("HardwareInformation.qwMemorySize")
                          ?? key.GetValue("HardwareInformation.MemorySize");

                var bytes = ToByteCount(raw);

                if (bytes <= 0)
                    return 0;

                var gigabytes = bytes / 1024d / 1024d / 1024d;

                // 个别驱动会把共享内存（等于内存容量）写进来，超过 64 GB 一律当读错。
                return gigabytes is > 0 and <= 64 ? gigabytes : 0;
            }
            catch (Exception)
            {
            }

            return 0;
        }

        private static long ToByteCount(object? value)
        {
            switch (value)
            {
                case long l when l > 0:
                    return l;
                case ulong u when u <= long.MaxValue:
                    return (long)u;
                case int i when i > 0:
                    return Math.Abs((long)i);
                case uint ui:
                    return ui;
                case byte[] bytes when bytes.Length >= 8:
                    return (long)BitConverter.ToUInt64(bytes, 0);
                case byte[] bytes when bytes.Length >= 4:
                    return BitConverter.ToUInt32(bytes, 0);
                default:
                    return 0;
            }
        }

        /// <summary>
        /// 输出盘剩余空间：用户把产物写到 D: 时，看 C: 的剩余量没有意义。
        /// 目标目录还不存在就沿父目录往上找，都找不到再退回系统盘。
        /// </summary>
        private static double ReadDiskFreeGigabytes(string? outputDirectory)
        {
            foreach (var candidate in DiskRootCandidates(outputDirectory))
            {
                try
                {
                    var drive = new DriveInfo(candidate);

                    if (drive.IsReady)
                        return drive.AvailableFreeSpace / 1024d / 1024d / 1024d;
                }
                catch (Exception)
                {
                }
            }

            return 0;
        }

        private static IEnumerable<string> DiskRootCandidates(string? outputDirectory)
        {
            if (!string.IsNullOrWhiteSpace(outputDirectory))
            {
                string? current;

                try
                {
                    current = Path.GetFullPath(outputDirectory);
                }
                catch (Exception)
                {
                    current = null;
                }

                while (!string.IsNullOrEmpty(current))
                {
                    var root = Path.GetPathRoot(current);

                    if (!string.IsNullOrEmpty(root))
                    {
                        yield return root;
                        break;
                    }

                    current = Path.GetDirectoryName(current);
                }
            }

            if (OperatingSystem.IsWindows())
                yield return Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            else
                yield return "/";
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

        private static bool TryGetMemory(out ulong totalBytes)
        {
            var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            totalBytes = 0;

            if (!GlobalMemoryStatusEx(ref status))
                return false;

            totalBytes = status.ullTotalPhys;
            return true;
        }
    }
}
