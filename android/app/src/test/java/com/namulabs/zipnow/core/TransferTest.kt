package com.namulabs.zipnow.core

import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.util.concurrent.atomic.AtomicInteger

class TransferTest {
    private val a = MemFs("saf:a"); private val b = MemFs("saf:b")
    private fun seed(f: MemFs) { f.put("/src/one.txt", "one"); f.put("/src/sub/two.txt", "two two", 2_000_000); f.put("/src/sub/deep/three.bin", "3".repeat(5000)); f.mkdirs("/src/empty") }
    private fun run(kind: JobKind, src: VPath, dst: VPath?, policy: Policy = Policy.ASK, host: Host = Host(), verify: Boolean = false, ctl: Ctl = Ctl(), resumed: Boolean = false) =
        Transfer(JobSpec("t1", kind, listOf(JobItem(src, dst)), policy, verify, resumed = resumed), host, ctl).run()
    private fun p(f: Fs, s: String) = VPath(f, s)

    @Test fun copyTree() {
        seed(a); b.mkdirs("/dst")
        val c = Ctl(); val r = run(JobKind.COPY, p(a, "/src"), p(b, "/dst/src"), ctl = c, verify = true)
        assertEquals(emptyList<String>(), r.errors); assertEquals(3, r.files)
        assertEquals("two two", b.text("/dst/src/sub/two.txt")); assertEquals(2_000_000L, b.stat("/dst/src/sub/two.txt")!!.time)
        assertTrue(b.stat("/dst/src/empty")!!.dir); assertEquals(3, a.files().size)
        assertEquals(c.total, c.bytes.get()); assertTrue(b.m.keys.none { Guard.PART in it })
    }
    @Test fun moveAcross() {
        seed(a)
        val r = run(JobKind.MOVE, p(a, "/src"), p(b, "/x/src"))
        assertTrue(r.errors.isEmpty()); assertNull(a.stat("/src")); assertEquals(3, b.files().size)
    }
    @Test fun moveSameIsRename() {
        seed(a); a.mkdirs("/to")
        val r = run(JobKind.MOVE, p(a, "/src"), p(a, "/to/src")); assertTrue(r.errors.isEmpty()); assertEquals("one", a.text("/to/src/one.txt")); assertNull(a.stat("/src"))
    }
    @Test fun intoItself() {
        seed(a); val r = run(JobKind.COPY, p(a, "/src"), p(a, "/SRC/sub/src")); assertEquals(1, r.errors.size); assertEquals(3, a.files().size)
        val m = run(JobKind.MOVE, p(a, "/src"), p(a, "/src/sub/src")); assertEquals(1, m.errors.size); assertEquals(3, a.files().size)
    }
    @Test fun copyHereMakesSecond() { a.put("/d/a.txt", "x"); run(JobKind.COPY, p(a, "/d/a.txt"), p(a, "/d/a.txt")); assertEquals("x", a.text("/d/a (2).txt")) }
    @Test fun moveHereDoesNothing() { a.put("/d/a.txt", "x"); val r = run(JobKind.MOVE, p(a, "/d/a.txt"), p(a, "/d/a.txt")); assertTrue(r.errors.isEmpty()); assertEquals("x", a.text("/d/a.txt")) }

    @Test fun policies() {
        fun set(srcTime: Long) { a.m.clear(); a.m["/"] = MemFs.N("", true); b.m.clear(); b.m["/"] = MemFs.N("", true); a.put("/f.txt", "new", srcTime); b.put("/f.txt", "old!", 1_000_000) }
        set(9_000_000); run(JobKind.MOVE, p(a, "/f.txt"), p(b, "/f.txt"), Policy.SKIP).let { assertEquals(1, it.skipped) }; assertEquals("old!", b.text("/f.txt")); assertEquals("new", a.text("/f.txt"))
        run(JobKind.COPY, p(a, "/f.txt"), p(b, "/f.txt"), Policy.OVERWRITE); assertEquals("new", b.text("/f.txt"))
        set(9_000_000); run(JobKind.COPY, p(a, "/f.txt"), p(b, "/f.txt"), Policy.RENAME); assertEquals("old!", b.text("/f.txt")); assertEquals("new", b.text("/f (2).txt"))
        set(9_000_000); run(JobKind.COPY, p(a, "/f.txt"), p(b, "/f.txt"), Policy.NEWER); assertEquals("new", b.text("/f.txt"))
        set(500_000); run(JobKind.COPY, p(a, "/f.txt"), p(b, "/f.txt"), Policy.NEWER); assertEquals("old!", b.text("/f.txt"))
    }
    @Test fun askOnceForAll() {
        for (i in 1..5) { a.put("/s/$i.txt", "n$i"); b.put("/s/$i.txt", "o$i") }
        val h = Host { Answer(Policy.OVERWRITE, it.src.name == "2.txt") }
        run(JobKind.COPY, p(a, "/s"), p(b, "/s"), host = h)
        assertEquals(2, h.asked); assertEquals("n5", b.text("/s/5.txt"))
    }
    @Test fun fileNeverReplacesFolder() {
        a.put("/x", "file"); b.put("/x/keep.txt", "k")
        run(JobKind.COPY, p(a, "/x"), p(b, "/x"), Policy.OVERWRITE); assertEquals("k", b.text("/x/keep.txt")); assertEquals("file", b.text("/x (2)"))
    }
    @Test fun fullStorageStopsAndKeepsSource() {
        seed(a); val small = MemFs("saf:s", 1000)
        val r = run(JobKind.MOVE, p(a, "/src"), p(small, "/src")); assertTrue(r.errors[0].contains("모자랍니다")); assertEquals(3, a.files().size)
        val r2 = run(JobKind.MOVE, p(a, "/src"), p(small, "/src"), Policy.SKIP); assertTrue(r2.errors[0].contains("가득"))
        assertEquals("3".repeat(5000), a.text("/src/sub/deep/three.bin")); assertTrue(small.m.keys.none { Guard.PART in it })
    }
    @Test fun verifyFindsDamage() { a.put("/f", "data"); b.corrupt = true; val r = run(JobKind.MOVE, p(a, "/f"), p(b, "/f"), verify = true); assertEquals(1, r.errors.size); assertEquals("data", a.text("/f")); assertNull(b.stat("/f")) }
    @Test fun noRenameStorage() { a.put("/f", "data"); val c = MemFs("saf:c", canMove = false); val r = run(JobKind.MOVE, p(a, "/f"), p(c, "/f")); assertTrue(r.errors.isEmpty()); assertEquals("data", c.text("/f")); assertEquals(1, c.files().size); assertNull(a.stat("/f")) }
    @Test fun cancelKeepsBoth() {
        seed(a); val c = Ctl(); val h = object : JobHost { override fun ask(c: Conflict) = Answer(Policy.SKIP, true); override fun trash(p: VPath): Trash? = null; override fun done(src: VPath, dst: VPath?) { c.cancel() } }
        val r = Transfer(JobSpec("t", JobKind.MOVE, listOf(JobItem(p(a, "/src"), p(b, "/src")))), h, c).run()
        assertTrue(r.cancelled); assertEquals(3, (a.files().keys + b.files().keys).size)
    }
    @Test fun linksAreNotFollowed() { a.put("/src/a", "a"); a.m["/src/loop"] = MemFs.N("loop", false, link = true); val r = run(JobKind.MOVE, p(a, "/src"), p(b, "/src")); assertEquals(1, r.errors.size); assertNotNull(a.stat("/src/loop")); assertEquals("a", b.text("/src/a")) }

    /** 어느 순간에 꺼져도 파일이 사라지지 않고, 다시 켜서 이어 하면 끝난다 */
    @Test fun killAnywhereLosesNothing() {
        val dir = File("build/tmp/journal").apply { deleteRecursively() }
        var n = 0
        while (true) {
            val x = MemFs("saf:x"); val y = MemFs("saf:y"); seed(x); y.put("/src/one.txt", "OTHER"); val want = x.files().values.sorted()
            val life = AtomicInteger(n); val kx = KillFs(x, life); val ky = KillFs(y, life)
            val spec = JobSpec("k$n", JobKind.MOVE, listOf(JobItem(p(kx, "/src"), p(ky, "/src"))), Policy.RENAME)
            val j = Journal(dir, spec.id); j.start(spec)
            var killed = false
            try { Transfer(spec, Host(j, life), Ctl()).run() } catch (e: KillFs.Killed) { killed = true }
            j.close(false)
            val now = x.files().values + y.files().filterKeys { Guard.PART !in it }.values
            for (t in want) assertTrue("n=$n lost ${t.take(8)}", t in now)
            assertTrue("OTHER" in now)
            // 다시 켜기
            val back = Journal.pending(dir) { k -> VPath(if (k.startsWith("saf:x")) x else y, k.substringAfter('|')) }.single().second!!
            val j2 = Journal(dir, back.id); j2.start(back)
            j2.parts().forEach { k -> y.m.remove(k.substringAfter('|')) }
            val r = Transfer(back, Host(j2), Ctl()).run(); j2.close(true)
            assertEquals("n=$n", emptyList<String>(), r.errors)
            assertEquals("n=$n", want.plus("OTHER").sorted(), y.files().values.sorted())
            assertTrue("n=$n " + x.files().keys, x.files().isEmpty())
            if (!killed) break
            n++
        }
        assertTrue("steps $n", n > 15)
    }

    @Test fun trashAndRestore() {
        seed(a)
        val r = run(JobKind.TRASH, p(a, "/src"), null); assertEquals(3, r.files); assertNull(a.stat("/src"))
        val t = Trash(VPath(a, "/" + Guard.TRASH)); val i = t.list().single(); assertEquals("/src", i.from); assertEquals(3, i.files); assertTrue(i.dir)
        a.put("/src", "in the way"); val at = t.restore(i, p(a, "/")); assertEquals("/src (2)", at.path); assertEquals("one", a.text("/src (2)/one.txt")); assertTrue(t.list().isEmpty())
        run(JobKind.TRASH, p(a, "/src (2)"), null); t.purge(t.list().single()); assertEquals(mapOf("/src" to "in the way"), a.files()); assertTrue(t.list().isEmpty())
    }
    @Test fun trashKillSafe() {
        var n = 0
        while (true) {
            val x = MemFs("saf:x"); seed(x); val life = AtomicInteger(n); val k = KillFs(x, life)
            var killed = false
            try { Transfer(JobSpec("z", JobKind.TRASH, listOf(JobItem(p(k, "/src"), null))), Host(null, life), Ctl()).run() } catch (e: KillFs.Killed) { killed = true }
            val t = Trash(VPath(x, "/" + Guard.TRASH)).list()
            assertTrue("n=$n", (x.stat("/src") != null) != (t.size == 1))
            t.forEach { assertEquals("/src", it.from) }
            if (!killed) break; n++
        }
    }
    @Test fun oldTrashIsEmptied() {
        a.put("/f", "x"); run(JobKind.TRASH, p(a, "/f"), null); val t = Trash(VPath(a, "/" + Guard.TRASH))
        assertEquals(0, t.purgeOlder(30).first); assertEquals(1, t.purgeOlder(30, System.currentTimeMillis() + 31L * 86400_000).first); assertTrue(t.list().isEmpty())
    }
    @Test fun deleteGuards() {
        seed(a); assertEquals(1, run(JobKind.DELETE, p(a, "/"), null).errors.size); assertEquals(3, a.files().size)
        a.m["/src/link"] = MemFs.N("link", false, link = true)
        val r = run(JobKind.DELETE, p(a, "/src"), null); assertTrue(r.errors.isEmpty()); assertTrue(a.files().isEmpty())
        fun loc(s: String) = Guard.blocked(VPath(LocalFs, s))
        for (s in listOf("/", "/system/app", "/data/data/x", "/storage/emulated/0", "/storage/emulated/0/Android", "/storage/emulated/0/android/DATA", "/storage/1234-ABCD", "/proc/1")) assertNotNull(s, loc(s))
        for (s in listOf("/storage/emulated/0/DCIM", "/storage/emulated/0/Download/a.txt", "/storage/1234-ABCD/x", "/storage/emulated/0/Android/media/com.x")) assertNull(s, loc(s))
        fun cl(s: String) = Guard.cleanable(VPath(LocalFs, s), listOf("/storage/emulated/0/Keep"))
        for (s in listOf("/storage/emulated/0/DCIM", "/storage/emulated/0/Android/data/x/y", "/storage/emulated/0/keep/a", "/storage/emulated/0/.zipnow-trash/1/a", "/data/x")) assertFalse(s, cl(s))
        assertTrue(cl("/storage/emulated/0/Download/x"))
    }
    @Test fun pauseWaits() {
        a.put("/f", "x"); val c = Ctl(); c.pause(true); var done = false
        val t = Thread { run(JobKind.COPY, p(a, "/f"), p(b, "/f"), ctl = c); done = true }.apply { start() }
        Thread.sleep(150); assertFalse(done); c.pause(false); t.join(2000); assertTrue(done); assertEquals("x", b.text("/f"))
    }
    @Test fun localFiles() {
        val d = File("build/tmp/local").absoluteFile.apply { deleteRecursively(); mkdirs() }
        val root = "/" + d.path.replace('\\', '/').substringAfter(":/").trimStart('/')
        Guard.extraRoots = listOf(root)
        val r = VPath(LocalFs, root)
        File(d, "in/deep").mkdirs(); File(d, "in/a.txt").writeText("a"); File(d, "in/deep/한글 이름.txt").writeText("b"); File(d, "in/a.txt").setLastModified(1_600_000_000_000)
        for (i in 0 until 1500) File(d, "in/deep/n$i").writeText("$i")
        assertEquals(1501, LocalFs.list((r / "in" / "deep").path).size)
        assertTrue(run(JobKind.COPY, r / "in", r / "out", verify = true).errors.isEmpty()); assertEquals("b", File(d, "out/deep/한글 이름.txt").readText()); assertEquals(1_600_000_000_000, File(d, "out/a.txt").lastModified())
        assertTrue(LocalFs.move((r / "in").path, (r / "IN").path)); assertTrue(d.list()!!.contains("IN"))
        assertTrue(runCatching { LocalFs.move((r / "IN").path, (r / "out").path) }.exceptionOrNull() is Exists)
        assertTrue(run(JobKind.DELETE, r / "IN", null).errors.isEmpty()); assertFalse(File(d, "in").exists())
        d.deleteRecursively(); Guard.extraRoots = emptyList()
    }
}
