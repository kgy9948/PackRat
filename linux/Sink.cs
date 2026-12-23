// 푼 것을 디스크에 놓는 곳: 어떤 형식이든 여기를 거침.
//  - 대상 폴더 밖으로 나가지 않음 (../ · 절대 경로 · 밖을 가리키는 심볼릭 링크)   - 같은 이름 규칙(덮어쓰기 · 건너뛰기 · 이름 바꾸기)
//  - 덮어쓸 때는 옆에 다 쓴 뒤 바꿔치기   - 권한 · 시간 되살리기   - 심볼릭 링크는 맨 끝에 만듦 (압축 파일 속 링크를 통해 다른 곳에 쓰지 못하게)
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZipNow
{
    sealed class Sink
    {
        readonly string _dest, _real; readonly Conflict _conflict; public readonly OpResult Res; public readonly bool Test;
        readonly ConcurrentDictionary<string, bool> _dirs = new(); readonly List<ZEntry> _links = new(), _folders = new();
        public Sink(string dest, Conflict conflict, OpResult res, bool test)
        {
            Res = res; Test = test; _conflict = conflict; if (test) return; Directory.CreateDirectory(dest); _dest = Path.GetFullPath(dest); _real = Real(_dest);
        }
        static string Real(string p) { try { return new DirectoryInfo(p).ResolveLinkTarget(true)?.FullName ?? p; } catch (IOException) { return p; } }
        public void Error(string name, string why) { lock (Res) Res.Errors.Add(name + ": " + why); }
        public void Skip() { lock (Res) Res.Skipped++; }

        /// <summary>폴더를 만들고, 이 폴더에 써도 되는지</summary>
        bool Into(string dir) => _dirs.GetOrAdd(dir, d =>
        {
            if (d.Length > _dest.TrimEnd('/').Length)
            {
                if (!Into(Path.GetDirectoryName(d))) return false; var i = new DirectoryInfo(d);
                if (i.LinkTarget != null) { string t = Zip.NoSlash(Path.GetFullPath(i.ResolveLinkTarget(true)?.FullName ?? "/")) + Path.DirectorySeparatorChar; if (!t.StartsWith(Zip.NoSlash(_real) + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !t.StartsWith(Zip.NoSlash(_dest) + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return false; }
            }
            Directory.CreateDirectory(d); return true;
        });

        /// <summary>파일 하나를 놓음. copy(쓸 곳) → 쓴 바이트. 놓았으면 true</summary>
        public bool File_(ZEntry e, Func<Stream, long> copy)
        {
            if (Test) { long n = copy(Stream.Null); lock (Res) { Res.Files++; Res.Bytes += n; } return true; }
            string p = Zip.SafeJoin(_dest, e.Name); if (p == null || !Into(Path.GetDirectoryName(p))) { Error(e.Name, "안전하지 않은 경로라 건너뜀"); Skip(); return false; }
            string tmp = null; var old = Nix.Stat(p);
            if (old != null)
            {
                if (old.Value.IsDir) { Error(e.Name, "같은 이름의 폴더가 있어 건너뜀"); Skip(); return false; }
                if (_conflict == Conflict.Skip) { Skip(); return false; }
                if (_conflict == Conflict.Rename) lock (Res) { p = Unique(p); using (File.Create(p)) { } } else tmp = Path.Combine(Path.GetDirectoryName(p), ".zipnow-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            }
            string w = tmp ?? p; bool ok = false;
            try
            {
                long n; using (var f = new FileStream(w, FileMode.Create, FileAccess.Write, FileShare.None, e.USize >= 1 << 20 ? 1 << 20 : 1 << 14))
                {
                    n = copy(f); f.Flush(); if (e.Time != default) try { File.SetLastWriteTime(f.SafeFileHandle, e.Time); } catch (IOException) { } catch (ArgumentOutOfRangeException) { }
                    if ((e.Mode & 0x1FF) != 0) try { Nix.Chmod(f.SafeFileHandle, e.Mode); } catch (IOException) { } catch (UnauthorizedAccessException) { }   // FAT · NTFS 등은 권한이 없음
                }
                if (tmp != null) File.Move(tmp, p, true); ok = true; lock (Res) { Res.Files++; Res.Bytes += n; } e.Out = p; return true;
            }
            finally { if (!ok) try { File.Delete(w); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        static string Unique(string path)
        {
            string dir = Path.GetDirectoryName(path), name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path); for (int i = 2; ; i++) { var p = Path.Combine(dir, name + " (" + i + ")" + ext); if (Nix.Stat(p) == null) return p; }
        }
        /// <summary>폴더 · 링크 (파일이 아닌 것). 링크와 폴더의 권한 · 시간은 Finish 에서</summary>
        public void Dir(ZEntry e) { if (Test) return; string p = Zip.SafeJoin(_dest, e.Name); if (p == null) return; try { if (!Into(p)) { Error(e.Name, "안전하지 않은 경로라 건너뜀"); return; } } catch (IOException ex) { Error(e.Name, Nix.Say(ex)); return; } lock (_folders) _folders.Add(e); }
        public void Link(ZEntry e) { if (Test) { lock (Res) Res.Files++; return; } lock (_links) _links.Add(e); }

        public void Finish()
        {
            if (Test) return;
            foreach (var e in _links.OrderBy(x => !x.Hard))   // 하드 링크(내용이 있는 것)부터
                try
                {
                    string p = Zip.SafeJoin(_dest, e.Name); if (p == null || !Into(Path.GetDirectoryName(p))) { Error(e.Name, "안전하지 않은 경로라 건너뜀"); Skip(); continue; }
                    if (Nix.Stat(p) is { } old) { if (old.IsDir) { Error(e.Name, "같은 이름의 폴더가 있어 건너뜀"); Skip(); continue; } if (_conflict == Conflict.Skip) { Skip(); continue; } if (_conflict == Conflict.Rename) p = Unique(p); else if (!e.Hard) File.Delete(p); }
                    if (e.Hard)
                    {
                        string from = Zip.SafeJoin(_dest, e.Link); if (from == p) continue; if (from == null || Nix.Stat(from) is not { IsReg: true }) { Error(e.Name, "가리키는 파일이 없습니다: " + e.Link); continue; }
                        File.Delete(p); if (!Nix.HardLink(from, p)) File.Copy(from, p, true);
                    }
                    else File.CreateSymbolicLink(p, e.Link); lock (Res) Res.Files++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error(e.Name, Nix.Say(ex)); }
            foreach (var e in _folders.OrderByDescending(x => x.Name.Length))
            {
                string p = Zip.SafeJoin(_dest, e.Name); if (p == null || Nix.Stat(p) is not { IsDir: true }) continue;
                try { if ((e.Mode & 0x1FF) != 0) Nix.Chmod(p, e.Mode | 0x1C0); if (e.Time != default) Directory.SetLastWriteTime(p, e.Time); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException) { }
            }
        }
    }
}
