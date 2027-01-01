// 자체 자동 업데이트: GitHub 저장소의 최신 릴리스를 확인해 새 설치 파일(<앱>-<버전>-Setup.exe)을 미리 받아 두고,
// 창을 닫을 때 조용히 설치한다 (작업을 끊지 않음). '지금 업데이트' 를 누르면 바로 설치 후 다시 연다.
// 포터블 실행이면 <앱>-<버전>-Portable.zip 을 받아 같은 폴더에 덮어쓴다 (--apply-update).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NowKit
{
    public sealed class ReleaseInfo
    {
        public string Tag = "", Url = "", Notes = "", SetupUrl, PortableUrl, Error;
        public long SetupSize, PortableSize;
        /// <summary>릴리스에 적힌 SHA-256 (없으면 null)</summary>
        public string SetupSha, PortableSha;
        public Version Ver;
        public DateTime Published;   // 릴리스 날짜 (API 로 읽었을 때만)
        public string VerText => Ver?.ToString(3) ?? Tag;
        public List<KeyValuePair<string, string>> Assets = new List<KeyValuePair<string, string>>();
        /// <summary>사전 릴리스 (베타)</summary>
        public bool Pre;
        /// <summary>파일 이름 → 크기 · SHA-256 (소문자, 모르면 null)</summary>
        public Dictionary<string, KeyValuePair<long, string>> Info = new Dictionary<string, KeyValuePair<long, string>>();
        /// <summary>릴리스 JSON 의 파일 하나 (이름 · 주소 · 크기 · 확인 값)</summary>
        public void Add(object asset)
        {
            string n = MiniJson.Str(asset, "name") ?? ""; Assets.Add(new KeyValuePair<string, string>(n, MiniJson.Str(asset, "browser_download_url")));
            Info[n] = new KeyValuePair<long, string>((long)MiniJson.Num(asset, 0, "size"), Updater.Digest(asset));
        }
    }

    public static class Updater
    {
        static HttpClient _http;
        public static HttpClient Http
        {
            get
            {
                if (_http != null) return _http;
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                // 관리자 권한일 때: 이 PC 전체가 믿는 인증서로 확인된 연결만 (사용자 저장소에는 일반 프로그램도 인증서를 넣을 수 있음)
                var h = new HttpClientHandler(); if (Strict) h.ServerCertificateCustomValidationCallback = (m, c, ch, e) => e == System.Net.Security.SslPolicyErrors.None && MachineTrusted(ch);
                _http = new HttpClient(h) { Timeout = TimeSpan.FromMinutes(10) };
                _http.DefaultRequestHeaders.UserAgent.ParseAdd("NAMU.LABS-" + (Kit.Meta?.Name ?? "Now") + "/" + Kit.Version);
                return _http;
            }
        }

        /// <summary>관리자 권한으로 돌고 있음 → 받은 파일을 다른 프로그램이 바꿔치기할 수 없게 하고, 확인 값(SHA-256)이 맞을 때만 실행</summary>
        static bool Strict => Kit.IsAdmin;
        /// <summary>설치 파일 대신 포터블 zip 을 쓰는가 (포터블 · 자동 실행용 보호된 복사본)</summary>
        public static bool UseZip => Kit.Portable || Kit.Meta.Auto != null && Protected.IsCopy;
        internal static bool MachineTrusted(System.Security.Cryptography.X509Certificates.X509Chain ch)
        {
            if (ch == null || ch.ChainElements.Count == 0) return false;
            string root = ch.ChainElements[ch.ChainElements.Count - 1].Certificate.Thumbprint;
            using (var s = new System.Security.Cryptography.X509Certificates.X509Store(System.Security.Cryptography.X509Certificates.StoreName.Root, System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine))
            {
                s.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
                return s.Certificates.Find(System.Security.Cryptography.X509Certificates.X509FindType.FindByThumbprint, root, false).Count > 0;
            }
        }
        internal static string Digest(object asset) { var m = Regex.Match(MiniJson.Str(asset, "digest") ?? "", "^sha256:([0-9a-fA-F]{64})$"); return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null; }

        public static Version Parse(string tag)
        {
            var m = Regex.Match(tag ?? "", @"(\d+)\.(\d+)(?:\.(\d+))?");
            return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0) : null;
        }
        public static Version Current => Parse(Kit.Version) ?? new Version(0, 0, 0);

        /// <summary>정해진 시간 안에 끝나지 않으면 그만 기다림 (연결은 됐는데 답이 오지 않을 때 화면이 끝없이 '확인 중'이지 않게)</summary>
        public static async Task<TR> Within<TR>(Task<TR> t, int seconds = 20)
        {
            if (await Task.WhenAny(t, Task.Delay(seconds * 1000)).ConfigureAwait(false) == t) return await t.ConfigureAwait(false);
            _ = t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted); throw new TimeoutException(I18n.T("응답 시간 초과"));
        }

        /// <summary>저장소의 최신 릴리스 (prefix = 설치 파일 이름 앞부분)</summary>
        public static async Task<ReleaseInfo> LatestAsync(string repo, string prefix)
        {
            var r = new ReleaseInfo { Url = "https://github.com/" + repo + "/releases" };
            // 1. 사이트의 releases.json (모든 앱의 최근 릴리스, 3시간 이내면 믿음): GitHub API 한도(시간당 60회)에 걸리지 않음
            try { var site = await FromSite(repo, prefix).ConfigureAwait(false); if (site != null) return site; } catch { }
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" + repo + "/releases/latest"))
                {
                    req.Headers.Accept.ParseAdd("application/vnd.github+json");
                    using (var resp = await Within(Http.SendAsync(req)).ConfigureAwait(false))
                    {
                        if ((int)resp.StatusCode == 404) { r.Error = "아직 릴리스가 없습니다"; return r; }
                        if (!resp.IsSuccessStatusCode) return await PageFallback(repo, prefix, r, (int)resp.StatusCode == 403 ? "GitHub 요청 한도를 넘었습니다. 잠시 뒤 다시 확인하세요" : "HTTP " + (int)resp.StatusCode).ConfigureAwait(false);
                        var j = MiniJson.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
                        r.Tag = MiniJson.Str(j, "tag_name") ?? "";
                        r.Ver = Parse(r.Tag);
                        r.Url = MiniJson.Str(j, "html_url") ?? r.Url;
                        r.Notes = MiniJson.Str(j, "body") ?? "";
                        if (DateTime.TryParse(MiniJson.Str(j, "published_at") ?? "", null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var pub)) r.Published = pub;
                        foreach (var a in MiniJson.Arr(MiniJson.Get(j, "assets")) ?? new List<object>())
                        {
                            string n = MiniJson.Str(a, "name") ?? "", u = MiniJson.Str(a, "browser_download_url");
                            long sz = (long)MiniJson.Num(a, 0, "size");
                            r.Add(a);
                            if (Regex.IsMatch(n, "^" + Regex.Escape(prefix) + @"-[\d.]+-Setup\.exe$", RegexOptions.IgnoreCase)) { r.SetupUrl = u; r.SetupSize = sz; r.SetupSha = Digest(a); }
                            else if (Regex.IsMatch(n, "^" + Regex.Escape(prefix) + @"-[\d.]+-Portable\.zip$", RegexOptions.IgnoreCase)) { r.PortableUrl = u; r.PortableSize = sz; r.PortableSha = Digest(a); }
                        }
                        if (r.Ver == null) r.Error = "릴리스 태그에서 버전을 읽지 못했습니다: " + r.Tag;
                    }
                }
            }
            catch (Exception ex) { r.Error = ex is TaskCanceledException ? "응답 시간 초과" : ex.GetBaseException().Message; }
            return r;
        }

        /// <summary>kgy9948.github.io/releases.json 에서 이 저장소의 최신 정식 릴리스 (없거나 오래되면 null)</summary>
        static async Task<ReleaseInfo> FromSite(string repo, string prefix)
        {
            string name = repo.Substring(repo.IndexOf('/') + 1);
            var j = MiniJson.Parse(await Within(Http.GetStringAsync("https://kgy9948.github.io/releases.json")).ConfigureAwait(false));
            // generated: 유닉스 초 (숫자) 또는 ISO 날짜 문자열
            double secs = MiniJson.Num(j, 0, "generated");
            DateTime gen;
            if (secs > 0) gen = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(secs);
            else if (!DateTime.TryParse(MiniJson.Str(j, "generated") ?? "", null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out gen)) return null;
            if (DateTime.UtcNow - gen > TimeSpan.FromHours(3)) return null;
            var list = MiniJson.Arr(MiniJson.Get(MiniJson.Get(j, "repos"), name));
            if (list == null) return null;
            foreach (var rel in list)
            {
                if (MiniJson.Get(rel, "prerelease") is bool pre && pre) continue;
                var r = new ReleaseInfo { Url = MiniJson.Str(rel, "html_url") ?? "https://github.com/" + repo + "/releases" };
                r.Tag = MiniJson.Str(rel, "tag_name") ?? ""; r.Ver = Parse(r.Tag); r.Notes = MiniJson.Str(rel, "body") ?? "";
                if (r.Ver == null) return null;
                if (DateTime.TryParse(MiniJson.Str(rel, "published_at") ?? "", null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var pub)) r.Published = pub;
                foreach (var a in MiniJson.Arr(MiniJson.Get(rel, "assets")) ?? new List<object>())
                {
                    string n = MiniJson.Str(a, "name") ?? "", u = MiniJson.Str(a, "browser_download_url");
                    long sz = (long)MiniJson.Num(a, 0, "size");
                    r.Add(a);
                    if (Regex.IsMatch(n, "^" + Regex.Escape(prefix) + @"-[\d.]+-Setup\.exe$", RegexOptions.IgnoreCase)) { r.SetupUrl = u; r.SetupSize = sz; r.SetupSha = Digest(a); }
                    else if (Regex.IsMatch(n, "^" + Regex.Escape(prefix) + @"-[\d.]+-Portable\.zip$", RegexOptions.IgnoreCase)) { r.PortableUrl = u; r.PortableSize = sz; r.PortableSha = Digest(a); }
                }
                return r;
            }
            return null;
        }

        static HttpClient _noRedirect;
        /// <summary>API 한도(시간당 60회)에 걸리면: 릴리스 페이지(/releases/latest → 태그)와 자산 목록 HTML 로 대신 읽는다</summary>
        static async Task<ReleaseInfo> PageFallback(string repo, string prefix, ReleaseInfo r, string apiError)
        {
            try
            {
                if (_noRedirect == null)
                {
                    _noRedirect = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
                    _noRedirect.DefaultRequestHeaders.UserAgent.ParseAdd("NAMU.LABS-" + (Kit.Meta?.Name ?? "Now") + "/" + Kit.Version);
                }
                using (var resp = await _noRedirect.GetAsync("https://github.com/" + repo + "/releases/latest").ConfigureAwait(false))
                {
                    string loc = resp.Headers.Location?.ToString() ?? "";
                    var m = Regex.Match(loc, @"/releases/tag/([^/?#]+)");
                    if (!m.Success) { r.Error = loc.EndsWith("/releases") ? "아직 릴리스가 없습니다" : apiError; return r; }
                    r.Tag = Uri.UnescapeDataString(m.Groups[1].Value); r.Ver = Parse(r.Tag); r.Url = "https://github.com/" + repo + "/releases/tag/" + m.Groups[1].Value;
                }
                string html = await Within(Http.GetStringAsync("https://github.com/" + repo + "/releases/expanded_assets/" + Uri.EscapeDataString(r.Tag))).ConfigureAwait(false);
                foreach (Match a in Regex.Matches(html, "href=\"(/" + Regex.Escape(repo) + "/releases/download/[^\"]+)\""))
                {
                    string u = "https://github.com" + a.Groups[1].Value, n = Uri.UnescapeDataString(u.Substring(u.LastIndexOf('/') + 1));
                    if (r.Assets.Any(x => x.Key == n)) continue;
                    r.Assets.Add(new KeyValuePair<string, string>(n, u));
                    if (Regex.IsMatch(n, "^" + Regex.Escape(prefix) + @"-[\d.]+-Setup\.exe$", RegexOptions.IgnoreCase)) r.SetupUrl = u;
                    else if (Regex.IsMatch(n, "^" + Regex.Escape(prefix) + @"-[\d.]+-Portable\.zip$", RegexOptions.IgnoreCase)) r.PortableUrl = u;
                }
                r.Notes = "";
                r.Error = r.Ver == null ? "릴리스 태그에서 버전을 읽지 못했습니다: " + r.Tag : null;
            }
            catch (Exception ex) { r.Error = apiError + " (" + ex.GetBaseException().Message + ")"; }
            return r;
        }

        /// <summary>이만큼 아무것도 오지 않으면 끊긴 것으로 봄 (초)</summary>
        public static int StallSeconds = 30;
        /// <summary>파일 받기 (진행률 0~1). 이미 같은 크기로 받아 둔 파일이 있으면 그대로. sha = 릴리스에 적힌 SHA-256: 다르면 그 파일은 쓰지 않음.
        /// 받다가 끊기면 한 번은 스스로 다시 받음</summary>
        public static async Task<string> DownloadAsync(string url, string path, long size, IProgress<double> progress, CancellationToken ct = default(CancellationToken), string sha = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (size > 0 && File.Exists(path) && new FileInfo(path).Length == size && (sha == null || Protected.Sha(path) == sha)) { progress?.Report(1); return path; }
            string part = path + ".part";
            for (int tries = 0; ; tries++)
                try { await OnceAsync(url, part, size, progress, ct, sha).ConfigureAwait(false); break; }
                catch (Exception ex)
                {
                    try { File.Delete(part); } catch { }
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    bool full = (ex.HResult & 0xFFFF) == 112 || (ex.HResult & 0xFFFF) == 39;
                    if (tries > 0 || full || !(ex is IOException || ex is HttpRequestException)) throw;
                    Kit.Log("받다가 끊겨 다시 받음: " + Path.GetFileName(path) + " — " + ex.GetBaseException().Message); await Task.Delay(1000, ct).ConfigureAwait(false);
                }
            if (File.Exists(path)) File.Delete(path);
            File.Move(part, path);
            progress?.Report(1);
            return path;
        }
        static async Task OnceAsync(string url, string part, long size, IProgress<double> progress, CancellationToken ct, string sha)
        {
            // 멈춘 연결의 읽기는 취소 신호를 듣지 않으므로, 읽기와 '멈춤 · 취소' 가운데 먼저 오는 것을 봄
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var off = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously); stop.Token.Register(() => off.TrySetResult(true));
                async Task<TR> Or<TR>(Task<TR> t)
                {
                    stop.CancelAfter(StallSeconds * 1000);
                    if (await Task.WhenAny(t, off.Task).ConfigureAwait(false) == t && !t.IsCanceled) return await t.ConfigureAwait(false);
                    _ = t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    ct.ThrowIfCancellationRequested(); throw new IOException(I18n.F("{0}초 동안 아무것도 오지 않아 받기를 멈췄습니다. 인터넷 연결을 확인하고 다시 해 보세요.", StallSeconds));
                }
                HttpResponseMessage resp = null;
                try
                {
                    resp = await Or(Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop.Token)).ConfigureAwait(false); int code = (int)resp.StatusCode;
                    if (!resp.IsSuccessStatusCode) throw new InvalidOperationException(code == 404 ? I18n.T("릴리스에 이 파일이 없습니다 (404)") : code == 403 || code == 429 ? I18n.F("GitHub 이 지금은 받기를 막고 있습니다. 잠시 뒤 다시 해 보세요 ({0})", code) : I18n.F("서버가 파일을 주지 않았습니다 ({0})", code));
                    long total = resp.Content.Headers.ContentLength ?? size, done = 0;
                    var src = await Or(resp.Content.ReadAsStreamAsync()).ConfigureAwait(false);
                    using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
                    {
                        var buf = new byte[1 << 16]; int n; var last = Stopwatch.StartNew();
                        while ((n = await Or(src.ReadAsync(buf, 0, buf.Length)).ConfigureAwait(false)) > 0)
                        {
                            await dst.WriteAsync(buf, 0, n).ConfigureAwait(false); done += n;
                            if (total > 0 && last.ElapsedMilliseconds > 100) { last.Restart(); progress?.Report(Math.Min(1, done / (double)total)); }
                        }
                    }
                    if (total > 0 && done != total) throw new IOException(I18n.F("받은 크기가 맞지 않습니다 ({0} / {1})", done, total));
                }
                finally { if (resp != null) { var r = resp; _ = Task.Run(() => { try { r.Dispose(); } catch { } }); } }   // 멈춘 연결을 닫는 일도 오래 걸릴 수 있어 따로
            }
            if (sha != null && Protected.Sha(part) != sha) throw new IOException(I18n.T("받은 파일이 릴리스의 것과 달라 지웠습니다. 잠시 뒤 다시 해 보세요."));
        }

        public static string TempDir => Path.Combine(Path.GetTempPath(), "NAMU.LABS", "update");

        /// <summary>모든 사용자용으로 설치돼 있나. 설치 기록(uninstall.dat)의 범위를 보고, 기록이 없으면 Program Files 아래인지로 앎
        /// (설치할 폴더를 직접 고른 모든 사용자용 설치를 '나만'으로 잘못 보면, 업데이트가 사용자 폴더에 하나 더 깔리고 쓰던 것은 옛 버전으로 남음)</summary>
        public static bool InstalledForAll => ForAll(Kit.ExePath);
        internal static bool ForAll(string exe)
        {
            string scope = Recorded(Path.GetDirectoryName(exe), "scope"); if (!string.IsNullOrEmpty(scope)) return scope == "all";
            return new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Select(Environment.GetFolderPath).Any(d => d.Length > 0 && exe.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
        }
        /// <summary>그 폴더의 설치 기록에서 값 하나 (기록이 없으면 null)</summary>
        static string Recorded(string dir, string key)
        {
            try { string f = Path.Combine(dir, "uninstall.dat"); return File.Exists(f) ? File.ReadAllLines(f, System.Text.Encoding.UTF8).FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.Ordinal))?.Substring(key.Length + 1).Trim() : null; }
            catch (Exception) { return null; }
        }
        /// <summary>자기 업데이트 때 설치 프로그램에 줄 인자: 지금 범위 · 지금 폴더 그대로 (폴더는 설치 기록이 있을 때만)</summary>
        internal static string SetupArgs(string exe, bool run)
        {
            string dir = Path.GetDirectoryName(exe).TrimEnd('\\');
            return "/S" + (ForAll(exe) ? " /allusers" : " /me") + (Recorded(dir, "name") != null && dir.Length > 3 ? " \"/D=" + dir + "\"" : "") + (run ? " /run" : "");
        }

        // ── 자동 업데이트 상태 (KitForm 이 씀) ──
        public static ReleaseInfo Pending;          // 받아 둔 새 버전
        public static string PendingFile;           // 받아 둔 설치 파일 (또는 포터블 zip)
        public static event Action StateChanged;
        public static string LastError;
        static int _busy;

        public static bool AutoCheck => Kit.GetBool("update.auto", true);
        public static bool AutoInstall => Kit.GetBool("update.install", true);
        /// <summary>'업데이트한 뒤 다시 켜기' (기본 켜짐). 명령줄의 --run · --no-run 은 이번 한 번만</summary>
        public static bool Relaunch => RunOnce ?? Kit.GetBool("update.relaunch", true);
        public static bool? RunOnce;

        /// <summary>하루(20시간)에 한 번 · 또는 force 면 지금 확인하고, 새 버전이면 미리 받아 둔다</summary>
        public static async Task CheckAsync(bool force)
        {
            if (!Kit.Meta.SelfUpdate) return;
            if (!force && (!AutoCheck || (DateTime.UtcNow - new DateTime((long)Kit.GetNum("update.last", 0), DateTimeKind.Utc)).TotalHours < 20)) return;
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var r = await LatestAsync(Kit.Meta.Repo, Kit.Meta.AssetPrefix ?? Kit.Meta.Name).ConfigureAwait(false);
                Kit.Set("update.last", (double)DateTime.UtcNow.Ticks);
                LastError = r.Error;
                if (r.Error != null || r.Ver == null || r.Ver <= Current) { if (r.Error == null) Pending = null; StateChanged?.Invoke(); return; }
                if (!force && Kit.Get("update.skip", "") == r.VerText) return;   // 사용자가 건너뛴 버전
                await FetchAsync(r, null, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.GetBaseException().Message; Kit.Log("업데이트 확인 실패: " + ex.Message); StateChanged?.Invoke(); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        /// <summary>이 앱을 낸 계정의 저장소에 올린 릴리스 파일의 주소인가 (저장소 이름은 바뀔 수 있어 계정까지만 봄)</summary>
        internal static bool Ours(string url, string repo) => Regex.IsMatch(url ?? "", "^https://github\\.com/" + Regex.Escape(repo.Split('/')[0]) + @"/[\w.-]+/releases/download/[^/?#\\]+/[^/?#\\]+$", RegexOptions.IgnoreCase) && !url.Contains("..");
        /// <summary>릴리스 정보에 확인 값이 없을 때 (GitHub 요청 한도에 걸려 페이지로 읽었을 때 등): GitHub 에 그 태그를 묻고, 안 되면 사이트 목록에서 같은 주소를 찾음 (주소가 같은 파일의 값이므로 오래된 목록도 괜찮음)</summary>
        static async Task<string> FindDigest(string tag, string url)
        {
            string In(object assets) => (MiniJson.Arr(assets) ?? new List<object>()).Where(a => string.Equals(MiniJson.Str(a, "browser_download_url"), url, StringComparison.OrdinalIgnoreCase)).Select(Digest).FirstOrDefault(d => d != null);
            try { var d = In(MiniJson.Get(MiniJson.Parse(await Within(Http.GetStringAsync("https://api.github.com/repos/" + Kit.Meta.Repo + "/releases/tags/" + Uri.EscapeDataString(tag))).ConfigureAwait(false)), "assets")); if (d != null) return d; }
            catch (Exception ex) { Kit.Log("확인 값을 읽지 못함 (GitHub): " + ex.GetBaseException().Message); }
            try { return (MiniJson.Arr(MiniJson.Get(MiniJson.Get(MiniJson.Parse(await Within(Http.GetStringAsync("https://kgy9948.github.io/releases.json")).ConfigureAwait(false)), "repos"), Kit.Meta.Repo.Substring(Kit.Meta.Repo.IndexOf('/') + 1))) ?? new List<object>()).Select(r => In(MiniJson.Get(r, "assets"))).FirstOrDefault(d => d != null); }
            catch (Exception ex) { Kit.Log("확인 값을 읽지 못함 (사이트): " + ex.GetBaseException().Message); return null; }
        }
        static readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        /// <summary>이 릴리스의 설치 파일(포터블이면 zip)을 받아 둔다. 뒤에서 이미 받는 중이면 끝나길 기다려 그 파일을 씀</summary>
        public static async Task FetchAsync(ReleaseInfo r, IProgress<double> progress, CancellationToken ct)
        {
            string url = UseZip ? r.PortableUrl : r.SetupUrl, sha = UseZip ? r.PortableSha : r.SetupSha; long size = UseZip ? r.PortableSize : r.SetupSize;
            if (url == null) throw new IOException(I18n.T("이 릴리스에 설치 파일이 없습니다"));
            if (sha == null && Ours(url, Kit.Meta.Repo)) sha = await FindDigest(r.Tag, url).ConfigureAwait(false);
            // 확인 값이 없거나 이 앱을 낸 계정의 것이 아닌 파일은 권한과 상관없이 실행하지 않음
            if (sha == null || !Ours(url, Kit.Meta.Repo)) throw new IOException(I18n.T("이 릴리스에는 파일이 진짜인지 확인할 값이 없어 설치하지 않습니다. 잠시 뒤 다시 해 보세요."));
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (Pending == null || Pending.Ver != r.Ver || PendingFile == null || !File.Exists(PendingFile))
                {
                    string to = Path.Combine(Strict ? Protected.MakeStaging() : TempDir, Path.GetFileName(new Uri(url).LocalPath)), f = await DownloadAsync(url, to, size, progress, ct).ConfigureAwait(false);
                    if (sha != null && Protected.Sha(f) != sha) { File.Delete(f); f = await DownloadAsync(url, to, size, progress, ct).ConfigureAwait(false); }   // 예전에 받다 만 파일일 수 있음 → 한 번 더
                    Hold(f, sha);
                    PendingFile = f; Pending = r;
                    Kit.Log("새 버전 받아 둠: " + r.VerText);
                }
            }
            finally { _gate.Release(); }
            StateChanged?.Invoke();
        }
        static FileStream _hold;
        /// <summary>받은 파일이 릴리스의 것과 같은지 보고, 실행할 때까지 아무도 바꾸거나 지울 수 없게 붙잡아 둠</summary>
        static void Hold(string f, string sha)
        {
            _hold?.Dispose(); _hold = null;
            var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (sha != null && Protected.Sha(s) != sha) { s.Dispose(); try { File.Delete(f); } catch { } throw new IOException(I18n.T("받은 파일이 릴리스의 것과 달라 지웠습니다. 잠시 뒤 다시 해 보세요.")); }
            _hold = s;
        }
        /// <summary>'끝낼 때 설치': 뒤에서 받아 두기만</summary>
        public static async void FetchInBackground(ReleaseInfo r)
        {
            try { await FetchAsync(r, null, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) { LastError = ex.GetBaseException().Message; Kit.Log("업데이트 받기 실패: " + ex.Message); }
        }
        /// <summary>이 버전 건너뛰기 (다음 버전이 나오면 다시 알림. '지금 확인' 으로는 언제든 볼 수 있음)</summary>
        public static void Skip(ReleaseInfo r) { if (r == null) return; Kit.Set("update.skip", r.VerText); Pending = null; PendingFile = null; StateChanged?.Invoke(); }

        /// <summary>업데이트 창의 '지금 업데이트': 설치를 시작하고 quit 으로 앱을 끝냄 (설치가 끝나면 다시 열림). 시작하지 못하면 이유</summary>
        public static async Task<string> InstallAsync(Action quit)
        {
            _resume = Relaunch ? State() : null;
            bool ok = await Task.Run(() => ApplyPending(true));
            if (!ok) return _canceled ? "관리자 권한 요청을 취소해 업데이트하지 않았습니다. 지금 버전을 그대로 씁니다." : LastError ?? "설치를 시작하지 못했습니다";
            quit?.Invoke(); return null;
        }
        static bool _canceled;

        // ── 다시 켤 때 하던 모습 그대로 ──
        static string _resume;
        /// <summary>지금 모습: 때 | 페이지 | 시작 인자 | 최소화 | 관리자</summary>
        static string State()
        {
            var f = System.Windows.Forms.Application.OpenForms.Cast<System.Windows.Forms.Form>().FirstOrDefault(x => x is IUpdateHost && !x.IsDisposed);
            string args = "", page = (f as KitForm)?.Page ?? "";
            if (f != null && !f.Visible) { args = RunState.KeepArgs(Environment.CommandLine); if (args.Length == 0) args = Kit.Meta.TrayArg ?? ""; }
            return Record(page, args, f != null && f.Visible && f.WindowState == System.Windows.Forms.FormWindowState.Minimized, Kit.IsAdmin && !Kit.Meta.NeedsAdmin);
        }
        static string Record(string page, string args, bool min, bool admin) => DateTime.UtcNow.Ticks + "|" + page + "|" + args + "|" + (min ? 1 : 0) + "|" + (admin ? 1 : 0);
        /// <summary>업데이트가 끝나 다시 켜졌으면 하던 모습으로. true = 알맞게 다시 켰으니 이 프로세스는 끝낼 것</summary>
        static bool Resume(string[] args)
        {
            if (args.Length > 0) return false;
            var s = Kit.Get("update.resume", ""); if (string.IsNullOrEmpty(s)) return false;
            Kit.Set("update.resume", null); var p = s.Split('|');
            if (p.Length != 5 || !long.TryParse(p[0], out long t) || Math.Abs((DateTime.UtcNow - new DateTime(t, DateTimeKind.Utc)).TotalMinutes) > 10) return false;
            string a = RunState.KeepArgs("x " + p[2]);
            if (p[4] == "1" && !Kit.IsAdmin)
            {
                if (a.Length == 0) Kit.Set("update.resume", Record(p[1], "", p[3] == "1", false));
                if (Kit.RelaunchElevated(a)) return true;
                Kit.Set("update.resume", null);   // 관리자 확인을 취소함 → 보통 권한으로 계속
            }
            if (a.Length > 0) return RunState.Launch(Kit.ExePath, a, true, false) == RunState.Result.Ok;
            if (p[1].Length > 0) KitForm.StartPage = p[1];
            KitForm.StartMin = p[3] == "1";
            return false;
        }

        /// <summary>명령줄 'update [--check] [--run | --no-run]': 이 앱의 새 버전 확인 · 설치. 앱은 자기 명령 처리에서 이것만 부르면 됨. 따로 말하지 않으면 켜져 있던 앱만 설정대로 다시 켬</summary>
        public static int Command(List<string> a)
        {
            bool check = Cli.Flag(a, "--check"), run = Cli.Flag(a, "--run"), no = Cli.Flag(a, "--no-run");
            if (a.Count > 0 || run && no) { Cli.Err("update [--check] [--run | --no-run]"); return 2; }
            if (!Kit.Meta.SelfUpdate) { Cli.Err("이 앱은 런처에서 업데이트합니다."); return 2; }
            var r = LatestAsync(Kit.Meta.Repo, Kit.Meta.AssetPrefix ?? Kit.Meta.Name).GetAwaiter().GetResult();
            if (r.Error != null || r.Ver == null) { Cli.Err(r.Error ?? "인터넷 연결을 확인하고 다시 해 보세요."); return 1; }
            bool newer = r.Ver > Current;
            if (check || !newer) { if (Cli.Json) Cli.JsonOut(MiniJson.O("version", Kit.Version, "latest", r.VerText, "update", newer)); else Cli.Out(newer ? I18n.F("새 버전 v{0} 이 있습니다 (지금 v{1})", r.VerText, Kit.Version) : I18n.F("최신 버전입니다 (v{0})", Kit.Version)); return 0; }
            var was = RunState.Of(Path.ChangeExtension(Kit.ExePath, ".exe"), Process.GetCurrentProcess().Id);
            if (was.Running && UseZip) { Cli.Err("앱이 켜져 있습니다. 끄고 다시 하거나, 앱의 설정에서 업데이트하세요."); return 1; }
            RunOnce = run ? true : no ? false : was.Running && Relaunch;
            try { FetchAsync(r, null, CancellationToken.None).GetAwaiter().GetResult(); } catch (Exception ex) { Cli.Err(ex.GetBaseException().Message); return 1; }
            _resume = Relaunch ? Record("", was.Hidden ? was.Args.Length > 0 ? was.Args : Kit.Meta.TrayArg ?? "" : "", was.Min, false) : null;
            if (!ApplyPending(true)) { Cli.Err(_canceled ? "관리자 권한 요청을 취소해 업데이트하지 않았습니다. 지금 버전을 그대로 씁니다." : LastError ?? "설치를 시작하지 못했습니다"); return 1; }
            if (Cli.Json) Cli.JsonOut(MiniJson.O("version", r.VerText, "started", true, "run", Relaunch)); else Cli.Out(I18n.F(Relaunch ? "v{0} 설치를 시작했습니다. 끝나면 앱을 다시 켭니다." : "v{0} 설치를 시작했습니다. 앱은 켜지 않습니다.", r.VerText));
            return 0;
        }

        /// <summary>받아 둔 새 버전 설치를 시작 (이 프로세스는 곧 끝낼 것). relaunch = 설치 후 다시 열기 (설정에서 껐으면 열지 않음)</summary>
        public static bool ApplyPending(bool relaunch)
        {
            _canceled = false; relaunch = relaunch && Relaunch;
            if (Pending == null || PendingFile == null || !File.Exists(PendingFile)) return false;
            try
            {
                Kit.Set("update.resume", relaunch ? _resume : null);
                if (PendingFile.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    if (UseZip && !Kit.Portable) return ReplaceCopy(relaunch);
                    string dir = Path.Combine(Strict ? Path.GetDirectoryName(PendingFile) : TempDir, Kit.Meta.Name + "-" + Pending.VerText);
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    ZipFile.ExtractToDirectory(PendingFile, dir);
                    string exe = Directory.GetFiles(dir, Path.GetFileName(Kit.ExePath), SearchOption.AllDirectories).FirstOrDefault();
                    if (exe == null) return false;
                    Process.Start(new ProcessStartInfo(exe, "--apply-update " + Process.GetCurrentProcess().Id + " " + Kit.Quote(Kit.ExeDir) + (relaunch ? " --relaunch" : "")) { UseShellExecute = false });
                }
                else
                {
                    var psi = new ProcessStartInfo(PendingFile, SetupArgs(Kit.ExePath, relaunch)) { UseShellExecute = true, WorkingDirectory = Strict ? Path.GetDirectoryName(PendingFile) : Path.GetTempPath() };
                    // 모든 사용자용 설치: 여기서 바로 권한을 물어, 취소하면 앱을 끄지 않고 그대로 둠
                    if (InstalledForAll && !Kit.IsAdmin) psi.Verb = "runas";
                    Process.Start(psi);
                }
                Kit.Log("업데이트 설치 시작: " + Pending.VerText);
                return true;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { _canceled = true; Kit.Log("업데이트 설치: 권한 요청 취소"); return false; }
            catch (Exception ex) { Kit.Log("업데이트 설치 실패: " + ex.Message); LastError = ex.Message; return false; }
        }

        /// <summary>자동 실행용 보호된 복사본: 확인을 마친 zip 에서 exe 만 꺼내 바꿔 넣음 (관리자 확인 없이, 폴더는 관리자만 쓸 수 있음)</summary>
        static bool ReplaceCopy(bool relaunch)
        {
            string name = Kit.Meta.Name + ".exe"; byte[] exe = null;
            using (var z = ZipFile.OpenRead(PendingFile)) { var e = z.GetEntry(name); if (e != null) using (var s = e.Open()) using (var m = new MemoryStream()) { s.CopyTo(m); exe = m.ToArray(); } }
            if (exe == null || Pending.Ver <= Current) return false;
            Protected.ReplaceCopy(exe);
            Kit.Log("자동 실행 복사본 업데이트: " + Pending.VerText);
            if (!relaunch) return true;
            if (Environment.GetEnvironmentVariable("NOWSTART") == "1") Kit.ExitCode = 77;
            else Process.Start(new ProcessStartInfo(Protected.Launcher, Kit.Quote(Protected.CopyExe) + " --after " + Process.GetCurrentProcess().Id) { UseShellExecute = false });
            return true;
        }

        /// <summary>포터블 업데이트 (--apply-update pid dir [--relaunch]): 옛 프로세스가 끝나길 기다렸다가 내 폴더 파일들을 dir 로 복사</summary>
        public static bool HandleApplyUpdate(string[] args)
        {
            if (args.Length < 3 || args[0] != "--apply-update") return Resume(args);
            try { if (int.TryParse(args[1], out int pid)) Process.GetProcessById(pid).WaitForExit(30000); } catch { }
            string target = args[2], src = Kit.ExeDir, my = Path.GetFileName(Kit.ExePath), run = my;
            // 옛 이름의 포터블이 이 파일을 불렀음 (zip 안의 옛이름.exe = 새 앱과 같은 파일): 새 이름의 exe 로 바꿔 놓음
            string was = Kit.Meta.OldNames.FirstOrDefault(n => my.Equals(n + ".exe", StringComparison.OrdinalIgnoreCase)); if (was != null && File.Exists(Path.Combine(src, Kit.Meta.Name + ".exe"))) run = Kit.Meta.Name + ".exe"; else was = null;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                try
                {
                    foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                    {
                        string rel = f.Substring(src.Length).TrimStart('\\'), dst = Path.Combine(target, rel);
                        if (rel.StartsWith("data\\", StringComparison.OrdinalIgnoreCase) || Kit.Meta.OldNames.Any(n => rel.Equals(n + ".exe", StringComparison.OrdinalIgnoreCase))) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        File.Copy(f, dst, true);
                    }
                    break;
                }
                catch (Exception ex) { if (attempt == 19) Kit.Log("업데이트 파일을 바꾸지 못함: " + ex.Message); Thread.Sleep(500); }   // 폴더에 쓸 수 없어도 앱은 다시 켬
            }
            if (was != null) TakeOver.Exe(target, was, Kit.Meta.Name);
            if (args.Contains("--relaunch")) Kit.Open(Path.Combine(target, run));
            return true;
        }
    }
}
