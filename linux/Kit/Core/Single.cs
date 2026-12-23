// 한 번만 켜지게: 잠금 파일(flock, 앱이 죽어도 저절로 풀림) + 유닉스 소켓으로 두 번째 실행의 인자를 첫 창에 넘김.
using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace NowKit
{
    public static class SingleInstance
    {
        static FileStream _lock; static Socket _srv;
        static string Base => Path.Combine(Kit.RuntimeDir, "now-" + Kit.Meta.Cmd + (Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } ? "" : "-" + Environment.UserName));
        /// <summary>첫 실행이면 true. 이미 켜져 있으면 인자를 넘기고 false</summary>
        public static bool Acquire(string[] args)
        {
            try { _lock = new FileStream(Base + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); return true; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { return true; }
            for (int i = 0; i < 20; i++)
                try
                {
                    using var c = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified); c.Connect(new UnixDomainSocketEndPoint(Base + ".sock")); c.SendTimeout = c.ReceiveTimeout = 5000;
                    c.Send(Encoding.UTF8.GetBytes(MiniJson.Write(MiniJson.O("cwd", Environment.CurrentDirectory, "args", args)))); c.Shutdown(SocketShutdown.Send); var b = new byte[2]; if (c.Receive(b) > 0) return false;
                }
                catch (SocketException) { Thread.Sleep(150); }   // 첫 창이 막 켜지는 중
            Kit.Log("이미 켜져 있지만 응답이 없습니다."); return false;
        }
        /// <summary>두 번째 실행이 넘긴 (폴더, 인자) 를 받음 (작업 스레드에서 부름)</summary>
        public static void Listen(Action<string, string[]> got)
        {
            if (_lock == null || _srv != null) return;
            try
            {
                File.Delete(Base + ".sock"); _srv = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified); _srv.Bind(new UnixDomainSocketEndPoint(Base + ".sock"));
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Base + ".sock", UnixFileMode.UserRead | UnixFileMode.UserWrite); _srv.Listen(4);
            }
            catch (Exception ex) { Kit.Log("소켓 열기 실패: " + ex.Message); return; }
            new Thread(() =>
            {
                var buf = new byte[1 << 16];
                while (true)
                {
                    Socket c; try { c = _srv.Accept(); } catch (SocketException) { return; } catch (ObjectDisposedException) { return; }
                    using (c)
                        try
                        {
                            c.ReceiveTimeout = 3000; int n = 0, r; while (n < buf.Length && (r = c.Receive(buf, n, buf.Length - n, SocketFlags.None)) > 0) n += r; var j = MiniJson.Parse(Encoding.UTF8.GetString(buf, 0, n));
                            var l = MiniJson.Arr(MiniJson.Get(j, "args")); var a = l == null ? Array.Empty<string>() : l.ConvertAll(x => x as string ?? "").ToArray(); c.Send(new byte[] { 1 }); got(MiniJson.Str(j, "cwd") ?? "/", a);
                        }
                        catch (Exception ex) { Kit.Log("두 번째 실행 처리 실패: " + ex.Message); }
                }
            }) { IsBackground = true, Name = "single" }.Start();
        }
        public static void Release() { try { _srv?.Dispose(); File.Delete(Base + ".sock"); _lock?.Dispose(); } catch (IOException) { } }
    }
}
