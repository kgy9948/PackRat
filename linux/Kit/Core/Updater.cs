// 자체 업데이트 (리눅스). 사이트 releases.json → GitHub API 순으로 확인하고, 설치된 모양에 맞는 파일을 받아 크기 · SHA-256 을 확인한 뒤 앱 안에서 끝냄.
//  AppImage: 옆에 받아 한 번에 바꿔 끼움 · tar.gz: 새 판의 install-user.sh 또는 app 폴더 교체 · deb/rpm/pacman: pkexec 로 설치, 안 되면 명령 한 줄을 보여 줌
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NowKit
{
    public sealed class ReleaseInfo
    {
        public string Tag = "", Url = "", Notes = "", SetupUrl, PortableUrl, Error; public long SetupSize, PortableSize; public Version Ver; public DateTime Published;
        /// <summary>사전 릴리스 (베타)</summary>
        public bool Pre;
        public string VerText => Ver == null ? Tag : Ver.Revision > 1 ? Ver.ToString(3) + "-" + Ver.Revision : Ver.ToString(3);
        /// <summary>같은 태그에 리눅스 파일만 다시 올린 것: SHA256SUMS 의 이름(…-linux-r2-SHA256SUMS)이 몇 번째인지 말해 줌. Windows · Android · 옛 판은 이 이름을 보지 않음. 파일을 다 더한 뒤 부름</summary>
        public void Revise() { var m = Assets.Select(a => Regex.Match(a.Key, @"-linux-r(\d{1,4})-SHA256SUMS$")).FirstOrDefault(x => x.Success); if (m != null && Ver != null) Ver = new Version(Ver.Major, Ver.Minor, Math.Max(0, Ver.Build), int.Parse(m.Groups[1].Value)); }
        public List<KeyValuePair<string, string>> Assets = new();
        /// <summary>파일 이름 → 크기 · SHA-256 (소문자 16진수, 모르면 null)</summary>
        public readonly Dictionary<string, (long size, string sha)> Info = new();
        public string UrlOf(string name) => Assets.FirstOrDefault(a => a.Key == name).Value;
        /// <summary>정규식에 맞는 첫 파일 이름</summary>
        public string Match(string pattern) => pattern == null ? null : Assets.Select(a => a.Key).FirstOrDefault(n => Regex.IsMatch(n, pattern, RegexOptions.IgnoreCase));
        public void Add(object asset)
        {
            string n = MiniJson.Str(asset, "name") ?? ""; Assets.Add(new(n, MiniJson.Str(asset, "browser_download_url")));
            Info[n] = ((long)MiniJson.Num(asset, 0, "size"), Updater.Digest(asset));
        }
    }

    public static class Updater
    {
        static HttpClient _http;
        public static HttpClient Http { get { if (_http != null) return _http; var h = Test == null ? new HttpClient { Timeout = TimeSpan.FromMinutes(30) } : new HttpClient(new ToTest()) { Timeout = TimeSpan.FromMinutes(30) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("NAMU.LABS-" + (Kit.Meta?.Name ?? "Now") + "/" + Kit.Version); return _http = h; } }
        /// <summary>시험할 때 다른 서버를 가리키게 (NOW_SITE=http://127.0.0.1:port). 127.0.0.1 만 받음</summary>
        static string Test => Environment.GetEnvironmentVariable("NOW_SITE") is { } s && Regex.IsMatch(s, @"^http://127\.0\.0\.1:\d+$") ? s : null;
        /// <summary>(시험용) 우리 사이트 · GitHub API 로 가는 요청을 시험 서버로 돌림</summary>
        sealed class ToTest : DelegatingHandler
        {
            public ToTest() : base(new HttpClientHandler()) { }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct) { string u = q.RequestUri.ToString(); if (u.StartsWith("https://kgy9948.github.io/")) q.RequestUri = new Uri(Test + u.Substring(25)); else if (u.StartsWith("https://api.github.com/")) q.RequestUri = new Uri(Test + "/api" + u.Substring(22)); return base.SendAsync(q, ct); }
        }
        public static string SiteUrl => Test ?? "https://kgy9948.github.io";
        static string Api => Test != null ? Test + "/api" : "https://api.github.com";

        public static Version Parse(string tag)
        {
            var m = Regex.Match(tag ?? "", @"(\d+)\.(\d+)(?:\.(\d+)(?:-(\d{1,4})(?![\w.]))?)?"); if (!m.Success) return null; int N(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value) : 0; return N(4) > 1 ? new Version(N(1), N(2), N(3), N(4)) : new Version(N(1), N(2), N(3));
        }
        /// <summary>'앱 version --json' 의 답에서 버전 (1.3.2 또는 1.3.2-2). 못 읽으면 null</summary>
        public static string Told(string o) { try { int i = o.IndexOf('{'); if (i < 0) return null; var j = MiniJson.Parse(o.Substring(i)); var v = MiniJson.Str(j, "version"); return v != null && MiniJson.Num(j, 1, "revision") is > 1 and var n ? v + "-" + (int)n : v; } catch (FormatException) { return null; } }
        public static Version Current => Parse(Kit.VersionText) ?? new Version(0, 0, 0);
        static string Why(Exception ex) => Kit.Why(ex);
        /// <summary>GitHub 이 적어 둔 파일의 SHA-256 (모르면 null)</summary>
        internal static string Digest(object asset) { var m = Regex.Match(MiniJson.Str(asset, "digest") ?? "", "^sha256:([0-9a-fA-F]{64})$"); return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null; }
        /// <summary>정해진 시간 안에 끝나지 않으면 그만 기다림 (Windows 판과 같은 이름)</summary>
        public static async Task<TR> Within<TR>(Task<TR> t, int seconds = 20)
        {
            if (await Task.WhenAny(t, Task.Delay(seconds * 1000)).ConfigureAwait(false) == t) return await t.ConfigureAwait(false);
            _ = t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted); throw new TimeoutException(I18n.T("응답 시간 초과"));
        }

        /// <summary>릴리스 JSON (GitHub API 와 releases.json 이 같은 모양)</summary>
        public static ReleaseInfo Read(object rel, string repo)
        {
            var r = new ReleaseInfo { Url = MiniJson.Str(rel, "html_url") ?? "https://github.com/" + repo + "/releases", Tag = MiniJson.Str(rel, "tag_name") ?? "", Notes = MiniJson.Str(rel, "body") ?? "" }; r.Ver = Parse(r.Tag); r.Pre = MiniJson.Bool(rel, false, "prerelease") || Regex.IsMatch(r.Tag, @"\d-\s*[A-Za-z]");
            if (DateTime.TryParse(MiniJson.Str(rel, "published_at") ?? "", null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var pub)) r.Published = pub;
            foreach (var a in MiniJson.Arr(MiniJson.Get(rel, "assets")) ?? new List<object>()) r.Add(a); r.Revise();
            if (r.Ver == null) r.Error = "릴리스 태그에서 버전을 읽지 못했습니다: " + r.Tag; return r;
        }
        static async Task<string> GetAsync(string url, int seconds = 20) { using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(seconds)); return await Http.GetStringAsync(url, ct.Token).ConfigureAwait(false); }

        /// <summary>고르는 규칙: 정식 릴리스 가운데 이 시스템용 파일(pattern)이 든 가장 높은 버전. 가장 새 릴리스가 Windows · Android 파일뿐이어도 됨. 그런 것이 하나도 없으면 가장 높은 것</summary>
        internal static ReleaseInfo Best(IEnumerable<ReleaseInfo> all, string pattern) { var l = all.Where(r => r?.Ver != null && !r.Pre).OrderByDescending(r => r.Ver).ToList(); return l.FirstOrDefault(r => pattern != null && r.Match(pattern) != null) ?? l.FirstOrDefault(); }
        /// <summary>저장소의 최신 정식 릴리스 (prefix 는 Windows 판과 모양을 맞추려고 받음). pattern = 있어야 할 파일 (이 앱의 저장소면 저절로)</summary>
        public static async Task<ReleaseInfo> LatestAsync(string repo, string prefix = null, string pattern = null)
        {
            if (pattern == null && repo == Kit.Meta.Repo) pattern = AssetPattern;
            try { var s = await FromSite(repo, pattern).ConfigureAwait(false); if (s != null) return s; } catch (Exception ex) { Kit.Log("releases.json 받기 실패: " + Why(ex)); }
            var r = new ReleaseInfo { Url = "https://github.com/" + repo + "/releases" };
            try
            {
                using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(20)); using var q = new HttpRequestMessage(HttpMethod.Get, Api + "/repos/" + repo + "/releases?per_page=20"); q.Headers.Accept.ParseAdd("application/vnd.github+json");
                using var resp = await Http.SendAsync(q, ct.Token).ConfigureAwait(false);
                if ((int)resp.StatusCode == 404) { r.Error = "아직 릴리스가 없습니다"; return r; }
                if (!resp.IsSuccessStatusCode) { r.Error = (int)resp.StatusCode is 403 or 429 ? "GitHub 요청 한도를 넘었습니다. 잠시 뒤 다시 확인하세요" : "HTTP " + (int)resp.StatusCode; return r; }
                var best = Best((MiniJson.Arr(MiniJson.Parse(await resp.Content.ReadAsStringAsync(ct.Token).ConfigureAwait(false))) ?? new List<object>()).Where(x => !MiniJson.Bool(x, false, "draft")).Select(x => Read(x, repo)), pattern);
                if (best != null) return best; r.Error = "아직 릴리스가 없습니다"; return r;
            }
            catch (Exception ex) { r.Error = Why(ex); return r; }
        }
        static async Task<ReleaseInfo> FromSite(string repo, string pattern)
        {
            var j = MiniJson.Parse(await GetAsync(SiteUrl + "/releases.json?t=" + DateTime.UtcNow.Ticks / (TimeSpan.TicksPerMinute * 5)).ConfigureAwait(false)); double secs = MiniJson.Num(j, 0, "generated");
            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - secs > 3 * 3600) return null;   // 자동 갱신이 멈춤 → API 로
            return Best((MiniJson.Arr(MiniJson.Get(MiniJson.Get(j, "repos"), repo.Substring(repo.IndexOf('/') + 1))) ?? new List<object>()).Where(x => !MiniJson.Bool(x, false, "draft")).Select(x => Read(x, repo)), pattern);
        }

        /// <summary>파일의 SHA-256: 릴리스 정보 → 같은 릴리스의 SHA256SUMS 파일 → GitHub API 의 digest. 어디에도 없으면 null</summary>
        public static async Task<string> ShaAsync(ReleaseInfo r, string name)
        {
            if (r.Info.TryGetValue(name, out var i) && i.sha != null) return i.sha;
            try
            {
                string sums = r.Match(@"SHA256SUMS(\.txt)?$");
                if (sums != null) foreach (var l in (await GetAsync(r.UrlOf(sums)).ConfigureAwait(false)).Split('\n')) { var m = Regex.Match(l.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+)$"); if (m.Success && m.Groups[2].Value == name) return m.Groups[1].Value.ToLowerInvariant(); }
                var t = Regex.Match(r.UrlOf(name) ?? "", @"github\.com/([\w.-]+/[\w.-]+)/releases/download/([^/]+)/");
                if (t.Success) return Read(MiniJson.Parse(await GetAsync(Api + "/repos/" + t.Groups[1].Value + "/releases/tags/" + t.Groups[2].Value, 10).ConfigureAwait(false)), t.Groups[1].Value).Info.TryGetValue(name, out var d) ? d.sha : null;
            }
            catch (Exception ex) { Kit.Log("SHA-256 확인 정보 없음 " + name + ": " + Why(ex)); }
            return null;
        }

        /// <summary>이만큼 아무것도 오지 않으면 끊긴 것으로 봄 (초)</summary>
        public static int StallSeconds = 30;
        /// <summary>파일 받기 (진행률 0~1). 크기 · SHA-256 이 다르면 지우고 예외. 받아 둔 같은 파일이 있으면 그대로. 받다가 끊기면 한 번은 스스로 다시 받음</summary>
        public static async Task<string> DownloadAsync(string url, string path, long size, IProgress<double> progress, CancellationToken ct = default, string sha = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)); if (size > 0 && sha != null && File.Exists(path) && new FileInfo(path).Length == size && await HashAsync(path, ct).ConfigureAwait(false) == sha) { progress?.Report(1); return path; }
            string part = path + "." + Environment.ProcessId + ".part";
            for (int tries = 0; ; tries++)
                try { await OnceAsync(url, part, size, progress, ct, sha).ConfigureAwait(false); break; }
                catch (Exception ex)
                {
                    try { File.Delete(part); } catch (IOException) { }
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    bool full = (ex.HResult & 0xFFFF) == 28; if (tries > 0 || full || ex is not (IOException or HttpRequestException)) throw;
                    Kit.Log("받다가 끊겨 다시 받음: " + Path.GetFileName(path) + " — " + Why(ex)); await Task.Delay(1000, ct).ConfigureAwait(false);
                }
            File.Move(part, path, true); progress?.Report(1); return path;
        }
        static async Task OnceAsync(string url, string part, long size, IProgress<double> progress, CancellationToken ct, string sha)
        {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct); idle.CancelAfter(StallSeconds * 1000);   // 연결이 멈춘 채 끝없이 기다리지 않게
            try
            {
                using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false); int code = (int)resp.StatusCode;
                if (!resp.IsSuccessStatusCode) throw new InvalidOperationException(code == 404 ? I18n.T("릴리스에 이 파일이 없습니다 (404)") : code is 403 or 429 ? I18n.F("GitHub 이 지금은 받기를 막고 있습니다. 잠시 뒤 다시 해 보세요 ({0})", code) : I18n.F("서버가 파일을 주지 않았습니다 ({0})", code));
                long total = resp.Content.Headers.ContentLength ?? size, done = 0; if (size > 0 && total > 0 && total != size) throw new IOException(I18n.F("받은 크기가 맞지 않습니다 ({0} / {1})", total, size));
                using var src = await resp.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false); using var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 17, true); var buf = new byte[1 << 17]; int n; long last = 0;
                while ((n = await src.ReadAsync(buf, idle.Token).ConfigureAwait(false)) > 0)
                {
                    idle.CancelAfter(StallSeconds * 1000); await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false); h.AppendData(buf, 0, n); done += n; if (total > 0 && Environment.TickCount64 - last > 100) { last = Environment.TickCount64; progress?.Report(done / (double)total); }
                }
                if (total > 0 && done != total) throw new IOException(I18n.F("받은 크기가 맞지 않습니다 ({0} / {1})", done, total)); dst.Flush(true);
                if (sha != null && Convert.ToHexString(h.GetHashAndReset()).ToLowerInvariant() != sha) throw new IOException(I18n.T("받은 파일의 SHA-256 이 다릅니다. 다시 받아 주세요"));
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException(I18n.F("{0}초 동안 아무것도 오지 않아 받기를 멈췄습니다. 인터넷 연결을 확인하고 다시 해 보세요.", StallSeconds)); }
        }
        public static async Task<string> HashAsync(string path, CancellationToken ct = default) { using var f = File.OpenRead(path); return Convert.ToHexString(await SHA256.HashDataAsync(f, ct).ConfigureAwait(false)).ToLowerInvariant(); }

        /// <summary>이 컴퓨터에서 도는 AppImage 인지 (ELF · type 2 · CPU 종류)</summary>
        public static bool IsAppImage(string path)
        {
            try { var b = new byte[20]; using (var f = File.OpenRead(path)) if (f.ReadAtLeast(b, 20, false) < 20) return false; return b[0] == 0x7F && b[1] == 'E' && b[2] == 'L' && b[3] == 'F' && b[8] == 'A' && b[9] == 'I' && b[10] == 2 && (b[18] | b[19] << 8) == (Kit.Arch == "arm64" ? 183 : 62); } catch (IOException) { return false; }
        }
        /// <summary>갈아 끼우기 전에 새 파일이 이 시스템에서 정말 켜지는지 (너무 오래된 배포판 등). 켜지지 않으면 이유</summary>
        static string Probe(string file)
        {
            if (!Kit.Meta.Cli) return null; bool x = file.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase) && !DesktopEntry.FuseOk; int c = Kit.Run(x ? "env" : file, x ? new[] { "APPIMAGE_EXTRACT_AND_RUN=1", file, "version" } : new[] { "version" }, out string o, 60000);
            return c == 0 ? null : I18n.T("새 버전이 이 시스템에서 켜지지 않아 지금 버전을 그대로 둡니다.") + " (" + (o.Trim().Split('\n').LastOrDefault() is { Length: > 0 } l ? l : "exit " + c) + ")";
        }
        public static void MakeExecutable(string path) { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, (UnixFileMode)0x1ED); }   // 0755

        /// <summary>받다가 · 바꾸다가 꺼져서 남은 조각 치우기 (하루 지난 것만). 창이 뜬 뒤 뒤에서 한 번</summary>
        internal static void Sweep()
        {
            var old = DateTime.UtcNow.AddDays(-1); void F(string dir, string pat) { try { if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, pat)) if (File.GetLastWriteTimeUtc(f) < old) File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            try { foreach (var d in Directory.GetDirectories(Kit.CacheDir).Append(Kit.CacheDir)) { F(d, "*.part"); foreach (var x in Directory.GetDirectories(d, "x-*")) if (Directory.GetLastWriteTimeUtc(x) < old) Directory.Delete(x, true); } } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (Kit.AppImage is { } me) F(Path.GetDirectoryName(me), "." + Path.GetFileName(me) + ".new"); F(Kit.DataDir, "*.tmp");
        }

        // ── 이 앱의 업데이트 ──
        /// <summary>이 설치 모양에 맞는 릴리스 파일 이름 (정규식)</summary>
        public static string AssetPattern => "^" + Regex.Escape(Kit.Meta.AssetPrefix ?? Kit.Meta.Name) + @"-[\d.]+-linux-" + Kit.Arch + Regex.Escape(Kit.Package switch { PackageKind.Tar => ".tar.gz", PackageKind.Deb => ".deb", PackageKind.Rpm => ".rpm", PackageKind.Pacman => ".pkg.tar.zst", _ => ".AppImage" }) + "$";
        public static bool IsPackage => Kit.Package is PackageKind.Deb or PackageKind.Rpm or PackageKind.Pacman;
        public static ReleaseInfo Pending; public static string PendingFile, LastError; public static event Action StateChanged; static int _busy;
        public static bool AutoCheck => Kit.GetBool("update.auto", true);
        /// <summary>끝낼 때 자동 설치. 꾸러미(deb 등)는 관리자 암호가 필요해 하지 않음</summary>
        public static bool AutoInstall => Kit.GetBool("update.install", true) && !IsPackage && Kit.Package != PackageKind.Dev;
        static string TempDir => Path.Combine(Kit.CacheDir, "update");

        public static async Task CheckAsync(bool force)
        {
            if (!Kit.Meta.SelfUpdate || !force && (!AutoCheck || (DateTime.UtcNow - new DateTime((long)Kit.GetNum("update.last", 0), DateTimeKind.Utc)).TotalHours < 20) || Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var r = await LatestAsync(Kit.Meta.Repo).ConfigureAwait(false); Kit.Set("update.last", (double)DateTime.UtcNow.Ticks); LastError = r.Error;
                if (r.Error != null || r.Ver <= Current || r.Match(AssetPattern) == null) { if (r.Error == null) Pending = null; StateChanged?.Invoke(); return; }
                if (!force && Kit.Get("update.skip") == r.VerText) return; await FetchAsync(r, null, default).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = Why(ex); Kit.Log("업데이트 확인 실패: " + LastError); StateChanged?.Invoke(); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }
        static readonly SemaphoreSlim Gate = new(1, 1);
        /// <summary>이 앱을 낸 계정의 저장소에 올린 릴리스 파일의 주소인가 (저장소 이름은 바뀔 수 있어 계정까지만 봄). 시험 때는 가짜 사이트의 것</summary>
        internal static bool Ours(string url, string repo) => Test != null && (url ?? "").StartsWith(Test + "/", StringComparison.Ordinal) || Regex.IsMatch(url ?? "", "^https://github\\.com/" + Regex.Escape(repo.Split('/')[0]) + @"/[\w.-]+/releases/download/[^/?#\\]+/[^/?#\\]+$", RegexOptions.IgnoreCase) && !url.Contains("..");
        public static async Task FetchAsync(ReleaseInfo r, IProgress<double> progress, CancellationToken ct)
        {
            string name = r.Match(AssetPattern) ?? throw new IOException(I18n.T("이 릴리스에 이 시스템용 파일이 없습니다")); await Gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (Pending?.Ver != r.Ver || PendingFile == null || !File.Exists(PendingFile))
                {
                    r.Info.TryGetValue(name, out var i); string sha = await ShaAsync(r, name).ConfigureAwait(false);
                    // 확인 값이 없거나 이 앱을 낸 계정의 것이 아닌 파일은 쓰지 않음
                    if (sha == null || !Ours(r.UrlOf(name), Kit.Meta.Repo)) throw new IOException(I18n.T("이 릴리스에는 파일이 진짜인지 확인할 값이 없어 설치하지 않습니다. 잠시 뒤 다시 해 보세요."));
                    PendingFile = await DownloadAsync(r.UrlOf(name), Path.Combine(TempDir, name), i.size, progress, ct, sha).ConfigureAwait(false); Pending = r; Kit.Log("새 버전 받아 둠: " + r.VerText);
                }
            }
            finally { Gate.Release(); }
            StateChanged?.Invoke();
        }
        public static async void FetchInBackground(ReleaseInfo r) { try { await FetchAsync(r, null, default).ConfigureAwait(false); } catch (Exception ex) { LastError = Why(ex); Kit.Log("업데이트 받기 실패: " + LastError); StateChanged?.Invoke(); } }
        public static void Skip(ReleaseInfo r) { if (r == null) return; Kit.Set("update.skip", r.VerText); Pending = null; PendingFile = null; StateChanged?.Invoke(); }

        /// <summary>업데이트 창의 '지금 업데이트'. 못 하면 이유, 되면 quit 을 부름 (끝난 뒤 새 버전이 저절로 열림)</summary>
        public static async Task<string> InstallAsync(Action quit) { bool ok = await Task.Run(() => ApplyPending(true)); if (!ok) return LastError ?? "설치를 시작하지 못했습니다"; quit?.Invoke(); return null; }

        // ── 꾸러미(deb · rpm · pacman) ──
        /// <summary>터미널에 칠 설치 명령 한 줄 (꾸러미로 설치한 앱만, 아니면 null)</summary>
        public static string PackageCommand => PendingFile == null || !IsPackage ? null : "sudo " + string.Join(" ", PackageArgs(PendingFile).Select(a => Regex.IsMatch(a, @"^[\w./=+:-]+$") ? a : Kit.ShQuote(a)));
        public static bool CanElevate => Kit.IsAdmin || Kit.Which("pkexec") != null && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY") + Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
        static string[] PackageArgs(string f) => Kit.Package switch
        {
            PackageKind.Deb => Kit.Which("apt-get") != null ? new[] { "apt-get", "install", "-y", "--allow-downgrades", f } : new[] { "dpkg", "-i", f },
            PackageKind.Pacman => new[] { "pacman", "-U", "--noconfirm", f },
            _ => File.Exists("/run/ostree-booted") && Kit.Which("rpm-ostree") != null ? new[] { "rpm-ostree", "install", "--uninstall=" + Kit.Meta.Cmd, f } : Kit.Which("dnf") != null ? new[] { "dnf", "install", "-y", "--nogpgcheck", f } : Kit.Which("zypper") != null ? new[] { "zypper", "--non-interactive", "install", "--allow-unsigned-rpm", f } : new[] { "rpm", "-U", "--nosignature", f },
        };

        /// <summary>창이 알림 영역에 숨어 있나: 그렇다면 새 버전도 숨은 채로 켬</summary>
        internal static Func<bool> HiddenNow;
        public static bool ApplyPending(bool relaunch)
        {
            LastError = null; if (Pending == null || PendingFile == null || !File.Exists(PendingFile)) return false;
            try
            {
                string run = Kit.LaunchPath;
                switch (Kit.Package)
                {
                    case PackageKind.AppImage: if (!IsAppImage(PendingFile)) { try { File.Delete(PendingFile); } catch (IOException) { } throw new IOException(I18n.T("받은 파일이 이 시스템에서 도는 AppImage 가 아닙니다")); } MakeExecutable(PendingFile); if (Probe(PendingFile) is { } no) throw new IOException(no); run = ReplaceAppImage(Kit.AppImage, PendingFile, Current.ToString(3), Pending.VerText); break;
                    case PackageKind.Tar: run = ReplaceTar(PendingFile, Kit.ExeDir); break;
                    case PackageKind.Dev: throw new InvalidOperationException(I18n.T("개발용으로 실행 중이라 바꿀 설치본이 없습니다"));
                    default:
                        var a = PackageArgs(PendingFile).ToList(); if (!Kit.IsAdmin) a.Insert(0, "pkexec"); int code = Kit.Run(a[0], a.Skip(1), out string o, 900000);
                        if (code is 126 or 127) { LastError = I18n.T("관리자 권한 요청을 취소해 업데이트하지 않았습니다. 지금 버전을 그대로 씁니다."); return false; }
                        if (code != 0) throw new IOException(o.Trim().Split('\n').LastOrDefault() ?? "exit " + code); break;
                }
                Kit.Log("업데이트 설치함: " + Pending.VerText); try { File.Delete(PendingFile); } catch (IOException) { }
                Pending = null; PendingFile = null; if (relaunch) Kit.RelaunchAfterExit(run, HiddenNow?.Invoke() == true ? new[] { "--minimized" } : Array.Empty<string>()); return true;
            }
            catch (Exception ex) { LastError = Kit.Why(ex); Kit.Log("업데이트 설치 실패: " + ex); return false; }
        }

        /// <summary>AppImage 바꿔 끼우기: 같은 폴더에 복사 → 검사 → 이름 바꾸기 한 번 (도는 중에도 안전). 파일 이름에 옛 버전이 있으면 새 버전으로 고침. 새 경로를 돌려줌</summary>
        public static string ReplaceAppImage(string old, string file, string oldVer = null, string newVer = null)
        {
            if (!IsAppImage(file)) throw new IOException(I18n.T("받은 파일이 이 시스템에서 도는 AppImage 가 아닙니다")); string dir = Path.GetDirectoryName(Path.GetFullPath(old)), name = Path.GetFileName(old), to = Path.Combine(dir, oldVer != null && name.Contains(oldVer) ? name.Replace(oldVer, newVer) : name), tmp = Path.Combine(dir, "." + name + ".new");
            try { File.Copy(file, tmp, true); MakeExecutable(tmp); using (var f = new FileStream(tmp, FileMode.Open, FileAccess.ReadWrite)) f.Flush(true); File.Move(tmp, to, true); }
            catch (UnauthorizedAccessException) { throw new IOException(I18n.F("이 폴더에 쓸 수 없습니다: {0}", dir) + "\n" + I18n.F("받아 둔 새 버전을 직접 옮기려면: {0}", "sudo install -m 755 " + Kit.ShQuote(file) + " " + Kit.ShQuote(old))); }
            finally { try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            if (to != old) { SelfMenu.Repoint(old, to); try { File.Delete(old); } catch (IOException) { } }
            return to;
        }
        [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)] static extern int renameat2(int fd1, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string a, int fd2, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string b, uint flags);
        /// <summary>두 폴더를 한 번에 맞바꿈 (옛 커널 · 파일 시스템이 못 하면 false)</summary>
        static bool Exchange(string a, string b) { try { return renameat2(-100, a, -100, b, 2) == 0; } catch (EntryPointNotFoundException) { return false; } }
        /// <summary>tar.gz: 내 계정에 설치한 것(~/.local/lib/명령)이면 새 판의 install-user.sh 로, 그냥 푼 폴더면 app 폴더만 바꿔 끼움</summary>
        static string ReplaceTar(string file, string appDir)
        {
            appDir = Path.GetFullPath(appDir).TrimEnd('/'); string tmp = Path.Combine(TempDir, "x-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);
            try
            {
                if (Kit.Run("tar", new[] { "-xzf", file, "-C", tmp }, out string o) != 0) throw new IOException("tar: " + o.Trim()); string top = Directory.GetDirectories(tmp).Single(), src = Path.Combine(top, "app"), cmd = Kit.Meta.Cmd;
                if (!File.Exists(Path.Combine(src, cmd))) throw new IOException(I18n.T("받은 꾸러미에 실행 파일이 없습니다"));
                if (appDir == Path.Combine(Kit.Home, ".local/lib", cmd)) { if (Kit.Run("/bin/sh", new[] { Path.Combine(top, "install-user.sh") }, out o) != 0) throw new IOException(o.Trim()); return Path.Combine(appDir, cmd); }
                string fresh = appDir + ".new", old = appDir + ".old"; foreach (var d in new[] { fresh, old }) if (Directory.Exists(d)) Directory.Delete(d, true);
                if (Kit.Run("cp", new[] { "-a", src, fresh }, out o) != 0) throw new IOException(o.Trim()); if (Probe(Path.Combine(fresh, cmd)) is { } no) { Directory.Delete(fresh, true); throw new IOException(no); }
                if (Exchange(fresh, appDir)) { Directory.Delete(fresh, true); return Path.Combine(appDir, cmd); }   // 한 번에 맞바꿈: 이 순간에 꺼져도 둘 중 하나는 제자리에
                Directory.Move(appDir, old); try { Directory.Move(fresh, appDir); } catch { Directory.Move(old, appDir); throw; }
                Directory.Delete(old, true); return Path.Combine(appDir, cmd);
            }
            finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
        }
    }
}
