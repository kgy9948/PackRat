// 비밀 값(토큰 등) 보관: 데스크톱의 열쇠고리(libsecret · GNOME Keyring · KWallet)가 있으면 거기에, 없으면 나만 읽을 수 있는 파일(0600)에.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace NowKit
{
    public static class Secret
    {
        const string S = "libsecret-1.so.0", G = "libglib-2.0.so.0";
        [StructLayout(LayoutKind.Sequential)] struct GError { public uint Domain; public int Code; public IntPtr Message; }
        [DllImport(S)] static extern int secret_password_storev_sync(IntPtr schema, IntPtr attrs, [MarshalAs(UnmanagedType.LPUTF8Str)] string collection, [MarshalAs(UnmanagedType.LPUTF8Str)] string label, [MarshalAs(UnmanagedType.LPUTF8Str)] string password, IntPtr cancel, out IntPtr error);
        [DllImport(S)] static extern IntPtr secret_password_lookupv_sync(IntPtr schema, IntPtr attrs, IntPtr cancel, out IntPtr error);
        [DllImport(S)] static extern int secret_password_clearv_sync(IntPtr schema, IntPtr attrs, IntPtr cancel, out IntPtr error);
        [DllImport(S)] static extern void secret_password_free(IntPtr p);
        [DllImport(G)] static extern IntPtr g_hash_table_new(IntPtr hash, IntPtr equal);
        [DllImport(G)] static extern int g_hash_table_insert(IntPtr t, IntPtr k, IntPtr v);
        [DllImport(G)] static extern void g_hash_table_destroy(IntPtr t);
        [DllImport(G)] static extern void g_error_free(IntPtr e);

        // SecretSchema { name; flags; attributes[32] { name; type }; reserved... }. DONT_MATCH_NAME(2) 는 쓰지 않음
        static IntPtr _schema; static readonly List<IntPtr> Keep = new();
        static IntPtr Utf(string s) { var p = Marshal.StringToCoTaskMemUTF8(s); Keep.Add(p); return p; }
        static IntPtr Schema()
        {
            if (_schema != IntPtr.Zero) return _schema; int p = IntPtr.Size, size = p * 2 + 32 * p * 2 + p * 8; var m = Marshal.AllocHGlobal(size); for (int i = 0; i < size; i += p) Marshal.WriteIntPtr(m, i, IntPtr.Zero);
            Marshal.WriteIntPtr(m, 0, Utf("com.namulabs.now")); Marshal.WriteInt32(m, p, 0); int at = p * 2; foreach (var n in new[] { "app", "key" }) { Marshal.WriteIntPtr(m, at, Utf(n)); Marshal.WriteInt32(m, at + p, 0); at += p * 2; }
            return _schema = m;
        }
        static T With<T>(string key, Func<IntPtr, T> f)
        {
            var lib = NativeLibrary.Load(G); var t = g_hash_table_new(NativeLibrary.GetExport(lib, "g_str_hash"), NativeLibrary.GetExport(lib, "g_str_equal"));
            try { g_hash_table_insert(t, Utf("app"), Utf(Kit.Meta.Name)); g_hash_table_insert(t, Utf("key"), Utf(key)); return f(t); } finally { g_hash_table_destroy(t); }
        }
        static void Check(IntPtr e) { if (e == IntPtr.Zero) return; string m = Marshal.PtrToStringUTF8(Marshal.PtrToStructure<GError>(e).Message); g_error_free(e); throw new InvalidOperationException(m); }

        static bool? _ring;
        /// <summary>열쇠고리를 쓸 수 있나 (라이브러리 + 도는 서비스)</summary>
        public static bool Keyring
        {
            get
            {
                if (_ring != null) return _ring.Value;
                if (OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("NOW_NO_KEYRING") == "1" || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS")) && !File.Exists(Path.Combine(Kit.RuntimeDir, "bus"))) { _ring = false; return false; }
                try { With("probe", t => { var r = secret_password_lookupv_sync(Schema(), t, IntPtr.Zero, out var e); if (r != IntPtr.Zero) secret_password_free(r); Check(e); return 0; }); _ring = true; }
                catch (Exception ex) { Kit.Log("열쇠고리 없음: " + ex.Message); _ring = false; }
                return _ring.Value;
            }
        }
        static string FileOf(string key) => Path.Combine(Kit.DataDir, "secret-" + key);
        /// <summary>저장. 열쇠고리에 넣었으면 true, 파일(0600)에 넣었으면 false (화면에서 알릴 것)</summary>
        public static bool Store(string key, string value)
        {
            if (Keyring)
                try { With(key, t => { secret_password_storev_sync(Schema(), t, "default", Kit.Meta.Title + " — " + key, value, IntPtr.Zero, out var e); Check(e); return 0; }); File.Delete(FileOf(key)); return true; }
                catch (Exception ex) { Kit.Log("열쇠고리 저장 실패: " + ex.Message); }
            Kit.WritePrivate(FileOf(key), value); return false;
        }
        public static string Load(string key)
        {
            if (Keyring) try { var v = With(key, t => { var p = secret_password_lookupv_sync(Schema(), t, IntPtr.Zero, out var e); Check(e); if (p == IntPtr.Zero) return null; string s = Marshal.PtrToStringUTF8(p); secret_password_free(p); return s; }); if (v != null) return v; } catch (Exception ex) { Kit.Log("열쇠고리 읽기 실패: " + ex.Message); }
            try { return File.Exists(FileOf(key)) ? File.ReadAllText(FileOf(key)).Trim() : null; } catch (IOException) { return null; }
        }
        public static void Delete(string key)
        {
            if (Keyring) try { With(key, t => { secret_password_clearv_sync(Schema(), t, IntPtr.Zero, out var e); Check(e); return 0; }); } catch (Exception ex) { Kit.Log("열쇠고리 지우기 실패: " + ex.Message); }
            try { File.Delete(FileOf(key)); } catch (IOException) { }
        }
        /// <summary>지금 이 값이 파일에 있나 (열쇠고리가 아니라)</summary>
        public static bool InFile(string key) => File.Exists(FileOf(key));
    }
}
