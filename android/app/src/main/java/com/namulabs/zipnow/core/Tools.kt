// 나누기 · 합치기 · 확인 값 · 지도 그리기 · 글 파일 알아보기 · 이름 순서
package com.namulabs.zipnow.core

import java.io.IOException
import java.io.InputStream
import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.Charset
import java.nio.charset.CodingErrorAction
import java.security.MessageDigest
import java.util.zip.CRC32

object Split {
    /** 이름.001 .002 … 과 이름.crc (Total Commander 와 같은 방식) */
    fun split(src: VPath, dir: VPath, part: Long, ctl: Ctl): List<VPath> {
        val e = src.stat() ?: throw IOException(src.name)
        require(part > 0)
        val n = ((e.size + part - 1) / part).toInt().coerceAtLeast(1)
        if (n > 999) throw IOException(w("조각이 999개를 넘습니다. 조각 크기를 키우세요", "More than 999 parts. Use a bigger part size"))
        ctl.total = e.size; ctl.phase = w("나누는 중", "Splitting")
        val names = (1..n).map { "${src.name}.%03d".format(it) } + "${src.name}.crc"
        names.firstOrNull { (dir / it).exists() }?.let { throw Exists((dir / it).path) }
        val made = ArrayList<VPath>(); val crc = CRC32(); val buf = ByteArray(1 shl 18)
        try {
            src.fs.read(src.path).use { i ->
                for (k in 0 until n) {
                    val p = dir / names[k]; made += p
                    p.fs.write(p.path).use { o -> var left = part; while (left > 0) { val r = i.read(buf, 0, minOf(left, buf.size.toLong()).toInt()); if (r < 0) break; o.write(buf, 0, r); crc.update(buf, 0, r); left -= r; ctl.cur = p.name; ctl.add(r.toLong()) } }
                }
            }
            val c = dir / names.last(); made += c
            c.fs.write(c.path).use { it.write("filename=${src.name}\r\nsize=${e.size}\r\ncrc32=%08X\r\n".format(crc.value).toByteArray()) }
        } catch (x: Throwable) { made.forEach { runCatching { it.fs.delete(it.path) } }; throw x }
        return made
    }

    fun isFirst(name: String) = name.endsWith(".001") && name.length > 4
    /** 첫 조각(.001) → 하나로. .crc 가 있으면 끝에 확인한다. 돌려줌 = 확인했는지 */
    fun join(first: VPath, out: VPath, ctl: Ctl): Boolean {
        val dir = first.parent!!; val base = first.name.removeSuffix(".001")
        val parts = ArrayList<VPath>(); var total = 0L
        while (true) { val p = dir / "$base.%03d".format(parts.size + 1); val e = p.stat() ?: break; parts += p; total += e.size }
        if (out.exists()) throw Exists(out.path)
        ctl.total = total; ctl.phase = w("합치는 중", "Joining")
        val want = dir.fs.stat((dir / "$base.crc").path)?.let { e -> if (e.size > 4096) null else dir.fs.read((dir / "$base.crc").path).use { it.readBytes() }.toString(Charsets.UTF_8) }
        val size = want?.let { Regex("""(?im)^size=(\d+)""").find(it)?.groupValues?.get(1)?.toLongOrNull() }; val sum = want?.let { Regex("""(?im)^crc32=([0-9a-f]{1,8})""").find(it)?.groupValues?.get(1)?.toLongOrNull(16) }
        if (size != null && size != total) throw IOException(w("조각이 모자라거나 잘렸습니다 (${parts.size}개, ${Transfer.size(total)} / ${Transfer.size(size)})", "Parts are missing or cut short (${parts.size}, ${Transfer.size(total)} of ${Transfer.size(size)})"))
        val crc = CRC32(); val buf = ByteArray(1 shl 18)
        val part = out.parent!! / (Guard.PART + "join-" + java.lang.Long.toHexString(System.nanoTime())); Leftover.begin(part)
        try {
            part.fs.write(part.path).use { o -> for (p in parts) { ctl.cur = p.name; p.fs.read(p.path).use { i -> while (true) { val r = i.read(buf); if (r < 0) break; o.write(buf, 0, r); crc.update(buf, 0, r); ctl.add(r.toLong()) } } } }
            if (sum != null && sum != crc.value) throw IOException(w("합친 파일이 원래와 다릅니다 (조각이 손상됨)", "The joined file doesn't match the original (a part is damaged)"))
            if (!part.fs.move(part.path, out.path)) throw IOException(out.name)
        } catch (x: Throwable) { runCatching { part.fs.delete(part.path) }; throw x }
        return sum != null
    }
}

object Sums {
    val ALL = listOf("CRC32", "MD5", "SHA-1", "SHA-256", "SHA-512")
    fun of(i: InputStream, algos: List<String>, ctl: Ctl): Map<String, String> {
        val crc = CRC32(); val mds = algos.filter { it != "CRC32" }.associateWith { MessageDigest.getInstance(it) }
        val b = ByteArray(1 shl 18)
        while (true) { val n = i.read(b); if (n < 0) break; if ("CRC32" in algos) crc.update(b, 0, n); mds.values.forEach { it.update(b, 0, n) }; ctl.add(n.toLong()) }
        return algos.associateWith { a -> if (a == "CRC32") "%08x".format(crc.value) else mds[a]!!.digest().joinToString("") { "%02x".format(it) } }
    }
}

/** 네모 지도 (squarified treemap): 가로세로 비율이 1 에 가깝게 */
object Treemap {
    class Box(val index: Int, val x: Float, val y: Float, val w: Float, val h: Float)
    fun layout(sizes: List<Long>, w: Float, h: Float): List<Box> {
        val items = sizes.withIndex().filter { it.value > 0 }.sortedByDescending { it.value }
        val sum = items.sumOf { it.value }.toDouble(); if (sum <= 0 || w <= 0 || h <= 0) return emptyList()
        val k = w.toDouble() * h / sum
        val out = ArrayList<Box>(items.size)
        var x = 0.0; var y = 0.0; var rw = w.toDouble(); var rh = h.toDouble(); var i = 0
        while (i < items.size) {
            val side = minOf(rw, rh); if (side <= 0) break
            var j = i; var area = 0.0; var worst = Double.MAX_VALUE
            val big = items[i].value * k
            while (j < items.size) {
                val a = items[j].value * k; val s = area + a
                val r = maxOf(side * side * big / (s * s), s * s / (side * side * a))
                if (r > worst) break
                worst = r; area = s; j++
            }
            val thick = area / side; var at = 0.0
            for (n in i until j) {
                val len = items[n].value * k / thick
                out += if (rw >= rh) Box(items[n].index, x.toFloat(), (y + at).toFloat(), thick.toFloat(), len.toFloat()) else Box(items[n].index, (x + at).toFloat(), y.toFloat(), len.toFloat(), thick.toFloat())
                at += len
            }
            if (rw >= rh) { x += thick; rw -= thick } else { y += thick; rh -= thick }
            i = j
        }
        return out
    }
}

/** 글 파일: 글자 방식 · 줄바꿈 알아내기 */
object TextFile {
    class Info(val charset: Charset, val bom: Int, val crlf: Boolean, val binary: Boolean)
    val CP949: Charset = listOf("x-windows-949", "windows-949", "MS949", "EUC-KR").firstNotNullOfOrNull { runCatching { Charset.forName(it) }.getOrNull() } ?: Charsets.ISO_8859_1
    fun detect(b: ByteArray, whole: Boolean = true): Info {
        fun at(i: Int) = if (i < b.size) b[i].toInt() and 0xFF else -1
        val (cs, bom) = when {
            at(0) == 0xEF && at(1) == 0xBB && at(2) == 0xBF -> Charsets.UTF_8 to 3
            at(0) == 0xFF && at(1) == 0xFE -> Charsets.UTF_16LE to 2
            at(0) == 0xFE && at(1) == 0xFF -> Charsets.UTF_16BE to 2
            strict(b, Charsets.UTF_8, whole) -> Charsets.UTF_8 to 0
            strict(b, CP949, whole) -> CP949 to 0
            else -> Charsets.ISO_8859_1 to 0
        }
        val bin = bom == 0 && b.take(8192).any { it == 0.toByte() }
        val s = String(b, bom, minOf(b.size - bom, 65536), cs)
        val lf = s.indexOf('\n')
        return Info(cs, bom, lf > 0 && s[lf - 1] == '\r', bin)
    }
    private fun strict(b: ByteArray, cs: Charset, whole: Boolean): Boolean {
        // 앞부분만 읽었으면 마지막 글자가 잘렸을 수 있다
        for (cut in 0..(if (whole) 0 else minOf(3, b.size))) try {
            cs.newDecoder().onMalformedInput(CodingErrorAction.REPORT).onUnmappableCharacter(CodingErrorAction.REPORT).decode(ByteBuffer.wrap(b, 0, b.size - cut)); return true
        } catch (e: CharacterCodingException) { }
        return false
    }
    fun name(c: Charset) = when (c) { Charsets.UTF_8 -> "UTF-8"; Charsets.UTF_16LE -> "UTF-16"; Charsets.UTF_16BE -> "UTF-16 BE"; CP949 -> w("한국어 (CP949)", "Korean (CP949)"); else -> w("서유럽 (Latin-1)", "Latin-1") }
}

/** 사람이 보는 이름 순서: 파일2 가 파일10 보다 앞 */
object Natural : Comparator<String> {
    override fun compare(a: String, b: String): Int {
        var i = 0; var j = 0
        while (i < a.length && j < b.length) {
            val c = a[i]; val d = b[j]
            if (c in '0'..'9' && d in '0'..'9') {
                var x = i; while (x < a.length && a[x] == '0') x++
                var y = j; while (y < b.length && b[y] == '0') y++
                var p = x; while (p < a.length && a[p] in '0'..'9') p++
                var q = y; while (q < b.length && b[q] in '0'..'9') q++
                if (p - x != q - y) return (p - x) - (q - y)
                while (x < p) { if (a[x] != b[y]) return a[x] - b[y]; x++; y++ }
                i = p; j = q
            } else { if (c != d) return c - d; i++; j++ }
        }
        return (a.length - i) - (b.length - j)
    }
}
