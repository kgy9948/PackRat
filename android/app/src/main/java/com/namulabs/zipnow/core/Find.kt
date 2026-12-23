package com.namulabs.zipnow.core

import java.nio.charset.Charset
import java.util.regex.PatternSyntaxException

/** 이름 틀: "*.jpg;IMG_*" (여럿은 ; 로), 틀 글자가 없으면 그 글자가 들어간 것, regex 면 정규식 */
class NameMatch(pattern: String, regex: Boolean = false, matchCase: Boolean = false) {
    private val rx: List<Regex>
    private val full: Boolean
    init {
        val o = if (matchCase) emptySet() else setOf(RegexOption.IGNORE_CASE)
        rx = if (pattern.isBlank()) emptyList() else if (regex) listOf(Regex(pattern, o)) else pattern.split(';', '|').map { it.trim() }.filter { it.isNotEmpty() }.map { p ->
            if (p.none { it == '*' || it == '?' }) Regex(".*" + Regex.escape(p) + ".*", o)
            else Regex(buildString { p.forEach { c -> append(when (c) { '*' -> ".*"; '?' -> "."; else -> Regex.escape(c.toString()) }) } }, o)
        }
        full = !regex
    }
    fun ok(name: String) = rx.isEmpty() || rx.any { if (full) it.matches(name) else it.containsMatchIn(name) }
    companion object { fun error(p: String, regex: Boolean): String? = if (!regex || p.isBlank()) null else try { Regex(p); null } catch (e: PatternSyntaxException) { e.description ?: "regex" } }
}

class Query(val name: String = "", val regex: Boolean = false, val matchCase: Boolean = false, val minSize: Long = -1, val maxSize: Long = -1, val from: Long = 0, val to: Long = 0,
            val kinds: Set<Kind> = emptySet(), val text: String = "", val hidden: Boolean = false, val dirs: Boolean = true)

object Finder {
    const val TEXT_MAX = 256L shl 20

    fun run(root: VPath, q: Query, ctl: Ctl, sink: (VPath, Ent) -> Unit) {
        val m = NameMatch(q.name, q.regex, q.matchCase)
        val needle = if (q.text.isEmpty()) null else TextSearch(q.text, q.matchCase)
        val onlyFiles = q.minSize >= 0 || q.maxSize >= 0 || q.kinds.isNotEmpty() || needle != null || !q.dirs
        fun ok(p: VPath, e: Ent): Boolean {
            if (e.dir) { if (onlyFiles) return false } else {
                if (q.minSize >= 0 && e.size < q.minSize || q.maxSize >= 0 && e.size > q.maxSize) return false
                if (q.kinds.isNotEmpty() && Kind.of(e.name) !in q.kinds) return false
            }
            if (q.from > 0 && e.time < q.from || q.to > 0 && e.time > q.to) return false
            if (!m.ok(e.name)) return false
            if (needle != null) { if (e.link || e.size > TEXT_MAX) return false; return runCatching { p.fs.read(p.path).use { needle.find(it, ctl) } }.getOrElse { if (it is Cancelled) throw it; false } }
            return true
        }
        fun go(d: VPath) {
            ctl.check(); ctl.cur = d.path
            val sub = ArrayList<VPath>()
            try { d.fs.each(d.path) { l -> for (e in l) { ctl.check(); if (!q.hidden && e.hidden) continue; val p = d / e.name; ctl.files.incrementAndGet(); if (ok(p, e)) sink(p, e); if (e.dir && !e.link && e.name != Guard.TRASH) sub += p } } }
            catch (e: Cancelled) { throw e } catch (e: Exception) { /* 못 읽는 폴더는 넘어감 */ }
            sub.forEach { go(it) }
        }
        go(root)
    }
}

/** 파일 내용에서 글자 찾기: UTF-8 · UTF-16 · 옛 한국어(CP949) 로 적힌 것 모두. 영문 대소문자는 가리지 않음(고를 수 있음) */
class TextSearch(text: String, private val matchCase: Boolean) {
    private val pats: List<ByteArray>
    private val max: Int
    init {
        val cs = listOf(Charsets.UTF_8, Charsets.UTF_16LE, Charsets.UTF_16BE) + listOfNotNull(runCatching { Charset.forName("x-windows-949") }.getOrNull() ?: runCatching { Charset.forName("EUC-KR") }.getOrNull())
        pats = cs.filter { it.newEncoder().canEncode(text) }.map { fold(text.toByteArray(it)) }.distinctBy { it.toList() }
        max = pats.maxOf { it.size }
    }
    private fun fold(b: ByteArray): ByteArray { if (!matchCase) for (i in b.indices) if (b[i] in 65..90) b[i] = (b[i] + 32).toByte(); return b }
    fun find(i: java.io.InputStream, ctl: Ctl): Boolean {
        val buf = ByteArray((1 shl 16) + max); var keep = 0
        while (true) {
            ctl.check()
            val n = i.read(buf, keep, buf.size - keep); if (n < 0) return false
            val end = keep + n
            if (!matchCase) for (k in keep until end) if (buf[k] in 65..90) buf[k] = (buf[k] + 32).toByte()
            for (p in pats) if (has(buf, end, p)) return true
            keep = minOf(max - 1, end); System.arraycopy(buf, end - keep, buf, 0, keep)
        }
    }
    private fun has(b: ByteArray, end: Int, p: ByteArray): Boolean {
        val f = p[0]; var i = 0; val last = end - p.size
        while (i <= last) { if (b[i] == f) { var j = 1; while (j < p.size && b[i + j] == p[j]) j++; if (j == p.size) return true }; i++ }
        return false
    }
}
