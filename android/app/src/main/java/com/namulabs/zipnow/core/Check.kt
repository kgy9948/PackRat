package com.namulabs.zipnow.core

/** 검사 결과. SHAPE = 구조만 확인 (형식에 확인 값이 없음) */
enum class Health { WAIT, BUSY, FINE, SHAPE, DAMAGED, CUT, PASSWORD, MISSING, NOT_ARCHIVE, UNREADABLE, EMPTY, STOPPED }

/** 나뉜 압축 파일 한 벌 (이름만으로). missing = 있어야 하는데 없는 조각 */
class PartSet(val first: String, val files: List<String>, val missing: List<String>, val kind: String) { val split get() = files.size + missing.size > 1 }

object Parts {
    private val RAR = Regex("""^(.+\.part)(\d{1,5})(\.rar)$""", RegexOption.IGNORE_CASE); private val NUM = Regex("""^(.+)\.(\d{3})$"""); private val OLD = Regex("""^(.+)\.r(\d\d)$""", RegexOption.IGNORE_CASE); private val ZED = Regex("""^(.+)\.z(\d\d+)$""", RegexOption.IGNORE_CASE)
    private fun nums(l: Collection<String>, r: Regex, stem: String) = l.mapNotNull { n -> r.matchEntire(n)?.takeIf { it.groupValues[1].equals(stem, true) }?.groupValues?.get(2)?.toIntOrNull() }
    /** siblings = 같은 폴더의 이름들 */
    fun of(name: String, siblings: Collection<String>): PartSet {
        val have = HashMap<String, String>(); siblings.forEach { have[it.lowercase()] = it }; have[name.lowercase()] = name
        fun set(kind: String, want: List<String>): PartSet { val f = want.mapNotNull { have[it.lowercase()] }; return PartSet(f.firstOrNull() ?: want.first(), f, want.filter { it.lowercase() !in have }, kind) }
        RAR.matchEntire(name)?.let { m -> val (a, d, z) = m.destructured; return set("rar", (1..(nums(siblings + name, RAR, a).maxOrNull() ?: 1)).map { a + it.toString().padStart(d.length, '0') + z }) }
        NUM.matchEntire(name)?.let { m -> val (a, _) = m.destructured; val top = nums(siblings + name, NUM, a).maxOrNull() ?: 1; if (top > 1 || name.endsWith(".001")) return set("001", (1..top).map { a + ".%03d".format(it) }) }
        val old = OLD.matchEntire(name)?.groupValues?.get(1) ?: if (name.endsWith(".rar", true)) name.dropLast(4) else null
        if (old != null) { val n = nums(siblings + name, OLD, old); if (n.isNotEmpty()) return set("rar", listOf("$old.rar") + (0..n.max()).map { old + ".r%02d".format(it) }) }
        val zed = ZED.matchEntire(name)?.groupValues?.get(1) ?: if (name.endsWith(".zip", true)) name.dropLast(4) else null
        if (zed != null) { val n = nums(siblings + name, ZED, zed); if (n.isNotEmpty()) { val s = set("z01", (1..n.max()).map { zed + ".z%02d".format(it) } + "$zed.zip"); return PartSet(have["$zed.zip".lowercase()] ?: "$zed.zip", s.files, s.missing, "z01") } }
        return PartSet(name, listOf(name), emptyList(), "")
    }
}

/** 확인 값 글: SHA256SUMS · .sfv · "SHA256 (이름) = 값" · 값만 */
object SumText {
    class Line(val name: String?, val algo: String, val hex: String)
    private val GNU = Regex("""^\\?([0-9A-Fa-f]{8}|[0-9A-Fa-f]{32}|[0-9A-Fa-f]{40}|[0-9A-Fa-f]{64}|[0-9A-Fa-f]{128})(?:\s+[*]?(.+))?$"""); private val BSD = Regex("""^(CRC32|MD5|SHA-?1|SHA-?256|SHA-?512)\s*\((.+)\)\s*=\s*([0-9A-Fa-f]+)$""", RegexOption.IGNORE_CASE); private val SFV = Regex("""^(.+?)\s+([0-9A-Fa-f]{8})$"""); private val SAID = Regex("""(?<![0-9A-Za-z])([0-9A-Fa-f]{128}|[0-9A-Fa-f]{64}|[0-9A-Fa-f]{40}|[0-9A-Fa-f]{32})(?![0-9A-Za-z])""")
    fun algo(n: Int) = when (n) { 8 -> "CRC32"; 32 -> "MD5"; 40 -> "SHA-1"; 64 -> "SHA-256"; 128 -> "SHA-512"; else -> null }
    private fun clean(n: String) = n.trim().trim('"').replace('\\', '/').trimStart('*')
    fun parse(text: String): List<Line> {
        val out = ArrayList<Line>(); fun add(n: String?, h: String) { algo(h.length)?.let { out += Line(n, it, h.lowercase()) } }
        for (raw in text.lineSequence().take(100_000)) {
            val s = raw.trim(' ', '\t', '\r', '\uFEFF'); if (s.length < 8 || s.length > 4000 || s[0] == ';' || s[0] == '#') continue
            val b = BSD.matchEntire(s); val g = GNU.matchEntire(s); val f = SFV.matchEntire(s)
            if (b != null) add(clean(b.groupValues[2]), b.groupValues[3]) else if (g != null) add(g.groupValues[2].takeIf { it.isNotEmpty() }?.let { clean(it) }, g.groupValues[1]) else if (f != null) add(clean(f.groupValues[1]), f.groupValues[2]) else SAID.findAll(s).forEach { add(null, it.groupValues[1]) }
        }
        return out
    }
    private val ENDS = listOf(".sha256", ".sha256sum", ".sha1", ".sha512", ".md5", ".sfv"); private val LISTS = setOf("sha256sums", "sha256sums.txt", "sha1sums", "md5sums", "md5sums.txt", "checksums.txt")
    /** 이 파일의 확인 값이 들었을 만한 옆 파일의 이름인지. 둘째 = 이 파일의 짝(값만 적혀 있어도 됨) */
    fun near(file: String, other: String): Pair<Boolean, Boolean> { val x = other.lowercase(); val e = ENDS.firstOrNull { x.endsWith(it) }; val own = e != null && (other.dropLast(e.length).equals(file, true) || other.dropLast(e.length).equals(file.substringBeforeLast('.'), true)); return (e != null || x in LISTS) to own }
    /** 글에서 이 파일의 값 고르기 (종류마다 하나) */
    fun pick(l: List<Line>, file: String, own: Boolean): List<Line> { val h = l.filter { it.name?.substringAfterLast('/').equals(file, true) }; return (if (h.isEmpty() && own && l.size == 1 && l[0].name == null) l else h).distinctBy { it.algo } }
}

/** 압축 파일이 아닌 것이 무엇인지: html · zeros · json · other (압축 파일일 수 있으면 null) */
object Odd {
    fun of(h: ByteArray): String? {
        if (h.isEmpty()) return "empty"; if (h.size >= 512 && h.all { it == 0.toByte() }) return "zeros"; val s = String(h, 0, minOf(h.size, 300), Charsets.ISO_8859_1).trimStart(' ', '\r', '\n', '\t', '\u00EF', '\u00BB', '\u00BF').lowercase()
        return if (s.startsWith("<!doctype") || s.startsWith("<html")) "html" else if (s.startsWith("{") || s.startsWith("[")) "json" else if (s.startsWith("%pdf")) "pdf" else null
    }
    /** 7z 의 머리에 적힌 전체 크기 (7z 가 아니면 0) */
    fun sevenSize(h: ByteArray): Long { if (h.size < 32 || h[0] != 0x37.toByte() || h[1] != 0x7A.toByte() || h[2] != 0xBC.toByte() || h[3] != 0xAF.toByte()) return 0; val b = java.nio.ByteBuffer.wrap(h).order(java.nio.ByteOrder.LITTLE_ENDIAN); val off = b.getLong(12); val size = b.getLong(20); return if (off < 0 || size < 0 || off > 1L shl 50 || size > 1L shl 40) 0 else 32 + off + size }
}
