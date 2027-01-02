package com.namulabs.zipnow

import android.net.Uri
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.util.Random

/** 1.13.0: 압축 파일 검사 · 세 가지 세기 · 성능 테스트 */
@RunWith(AndroidJUnit4::class)
class CheckTest {
    private val ctx = InstrumentationRegistry.getInstrumentation().targetContext
    private val dir = File("/storage/emulated/0/PackRatCheck")
    @Before fun up() { assertTrue(Storage.hasAllAccess(ctx)); dir.deleteRecursively(); File(dir, "s/d").mkdirs(); val r = Random(3); for (i in 0..5) File(dir, "s/d/f$i.bin").writeBytes(ByteArray(120_000).also { r.nextBytes(it) }); File(dir, "s/글.txt").writeText("가나다 라마바 ".repeat(20000)) }
    @After fun down() { dir.deleteRecursively(); Checks.nested = false }
    private fun make(fmt: Fmt, name: String, pw: String? = null, k: Preset = Preset.AUTO, src: String = "s"): File { val f = File(dir, name); val o = runBlocking { compress(ctx, listOf(pickOf(ctx, Uri.fromFile(File(dir, src)), File(dir, src).isDirectory)), fmt, Presets.of(k), pw, Uri.fromFile(f), name, Prog()) }; assertTrue(o.errors.joinToString(), o.ok); return f }
    private fun row(f: File): CheckRow { val sib = f.parentFile!!.list()!!.toList(); val s = Parts.of(f.name, sib); val us = s.files.map { File(f.parentFile, it) }; return CheckRow(Uri.fromFile(File(f.parentFile, s.first)), s.first, us.sumOf { it.length() }, VPath(LocalFs, File(f.parentFile, s.first).path), us.map { Uri.fromFile(it) }, s.missing, s.kind) }
    private fun check(f: File, vararg pw: String) = row(f).also { r -> r.state = runBlocking { Checks.one(ctx, r, Prog(), pw.toList()) } }
    private fun hurt(f: File, at: Double = .5) { val b = f.readBytes(); val p = (b.size * at).toInt(); for (i in 0 until 30) b[p + i] = (b[p + i].toInt() xor 0x5A).toByte(); f.writeBytes(b) }

    @Test fun everyFormat() {
        for (f in Fmt.creatable) {
            val z = make(f, "c." + f.ext); val was = z.readBytes(); val r = check(z); assertEquals(f.label + " " + r.why, if (f == Fmt.TAR) Health.SHAPE else Health.FINE, r.state); assertEquals(7, r.files); assertArrayEquals(was, z.readBytes()); if (f == Fmt.TAR) continue
            hurt(z); check(z).let { assertTrue(f.label + " damaged: " + it.state + " " + it.why, it.broken); assertTrue(Checks.advice(it).isNotEmpty()) }; z.writeBytes(was.copyOf(was.size * 2 / 3)); check(z).let { assertTrue(f.label + " cut: " + it.state + " " + it.why, it.broken) }; if (f == Fmt.ZIP) assertEquals(Health.CUT, check(z).state)
        }
    }
    @Test fun whatItIs() {
        File(dir, "web.zip").writeText("<!DOCTYPE html><html></html>"); assertEquals(Health.NOT_ARCHIVE, check(File(dir, "web.zip")).state); File(dir, "zero.zip").writeBytes(ByteArray(90000)); assertEquals(Health.NOT_ARCHIVE, check(File(dir, "zero.zip")).state); File(dir, "none.zip").writeBytes(ByteArray(0)); assertEquals(Health.NOT_ARCHIVE, check(File(dir, "none.zip")).state)
        val p = make(Fmt.ZIP, "pw.zip", "Right1!"); assertEquals(Health.PASSWORD, check(p).state); assertEquals(Health.PASSWORD, check(p, "no").state); assertEquals(Health.FINE, check(p, "no", "Right1!").state)
        val z = make(Fmt.ZIP, "one.zip", k = Preset.LOOSE); hurt(z, .5); val r = check(z); assertEquals(r.why, 1, r.bad.size); assertEquals(6, r.files); assertTrue(Checks.detail(r).contains(r.bad[0].name))
    }
    @Test fun partsAndInside() {
        for (f in listOf(Fmt.ZIP, Fmt.SEVENZ, Fmt.TGZ)) { val b = make(f, "v." + f.ext).readBytes(); val n = b.size / 3 + 10; for (i in 0 until 3) File(dir, "v.${f.ext}.00${i + 1}").writeBytes(b.copyOfRange(i * n, minOf(b.size, (i + 1) * n))); check(File(dir, "v.${f.ext}.002")).let { assertEquals(f.label + " " + it.why, Health.FINE, it.state); assertEquals(3, it.parts.size) }; File(dir, "v.${f.ext}.002").delete(); check(File(dir, "v.${f.ext}.001")).let { assertEquals(Health.MISSING, it.state); assertEquals(listOf("v.${f.ext}.002"), it.missing) } }
        File(dir, "in").mkdirs(); make(Fmt.ZIP, "in/a.zip"); val bad = make(Fmt.SEVENZ, "in/b.7z"); hurt(bad); val o = make(Fmt.ZIP, "o.zip", src = "in"); assertEquals(Health.FINE, check(o).state); assertFalse(check(o).broken); Checks.nested = true; check(o).let { assertEquals(2, it.inner.size); assertTrue(it.broken); assertEquals(Health.FINE, it.inner.first { i -> i.name.endsWith("a.zip") }.state) }
    }
    @Test fun checksum() {
        val z = make(Fmt.ZIP, "s.zip"); val h = java.security.MessageDigest.getInstance("SHA-256").digest(z.readBytes()).joinToString("") { "%02x".format(it) }; File(dir, "s.zip.sha256").writeText("$h  s.zip\n"); assertTrue(check(z).sums.single().same); File(dir, "s.zip.sha256").writeText(h.reversed() + "  s.zip\n"); check(z).let { assertEquals(Health.FINE, it.state); assertTrue(it.broken) }
    }
    @Test fun strengths() {
        File(dir, "s/pic.jpg").writeBytes(ByteArray(300_000).also { Random(9).nextBytes(it) }); for (f in listOf(Fmt.ZIP, Fmt.SEVENZ, Fmt.TGZ, Fmt.TXZ, Fmt.TBZ2)) { val s = Presets.THREE.map { make(f, "p-$it." + f.ext, k = it).also { z -> assertEquals(Health.FINE, check(z).state) }.length() }; assertTrue(f.label + " $s", s[2] <= s[1] * 1.03 && s[1] <= s[0] * 1.03) }
        val pw = make(Fmt.ZIP, "tp.zip", "Abc1!", Preset.TIGHT); assertEquals(Health.FINE, check(pw, "Abc1!").state); assertTrue(Presets.auto(ctx, Fmt.ZIP, gather(ctx, listOf(pickOf(ctx, Uri.fromFile(File(dir, "s")), true)), Prog()), null).why.isNotEmpty())
        val got = ArrayList<Presets.Est>(); runBlocking { Presets.three(ctx, listOf(pickOf(ctx, Uri.fromFile(File(dir, "s")), true)), Fmt.ZIP, Prog()) { e, _, _ -> got += e } }; assertEquals(3, got.size); assertTrue(got.all { it.size > 0 && it.seconds > 0 })
    }
    @Test fun bench() { val l = ArrayList<BenchUi.Row_>(); val t = System.currentTimeMillis(); runBlocking { BenchUi.run(ctx, false, Prog()) { l += it } }; assertEquals(9, l.size); assertTrue(l.all { it.pack > 0 && it.unpack > 0 && it.percent in 5.0..100.0 }); assertTrue(ctx.cacheDir.listFiles().orEmpty().none { it.name.startsWith("zn-bench") }); android.util.Log.i("ZNTEST", "bench ${(System.currentTimeMillis() - t) / 1000}s " + l.joinToString { it.fmt.label + " " + it.kind + " %.1f/%.1f %.1f%%".format(it.pack, it.unpack, it.percent) }) }
}
