// 이 컴퓨터의 지금 형편: 남은 메모리 · 배터리 · 바쁨 · 자리가 가장 많은 드라이브. 읽기만 함
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace ZipNow
{
    public static class Machine
    {
#if LINUX
        static long Mem(string key) { try { foreach (var l in File.ReadLines("/proc/meminfo")) if (l.StartsWith(key, StringComparison.Ordinal)) return long.Parse(l.Substring(key.Length).Trim(' ', ':').Split(' ')[0]) << 10; } catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException) { } return 2L << 30; }
        public static long FreeMemory => Mem("MemAvailable:"); public static long AllMemory => Mem("MemTotal:");
        /// <summary>배터리로만 돌고 있는지</summary>
        public static bool OnBattery
        {
            get { try { bool bat = false; foreach (var d in Directory.GetDirectories("/sys/class/power_supply")) { string t = File.ReadAllText(Path.Combine(d, "type")).Trim(); if (t == "Mains" || t == "USB") { if (File.Exists(Path.Combine(d, "online")) && File.ReadAllText(Path.Combine(d, "online")).Trim() == "1") return false; } else if (t == "Battery" && !(File.Exists(Path.Combine(d, "scope")) && File.ReadAllText(Path.Combine(d, "scope")).Trim() == "Device") && File.Exists(Path.Combine(d, "status")) && File.ReadAllText(Path.Combine(d, "status")).Trim() == "Discharging") bat = true; } return bat; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; } }
        }
        static (long idle, long all) Cpu() { try { var v = File.ReadLines("/proc/stat").First().Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Select(long.Parse).ToArray(); return (v[3] + v[4], v.Sum()); } catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException) { return (0, 0); } }
#else
        [StructLayout(LayoutKind.Sequential)] struct MemStat { public uint Len, Load; public ulong Total, Free, PageTotal, PageFree, VirtTotal, VirtFree, Ext; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemStat m); [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        static MemStat Now() { var m = new MemStat { Len = (uint)Marshal.SizeOf(typeof(MemStat)) }; return GlobalMemoryStatusEx(ref m) ? m : new MemStat { Total = 4UL << 30, Free = 2UL << 30 }; }
        public static long FreeMemory => (long)Now().Free; public static long AllMemory => (long)Now().Total;
        [StructLayout(LayoutKind.Sequential)] struct Power { public byte Ac, Flag, Percent, Saver; public int Left, Full; } [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out Power p);
        /// <summary>배터리로만 돌고 있는지</summary>
        public static bool OnBattery => GetSystemPowerStatus(out var p) && p.Ac == 0 && (p.Flag & 128) == 0;
        static (long idle, long all) Cpu() { return GetSystemTimes(out long i, out long k, out long u) ? (i, k + u) : (0, 0); }   // 커널 시간에 쉬는 시간이 들어 있음
#endif
        /// <summary>지금 얼마나 바쁜지 (0 ~ 1). ms 동안 지켜봄</summary>
        public static double Busy(int ms = 400) { var a = Cpu(); Thread.Sleep(ms); var b = Cpu(); return b.all <= a.all ? 0 : Math.Max(0, Math.Min(1, 1 - (b.idle - a.idle) / (double)(b.all - a.all))); }
        /// <summary>임시 파일을 둘 곳: 붙박이 드라이브 가운데 자리가 가장 많은 곳 (쓸 수 없으면 임시 폴더)</summary>
        public static string Roomiest(long need)
        {
            string tmp = Path.GetTempPath();
#if LINUX
            try { long a = new DriveInfo(tmp).AvailableFreeSpace; string cache = NowKit.Kit.CacheDir; Directory.CreateDirectory(cache); return new DriveInfo(cache).AvailableFreeSpace > a || new DriveInfo(tmp).DriveFormat == "tmpfs" ? cache : tmp; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return tmp; }
#else
            long Free(string d) { try { return new DriveInfo(Path.GetPathRoot(d)).AvailableFreeSpace; } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { return 0; } } long here = Free(tmp);
            foreach (var d in DriveInfo.GetDrives().Where(x => { try { return x.DriveType == DriveType.Fixed && x.IsReady && x.AvailableFreeSpace > here + (need > here ? 0 : 20L << 30); } catch (IOException) { return false; } }).OrderByDescending(x => x.AvailableFreeSpace)) { string t = Path.Combine(d.Name, ".packrat-try-" + Guid.NewGuid().ToString("N").Substring(0, 6)); try { Directory.CreateDirectory(t); Directory.Delete(t); return d.Name; } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } } return tmp;
#endif
        }
    }
}
