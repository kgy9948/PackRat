// 푼 것을 디스크에 놓는 곳: 어떤 형식이든 여기를 거침 (리눅스 판: linux/Sink.cs).
//  - 대상 폴더 밖으로 나가지 않음 (../ · 절대 경로 · 밖을 가리키는 정션)
//  - 옆에 다 쓰고 확인한 뒤에 제 이름으로 → 멈추거나 깨져 있어도 있던 파일은 그대로, 덜 풀린 파일이 제 이름으로 남지 않음
//  - 압축 파일 안에 같은 이름(대소문자만 다른 것 포함)이 둘이면 둘 다 남김   - 깨진 파일은 읽은 데까지 '(손상)' 을 붙여 따로 남김
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NowKit;

namespace ZipNow
{
    sealed class Sink
    {
        readonly string _dest; readonly Conflict _conflict; public readonly OpResult Res; public readonly bool Test;
        readonly HashSet<string> _mine = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, bool> _dirs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);   // 폴더 → 써도 되는지
        readonly HashSet<string> _new = new HashSet<string>(StringComparer.OrdinalIgnoreCase);                       // 이번에 만든 폴더
        readonly List<ZEntry> _folders = new List<ZEntry>(), _links = new List<ZEntry>();
        const int Small = 1 << 20;

        readonly string _zone;
        /// <param name="from">압축 파일: 인터넷에서 받은 것이면 푼 파일에도 그 표시를 붙여, Windows 가 실행 전에 알리게</param>
        public Sink(string dest, Conflict conflict, OpResult res, bool test, string from = null)
        {
            if (!test && from != null && Labs.PassZone) _zone = Labs.InternetZone(from);
            Res = res; Test = test; _conflict = conflict; if (test) return;
            _dest = Path.GetFullPath(dest).TrimEnd('\\'); if (_dest.EndsWith(":")) _dest += "\\";
            Directory.CreateDirectory(Disk.L(_dest)); _dirs[_dest.TrimEnd('\\')] = true;
        }

        public void Error(string name, string why) { lock (Res) { Res.Errors.Add(Look.Show(name) + ": " + I18n.T(why)); Res.Bad.Add(new KeyValuePair<string, string>(name, why)); } }
        public void Skip() { lock (Res) Res.Skipped++; }

        /// <summary>풀 공간이 있는지 먼저 봄 (모자라면 하나도 쓰지 않고 그만둠)</summary>
        public void Room(IEnumerable<ZEntry> files)
        {
            if (Test) return; long need = files.Select(e => e.USize).Total();
            long free = Disk.Free(_dest); if (free < 0 || need <= free) return;
            if (_conflict != Conflict.Rename) foreach (var e in files) { var p = Zip.SafeJoin(_dest, e.Name); if (p != null) try { var f = new FileInfo(Disk.L(p)); if (f.Exists) need -= _conflict == Conflict.Skip ? e.USize : f.Length; } catch (IOException) { } }
            if (need > free) throw new IOException(I18n.F("남은 공간이 모자라 풀지 않았습니다 (필요 {0}, 남음 {1}).", Kit.Size(need), Kit.Size(free)));
        }

        /// <summary>폴더를 만들고, 이 폴더에 써도 되는지 (밖을 가리키는 정션이면 안 됨)</summary>
        bool Into(string dir)
        {
            lock (_dirs)
            {
                if (_dirs.TryGetValue(dir.TrimEnd('\\'), out bool ok)) return ok;
                if (!Into(Path.GetDirectoryName(dir))) ok = false;
                else if (Disk.Kind(dir) == 2) ok = !Disk.IsLink(dir) || Inside(dir);
                else { Directory.CreateDirectory(Disk.L(dir)); _new.Add(dir); ok = true; }
                return _dirs[dir] = ok;
            }
        }
        bool Inside(string dir) { string a = Final(dir), b = Final(_dest); return a != null && b != null && a.StartsWith(b.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string n, uint a, uint s, IntPtr sa, uint d, uint f, IntPtr t);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetFinalPathNameByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle h, System.Text.StringBuilder b, int n, int f);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetFileTime(Microsoft.Win32.SafeHandles.SafeFileHandle h, IntPtr c, IntPtr a, ref long w);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] static extern bool CreateSymbolicLinkW(string link, string to, int flags);
        static string Final(string p) { using (var h = CreateFileW(Disk.L(p), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero)) { if (h.IsInvalid) return null; var b = new System.Text.StringBuilder(32768); return GetFinalPathNameByHandleW(h, b, b.Capacity, 0) > 0 ? b.ToString() : null; } }

        /// <summary>이 항목이 놓일 자리. 이번에 이미 쓴 이름이면 (2) 를 붙여 둘 다 남김. null = 놓지 않음 (까닭은 적어 둠)</summary>
        string Claim(ZEntry e, out bool replace)
        {
            replace = false; string p = Zip.SafeJoin(_dest, e.Name);
            if (p == null || !Into(Path.GetDirectoryName(p))) { Error(e.Name, "안전하지 않은 경로라 건너뜀"); Skip(); return null; }
            // 자리는 잠근 채 맡아 두고, 디스크를 보는 일은 밖에서 (여러 스레드가 서로 기다리지 않게)
            bool first; lock (_mine) { first = _mine.Add(p); if (!first) { string q = Free(p); Note(e.Name, I18n.F("같은 이름이 이미 있어 '{0}' (으)로 풀었습니다", Path.GetFileName(q))); _mine.Add(q); return q; } }
            int k = Fresh(Path.GetDirectoryName(p)) ? 0 : Disk.Kind(p);
            if (k == 2) { Error(e.Name, "같은 이름의 폴더가 있어 건너뜀"); Skip(); return null; }
            if (k == 1) { if (_conflict == Conflict.Skip) { Skip(); return null; } if (_conflict == Conflict.Rename) lock (_mine) { p = Free(p); _mine.Add(p); } else replace = true; }
            return p;
        }
        /// <summary>이번에 만든 폴더면 우리가 놓은 것 말고는 아무것도 없음 (그 안의 새 폴더와 이름이 겹치면 다시 봄)</summary>
        bool Fresh(string dir) { lock (_dirs) return _new.Contains(dir); }
        void Note(string name, string text) { lock (Res) Res.Notes.Add(Look.Show(name) + ": " + text); }
        string Free(string path)
        {
            string dir = Path.GetDirectoryName(path), name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
            for (int i = 2; ; i++) { var p = Path.Combine(dir, name + " (" + i + ")" + ext); if (!_mine.Contains(p) && Disk.Kind(p) == 0) return p; }
        }

        /// <summary>파일 하나를 놓음. copy(쓸 곳) → 쓴 바이트 (크기 · CRC 까지 확인하고, 틀리면 예외). 놓았으면 true</summary>
        public bool File_(ZEntry e, Func<Stream, long> copy)
        {
            e.Out = null;
            if (Test) { long k = copy(Stream.Null); lock (Res) { Res.Files++; Res.Bytes += k; } return true; }
            string p = Claim(e, out bool replace); if (p == null) return false;
            string tmp = Path.Combine(Path.GetDirectoryName(p), "~" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".tmp"); bool put = false; MemoryStream mem = null; bool made = false;
            try
            {
                long n;
                if (e.USize >= 0 && e.USize < Small && !e.Cut && !e.NoSize)
                {
                    mem = new MemoryStream((int)e.USize); n = copy(mem); if (!replace) tmp = p; made = true;   // 내용을 이미 확인했고 한 번에 쓰므로, 새 파일은 바로 제 이름으로
                    using (var f = new FileStream(Disk.L(tmp), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1)) { f.Write(mem.GetBuffer(), 0, (int)mem.Length); Stamp(f, e); }
                }
                else { made = true; using (var f = new FileStream(Disk.L(tmp), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16)) { n = copy(f); f.Flush(); Stamp(f, e); } }
                if (replace) { uint a = Disk.Attr(p); if (a != 0xFFFFFFFF && (a & 0x10) != 0) throw new IOException("같은 이름의 폴더가 있어 건너뜀"); }
                if (_zone != null) { Labs.WriteZone(tmp, _zone); Stamp(tmp, e); } if (tmp != p) Disk.Put(tmp, p, replace); put = true; uint at = e.DosAttr & 0x27u; if ((at & 7) != 0) Disk.SetAttr(p, at);
                lock (Res) { Res.Files++; Res.Bytes += n; } e.Out = p; return true;
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is LaException) { Save(e, p, tmp, mem, ex, replace); put = mem == null; return false; }
            finally { if (!put && made) try { File.Delete(Disk.L(tmp)); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        /// <summary>임시 폴더에 이미 풀린 파일을 제자리로</summary>
        public bool Take(ZEntry e, string from, long size)
        {
            string p = Claim(e, out bool replace); if (p == null) return false; if (_zone != null) { Labs.WriteZone(from, _zone); Stamp(from, e); } Disk.Put(from, p, replace); e.Out = p; lock (Res) { Res.Files++; Res.Bytes += size; } return true;
        }
        static void Stamp(FileStream f, ZEntry e) { if (e.Time == default) return; try { long t = e.Time.ToUniversalTime().ToFileTimeUtc(); if (t > 0) SetFileTime(f.SafeFileHandle, IntPtr.Zero, IntPtr.Zero, ref t); } catch (ArgumentOutOfRangeException) { } }

        /// <summary>표시를 붙이면 고친 때가 바뀌므로 다시 적음</summary>
        static void Stamp(string p, ZEntry e) { try { using (var f = new FileStream(Disk.L(p), FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) Stamp(f, e); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        /// <summary>깨진 파일: 읽은 데까지 '이름 (손상).확장자' 로 남기고 오류로 적음. 있던 파일은 건드리지 않음</summary>
        void Save(ZEntry e, string p, string tmp, MemoryStream mem, Exception ex, bool had)
        {
            string say = I18n.T(ex.Message);
            try
            {
                long n = mem != null ? mem.Length : new FileInfo(Disk.L(tmp)).Length;
                if (n > 0)
                {
                    string q; lock (_mine) { q = Path.Combine(Path.GetDirectoryName(p), Path.GetFileNameWithoutExtension(p) + " " + I18n.T("(손상)") + Path.GetExtension(p)); if (_mine.Contains(q) || Disk.Kind(q) != 0) q = Free(q); _mine.Add(q); }
                    if (mem != null) using (var f = new FileStream(Disk.L(q), FileMode.CreateNew, FileAccess.Write, FileShare.None)) f.Write(mem.GetBuffer(), 0, (int)n); else Disk.Put(tmp, q, false); if (_zone != null) Labs.WriteZone(q, _zone);
                    say += " — " + I18n.F("읽은 데까지 '{0}' (으)로 남겼습니다", Path.GetFileName(q)); lock (Res) Res.Hurt.Add(q);
                }
                else if (mem == null) File.Delete(Disk.L(tmp));
            }
            catch (IOException) { if (mem == null) try { File.Delete(Disk.L(tmp)); } catch (IOException) { } }
            catch (UnauthorizedAccessException) { }
            if (had) say += " · " + I18n.T("있던 파일은 그대로 두었습니다");
            lock (Res) { Res.Errors.Add(Look.Show(e.Name) + ": " + say); Res.Bad.Add(new KeyValuePair<string, string>(e.Name, ex.Message)); }
        }

        public void Dir(ZEntry e)
        {
            if (Test) return; string p = Zip.SafeJoin(_dest, e.Name); if (p == null) return;
            try { if (!Into(p)) { Error(e.Name, "안전하지 않은 경로라 건너뜀"); return; } } catch (IOException ex) { Error(e.Name, ex.Message); return; } catch (UnauthorizedAccessException ex) { Error(e.Name, ex.Message); return; }
            _folders.Add(e);
        }
        /// <summary>심볼릭 링크 · 하드 링크: 파일이 모두 놓인 뒤 Finish 에서</summary>
        public void Link(ZEntry e) { e.Out = null; if (Test) { lock (Res) Res.Files++; return; } lock (_links) _links.Add(e); }

        public void Finish(Dictionary<string, string> outs = null)
        {
            if (Test) return;
            foreach (var e in _links.OrderBy(x => !x.Hard))
                try
                {
                    // 가리키는 곳: 하드 링크는 맨 위에서부터, 심볼릭 링크는 링크가 있는 폴더에서부터. 푼 폴더 밖이면 만들지 않음
                    string t = (e.Link ?? "").Replace('\\', '/'), from = e.Hard ? Join("", t) : t.StartsWith("/") || t.Contains(":") ? null : Join(Parent(e.Name), t);
                    string src = from == null ? null : Zip.SafeJoin(_dest, from); if (src != null && outs != null && outs.TryGetValue(from, out var o)) src = o;
                    int k = src == null || !Into(Path.GetDirectoryName(src)) ? 0 : Disk.Kind(src);
                    if (k == 0 || k == 2 && e.Hard) { Note(e.Name, I18n.F("링크라 풀지 않았습니다 (가리키는 곳: {0})", e.Link)); Skip(); continue; }
                    string p = Claim(e, out bool replace); if (p == null) continue; if (string.Equals(p, src, StringComparison.OrdinalIgnoreCase)) continue;
                    string tmp = Path.Combine(Path.GetDirectoryName(p), "~" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".tmp");
                    if (!e.Hard && CreateSymbolicLinkW(Disk.L(tmp), t.Replace('/', '\\'), (k == 2 ? 1 : 0) | 2)) { if (k == 2) Directory.Move(Disk.L(tmp), Disk.L(p)); else Disk.Put(tmp, p, replace); }
                    else if (k == 1) { try { File.Copy(Disk.L(src), Disk.L(tmp)); Disk.Put(tmp, p, replace); } catch { try { File.Delete(Disk.L(tmp)); } catch (IOException) { } throw; } }   // 링크를 만들 권한이 없으면 내용을 복사
                    else { Note(e.Name, I18n.F("링크라 풀지 않았습니다 (가리키는 곳: {0})", e.Link)); Skip(); continue; }
                    e.Out = p; lock (Res) Res.Files++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Error(e.Name, ex.Message); }
            foreach (var e in _folders.OrderByDescending(x => x.Name.Length))
            {
                string p = Zip.SafeJoin(_dest, e.Name); if (p == null || !_new.Contains(p)) continue;
                try { if (e.Time != default) Directory.SetLastWriteTime(Disk.L(p), e.Time); uint a = e.DosAttr & 7u; if (a != 0) Disk.SetAttr(p, a | 0x10); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentOutOfRangeException) { }
            }
        }
        static string Parent(string n) { n = n.TrimEnd('/'); int i = n.LastIndexOf('/'); return i < 0 ? "" : n.Substring(0, i); }
        /// <summary>a/b + ../c → a/c. 맨 위를 벗어나면 null</summary>
        static string Join(string dir, string rel)
        {
            var s = new List<string>(dir.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries));
            foreach (var x in rel.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)) { if (x == ".") continue; if (x == "..") { if (s.Count == 0) return null; s.RemoveAt(s.Count - 1); } else s.Add(x); }
            return s.Count == 0 ? null : string.Join("/", s);
        }
    }
}
