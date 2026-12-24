package com.namulabs.zipnow.core

/** 지우거나 옮기면 안 되는 자리. 직접 고른 작업에도, 정리에도 마지막 확인으로 쓴다 */
object Guard {
    const val TRASH = ".zipnow-trash"
    const val PART = ".zn-part-"
    private val VOL = Regex("""^(/storage/emulated/\d+|/storage/[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}|/storage/[0-9A-Fa-f-]{8,40}|/mnt/media_rw/[^/]+|/sdcard)(/.*)?$""")
    /** 폰이 처음부터 만드는 폴더: 비어 있어도 그대로 둔다 */
    val STANDARD = setOf("alarms", "android", "audiobooks", "dcim", "documents", "download", "movies", "music", "notifications", "pictures", "podcasts", "recordings", "ringtones", "lost.dir")
    private val ANDROID = setOf("android", "android/data", "android/obb", "android/media")
    /** 시험에서 저장소로 볼 폴더를 더할 수 있다 */
    @Volatile var extraRoots: List<String> = emptyList()

    /** 저장소 맨 위 (모르는 자리면 null) */
    fun volRoot(path: String): String? = extraRoots.firstOrNull { Paths2.isIn(path, it) } ?: VOL.find(path)?.groupValues?.get(1)
    /** 저장소 맨 위 기준 경로 ("" = 맨 위) */
    fun rel(path: String): String? = volRoot(path)?.let { path.substring(it.length).trim('/') }

    /** 지우기 · 옮기기를 막는 이유. null = 괜찮음 */
    fun blocked(p: VPath): String? {
        if (p.isRoot) return w("저장소 전체는 지우거나 옮길 수 없습니다", "A whole storage can't be deleted or moved")
        if (p.fs.key.startsWith("arc:") || p.fs.remote) return null
        val rel = if (p.fs.key.startsWith("saf:")) p.path.trim('/') else rel(p.path)
            ?: return w("시스템 폴더는 건드리지 않습니다", "System folders are off limits")
        if (rel.isEmpty()) return w("저장소 전체는 지우거나 옮길 수 없습니다", "A whole storage can't be deleted or moved")
        if (!p.fs.key.startsWith("saf:") && rel.lowercase() in ANDROID) return w("Android 시스템 폴더는 지우거나 옮길 수 없습니다", "Android system folders can't be deleted or moved")
        if (rel.equals(TRASH, true)) return w("PackRat 휴지통은 휴지통 화면에서 비우세요", "Empty PackRat's bin from its own screen")
        return null
    }

    /** 정리에서 아예 보지 않는 폴더 (앱 전용 폴더 · 우리 휴지통) */
    fun skipScan(path: String): Boolean {
        val r = (rel(path) ?: path.trim('/')).lowercase()
        return r == "android/data" || r == "android/obb" || r.substringAfterLast('/') == TRASH
    }
    /** 정리(자동으로 찾은 것)를 지워도 되는지: 위의 막기 + 표준 폴더 · 앱 전용 폴더 · 제외한 폴더 */
    fun cleanable(p: VPath, exclude: List<String>): Boolean {
        if (blocked(p) != null) return false
        val r = (if (p.fs.key.startsWith("saf:")) p.path.trim('/') else rel(p.path) ?: return false).lowercase()
        if (r in STANDARD || r.startsWith("android/data") || r.startsWith("android/obb") || r == TRASH || r.startsWith("$TRASH/")) return false
        return exclude.none { Paths2.isIn(p.path, it) }
    }
}
