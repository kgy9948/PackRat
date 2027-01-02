package com.namulabs.zipnow.core

import org.junit.Assert.*
import org.junit.Test

class CheckLogicTest {
    @Test fun parts() {
        fun p(n: String, vararg s: String) = Parts.of(n, s.toList())
        assertEquals(listOf("g.part3.rar"), p("g.part4.rar", "g.part1.rar", "g.part2.rar", "g.part4.rar", "g.part5.rar").missing); assertEquals("g.part1.rar", p("g.part4.rar", "g.part1.rar").first)
        p("a.7z.002", "a.7z.001", "a.7z.002", "a.7z.003", "b.7z.001").let { assertEquals("a.7z.001", it.first); assertEquals(3, it.files.size); assertTrue(it.missing.isEmpty()) }; assertEquals(listOf("a.zip.001"), p("a.zip.002", "a.zip.002").missing)
        assertEquals(listOf("h.r01"), p("h.rar", "h.rar", "h.r00", "h.r02").missing); p("w.zip", "w.zip", "w.z01", "w.z03").let { assertEquals("w.zip", it.first); assertEquals(listOf("w.z02"), it.missing); assertEquals("w.zip", it.files.last()) }
        assertFalse(p("a.zip", "a.zip", "b.zip").split); assertFalse(p("a.rar", "a.rar").split); assertFalse(p("report.txt", "report.txt").split)
    }
    @Test fun sums() {
        val h = "ab".repeat(32); val l = SumText.parse("# x\n$h *dir/a b.zip\nMD5 (c.zip) = ${"cd".repeat(16)}\nd.zip 1234ABCD\n; y\nSHA-256: $h (release)\nhello"); assertEquals(4, l.size); assertEquals("dir/a b.zip", l[0].name); assertEquals("MD5", l[1].algo); assertEquals("1234abcd", l[2].hex); assertNull(l[3].name)
        assertEquals(1, SumText.pick(l, "a b.zip", false).size); assertEquals(0, SumText.pick(l, "z.zip", true).size); assertEquals(1, SumText.pick(SumText.parse(h), "z.zip", true).size); assertEquals(true to true, SumText.near("a.zip", "a.zip.sha256")); assertEquals(true to false, SumText.near("a.zip", "SHA256SUMS")); assertEquals(false to false, SumText.near("a.zip", "b.txt"))
    }
    @Test fun odd() { assertEquals("html", Odd.of("<!DOCTYPE html>".toByteArray())); assertEquals("zeros", Odd.of(ByteArray(900))); assertEquals("empty", Odd.of(ByteArray(0))); assertNull(Odd.of(byteArrayOf(0x50, 0x4B, 3, 4, 9, 9))); val b = java.nio.ByteBuffer.allocate(32).order(java.nio.ByteOrder.LITTLE_ENDIAN).put(byteArrayOf(0x37, 0x7A, 0xBC.toByte(), 0xAF.toByte(), 0x27, 0x1C, 0, 4)).putInt(0).putLong(1000).putLong(50); assertEquals(1082L, Odd.sevenSize(b.array())) }
    /** PC 판이 여러 코어로 만든 7z (조각 여러 개를 이어 붙인 것)도 폰의 읽는 코드로 그대로 읽힘 */
    @Test fun sevenFromPc() {
        val f = java.io.File.createTempFile("pc7", ".7z"); f.writeBytes(javaClass.getResourceAsStream("/check/pc.7z")!!.readBytes()); val n = HashMap<String, Long>()
        org.apache.commons.compress.archivers.sevenz.SevenZFile.builder().setFile(f).get().use { z -> val b = ByteArray(1 shl 16); while (true) { val e = z.nextEntry ?: break; if (e.isDirectory) continue; var t = 0L; while (true) { val k = z.read(b); if (k < 0) break; t += k }; assertEquals(e.size, t); n[e.name] = t } }; f.delete(); assertEquals(setOf("s/line0.txt", "s/line1.txt", "s/line2.txt", "s/한글.txt"), n.keys); assertTrue(n.values.sum() > 20_000_000)
    }
}
