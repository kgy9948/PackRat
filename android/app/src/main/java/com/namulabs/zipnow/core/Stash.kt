// 나눠 두기: 파일 하나를 조각 K + M 개로. 아무 조각이나 K 개만 있으면 되살아남. 모양은 docs/STASH.md (PC 판과 같은 조각)
package com.namulabs.zipnow.core

import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.channels.SeekableByteChannel
import java.security.MessageDigest
import java.util.zip.CRC32

class Piece(val k: Int, val m: Int, val index: Int, val id: String, val size: Long, val block: Int, val sha: ByteArray, val time: Long, val name: String) {
    val stripes: Long get() { val w = k.toLong() * block; return size / w + if (size % w > 0) 1 else 0 }
    val length: Long get() = Stash.HEAD * 2L + stripes * (block + 4L)
}

object Stash {
    const val HEAD = 1024
    const val MOST = 32
    const val EXT = ".stash"
    private val MAGIC = byteArrayOf(0x50, 0x41, 0x43, 0x4B, 0x52, 0x41, 0x54, 0x1A)   // PACKRAT
    private val exp = IntArray(512); private val log = IntArray(256)
    init { var x = 1; for (i in 0 until 255) { exp[i] = x; exp[i + 255] = x; log[x] = i; x = x shl 1; if (x > 255) x = x xor 0x11D } }
    private fun mul(a: Int, b: Int) = if (a == 0 || b == 0) 0 else exp[log[a] + log[b]]
    private fun inv(a: Int) = exp[255 - log[a]]
    private fun row(i: Int, k: Int) = IntArray(k) { j -> if (i < k) (if (i == j) 1 else 0) else inv(i xor j) }
    private val tabs = arrayOfNulls<ByteArray>(256)
    private fun tab(c: Int) = tabs[c] ?: ByteArray(256) { mul(c, it).toByte() }.also { tabs[c] = it }
    /** to ^= c × from */
    private fun add(to: ByteArray, from: ByteArray, off: Int, n: Int, c: Int) {
        if (c == 0) return
        if (c == 1) { for (i in 0 until n) to[i] = (to[i].toInt() xor from[off + i].toInt()).toByte(); return }
        val t = tab(c); for (i in 0 until n) to[i] = (to[i].toInt() xor t[from[off + i].toInt() and 0xFF].toInt()).toByte()
    }
    private fun solve(have: IntArray, k: Int): Array<IntArray> {
        val a = Array(k) { row(have[it], k) }; val b = Array(k) { r -> IntArray(k) { if (it == r) 1 else 0 } }
        for (c in 0 until k) {
            val p = (c until k).first { a[it][c] != 0 }; a[p].let { a[p] = a[c]; a[c] = it }; b[p].let { b[p] = b[c]; b[c] = it }
            val v = inv(a[c][c]); for (j in 0 until k) { a[c][j] = mul(a[c][j], v); b[c][j] = mul(b[c][j], v) }
            for (r in 0 until k) { val f = a[r][c]; if (r != c && f != 0) for (j in 0 until k) { a[r][j] = a[r][j] xor mul(f, a[c][j]); b[r][j] = b[r][j] xor mul(f, b[c][j]) } }
        }
        return b
    }
    private fun crc(b: ByteArray, off: Int, n: Int) = CRC32().run { update(b, off, n); value.toInt() }
    private fun le(n: Int) = ByteBuffer.allocate(n).order(ByteOrder.LITTLE_ENDIAN)
    private fun ByteArray.hex() = joinToString("") { "%02x".format(it) }

    fun header(p: Piece): ByteArray {
        val b = le(HEAD); b.put(MAGIC).putShort(1).put(p.k.toByte()).put(p.m.toByte()).put(p.index.toByte()); b.position(16); b.put(p.id.chunked(2).map { it.toInt(16).toByte() }.toByteArray()); b.putLong(p.size).putInt(p.block).putInt(0).put(p.sha).putLong(p.time)
        val n = p.name.toByteArray(); b.putShort(n.size.toShort()).put(n); b.putInt(HEAD - 4, crc(b.array(), 0, HEAD - 4)); return b.array()
    }
    /** 조각의 머리가 아니면 null */
    fun parse(h: ByteArray): Piece? {
        if (h.size < HEAD || (0 until 8).any { h[it] != MAGIC[it] }) return null
        val b = ByteBuffer.wrap(h, 0, HEAD).order(ByteOrder.LITTLE_ENDIAN); if (b.getInt(HEAD - 4) != crc(h, 0, HEAD - 4) || b.getShort(8).toInt() != 1) return null
        val k = h[10].toInt() and 0xFF; val m = h[11].toInt() and 0xFF; val i = h[12].toInt() and 0xFF; val size = b.getLong(32); val block = b.getInt(40); val n = b.getShort(88).toInt() and 0xFFFF
        if (k < 1 || k + m > MOST || i >= k + m || size <= 0 || size > 1L shl 50 || block !in 64..(1 shl 20) || n !in 1..(HEAD - 94)) return null
        return Piece(k, m, i, h.copyOfRange(16, 32).hex(), size, block, h.copyOfRange(48, 80), b.getLong(80), String(h, 90, n))
    }
    fun isPiece(head: ByteArray) = head.size >= 8 && (0 until 8).all { head[it] == MAGIC[it] }
    private fun full(ch: SeekableByteChannel, pos: Long, n: Int): ByteArray? { if (pos < 0) return null; val b = ByteBuffer.allocate(n); ch.position(pos); while (b.hasRemaining()) if (ch.read(b) < 0) return null; return b.array() }
    /** 머리가 상했으면 끝의 사본으로 */
    fun read(ch: SeekableByteChannel): Piece? = full(ch, 0, HEAD)?.let(::parse) ?: full(ch, ch.size() - HEAD, HEAD)?.let(::parse)
    fun nameOf(name: String, index: Int, n: Int) = "$name.${index + 1}-$n$EXT"

    fun blockFor(size: Long, k: Int): Int = (((size + k - 1) / k + 63) and 63L.inv()).coerceIn(64, 1 shl 16).toInt()
    /** 먼저 한 번 읽어 확인 값을 정함 (머리에 적어야 함) → 조각 머리들 */
    fun plan(open: () -> InputStream, name: String, time: Long, k: Int, m: Int, ctl: (Long) -> Unit): List<Piece> {
        require(k >= 1 && m >= 0 && k + m in 2..MOST); val md = MessageDigest.getInstance("SHA-256"); var size = 0L; val buf = ByteArray(1 shl 17)
        open().use { i -> while (true) { val n = i.read(buf); if (n < 0) break; md.update(buf, 0, n); size += n; ctl(n.toLong()) } }
        if (size == 0L) throw IOException(w("빈 파일은 나눌 수 없습니다", "An empty file can't be split"))
        var nm = name; while (nm.toByteArray().size > 900) nm = nm.substring(1); val sha = md.digest(); val block = blockFor(size, k)
        val id = MessageDigest.getInstance("SHA-256").run { update(sha); update(le(8).putLong(size).array()); update(byteArrayOf(k.toByte(), m.toByte())); update(le(4).putInt(block).array()); update(nm.toByteArray()); digest() }.copyOf(16).hex()
        return List(k + m) { Piece(k, m, it, id, size, block, sha, time, nm) }
    }
    /** 조각을 씀. 그사이 파일이 바뀌었으면 예외 */
    fun split(open: () -> InputStream, ps: List<Piece>, outs: List<OutputStream>, ctl: (Long) -> Unit) {
        val z = ps[0]; val k = z.k; val b = z.block; val data = ByteArray(k * b); val par = ByteArray(b); val rows = (k until k + z.m).map { row(it, k) }; val md = MessageDigest.getInstance("SHA-256"); ps.forEachIndexed { i, p -> outs[i].write(header(p)) }
        open().use { i ->
            for (s in 0 until z.stripes) {
                val want = minOf(data.size.toLong(), z.size - s * data.size).toInt(); var g = 0; while (g < want) { val n = i.read(data, g, want - g); if (n < 0) break; g += n }
                if (g < want) throw IOException(w("나누는 동안 파일이 바뀌었습니다", "The file changed while it was being split")); data.fill(0, g, data.size); md.update(data, 0, g)
                for (j in 0 until k) { outs[j].write(data, j * b, b); outs[j].write(le(4).putInt(crc(data, j * b, b)).array()) }
                for (r in rows.indices) { par.fill(0); for (j in 0 until k) add(par, data, j * b, b, rows[r][j]); outs[k + r].write(par); outs[k + r].write(le(4).putInt(crc(par, 0, b)).array()) }
                ctl(g.toLong())
            }
            if (i.read() >= 0 || !md.digest().contentEquals(z.sha)) throw IOException(w("나누는 동안 파일이 바뀌었습니다", "The file changed while it was being split"))
        }
        ps.forEachIndexed { i, p -> outs[i].write(header(p)) }
    }
    /** 상한 블록 수 */
    fun damaged(p: Piece, ch: SeekableByteChannel, ctl: (Long) -> Unit): Long { var bad = 0L; for (s in 0 until p.stripes) { val b = full(ch, HEAD + s * (p.block + 4L), p.block + 4); if (b == null || crc(b, 0, p.block) != ByteBuffer.wrap(b).order(ByteOrder.LITTLE_ENDIAN).getInt(p.block)) bad++; ctl(p.block.toLong()) }; return bad }

    /** 되살려 out 에 씀. 줄마다 성한 블록이 K 개 있으면 됨. 끝에 SHA-256 을 확인. 반환 = 다른 조각으로 고친 곳의 수 */
    fun join(all: List<Pair<Piece, SeekableByteChannel>>, out: OutputStream, ctl: (Long) -> Unit): Long {
        val ps = all.filter { it.first.id == all[0].first.id }.distinctBy { it.first.index }.sortedBy { it.first.index }; val z = ps[0].first; val k = z.k; val b = z.block
        if (ps.size < k) throw IOException(w("조각이 모자랍니다. ${k}개가 있어야 하는데 ${ps.size}개뿐입니다", "Not enough pieces: $k are needed but only ${ps.size} are here"))
        val md = MessageDigest.getInstance("SHA-256"); var left = z.size; var fixed = 0L; val solved = HashMap<List<Int>, Array<IntArray>>()
        for (s in 0 until z.stripes) {
            val good = ArrayList<Pair<Int, ByteArray>>()
            for ((p, ch) in ps) { if (good.size == k) break; val r = runCatching { full(ch, HEAD + s * (b + 4L), b + 4) }.getOrNull(); if (r != null && crc(r, 0, b) == ByteBuffer.wrap(r).order(ByteOrder.LITTLE_ENDIAN).getInt(b)) good += p.index to r else fixed++ }
            if (good.size < k) throw IOException(w("조각이 너무 많이 상해 되살릴 수 없습니다. 다른 조각을 더 찾아 주세요", "The pieces are too damaged to restore the file. Please find more pieces"))
            val have = good.map { it.first }; val inv = if (have.any { it >= k }) solved.getOrPut(have) { solve(have.toIntArray(), k) } else null
            for (j in 0 until k) { val d = good.firstOrNull { it.first == j }?.second ?: ByteArray(b).also { t -> good.forEachIndexed { i, g -> add(t, g.second, 0, b, inv!![j][i]) } }; val n = minOf(left, b.toLong()).toInt(); out.write(d, 0, n); md.update(d, 0, n); left -= n; ctl(n.toLong()) }
        }
        if (left != 0L || !md.digest().contentEquals(z.sha)) throw IOException(w("되살린 파일이 원본과 달라 남기지 않았습니다", "The restored file did not match the original and was not kept")); return fixed
    }
}
