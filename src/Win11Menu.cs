// Windows 11 기본 오른쪽 클릭 메뉴: 설치 폴더의 ZipNowShell.msix(앱 신원 패키지)를 현재 사용자에게 등록한다.
// 패키지는 자체 서명이라, 처음 한 번 그 인증서(ZipNowShell.cer, 공개 키만)를 '신뢰할 수 있는 사람' 저장소에 넣어야 한다 → 관리자 권한(UAC) 한 번.
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;
using NowKit;

namespace ZipNow
{
    public static class Win11Menu
    {
        public const string Pkg = "NAMU.LABS.ZipNow.Shell";   // 옛 이름 그대로: 신원과 서명이 같아야 등록된 메뉴를 이어받고 확인 창이 다시 뜨지 않음
        static string Msix => Path.Combine(Kit.ExeDir, "ZipNowShell.msix");
        static string Cer => Path.Combine(Kit.ExeDir, "ZipNowShell.cer");

        /// <summary>Windows 11 (빌드 22000 이상) 이고 패키지 파일이 있음 (설치 판)</summary>
        public static bool Supported
        {
            get
            {
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                        if (!int.TryParse(k?.GetValue("CurrentBuild") as string, out int b) || b < 22000) return false;
                }
                catch { return false; }
                return File.Exists(Msix) && File.Exists(Cer) && !Kit.Portable;
            }
        }

        public static bool Pref { get => Kit.GetBool("shell.win11", true); set { Kit.Set("shell.win11", value); Apply(value, true); } }

        static string Ps(string cmd)
        {
            Kit.Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + cmd.Replace("\"", "\\\"") + "\"", out string o, 60000);
            return (o ?? "").Trim();
        }

        /// <summary>등록된 패키지 판 (없으면 null)</summary>
        public static string InstalledVersion()
        {
            var v = Ps("(Get-AppxPackage -Name " + Pkg + ").Version");
            return string.IsNullOrWhiteSpace(v) ? null : v.Split('\n').Last().Trim();
        }

        static X509Certificate2 Cert() { try { return new X509Certificate2(Cer); } catch { return null; } }
        public static bool Trusted
        {
            get
            {
                var c = Cert(); if (c == null) return false;
                using (var s = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine))
                {
                    s.Open(OpenFlags.ReadOnly);
                    return s.Certificates.Find(X509FindType.FindByThumbprint, c.Thumbprint, false).Count > 0;
                }
            }
        }

        /// <summary>(관리자) 인증서를 신뢰 · 지우기. --win11-trust / --win11-untrust</summary>
        public static int TrustCli(bool on)
        {
            try
            {
                var c = Cert(); if (c == null) return 2;
                using (var s = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine))
                {
                    s.Open(OpenFlags.ReadWrite);
                    if (on) s.Add(c); else s.Remove(c);
                }
                return 0;
            }
            catch (Exception ex) { Kit.Log("Windows 11 메뉴 인증서: " + ex.Message); return 1; }
        }

        /// <summary>켜기 · 끄기. allowUac=false 면 인증서가 아직 신뢰되지 않았을 때 아무것도 하지 않음 (창을 열 때 저절로 맞출 때)</summary>
        public static string Apply(bool on, bool allowUac)
        {
            try
            {
                if (!on)
                {
                    if (InstalledVersion() != null) Ps("Get-AppxPackage -Name " + Pkg + " | Remove-AppxPackage");
                    return null;
                }
                if (!Supported) return I18n.T("Windows 11 에서 설치 판만 쓸 수 있습니다.");
                if (!Trusted)
                {
                    if (!allowUac) return null;
                    Kit.RelaunchElevated("--win11-trust", true);
                    if (!Trusted) return I18n.T("관리자 권한을 허용해야 켤 수 있습니다.");
                }
                var r = Ps("Add-AppxPackage -Path '" + Msix.Replace("'", "''") + "' -ExternalLocation '" + Kit.ExeDir.TrimEnd('\\').Replace("'", "''") + "' -ForceUpdateFromAnyVersion; if ($?) { 'ok' }");
                if (!r.EndsWith("ok")) { Kit.Log("Windows 11 메뉴 등록 실패: " + r); return I18n.T("Windows 11 메뉴를 등록하지 못했습니다: ") + r.Split('\n').FirstOrDefault(); }
                Kit.Log("Windows 11 메뉴 등록");
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>창을 열 때: 바라는 상태인데 아직 등록 안 됨 / 업데이트로 판이 바뀜 → (UAC 없이 되는 경우만) 다시 등록</summary>
        public static void Sync()
        {
            try
            {
                if (!Supported || !Pref || !Trusted) return;
                var want = Kit.Version + ".0";
                var have = InstalledVersion();
                if (have != want) Apply(true, false);
            }
            catch (Exception ex) { Kit.Log("Windows 11 메뉴 맞추기 실패: " + ex.Message); }
        }
    }
}
