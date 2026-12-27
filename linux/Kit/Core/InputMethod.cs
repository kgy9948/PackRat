// 입력기 고르기: Avalonia 는 AVALONIA_IM_MODULE · GTK_IM_MODULE · QT_IM_MODULE · XMODIFIERS 가 ibus · fcitx 를 가리킬 때만 한글 조합을 받음.
// 요즘 Wayland 데스크톱은 이것들을 비우거나 'wayland' 로 두므로, 아무것도 없으면 지금 도는 입력기를 찾아 알려 줌 (창을 만들기 전에 한 번).
using System;
using System.IO;
using System.Linq;

namespace NowKit
{
    public static class InputMethod
    {
        /// <summary>고른 것: ibus · fcitx, 없으면 null</summary>
        public static string Pick()
        {
            string Of(string v) => v == null ? null : v.Contains("fcitx", StringComparison.OrdinalIgnoreCase) ? "fcitx" : v.Contains("ibus", StringComparison.OrdinalIgnoreCase) ? "ibus" : null; string own = Environment.GetEnvironmentVariable("AVALONIA_IM_MODULE"); if (!string.IsNullOrEmpty(own)) return own;
            string run = Running(), said = new[] { "GTK_IM_MODULE", "QT_IM_MODULE", "XMODIFIERS" }.Select(k => Of(Environment.GetEnvironmentVariable(k))).FirstOrDefault(v => v != null), use = run != null && (said == null || !run.Contains(said)) ? run.Split(' ')[0] : said;   // 적힌 입력기가 돌지 않고 다른 것이 돌면 도는 것으로
            if (use != null) Environment.SetEnvironmentVariable("AVALONIA_IM_MODULE", use); return use;
        }
        /// <summary>내 계정에서 도는 입력기들 (fcitx 가 먼저)</summary>
        static string Running()
        {
            bool f = false, i = false; try { foreach (var d in Directory.EnumerateDirectories("/proc")) { if (!char.IsDigit(d[6])) continue; try { string n = File.ReadAllText(d + "/comm").Trim(); if (n is not ("fcitx5" or "fcitx" or "ibus-daemon")) continue; if (n[0] == 'f') f = true; else i = true; } catch (IOException) { } catch (UnauthorizedAccessException) { } } } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return f && i ? "fcitx ibus" : f ? "fcitx" : i ? "ibus" : null;
        }
    }
}
