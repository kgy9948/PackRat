package com.namulabs.zipnow.core

import org.apache.commons.compress.utils.SeekableInMemoryByteChannel
import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayOutputStream
import java.util.Random

class StashTest {
    private fun make(data: ByteArray, k: Int, m: Int, name: String = "a.zip", time: Long = 1_700_000_000): List<ByteArray> {
        val ps = Stash.plan({ data.inputStream() }, name, time, k, m) {}; val outs = ps.map { ByteArrayOutputStream() }; Stash.split({ data.inputStream() }, ps, outs) {}; return outs.map { it.toByteArray() }
    }
    private fun join(l: List<ByteArray>): Pair<ByteArray, Long> { val o = ByteArrayOutputStream(); val n = Stash.join(l.map { val c = SeekableInMemoryByteChannel(it); Stash.read(c)!! to c }, o) {}; return o.toByteArray() to n }

    @Test fun anyKPiecesAreEnough() {
        val r = Random(5)
        for ((k, m) in listOf(3 to 2, 1 to 1, 2 to 0, 5 to 3, 28 to 4)) for (size in listOf(1, 63, 1000, 200_000, 700_001)) {
            val d = ByteArray(size).also { r.nextBytes(it) }; val p = make(d, k, m); repeat(4) { assertArrayEquals(d, join(p.shuffled(r).take(k)).first) }
            if (k > 1) assertThrows(java.io.IOException::class.java) { join(p.take(k - 1)) }
        }
    }
    @Test fun damageInDifferentPlaces() {
        val d = ByteArray(900_000).also { Random(1).nextBytes(it) }; val p = make(d, 3, 2); p.forEachIndexed { i, b -> val line = i % 4; b[Stash.HEAD + line * (65536 + 4) + 77 + i] = (b[Stash.HEAD + line * (65536 + 4) + 77 + i] + 1).toByte() }
        assertEquals(1L, Stash.damaged(Stash.read(SeekableInMemoryByteChannel(p[0]))!!, SeekableInMemoryByteChannel(p[0])) {}); val (x, n) = join(p); assertArrayEquals(d, x); assertTrue(n > 0)
        p[0].fill(0, 0, 900); assertEquals(0, Stash.read(SeekableInMemoryByteChannel(p[0]))!!.index)   // 머리가 상하면 끝의 사본으로
    }
    /** PC 판이 만든 조각과 한 바이트도 다르지 않음 (서로 바꿔 쓸 수 있음) */
    @Test fun sameAsOnThePc() {
        fun res(n: String) = javaClass.getResourceAsStream("/stash/$n")!!.readBytes()
        val d = res("memo.txt"); val mine = make(d, 3, 2, "memo.txt", 1_614_801_908); val pc = (1..5).map { res("memo.txt.$it-5.stash") }
        for (i in 0 until 5) assertArrayEquals("piece ${i + 1}", pc[i], mine[i]); assertArrayEquals(d, join(listOf(pc[1], mine[3], pc[4])).first)
    }
    @Test fun strangePiecesAreRefused() {
        val p = make(ByteArray(5000) { it.toByte() }, 2, 1)[0]; val r = Random(3); var n = 0
        repeat(2000) { val b = p.copyOf(Stash.HEAD * 2); b[r.nextInt(Stash.HEAD)] = r.nextInt().toByte(); runCatching { Stash.parse(b.copyOf(Stash.HEAD)) }.onFailure { n++ } }; assertEquals(0, n)
    }
    @Test fun names() {
        for (n in listOf("사진.jpg.exe", "a/영수증.pdf          .scr", "photo\u202Egpj.exe")) assertTrue(n, Look.disguised(n)); for (n in listOf("setup.exe", "v1.2.exe", "사진.exe.jpg", "a.tar.gz")) assertFalse(n, Look.disguised(n))
        for (n in listOf("../x", "a/../../b", "/etc/x", "C:\\x", "..\\x")) assertTrue(n, Look.outside(n)); assertFalse(Look.outside("a/..b/c..")); assertEquals(1L shl 60, Look.total(listOf(Long.MAX_VALUE, Long.MAX_VALUE))); assertEquals(2L shl 30, Look.limit(10)); assertEquals(200L * (1L shl 30), Look.limit(1L shl 30))
    }
}
