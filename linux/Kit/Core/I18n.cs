// 다국어 (한국어 · English). 코드는 한국어 그대로 쓰고 보일 때만 바꿈. 표 형식 · 찾는 순서는 Windows 판과 같음:
//  i18n_en.tsv (Windows 앱의 표를 그대로 넣음) · linux.i18n_en.tsv (리눅스 판에만 있는 말) · kit.*.i18n_en.tsv (공용)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NowKit
{
    public static partial class I18n
    {
        public static string Pref { get; private set; } = "auto";
        public static bool En { get; private set; }
        static readonly Dictionary<string, string> Exact = new(), Cache = new();
        static readonly List<(Regex re, string en, int lit)> Patterns = new(); static readonly List<(string ko, string en)> Frags = new();
        static readonly object Lock = new(); static bool _loaded;
        static readonly Regex Hangul = new("[가-힣]"), Ph = new(@"\{(\d+)\}");

        /// <summary>시스템 언어: LC_ALL → LC_MESSAGES → LANG</summary>
        public static bool SystemKo => (new[] { "LC_ALL", "LC_MESSAGES", "LANG" }.Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "").StartsWith("ko", StringComparison.OrdinalIgnoreCase);
        public static void Init(string pref)
        {
            Pref = pref is "ko" or "en" ? pref : "auto"; En = Pref == "en" || Pref == "auto" && !SystemKo;
            lock (Lock) Cache.Clear(); if (En) Load();
        }
        static void Load()
        {
            lock (Lock)
            {
                if (_loaded) return; _loaded = true; var asm = typeof(I18n).Assembly;
                foreach (string name in asm.GetManifestResourceNames().Where(n => n.EndsWith("i18n_en.tsv")).OrderBy(n => n.StartsWith("kit.") ? 2 : n.StartsWith("linux.") ? 0 : 1))
                {
                    using var r = new StreamReader(asm.GetManifestResourceStream(name), Encoding.UTF8); string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.Length == 0 || line[0] == '#') continue; int tab = line.IndexOf('\t'); if (tab <= 0) continue;
                        string ko = Unesc(line.Substring(0, tab)), en = Unesc(line.Substring(tab + 1));
                        if (Ph.IsMatch(ko))
                        {
                            var sb = new StringBuilder("^"); int last = 0, lit = 0;
                            foreach (Match m in Ph.Matches(ko)) { string part = ko.Substring(last, m.Index - last); sb.Append(Regex.Escape(part)); lit += part.Length; sb.Append("(?<p").Append(m.Groups[1].Value).Append(">.*?)"); last = m.Index + m.Length; }
                            string tail = ko.Substring(last); sb.Append(Regex.Escape(tail)).Append('$'); lit += tail.Length; if (lit == 0 || !Hangul.IsMatch(ko)) continue;
                            Exact.TryAdd(ko, en); try { Patterns.Add((new Regex(sb.ToString(), RegexOptions.Singleline), en, lit)); } catch (ArgumentException) { }
                        }
                        else
                        {
                            Exact.TryAdd(ko, en); string t = ko.Trim(); if (t != ko) Exact.TryAdd(t, en.Trim()); if (Hangul.Matches(t).Count >= 2) Frags.Add((t, en.Trim()));
                        }
                    }
                }
                Patterns.Sort((a, b) => b.lit.CompareTo(a.lit)); Frags.Sort((a, b) => b.ko.Length.CompareTo(a.ko.Length));
            }
        }
        static string Unesc(string s)
        {
            if (s.IndexOf('\\') < 0) return s; var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++) if (s[i] == '\\' && i + 1 < s.Length) { char n = s[++i]; sb.Append(n == 'n' ? '\n' : n == 't' ? '\t' : n); } else sb.Append(s[i]);
            return sb.ToString();
        }
        static HashSet<string> _keep = new(), _keepOld = new();
        /// <summary>파일 · 기기 · 사람의 이름이 든 다 된 글: 화면에 넣을 때 다시 옮기지 않게 함 (안 그러면 '문서' 같은 이름이 영어 화면에서 바뀜). F 로 만든 글은 저절로. 예: L.Text(I18n.Keep(name + " · " + size))</summary>
        public static string Keep(string s) { if (!En || string.IsNullOrEmpty(s) || !Hangul.IsMatch(s)) return s; lock (Lock) { if (_keep.Count > 6000) { _keepOld = _keep; _keep = new(); } _keep.Add(s); } return s; }
        /// <summary>화면에 보일 글자. 한국어 설정이거나 한글이 없으면 그대로</summary>
        public static string T(string s)
        {
            if (!En || string.IsNullOrEmpty(s) || !Hangul.IsMatch(s)) return s;
            lock (Lock) { if (_keep.Contains(s) || _keepOld.Contains(s)) return s; if (Cache.TryGetValue(s, out var c)) return c; string r = Find(s, 0); if (Cache.Count > 4000) Cache.Clear(); return Cache[s] = r; }
        }
        /// <summary>틀을 옮긴 뒤 값을 채움: F("{0}개 지움", n)</summary>
        public static string F(string fmt, params object[] a) { try { return Keep(Josa(string.Format(T(fmt), a))); } catch (FormatException) { return Josa(string.Format(fmt, a)); } }
        static readonly Regex Js = new(@"(\S)([\s'""’”)]*)(을\(를\)|은\(는\)|이\(가\)|과\(와\)|\(으\)로)");
        /// <summary>'을(를)' 같은 조사를 앞말에 맞는 하나로 (ZipNow 을(를) → ZipNow 를)</summary>
        public static string Josa(string s)
        {
            if (En || s == null || s.IndexOf('(') < 0) return s;
            return Js.Replace(s, m => { char c = m.Groups[1].Value[0]; int f = c >= 0xAC00 && c <= 0xD7A3 ? (c - 0xAC00) % 28 : "lLmMnN013678".IndexOf(c) is var i && i >= 0 ? (i < 2 || i is 7 or 10 or 11 ? 8 : 1) : 0; string j = m.Groups[3].Value; return m.Groups[1].Value + m.Groups[2].Value + (j[0] == '(' ? f != 0 && f != 8 ? "으로" : "로" : f != 0 ? j.Substring(0, 1) : j.Substring(2, 1)); });
        }
        /// <summary>한국어 · 영어를 그 자리에서 (표에 넣지 않을 짧은 말)</summary>
        public static string Tx(string ko, string en) => En ? en : ko;
        /// <summary>표에 꼭 맞는 것만 (사용자가 지은 이름 등)</summary>
        public static string Exactly(string s) { if (!En || string.IsNullOrEmpty(s)) return s; lock (Lock) return Exact.TryGetValue(s, out var e) || Exact.TryGetValue(s.Trim(), out e) ? e : s; }

        /// <summary>(검수용) 영어 화면에서 표에 없던 한국어</summary>
        public static readonly HashSet<string> Missing = new();
        static string Find(string s, int depth)
        {
            if (Exact.TryGetValue(s, out var e)) return e; string t = s.Trim();
            if (t.Length != s.Length && Exact.TryGetValue(t, out e)) { int at = s.IndexOf(t[0]); return s.Substring(0, at) + e + s.Substring(at + t.Length); }
            if (s.IndexOf('\n') >= 0) return string.Join("\n", s.Split('\n').Select(l => Hangul.IsMatch(l) ? Find(l, depth) : l));
            if (depth < 2)
                foreach (var (re, en, _) in Patterns)
                {
                    var m = re.Match(s); if (!m.Success) continue;
                    return Ph.Replace(en, x => { var g = m.Groups["p" + x.Groups[1].Value]; return !g.Success ? x.Value : Hangul.IsMatch(g.Value) ? Find(g.Value, depth + 1) : g.Value; });
                }
            string r = s; foreach (var (ko, en) in Frags) { if (r.IndexOf(ko, StringComparison.Ordinal) < 0) continue; r = r.Replace(ko, en); if (!Hangul.IsMatch(r)) break; }
            Missing.Add(s); return r;
        }
    }
}
