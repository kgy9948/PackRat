package com.namulabs.zipnow

import android.net.Uri
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.runBlocking
import org.apache.commons.compress.archivers.tar.TarArchiveEntry
import org.apache.commons.compress.archivers.tar.TarConstants
import org.apache.commons.compress.archivers.zip.Zip64Mode
import org.apache.commons.compress.archivers.zip.ZipArchiveEntry
import org.apache.commons.compress.archivers.zip.ZipArchiveOutputStream
import org.junit.After
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/** 모르는 사이에 틀리지 않는지: 큰 ZIP · 맞지 않는 목록 · 깨진 gz · 같은 이름 · 꺼내고 지우기. 온전하지 않으면 반드시 말하고, 고치지 않아야 한다 */
@RunWith(AndroidJUnit4::class)
class TruthTest {
    private val ctx = InstrumentationRegistry.getInstrumentation().targetContext
    private val dir = File("/storage/emulated/0/ZipNowTruth"); private val root = VPath(LocalFs, dir.path)
    private val host = object : JobHost { override fun ask(c: Conflict) = throw AssertionError("asked"); override fun trash(p: VPath) = Places.trash(p) }
    @Before fun up() { assertTrue(Storage.hasAllAccess(ctx)); dir.deleteRecursively(); dir.mkdirs() }
    @After fun down() { dir.deleteRecursively() }
    private fun run(k: JobKind, s: VPath, d: VPath?, p: Policy = Policy.OVERWRITE) = Transfer(JobSpec("truth", k, listOf(JobItem(s, d)), p), host, Ctl()).run()
    private fun open(f: File, pw: String? = null) = list(ctx, Uri.fromFile(f), pw, Prog())
    private fun check(i: ArchiveInfo) = runBlocking { test(ctx, i, i.password, Prog()) }
    private fun out(i: ArchiveInfo, to: String) = runBlocking { extract(ctx, i, i.password, FileDest(File(dir, to)), i.entries.map { it.path.substringBefore('/') }.toSet(), "", Prog()) }
    private fun noisy(n: Int, seed: Long) = ByteArray(n).also { java.util.Random(seed).nextBytes(it) }
    private fun zip(name: String, vararg files: Pair<String, ByteArray>) = File(dir, name).also { f -> ZipArchiveOutputStream(f).use { z -> for ((n, b) in files) { z.putArchiveEntry(ZipArchiveEntry(n)); z.write(b); z.closeArchiveEntry() } } }
    private fun find(b: ByteArray, sig: Int): Int { val w = byteArrayOf(0x50, 0x4B, (sig shr 8).toByte(), sig.toByte()); return (b.size - 4 downTo 0).first { i -> w.indices.all { b[i + it] == w[it] } } }

    /** 65,535개가 넘는 ZIP: 다 보이고, 넣고 지워도 나머지가 그대로 */
    @Test fun manyEntries() {
        val f = File(dir, "many.zip"); ZipArchiveOutputStream(f).use { z -> z.setUseZip64(Zip64Mode.AsNeeded); for (i in 0 until 66_000) { z.putArchiveEntry(ZipArchiveEntry("d${i / 1000}/f$i.txt")); z.write("$i".toByteArray()); z.closeArchiveEntry() } }
        val i = open(f); assertNull(i.broken); assertEquals(66_000, i.files); assertTrue(check(i).ok)
        File(dir, "n.txt").writeText("new"); val a = Places.openArc(root / "many.zip", null); assertEquals(emptyList<String>(), run(JobKind.MOVE, root / "n.txt", VPath(a, "/n.txt")).errors); assertFalse(File(dir, "n.txt").exists()); assertEquals(66_001, open(f).files)
        a.delete("/d0"); val b = open(f); assertEquals(65_001, b.files); assertEquals("65999", VPath(Places.openArc(root / "many.zip", null), "/d65/f65999.txt").let { it.fs.read(it.path).use { s -> s.readBytes().toString(Charsets.UTF_8) } })
    }
    /** 4GB 가 넘는 ZIP (자리가 있을 때만: -e big 1) */
    @Test fun overFourGig() {
        org.junit.Assume.assumeTrue(InstrumentationRegistry.getArguments().getString("big") != null)
        val f = File(dir, "big.zip"); val block = noisy(1 shl 20, 3)
        ZipArchiveOutputStream(f).use { z -> z.setUseZip64(Zip64Mode.Always); z.putArchiveEntry(ZipArchiveEntry("big.bin").apply { method = 0; size = 4200L shl 20; crc = java.util.zip.CRC32().also { c -> repeat(4200) { c.update(block) } }.value }); repeat(4200) { z.write(block) }; z.closeArchiveEntry(); z.putArchiveEntry(ZipArchiveEntry("end.txt")); z.write("end".toByteArray()); z.closeArchiveEntry() }
        val i = open(f); assertNull(i.broken); assertEquals(2, i.files); assertTrue(check(i).ok); assertTrue(i.unpacked > 4_300_000_000L)
        File(dir, "o").mkdirs(); val a = Places.openArc(root / "big.zip", null); assertEquals(emptyList<String>(), run(JobKind.COPY, VPath(a, "/end.txt"), root / "end.txt").errors); assertEquals("end", File(dir, "end.txt").readText())
    }
    /** 적힌 개수가 맞지 않거나 비었다고 적힌 ZIP: 이상 없다고 하지 않고, 고치지 않는다 */
    @Test fun listThatDoesNotAddUp() {
        val f = zip("c.zip", "a.txt" to "a".toByteArray(), "b.txt" to noisy(5000, 1), "c.txt" to "c".toByteArray()); val good = f.readBytes(); val e = find(good, 0x0506); val cd = find(good, 0x0102)
        fun case(name: String, change: (ByteArray) -> ByteArray) {
            f.writeBytes(change(good.copyOf())); val was = f.readBytes(); val i = runCatching { open(f) }.getOrNull()
            if (i != null) { assertNotNull(name, i.broken); assertFalse(name, check(i).ok); assertFalse(name, runCatching { out(i, "o").ok }.getOrDefault(false)); val a = Places.openArc(root / "c.zip", null); assertFalse(name, a.writable); assertTrue(name, runCatching { a.delete("/a.txt") }.isFailure) }
            assertArrayEquals(name, was, f.readBytes())
        }
        case("count 9") { it[e + 10] = 9; it }; case("count 0") { it[e + 10] = 0; it[e + 8] = 0; it }; case("all zero") { for (k in 8 until 20) it[e + k] = 0; it }
        case("list damaged") { it[cd] = 0; it }; case("cut") { it.copyOf(cd - 40) }
        f.writeBytes(byteArrayOf(0x50, 0x4B, 5, 6) + ByteArray(18)); assertFalse("empty is not 'fine'", check(open(f)).ok)
    }
    /** 하나가 깨진 ZIP: 나머지는 풀리고, 깨졌다고 말하고, 있던 파일은 그대로 */
    @Test fun oneDamagedFile() {
        val f = zip("d.zip", "a.txt" to "a".toByteArray(), "b.bin" to noisy(200_000, 2).map { (it.toInt() and 15).toByte() }.toByteArray(), "c.txt" to "c".toByteArray()); val b = f.readBytes(); for (k in 30_000..30_050) b[k] = 0x55; f.writeBytes(b); File(dir, "o").mkdirs()
        val r = out(open(f), "o"); assertFalse(r.ok); assertEquals("a", File(dir, "o/a.txt").readText()); assertEquals("c", File(dir, "o/c.txt").readText()); assertFalse(File(dir, "o/b.bin").exists()); assertFalse(check(open(f)).ok)
    }
    /** tar.gz: 잘렸거나 내용 · 확인값이 바뀐 것 */
    @Test fun damagedTarGz() {
        val f = File(dir, "t.tar.gz"); tarOut(f.outputStream(), Fmt.TGZ, 1).use { z -> for (k in 0 until 5) { val b = noisy(50_000, k.toLong()); z.putArchiveEntry(TarArchiveEntry("f$k.bin").apply { size = b.size.toLong() }); z.write(b); z.closeArchiveEntry() }; z.finish() }
        val good = f.readBytes(); assertTrue(check(open(f)).ok)
        for ((n, b) in listOf("crc" to good.copyOf().also { it[it.size - 6] = (it[it.size - 6] + 1).toByte() }, "cut" to good.copyOf(good.size * 2 / 3), "changed" to good.copyOf().also { it[good.size / 2] = (it[good.size / 2] + 1).toByte() })) {
            f.writeBytes(b); val i = open(f); assertFalse(n, check(i).ok); assertFalse(n, out(i, "o-$n").ok); val a = Places.openArc(root / "t.tar.gz", null); assertFalse(n, a.writable); assertArrayEquals(n, b, f.readBytes())
        }
    }
    /** 같은 이름이 둘인 압축 파일: 풀면 둘 다, 옮겨 꺼내면 압축 파일 안의 것은 남는다 */
    @Test fun sameNameTwice() {
        val f = File(dir, "s.tar"); tarOut(f.outputStream(), Fmt.TAR, 1).use { z -> for (s in listOf("one", "two")) { z.putArchiveEntry(TarArchiveEntry("d/x.txt").apply { size = 3 }); z.write(s.toByteArray()); z.closeArchiveEntry() }; z.putArchiveEntry(TarArchiveEntry("e/run").apply { size = 1 }); z.write(1); z.closeArchiveEntry(); z.putArchiveEntry(TarArchiveEntry("e/ln", TarConstants.LF_SYMLINK).apply { linkName = "run" }); z.closeArchiveEntry(); z.finish() }
        assertTrue(out(open(f), "o").ok); assertEquals(setOf("one", "two"), File(dir, "o/d").listFiles()!!.map { it.readText() }.toSet())
        val a = Places.openArc(root / "s.tar", null); for (n in listOf("d", "e")) { val r = run(JobKind.MOVE, VPath(a, "/$n"), root / "got-$n"); assertEquals(n, 1, r.errors.size); assertTrue(File(dir, "got-$n").exists()) }; assertEquals(3, open(f).files)
    }
    /** 이름이 겹치게 정리되는 파일도 모두 들어간다 */
    @Test fun packEverything() {
        File(dir, "p/k").mkdirs(); File(dir, "p/a.txt").writeText("1"); File(dir, "p/a.txt ").runCatching { writeText("2") }; File(dir, "p/k/b.txt").writeText("3"); val n = File(dir, "p").walk().count { it.isFile }; val z = File(dir, "p.zip").apply { createNewFile() }
        val r = runBlocking { compress(ctx, listOf(Pick(Uri.fromFile(File(dir, "p")), "p", true, -1)), Fmt.ZIP, 1, null, Uri.fromFile(z), "p.zip", Prog()) }; assertTrue(r.ok); val i = open(z); assertEquals(n, i.files); assertTrue(i.twice.isEmpty())
    }
    /** 고른 폴더(SAF)에 덮어쓰기: 깨졌으면 있던 파일이 그대로, 온전하면 바뀐다. 이름을 못 바꾸는 저장소에서도 있던 파일을 잃지 않는다 */
    @Test fun overwriteInPickedFolder() {
        val base = File(ctx.filesDir, "testdocs"); val tree = android.provider.DocumentsContract.buildTreeDocumentUri(ctx.packageName + ".testdocs", "root")
        val f = zip("s.zip", "a.txt" to "new".toByteArray(), "b.bin" to noisy(200_000, 2).map { (it.toInt() and 15).toByte() }.toByteArray()); val good = f.readBytes()
        fun go(ok: Boolean): Outcome { base.deleteRecursively(); base.mkdirs(); File(base, "a.txt").writeText("mine a"); File(base, "b.bin").writeText("mine b"); f.writeBytes(good.copyOf().also { if (!ok) for (k in 30_000..30_050) it[k] = 0x55 })
            val job = Thread { while (Work.ask == null) Thread.sleep(20); Work.ask!!.answer.complete(Clash.OVERWRITE to true) }.apply { start() }; val i = open(f); val r = runBlocking { extract(ctx, i, null, SafDest(ctx, tree), setOf("a.txt", "b.bin"), "", Prog()) }; job.join(3000); return r }
        try {
            assertTrue(go(true).ok); assertEquals("new", File(base, "a.txt").readText()); assertEquals(200_000L, File(base, "b.bin").length()); assertEquals(setOf("a.txt", "b.bin"), base.list()!!.toSet())
            assertFalse(go(false).ok); assertEquals("new", File(base, "a.txt").readText()); assertEquals("mine b", File(base, "b.bin").readText()); assertEquals(setOf("a.txt", "b.bin"), base.list()!!.toSet())
            TestDocs.canRename = false; val r = runCatching { go(true) }; assertTrue(r.isFailure || !r.getOrThrow().ok); assertEquals("mine a", File(base, "a.txt").readText()); assertEquals("mine b", File(base, "b.bin").readText()); assertEquals(setOf("a.txt", "b.bin"), base.list()!!.toSet())
        } finally { TestDocs.canRename = true; base.deleteRecursively() }
    }
}
