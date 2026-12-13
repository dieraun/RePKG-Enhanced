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
        public static HardwareReport Probe(string? outputDirectory = null)
        {
            var details = new List<string>();
            var reasons = new List<string>();

            var cpuName = ReadCpuName();
            var cores = Math.Max(1, Environment.ProcessorCount);
            var memoryGb = ReadMemoryGigabytes();
            var (gpuName, vramGb) = ReadGpu();
            var diskFreeGb = ReadDiskFreeGigabytes(outputDirectory);

            details.Add("CPU：" + (string.IsNullOrWhiteSpace(cpuName) ? "未知" : cpuName) + "（" + cores + " 个逻辑处理器）");
            details.Add("内存：" + (memoryGb > 0 ? memoryGb.ToString("0.0") + " GB" : "未知"));
            details.Add("显卡：" + (string.IsNullOrWhiteSpace(gpuName) ? "未知" : gpuName) +
                        (vramGb > 0 ? "（显存约 " + vramGb.ToString("0.0") + " GB）" : "（无独立显存 / 读不到）"));
            details.Add("输出盘剩余：" + (diskFreeGb > 0 ? diskFreeGb.ToString("0.0") + " GB" : "未知")
                        + (string.IsNullOrWhiteSpace(outputDirectory) ? string.Empty : "（" + Path.GetPathRoot(Path.GetFullPath(outputDirectory)) + "）"));
            details.Add("系统：" + RuntimeInformation.OSDescription);

            var tier = Recommend(cores, memoryGb, vramGb, reasons);

            if (diskFreeGb > 0 && diskFreeGb < 5)
                reasons.Add("输出盘剩余不足 5 GB，最高几档生成的文件会比较大。");

            return new HardwareReport(
                string.IsNullOrWhiteSpace(cpuName) ? "未知" : cpuName,
                cores,
                memoryGb,
                string.IsNullOrWhiteSpace(gpuName) ? "未知" : gpuName,
                vramGb,
                diskFreeGb,
                tier,
                details,
                reasons);
        }

        /// <summary>
        /// 档位建议：编码主要吃 CPU（h264_mf 之外的编码器基本是软件编码），显存只做加分。
        /// 规则写得保守——宁可建议低一档，也不要让老机器卡死。
        /// </summary>
        internal static int Recommend(int cores, double memoryGb, double vramGb, List<string> reasons)
        {
            int tier;

            if (cores >= 16 && memoryGb >= 32 && vramGb >= 12)
            {
                tier = 8;
                reasons.Add("16 核以上 + 32 GB 内存 + 12 GB 以上显存，可以放心用最高档。");
            }
            else if (cores >= 8 && memoryGb >= 16 && vramGb >= 6)
            {
                tier = 6;
                reasons.Add("8 核以上 + 16 GB 内存 + 6 GB 以上显存，可以跑高或极高档。");
            }
            else if (cores >= 6 && memoryGb >= 12 && vramGb >= 4)
            {
                tier = 5;
                reasons.Add("6 核以上、内存 12 GB 以上、有 4 GB 级独显，适合中等偏上。");
            }
            else if (cores >= 4 && memoryGb >= 8 && vramGb >= 2)
            {
                tier = 4;
                reasons.Add("4 核以上、内存 8 GB 以上、有入门独显，均衡档最稳。");
            }
            else if (cores >= 4 && memoryGb >= 8)
            {
                tier = 3;
                reasons.Add("够 4 核和 8 GB 内存，但没有可用独显，建议中等偏下。");
            }
            else if (cores >= 2 && memoryGb >= 4)
            {
                tier = 2;
                reasons.Add("CPU 或内存偏紧，低档更稳。");
            }
            else
            {
                tier = 1;
                reasons.Add("核数与内存都很紧，建议极低档，或先用少量帧试跑。");
            }

            // 已经压到最高档就不再往上加，避免 Math.Min 把 8 变成 9。
            if (vramGb >= 8 && cores >= 12 && tier < 8)
            {
                tier += 1;
                reasons.Add("显存 8 GB 以上且核数充足，上调一档。");
            }

            if (cores <= 2 || (memoryGb > 0 && memoryGb < 4))
                tier = Math.Min(tier, 1);

            return tier;
        }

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

            try
            {
                using var root = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");

                if (root == null)
                    return (string.Empty, 0);

                var bestName = string.Empty;
                double bestVram = 0;

                foreach (var subKeyName in root.GetSubKeyNames())
                {
                    using var sub = root.OpenSubKey(subKeyName);

                    if (sub?.GetValue("DriverDesc") is not string name || string.IsNullOrWhiteSpace(name))
                        continue;

                    var vram = ReadVideoMemory(sub);

                    // 多显卡时取显存最大的那块；集显通常读不到 qwMemorySize。
                    if (vram > bestVram || string.IsNullOrEmpty(bestName))
                    {
                        bestName = name;
                        bestVram = Math.Max(bestVram, vram);
                    }
                }

                return (bestName, bestVram);
            }
            catch (Exception)
            {
                return (string.Empty, 0);
            }
        }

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
