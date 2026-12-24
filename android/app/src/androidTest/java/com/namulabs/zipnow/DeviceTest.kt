package com.namulabs.zipnow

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
import android.net.Uri

/** 진짜 저장소에서: 복사 · 이동 · 휴지통 · 압축 파일 넣고 꺼내기 · 셸로 보기. 모든 파일 접근을 먼저 허용해 두어야 한다 (appops) */
@RunWith(AndroidJUnit4::class)
class DeviceTest {
    private val ctx = InstrumentationRegistry.getInstrumentation().targetContext
    private val dir = File("/storage/emulated/0/ZipNowTest"); private val root = VPath(LocalFs, dir.path)
    private val host = object : JobHost { override fun ask(c: Conflict) = throw AssertionError("asked"); override fun trash(p: VPath) = Places.trash(p) }
    @Before fun up() { assertTrue("모든 파일 접근 필요", Storage.hasAllAccess(ctx)); dir.deleteRecursively(); dir.mkdirs() }
    @After fun down() { dir.deleteRecursively() }
    private fun f(p: String, s: String) = File(dir, p).apply { parentFile!!.mkdirs(); writeText(s) }
    private fun run(k: JobKind, s: VPath, d: VPath?, p: Policy = Policy.ASK, v: Boolean = false) = Transfer(JobSpec("dev", k, listOf(JobItem(s, d)), p, v), host, Ctl()).run()
    private fun ok(r: JobResult) = assertEquals(emptyList<String>(), r.errors)
    private fun read(p: VPath) = p.fs.read(p.path).use { it.readBytes() }.toString(Charsets.UTF_8)

    @Test fun files() {
        f("a/one.txt", "1"); f("a/깊은 곳/둘 %#&'.txt", "2".repeat(300_000)); f("a/.hidden", "h"); File(dir, "a/one.txt").setLastModified(1_600_000_000_000)
        ok(run(JobKind.COPY, root / "a", root / "b", v = true)); assertEquals("2".repeat(300_000), File(dir, "b/깊은 곳/둘 %#&'.txt").readText()); assertEquals(1_600_000_000_000, File(dir, "b/one.txt").lastModified()); assertTrue(File(dir, "b/.hidden").exists())
        ok(run(JobKind.MOVE, root / "a", root / "c" / "a")); assertFalse(File(dir, "a").exists()); assertEquals("1", File(dir, "c/a/one.txt").readText())
        ok(run(JobKind.MOVE, root / "c" / "a", root / "b", Policy.OVERWRITE)); assertFalse(File(dir, "c/a").exists()); assertEquals(3, File(dir, "b").walk().count { it.isFile })
        assertTrue(LocalFs.move((root / "b").path, (root / "B").path)); assertEquals("B", dir.list()!!.first { it.equals("b", true) })
        assertEquals(1, run(JobKind.DELETE, VPath(LocalFs, "/storage/emulated/0/Android"), null).errors.size)
    }
    @Test fun bin() {
        f("t/x.txt", "keep me"); val r = run(JobKind.TRASH, root / "t", null); ok(r); assertFalse(File(dir, "t").exists())
        val tr = Places.trash(root)!!; val i = tr.list().first { it.from == (root / "t").path }; assertEquals(1, i.files)
        assertEquals((root / "t").path, tr.restore(i, root).path); assertEquals("keep me", File(dir, "t/x.txt").readText())
        ok(run(JobKind.TRASH, root / "t", null)); tr.list().filter { it.from.startsWith(dir.path) }.forEach { tr.purge(it) }; assertTrue(tr.list().none { it.from.startsWith(dir.path) })
    }
    private fun pack(name: String, fmt: Fmt, pw: String?): VPath {
        val out = File(dir, name).apply { createNewFile() }
        val picks = listOf(Pick(Uri.fromFile(File(dir, "src")), "src", true, -1), Pick(Uri.fromFile(File(dir, "top.txt")), "top.txt", false, 3))
        assertTrue(runBlocking { compress(ctx, picks, fmt, 1, pw, Uri.fromFile(out), name, Prog()) }.ok); return root / name
    }
    @Test fun archivesLikeFolders() {
        f("src/a.txt", "AAA"); f("src/sub/나.txt", "BBB"); f("top.txt", "top"); f("new/n1.txt", "N1"); f("new/deep/n2.jpg", "N2")
        for ((name, fmt, pw) in listOf(Triple("x.zip", Fmt.ZIP, null), Triple("x7.7z", Fmt.SEVENZ, null), Triple("x.tar.gz", Fmt.TGZ, null), Triple("x.tar", Fmt.TAR, null), Triple("lock.zip", Fmt.ZIP, "비밀pw1"))) {
            val box = pack(name, fmt, pw)
            if (pw != null) assertTrue(runCatching { Places.openArc(box, null) }.exceptionOrNull() is NeedPassword)
            val a = Places.openArc(box, pw); val top = VPath(a, "/")
            assertEquals(name, setOf("src", "top.txt"), a.list("/").map { it.name }.toSet()); assertEquals("BBB", read(top / "src" / "sub" / "나.txt"))
            // 꺼내기
            ok(run(JobKind.COPY, top / "src", root / "out")); assertEquals("BBB", File(dir, "out/sub/나.txt").readText()); File(dir, "out").deleteRecursively()
            // 넣기 → 지우기 → 이름 바꾸기 → 새 폴더
            ok(run(JobKind.COPY, root / "new", top / "src" / "new")); ok(run(JobKind.COPY, root / "top.txt", top / "top.txt", Policy.RENAME))
            assertEquals(name, "N2", read(top / "src" / "new" / "deep" / "n2.jpg")); assertNotNull(a.stat("/top (2).txt"))
            ok(run(JobKind.DELETE, top / "src" / "sub", null)); assertNull(name, a.stat("/src/sub"))
            assertTrue(a.move("/src/new", "/moved")); assertEquals(name, "N1", read(top / "moved" / "n1.txt")); assertEquals("AAA", read(top / "src" / "a.txt"))
            // 다시 열어도 같음 + 엔진의 검사
            val b = Places.openArc(box, pw); assertEquals(5, b.info.files); assertTrue(name, runBlocking { test(ctx, b.info, pw, Prog()) }.ok)
            // 다른 압축 파일로 바로 옮기기
            ok(run(JobKind.MOVE, VPath(b, "/moved"), root / "got")); assertEquals("N2", File(dir, "got/deep/n2.jpg").readText()); assertNull(b.stat("/moved")); File(dir, "got").deleteRecursively()
            assertTrue(dir.list()!!.none { it.startsWith(Guard.PART) })
        }
    }
    @Test fun archiveInArchive() {
        f("src/a.txt", "AAA"); f("top.txt", "top"); pack("in.zip", Fmt.ZIP, null); File(dir, "src/in.zip").writeBytes(File(dir, "in.zip").readBytes()); val out = pack("out.zip", Fmt.ZIP, null)
        val a = Places.openArc(out, null); val b = Places.openArc(VPath(a, "/src/in.zip"), null); assertFalse(b.writable); assertEquals("AAA", read(VPath(b, "/src/a.txt")))
    }
    /** 12만 개 검사 속도 (-e big 1 일 때만). 앱 자기 폴더라 저장소의 FUSE 는 거치지 않는다 */
    @Test fun bigScan() {
        org.junit.Assume.assumeTrue(InstrumentationRegistry.getArguments().getString("big") != null)
        val d = File(ctx.getExternalFilesDir(null), "many").apply { deleteRecursively() }; val t0 = System.nanoTime()
        for (i in 0 until 1200) { val k = File(d, "d${i / 100}/s$i").apply { mkdirs() }; for (n in 0 until 100) File(k, "file $n.dat").createNewFile() }
        val t1 = System.nanoTime(); val tr = Scanner.scan(VPath(LocalFs, d.path), Ctl()); val t2 = System.nanoTime(); assertEquals(120_000, tr.count)
        Scanner.large(tr, 1); Scanner.unused(tr, 0, 1); Scanner.empty(tr); val t3 = System.nanoTime(); val rt = Runtime.getRuntime()
        android.util.Log.i("ZNTEST", "bigScan make ${(t1 - t0) / 1_000_000} ms, scan ${(t2 - t1) / 1_000_000} ms, lists ${(t3 - t2) / 1_000_000} ms, heap ${(rt.totalMemory() - rt.freeMemory()) shr 20} MB"); d.deleteRecursively()
    }
    @Test fun shell() {
        val sh = ShellFs("sh:test") { Runtime.getRuntime().exec(arrayOf("sh", "-c", it)) }; val sd = File(ctx.cacheDir, "sh").apply { deleteRecursively(); mkdirs() }; val r = VPath(sh, sd.path)      // 앱이 띄운 sh 는 저장소를 못 보므로 앱 폴더에서
        val was = Guard.extraRoots; Guard.extraRoots = was + sd.path; try {
        File(sd, "s/d").mkdirs(); File(sd, "s/it's \$x `q`.txt").writeText("hello"); File(sd, "s/b.bin").writeText("z".repeat(3_000_000))
        assertEquals(setOf("it's \$x `q`.txt", "b.bin", "d"), sh.list((r / "s").path).map { it.name }.toSet()); assertTrue(sh.stat((r / "s" / "d").path)!!.dir); assertNull(sh.stat((r / "nope").path))
        ok(run(JobKind.COPY, r / "s", root / "fromShell", v = true)); assertEquals(3_000_000L, File(dir, "fromShell/b.bin").length()); assertEquals("hello", File(dir, "fromShell/it's \$x `q`.txt").readText())
        File(dir, "fromShell/b.bin").setLastModified(1_600_000_000_000); ok(run(JobKind.MOVE, root / "fromShell", r / "toShell")); assertEquals(3_000_000L, File(sd, "toShell/b.bin").length()); assertEquals(1_600_000_000_000, File(sd, "toShell/b.bin").lastModified()); assertFalse(File(dir, "fromShell").exists())
        ok(run(JobKind.DELETE, r / "toShell", null)); assertFalse(File(sd, "toShell").exists()) } finally { Guard.extraRoots = was }
    }
    /** 리눅스 tar: 링크 · 권한이 든 것을 고쳐도 그대로 남아야 한다 */
    @Test fun tarKeepsLinksAndModes() {
        val t = File(dir, "l.tar.gz"); val e = { n: String -> org.apache.commons.compress.archivers.tar.TarArchiveEntry(n) }; val x755 = 493
        tarOut(t.outputStream(), Fmt.TGZ, 1).use { z ->
            z.putArchiveEntry(e("app/")); z.closeArchiveEntry()
            z.putArchiveEntry(e("app/run.sh").apply { size = 3; mode = x755 }); z.write("abc".toByteArray()); z.closeArchiveEntry()
            z.putArchiveEntry(org.apache.commons.compress.archivers.tar.TarArchiveEntry("app/link", org.apache.commons.compress.archivers.tar.TarConstants.LF_SYMLINK).apply { linkName = "run.sh" }); z.closeArchiveEntry()
            z.putArchiveEntry(e("app/old.txt").apply { size = 1 }); z.write(1); z.closeArchiveEntry(); z.finish()
        }
        f("n.txt", "new"); val a = Places.openArc(root / "l.tar.gz", null); assertEquals(1, a.info.links); assertEquals(2, a.info.files)
        ok(run(JobKind.MOVE, root / "n.txt", VPath(a, "/app/n.txt"))); assertFalse(File(dir, "n.txt").exists()); ok(run(JobKind.DELETE, VPath(a, "/app/old.txt"), null)); assertTrue(a.move("/app", "/tool"))
        val seen = HashMap<String, org.apache.commons.compress.archivers.tar.TarArchiveEntry>()
        org.apache.commons.compress.archivers.tar.TarArchiveInputStream(java.util.zip.GZIPInputStream(t.inputStream())).use { i -> while (true) { val x = i.nextEntry ?: break; seen[x.name] = x } }
        assertEquals(setOf("tool/", "tool/run.sh", "tool/link", "tool/n.txt"), seen.keys); assertEquals(x755, seen["tool/run.sh"]!!.mode and 511); assertTrue(seen["tool/link"]!!.isSymbolicLink); assertEquals("run.sh", seen["tool/link"]!!.linkName)
    }
    /** 깨진 압축 파일을 덮어쓰기로 풀어도 원래 파일이 남아야 한다 */
    @Test fun damageLeavesOriginals() {
        val r0 = java.util.Random(1); f("src/a.bin", String(CharArray(400_000) { 'a' + r0.nextInt(26) })); f("top.txt", "top"); val z = pack("d.zip", Fmt.ZIP, null)
        val b = File(z.path).readBytes(); for (i in 60_000..60_400) b[i] = 0; File(z.path).writeBytes(b)
        f("out/src/a.bin", "mine"); f("out/top.txt", "mine")
        val info = list(ctx, Uri.fromFile(File(z.path)), null, Prog())
        val job = Thread { while (Work.ask == null) Thread.sleep(20); Work.ask!!.answer.complete(Clash.OVERWRITE to true) }.apply { start() }
        val r = runBlocking { runCatching { extract(ctx, info, null, FileDest(File(dir, "out")), setOf("src", "top.txt"), "", Prog()) } }; job.join(3000)
        assertTrue(r.isFailure || !r.getOrThrow().ok); assertEquals("mine", File(dir, "out/src/a.bin").readText()); assertTrue(File(dir, "out").walk().none { it.name.startsWith(Guard.PART) })
    }
    /** 압축 파일을 고치다 취소해도 압축 파일과 원본이 그대로여야 한다 */
    @Test fun cancelledEditLeavesArchive() {
        f("src/a.txt", "a"); f("top.txt", "top")
        for ((n, fmt) in listOf("g.zip" to Fmt.ZIP, "g.tar.gz" to Fmt.TGZ, "g.7z" to Fmt.SEVENZ)) {
            f("big.txt", "x".repeat(30_000_000)); val g = pack(n, fmt, null); val before = File(g.path).readBytes().contentHashCode(); val a = Places.openArc(g, null); val c = Ctl()
            Thread { while (c.bytes.get() < 2_000_000) Thread.sleep(1); c.cancel() }.start()
            val x = Transfer(JobSpec("dev", JobKind.MOVE, listOf(JobItem(root / "big.txt", VPath(a, "/big.txt")))), host, c).run()
            assertTrue(n, x.cancelled); assertTrue(File(dir, "big.txt").exists()); assertEquals(n, before, File(g.path).readBytes().contentHashCode()); assertTrue(dir.list()!!.none { it.startsWith(Guard.PART) })
        }
    }
    /** 덮어쓰다 꺼진 것: 쪽지대로 옛 파일이 제자리로 */
    @Test fun swapNote() {
        val at = root / "s.txt"; val bak = Guard.PART + "old-1"; f(bak, "old"); File(ctx.filesDir, "swap").writeText(at.key + "\t" + bak); Swap.recover()
        assertEquals("old", File(at.path).readText()); f(bak, "older"); File(ctx.filesDir, "swap").writeText(at.key + "\t" + bak); Swap.recover()
        assertEquals("old", File(at.path).readText()); assertFalse(File(dir, bak).exists()); assertFalse(File(ctx.filesDir, "swap").exists())
    }
    @Test fun masks() { val m = Log.mask("오류 /storage/emulated/0/내 사진/a.jpg: x@y.com 01012345678 휴가 사진.jpg 끝"); assertFalse(m, "사진" in m || "@" in m || "0101" in m || "emulated" in m) }
}
