package com.namulabs.zipnow.core

import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test

class LogicTest {
    private fun e(n: String, t: Long = 1_700_000_000_000, dir: Boolean = false, size: Long = 1) = Ent(n, dir, if (dir) -1 else size, t)
    private fun names(l: List<RenameRow>) = l.map { it.new }

    /** 갑자기 꺼진 뒤: 적어 둔 임시 파일만 지우고, 지금 쓰는 것과 다른 이름은 건드리지 않는다 */
    @Test fun leftoverSweep() {
        val m = MemFs(); val f = java.io.File.createTempFile("left", null); val find = { k: String -> VPath(m, k.substringAfter('|')) }; val a = VPath(m, "/d/.zn-part-zip-1"); val b = VPath(m, "/d/.zn-part-zip-2")
        m.put("/d/.zn-part-zip-1", "x"); m.put("/d/.zn-part-zip-2", "y"); m.put("/d/keep.txt", "k")
        Leftover.init(f); Leftover.begin(a); Leftover.begin(VPath(m, "/d/keep.txt"))
        Leftover.init(f); Leftover.begin(b); Leftover.sweep(find)                 // 다시 켬
        assertNull(a.stat()); assertNotNull(b.stat()); assertEquals("k", m.text("/d/keep.txt"))
        Leftover.end(b); assertFalse(f.exists())
    }
    @Test fun oneThing() { assertEquals("1 folder · 1 file", one("1 folders · 1 files")); assertEquals("11 files, 1,1 files, 21 items", one("11 files, 1,1 files, 21 items")); assertEquals("Made 1 part", one("Made 1 parts")) }
    @Test fun renamePatterns() {
        val l = listOf(e("IMG_0012.JPG"), e("사진 a.tar.gz"), e("폴더", dir = true))
        assertEquals(listOf("trip-008.JPG", "trip-010.tar.gz", "trip-012"), names(MultiRename.preview(l, RenameRule("trip-[C]", start = 8, step = 2, digits = 3), "p", emptySet())))
        assertEquals(listOf("0012_p.jpg", "진 a_p.jpg", "더_p"), names(MultiRename.preview(l, RenameRule("[N5-]_[P]", ext = "jpg"), "p", emptySet())).let { listOf(it[0], "진 a_p.jpg", "더_p") })
        assertEquals("img_0012.JPG", MultiRename.preview(l, RenameRule(case = RenameRule.Case.LOWER), "p", emptySet())[0].new)
        assertEquals("12-IMG.JPG", MultiRename.preview(l, RenameRule(find = """(\w+)_0*(\d+)""", replace = "$2-$1", regex = true), "p", emptySet())[0].new)
        assertEquals("IMG-0012.JPG", MultiRename.preview(l, RenameRule(find = "_", replace = "-"), "p", emptySet())[0].new)
        assertTrue(Regex("""\d{8}-\d{6}\.JPG""").matches(MultiRename.preview(l, RenameRule("[YMD]-[hms]"), "p", emptySet())[0].new))
    }
    @Test fun renameClashes() {
        val l = listOf(e("a.txt"), e("b.txt"))
        assertTrue(MultiRename.preview(l, RenameRule("same"), "p", emptySet()).all { it.error != null })
        assertNotNull(MultiRename.preview(l, RenameRule("[N]x"), "p", setOf("ax.txt"))[0].error); assertNotNull(MultiRename.preview(l, RenameRule("a/b"), "p", emptySet())[0].error)
        assertNotNull(MultiRename.badRegex(RenameRule(find = "(", regex = true)))
    }
    @Test fun renameSwapAndUndo() {
        val f = MemFs(); f.put("/a", "A"); f.put("/b", "B"); f.put("/c", "C"); val d = VPath(f, "/")
        val undo = MultiRename.apply(d, listOf("a" to "b", "b" to "c", "c" to "a"))
        assertEquals("A", f.text("/b")); assertEquals("B", f.text("/c")); assertEquals("C", f.text("/a")); assertEquals(3, f.files().size)
        MultiRename.apply(d, undo); assertEquals("A", f.text("/a")); assertEquals("C", f.text("/c"))
        MultiRename.apply(d, listOf("a" to "A")); assertEquals("A", f.stat("/a")!!.name)
        // 도중에 막히면 처음으로
        f.put("/z", "Z"); runCatching { MultiRename.apply(d, listOf("a" to "q", "b" to "z")) }; assertEquals("A", f.text("/a")); assertEquals("B", f.text("/b"))
    }

    @Test fun compareAndSync() {
        val l = MemFs("saf:l"); val r = MemFs("saf:r")
        l.put("/same", "1"); r.put("/same", "1", 1_001_500)
        l.put("/new", "22", 9_000_000); r.put("/new", "1")
        l.put("/old", "1"); r.put("/old", "22", 9_000_000)
        l.put("/diff", "123"); r.put("/diff", "12")
        l.put("/d/only", "x"); r.put("/d/right", "y"); l.put("/dirL/f", "z"); r.mkdirs("/dirR")
        l.put("/hash", "aa"); r.put("/hash", "bb")
        val rows = Compare.run(VPath(l, "/"), VPath(r, "/"), Ctl()); fun st(x: List<DiffRow>, n: String) = x.first { it.rel == n }.state
        assertEquals(DiffRow.State.SAME, st(rows, "same")); assertEquals(DiffRow.State.LEFT_NEWER, st(rows, "new")); assertEquals(DiffRow.State.RIGHT_NEWER, st(rows, "old")); assertEquals(DiffRow.State.DIFFERENT, st(rows, "diff"))
        assertEquals(DiffRow.State.LEFT_ONLY, st(rows, "d/only")); assertEquals(DiffRow.State.RIGHT_ONLY, st(rows, "d/right")); assertEquals(DiffRow.State.LEFT_ONLY, st(rows, "dirL")); assertEquals(DiffRow.State.SAME, st(rows, "hash"))
        assertEquals(DiffRow.State.DIFFERENT, st(Compare.run(VPath(l, "/"), VPath(r, "/"), Ctl(), byContent = true), "hash"))
        fun sync(m: SyncMode, mirror: Boolean) {
            val (c, d) = Compare.jobs(VPath(l, "/"), VPath(r, "/"), rows.map { it to Compare.plan(it, m, mirror) })
            assertTrue(Transfer(JobSpec("s", JobKind.COPY, c), Host(), Ctl()).run().errors.isEmpty()); if (d.isNotEmpty()) assertTrue(Transfer(JobSpec("s2", JobKind.TRASH, d), Host(), Ctl()).run().errors.isEmpty())
        }
        sync(SyncMode.BOTH, false)
        assertEquals("22", r.text("/new")); assertEquals("22", l.text("/old")); assertEquals("x", r.text("/d/only")); assertEquals("y", l.text("/d/right")); assertEquals("z", r.text("/dirl/f")); assertEquals("123", l.text("/diff")); assertEquals("12", r.text("/diff"))
        r.put("/extra", "e")
        val rows2 = Compare.run(VPath(l, "/"), VPath(r, "/"), Ctl())
        val (c, d) = Compare.jobs(VPath(l, "/"), VPath(r, "/"), rows2.map { it to Compare.plan(it, SyncMode.TO_RIGHT, true) }); assertEquals(listOf("/diff"), c.map { it.src.path }); assertEquals(listOf("/extra"), d.map { it.src.path })
        assertTrue(rows2.map { Compare.plan(it, SyncMode.TO_RIGHT, false) }.none { it == SyncAct.DEL_RIGHT })
    }

    @Test fun duplicates() {
        val f = MemFs(); val big = "x".repeat(300_000)
        f.put("/a/1", big, 5); f.put("/b/c/2", big, 3); f.put("/3", big, 9); f.put("/4", big.dropLast(1) + "y", 1); f.put("/5", big.substring(0, 150_000) + "z" + big.substring(150_001), 1); f.put("/s1", "tiny"); f.put("/s2", "tiny"); f.put("/s3", "tinY")
        val tree = Scanner.scan(VPath(f, "/"), Ctl()); val all = ArrayList<Hit>(); Scanner.each(tree) { d, x -> all += Hit(Paths2.join(d.path, x.name), x.size, x.time) }
        val g = Dupes.find(all, { f.read(it) }, Ctl())
        assertEquals(2, g.size); assertEquals(setOf("/a/1", "/b/c/2", "/3"), g[0].files.map { it.path }.toSet()); assertEquals(600_000L, g[0].waste)
        assertEquals("/b/c/2", Dupes.keeper(g[0], Keep.OLDEST).path); assertEquals("/3", Dupes.keeper(g[0], Keep.NEWEST).path); assertEquals("/3", Dupes.keeper(g[0], Keep.SHORTEST).path); assertEquals("/a/1", Dupes.keeper(g[0], Keep.FOLDER, "/a").path)
        for (k in Keep.entries) { val s = Dupes.autoSelect(g, k, "/a"); assertTrue(Dupes.wholeGroups(g, s).isEmpty()); assertEquals(3, s.size) }
        assertEquals(1, Dupes.wholeGroups(g, setOf("/s1", "/s2")).size)
    }
    @Test fun similarPhotos() { val h = listOf(0b1011L, 0b1111L, -2L, 0L, 0L).mapIndexed { i, x -> Hit("/$i", 10L + i, 0) to x }; val g = Dupes.similar(h, 4); assertEquals(1, g.size); assertEquals(setOf("/0", "/1"), g[0].files.map { it.path }.toSet()) }

    @Test fun scanFindsThings() {
        val f = MemFs("saf:q"); val now = 1_800_000_000_000; val old = now - 400L * 86400_000
        f.put("/DCIM/.thumbnails/1", "t", now); f.put("/App/cache/x/y", "ccc", now); f.put("/Download/a.apk", "apk", old); f.put("/Download/b.apk", "apk", old); f.put("/Download/movie.mp4", "m".repeat(900), old); f.put("/Download/n.part", "p", old); f.put("/Download/n2.part", "p", now); f.put("/x.log", "l", old)
        f.mkdirs("/Pictures"); f.mkdirs("/E/e1/e2"); f.mkdirs("/F/.nomedia_dir"); f.mkdirs("/Android/data/com.x/cache"); f.put("/Android/data/com.x/cache/z", "zz", old); f.put("/.zipnow-trash/1/f", "trash", old)
        val ok = { p: String -> Guard.cleanable(VPath(f, p), listOf("/App")) }
        val t = Scanner.scan(VPath(f, "/"), Ctl()); assertEquals(8, t.count)
        assertEquals(listOf("/E"), Scanner.empty(t, ok).map { it.path })
        val j = Junk.find(t, now, ok) { if (it.endsWith("a.apk")) Junk.Apk.INSTALLED else Junk.Apk.NOT }.associate { c -> c.id to c.items.map { it.path } }
        assertEquals(mapOf("thumbs" to listOf("/DCIM/.thumbnails"), "temp" to listOf("/Download/n.part"), "apk" to listOf("/Download/a.apk"), "apkold" to listOf("/Download/b.apk"), "log" to listOf("/x.log")), j)
        assertEquals(listOf("/App/cache"), Junk.find(t, now).first { it.id == "cache" }.items.map { it.path })
        assertEquals("/Download/movie.mp4", Scanner.large(t, 100).single().path); assertEquals(2, Scanner.large(t, 0, 2).size)
        assertTrue("/Download/movie.mp4" in Scanner.unused(t, now - 365L * 86400_000, 100).map { it.path })
    }

    @Test fun search() {
        val f = MemFs(); f.put("/a/IMG_1.jpg", "x"); f.put("/a/b/note.txt", "Hello 안녕"); f.put("/k.txt", ""); f.m["/k.txt"]!!.data = "옛 한글 문서".toByteArray(TextFile.CP949); f.put("/.h/note2.txt", "hello"); f.put("/big.bin", "0".repeat(200_000) + "needle")
        fun q(x: Query): List<String> { val o = ArrayList<String>(); Finder.run(VPath(f, "/"), x, Ctl()) { p, _ -> o += p.path }; return o.sorted() }
        assertEquals(listOf("/a/IMG_1.jpg"), q(Query("img*.JPG"))); assertEquals(listOf("/a/b/note.txt", "/k.txt"), q(Query("*.txt;*.md"))); assertEquals(listOf("/a/b/note.txt"), q(Query("note"))); assertEquals(2, q(Query("note", hidden = true)).size)
        assertEquals(listOf("/a/IMG_1.jpg"), q(Query("""^IMG_\d""", regex = true))); assertEquals(listOf("/a/b/note.txt"), q(Query(text = "HELLO"))); assertEquals(emptyList<String>(), q(Query(text = "HELLO", matchCase = true)))
        assertEquals(listOf("/a/b/note.txt"), q(Query(text = "안녕"))); assertEquals(listOf("/k.txt"), q(Query(text = "한글"))); assertEquals(listOf("/big.bin"), q(Query(text = "Needle"))); assertEquals(listOf("/big.bin"), q(Query(minSize = 1000))); assertEquals(listOf("/a/IMG_1.jpg"), q(Query(kinds = setOf(Kind.IMAGE))))
        assertNotNull(NameMatch.error("[", true)); assertNull(NameMatch.error("[", false))
    }
    @Test fun splitJoin() {
        val f = MemFs(); val s = (0 until 2500).joinToString("") { (it % 10).toString() }; f.put("/v.mp4", s); f.mkdirs("/o")
        val p = Split.split(VPath(f, "/v.mp4"), VPath(f, "/o"), 1000, Ctl()); assertEquals(4, p.size); assertEquals(500, f.text("/o/v.mp4.003")!!.length)
        assertTrue(Split.join(VPath(f, "/o/v.mp4.001"), VPath(f, "/o/v.mp4"), Ctl())); assertEquals(s, f.text("/o/v.mp4"))
        f.delete("/o/v.mp4"); f.m["/o/v.mp4.002"]!!.data[5] = 'x'.code.toByte(); assertTrue(runCatching { Split.join(VPath(f, "/o/v.mp4.001"), VPath(f, "/o/v.mp4"), Ctl()) }.isFailure); assertNull(f.stat("/o/v.mp4"))
        f.delete("/o/v.mp4.003"); assertTrue(runCatching { Split.join(VPath(f, "/o/v.mp4.001"), VPath(f, "/o/v.mp4"), Ctl()) }.exceptionOrNull()!!.message!!.contains("조각"))
        assertTrue(runCatching { Split.split(VPath(f, "/v.mp4"), VPath(f, "/o"), 1, Ctl()) }.isFailure)
    }
    @Test fun sums() { val r = Sums.of("123456789".byteInputStream(), Sums.ALL, Ctl()); assertEquals("cbf43926", r["CRC32"]); assertEquals("25f9e794323b453885f5181f1b624d0b", r["MD5"]); assertEquals("15e2b0d3c33891ebb0f1ef609ec419420c20e320ce94c65fbc8c3312448eb225", r["SHA-256"]) }
    @Test fun textKinds() {
        assertEquals(Charsets.UTF_8, TextFile.detect("가나".toByteArray()).charset); assertEquals(TextFile.CP949, TextFile.detect("가나다".toByteArray(TextFile.CP949)).charset)
        assertEquals(3, TextFile.detect(byteArrayOf(-17, -69, -65, 65)).bom); assertTrue(TextFile.detect("a\r\nb".toByteArray()).crlf); assertTrue(TextFile.detect(byteArrayOf(1, 0, 2)).binary)
        assertEquals(Charsets.UTF_8, TextFile.detect("가나".toByteArray().copyOf(5), whole = false).charset)
    }
    @Test fun names() {
        assertEquals(listOf("a1", "a2", "a10", "a10b", "b"), listOf("b", "a10b", "a10", "a2", "a1").sortedWith(Natural)); assertEquals("a (2).tar.gz", Paths2.unique("a.tar.gz") { it == "a.tar.gz" }); assertEquals("v1.2 (3).txt", Paths2.unique("v1.2.txt") { it != "v1.2 (3).txt" }); assertEquals(".nomedia (2)", Paths2.unique(".nomedia") { it == ".nomedia" })
        assertNotNull(Paths2.badName("a:b")); assertNotNull(Paths2.badName("가".repeat(90))); assertNull(Paths2.badName("한글 이름.txt")); assertTrue(runCatching { VPath(MemFs(), "/a/../b") }.isFailure); assertEquals("/a/b", VPath(MemFs(), "a//b/").path)
    }
    @Test fun treemap() {
        val s = listOf(60L, 0, 30, 10); val b = Treemap.layout(s, 200f, 100f); assertEquals(3, b.size); assertEquals(20000f, b.sumOf { (it.w * it.h).toDouble() }.toFloat(), 1f)
        b.forEach { assertTrue(it.x >= -0.01f && it.y >= -0.01f && it.x + it.w <= 200.01f && it.y + it.h <= 100.01f) }; assertEquals(12000f, b.first { it.index == 0 }.let { it.w * it.h }, 1f)
    }
    @Test fun updates() {
        fun rel(v: String, pre: Boolean) = """{"tag_name":"v$v","prerelease":$pre,"body":"ko\n---\nen","assets":[{"name":"PackRat-$v.apk","size":5,"browser_download_url":"https://x/$v"},{"name":"PackRat-$v-Setup.exe","size":1}]}"""
        val a = JSONArray("[${rel("1.9.0", true)},${rel("1.8.0", false)}]")
        assertEquals("1.8.0", UpdateCore.best(a, false)!!.version); assertEquals("1.9.0", UpdateCore.best(a, true)!!.version); assertTrue(UpdateCore.best(a, true)!!.beta)
        val site = """{"generated":1000,"repos":{"PackRat":$a}}"""; assertEquals("1.8.0", UpdateCore.fromSite(site, 1_000_000, false)!!.version); assertNull(UpdateCore.fromSite(site, 100_000_000_000, false))
        assertTrue(UpdateCore.newer("1.10.0", "1.9.9")); assertEquals("en", UpdateCore.notes("ko\n---\nen", false))
    }

    @Test fun updateBesidesPc() {   // PC 판과 한 릴리스에 실린 APK: 버전은 APK 이름에서
        val l = org.json.JSONArray("""[{"tag_name":"v1.10.0","body":"ko pc\n## Android 1.9.1\nko phone\n---\nen pc\n## Android 1.9.1\nen phone\n## Other\nx","assets":[{"name":"PackRat-1.10.0-Setup.exe","browser_download_url":"u0"},{"name":"PackRat-1.9.1.apk","browser_download_url":"u1","size":5,"digest":"sha256:AB"}]},
            {"tag_name":"v1.8.0-mobile-1.9.0-beta","prerelease":true,"assets":[{"name":"PackRat-1.9.0.apk","browser_download_url":"u2"}]},{"tag_name":"v1.11.0","assets":[{"name":"PackRat-1.11.0-Setup.exe","browser_download_url":"u3"}]}]""")
        val r = UpdateCore.best(l, false)!!; assertEquals("1.9.1", r.version); assertEquals("u1", r.url); assertEquals("v1.10.0", r.tag); assertEquals("ab", r.sha256)
        assertEquals("ko phone", UpdateCore.notes(r.notes, true)); assertEquals("en phone", UpdateCore.notes(r.notes, false)); assertEquals("ko", UpdateCore.notes("ko\n---\nen", true))
    }
    @Test fun newestApkInOneRelease() {
        val a = org.json.JSONArray(listOf("PackRat-1.10.0.apk", "PackRat-1.10.1.apk", "PackRat-1.9.9.apk", "ZipNow-1.12.0.apk").map { org.json.JSONObject().put("name", it).put("browser_download_url", it) })
        assertEquals("1.10.1", UpdateCore.release(org.json.JSONObject().put("tag_name", "v1.11.3").put("assets", a))!!.version)
    }
}
