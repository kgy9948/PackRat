// 자모로 풀어 쓴 한글 이름 (파일 정보 · 이름 바꾸기 · 오류 문장은 Kit/Core/Nix.cs)
using System.Text;

namespace ZipNow
{
    /// <summary>자모로 풀어 쓴 한글 이름(macOS 에서 만든 압축 파일)을 완성형으로</summary>
    static class Hangul
    {
        public static string Compose(string s)
        {
            bool any = false; foreach (char c in s) if (c >= 0x1100 && c <= 0x11FF) { any = true; break; } if (!any) return s; var b = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                int l = s[i] - 0x1100, v = i + 1 < s.Length ? s[i + 1] - 0x1161 : -1; if (l is < 0 or > 18 || v is < 0 or > 20) { b.Append(s[i]); continue; }
                int t = i + 2 < s.Length ? s[i + 2] - 0x11A7 : 0; if (t is < 1 or > 27) t = 0; b.Append((char)(0xAC00 + (l * 21 + v) * 28 + t)); i += t > 0 ? 2 : 1;
            }
            return b.ToString();
        }
    }
}
