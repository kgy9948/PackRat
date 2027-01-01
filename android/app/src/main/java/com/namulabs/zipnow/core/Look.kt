// 모르는 사람이 보낸 압축 파일: 풀기 전에 조심할 것 · 지나치게 커지는 파일 막기 (PC 판 src/Look.cs 와 같은 기준)
package com.namulabs.zipnow.core

object Look {
    private const val MIN = 2L shl 30
    private const val TIMES = 200L
    fun limit(packed: Long) = maxOf(MIN, if (packed <= 0) MIN else if (packed > Long.MAX_VALUE / TIMES) Long.MAX_VALUE else packed * TIMES)
    /** 넘치지 않는 합계 (크기를 거짓으로 적은 파일) */
    fun total(l: Iterable<Long>): Long { var t = 0L; for (n in l) { if (n <= 0) continue; t += n; if (t < 0 || t > 1L shl 60) return 1L shl 60 }; return t }

    fun turns(c: Char) = c in '\u202A'..'\u202E' || c in '\u2066'..'\u2069'
    private val RUNS = setOf("exe", "scr", "com", "pif", "bat", "cmd", "ps1", "vbs", "vbe", "js", "jse", "wsf", "hta", "msi", "msix", "lnk", "url", "jar", "cpl", "reg", "chm", "xll", "docm", "xlsm", "pptm", "sh", "run", "appimage", "desktop", "apk", "apks", "xapk")
    private val CALM = setOf("jpg", "jpeg", "png", "gif", "webp", "bmp", "pdf", "txt", "doc", "docx", "hwp", "hwpx", "xls", "xlsx", "ppt", "pptx", "mp3", "mp4", "avi", "mkv", "mov", "zip", "rtf", "csv", "html", "htm", "jfif", "wav")
    private fun ext(n: String) = n.substringAfterLast('.', "").lowercase()
    fun runs(path: String) = ext(path.trimEnd(' ', '.')) in RUNS
    /** 다른 것처럼 꾸민 이름: 사진.jpg.exe · 빈칸으로 확장자를 밀어낸 이름 · 글자 방향을 뒤집은 이름 */
    fun disguised(raw: String): Boolean {
        val n = raw.replace('\\', '/').trimEnd('/').substringAfterLast('/'); if (n.any(::turns)) return true; val t = n.trimEnd(' ', '.'); if (!runs(t)) return false
        val stem = t.substringBeforeLast('.'); return ext(stem.trimEnd()) in CALM || stem.endsWith("     ")
    }
    fun outside(raw: String): Boolean { val n = raw.replace('\\', '/'); return n.startsWith("/") || n.length > 1 && n[1] == ':' || "/$n/".contains("/../") }
}
