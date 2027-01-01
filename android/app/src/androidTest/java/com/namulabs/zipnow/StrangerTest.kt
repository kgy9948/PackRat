package com.namulabs.zipnow

import android.net.Uri
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.runBlocking
import org.apache.commons.compress.archivers.zip.ZipArchiveEntry
import org.apache.commons.compress.archivers.zip.ZipArchiveOutputStream
import org.junit.After
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/** 모르는 사람이 만든 압축 파일 (폭탄 · 깊은 폴더 · 꾸민 이름) 과 ZIP 의 메모 */
@RunWith(AndroidJUnit4::class)
class StrangerTest {
    private val ctx = InstrumentationRegistry.getInstrumentation().targetContext
    private val dir = File("/storage/emulated/0/PackRatStranger")
    @Before fun up() { assertTrue(Storage.hasAllAccess(ctx)); dir.deleteRecursively(); dir.mkdirs() }
    @After fun down() { dir.deleteRecursively() }
    private fun open(f: File) = list(ctx, Uri.fromFile(f), null, Prog())
    private fun out(i: ArchiveInfo, to: String) = runBlocking { extract(ctx, i, null, FileDest(File(dir, to)), null, "", Prog()) }
    private fun zip(name: String, note: String? = null, vararg files: Pair<String, ByteArray>) = File(dir, name).also { f -> ZipArchiveOutputStream(f).use { z -> note?.let { z.setComment(it) }; for ((n, b) in files) { z.putArchiveEntry(ZipArchiveEntry(n)); z.write(b); z.closeArchiveEntry() } } }

    @Test fun bombs() {
        val b = ByteArray(1 shl 20); val f = File(dir, "bomb.zip"); ZipArchiveOutputStream(f).use { z -> z.putArchiveEntry(ZipArchiveEntry("zeros.bin")); repeat(2200) { z.write(b) }; z.closeArchiveEntry() }
        val i = open(f); assertTrue(i.finds.isNotEmpty()); assertThrows(BigArchive::class.java) { out(i, "o") }; assertTrue(File(dir, "o").listFiles().orEmpty().isEmpty())
        // 크기가 적혀 있지 않은 gz: 푸는 도중에 멈추고 남기지 않음
        val g = File(dir, "x.gz"); object : java.util.zip.GZIPOutputStream(g.outputStream()) { init { def.setLevel(9) } }.use { z -> repeat(2200) { z.write(b) } }; assertThrows(BigArchive::class.java) { out(open(g), "o2") }; assertEquals(emptyList<String>(), File(dir, "o2").walkTopDown().filter { it.isFile }.map { it.name }.toList())
    }
    @Test fun deepAndDisguised() {
        val f = zip("deep.zip", null, "a/".repeat(20_000) + "x.txt" to "deep".toByteArray(), "ok.txt" to "ok".toByteArray(), "사진.jpg.exe" to "x".toByteArray(), "../../up.txt" to "up".toByteArray(), "p\u202Egpj.exe" to "y".toByteArray())
        val i = open(f); assertEquals(2, i.finds.count { it.contains("exe") || it.contains("up.txt") }); val r = out(i, "o"); val all = File(dir, "o").walkTopDown().filter { it.isFile }.toList(); assertEquals(r.errors.joinToString(), 5, all.size + r.errors.size); assertTrue(all.any { it.name == "ok.txt" }); assertTrue(all.none { '\u202E' in it.name }); assertFalse(File(dir, "up.txt").exists())
    }
    /** 한글로 끝나는 짧은 이름 (확장자 없음): 마지막 글자까지 그대로 */
    @Test fun koreanNames() {
        val names = listOf("둘째", "회의록", "메모", "가", "가나다라마", "a가", "목록 2호기", "끝.글"); val d = File(dir, "이름").apply { mkdirs() }; names.forEach { File(d, it).writeText(it) }
        for (f in listOf(Fmt.ZIP, Fmt.TAR, Fmt.TGZ, Fmt.SEVENZ)) { val o = File(dir, "n." + f.ext).apply { createNewFile() }; val r = runBlocking { compress(ctx, listOf(Pick(Uri.fromFile(d), d.name, true, -1)), f, 1, null, Uri.fromFile(o), o.name, Prog()) }; assertTrue(r.ok); assertEquals(f.label, names.map { "이름/$it" }.toSet(), open(o).entries.filter { !it.dir }.map { it.path }.toSet()) }
        val fs = Places.openArc(VPath(LocalFs, File(dir, "n.zip").path), null); fs.move("/이름/메모", "/이름/셋째", false); assertTrue(open(File(dir, "n.zip")).entries.any { it.path == "이름/셋째" })
    }
    @Test fun noteStays() {
        val f = zip("note.zip", "첫 메모 😀", "a.txt" to "a".toByteArray(), "b.txt" to "b".toByteArray()); assertEquals("첫 메모 😀", open(f).note); val fs = Places.openArc(VPath(LocalFs, f.path), null) as ArchiveFs
        fs.delete("/b.txt"); assertEquals("첫 메모 😀", open(f).note); assertEquals(1, open(f).files); fs.setNote("둘째", Ctl()); assertEquals("둘째", open(f).note); assertEquals(1, open(f).files); fs.setNote("", Ctl()); assertEquals("", open(f).note)
    }
}
