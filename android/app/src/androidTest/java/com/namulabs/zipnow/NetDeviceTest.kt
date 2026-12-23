package com.namulabs.zipnow

import android.net.Uri
import android.provider.DocumentsContract
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.namulabs.zipnow.core.*
import com.namulabs.zipnow.net.*
import kotlinx.coroutines.runBlocking
import org.junit.*
import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import org.junit.runner.RunWith
import java.io.File
import java.util.Random

/**
 * 기기 안에서: 클라우드 엔진 실행 · 잠긴 설정 · 문서 제공자(다른 앱의 파일 고르기) · 원격 압축 파일.
 * 클라우드 = 앱 폴더를 가리키는 alias. 서버 = PC 의 시험 서버 (-e sftp 포트 · -e dav 포트 를 줄 때만)
 */
@RunWith(AndroidJUnit4::class)
class NetDeviceTest {
    private val ins = InstrumentationRegistry.getInstrumentation(); private val ctx = ins.targetContext
    private val dir = File(ctx.filesDir, "fakecloud"); private val local = File("/storage/emulated/0/ZipNowNet")
    private val made = ArrayList<Acct>(); private val sites = ArrayList<Site>()
    private val host = object : JobHost { override fun ask(c: Conflict) = throw AssertionError("asked"); override fun trash(p: VPath): Trash? = null }
    private fun run(k: JobKind, s: VPath, d: VPath?, v: Boolean = false) = Transfer(JobSpec("dev", k, listOf(JobItem(s, d)), Policy.OVERWRITE, v), host, Ctl()).run().also { assertEquals(emptyList<String>(), it.errors) }
    private fun rnd(n: Int) = ByteArray(n).also { Random(5).nextBytes(it) }
    @Before fun up() { dir.deleteRecursively(); dir.mkdirs(); local.deleteRecursively(); local.mkdirs(); Trust.auto = { true } }
    @After fun down() { made.forEach { runCatching { Cloud.remove(it) } }; sites.forEach { Sites.remove(it) }; dir.deleteRecursively(); local.deleteRecursively(); Trust.auto = null }
    private fun cloud(type: String, vararg p: Pair<String, String>) = Cloud.create(type, "", p.toMap(), false, null) { f, e -> throw AssertionError("asked ${f.name} $e") }.also { made += it }

    private fun all(root: VPath) {
        val big = rnd(20_000_000); File(local, "큰 것.bin").writeBytes(big); File(local, "큰 것.bin").setLastModified(1_600_000_000_000)
        run(JobKind.COPY, VPath(LocalFs, "$local/큰 것.bin"), root / "큰 것.bin")
        run(JobKind.COPY, root / "큰 것.bin", VPath(LocalFs, "$local/b/받음.bin"), true); assertArrayEquals(big, File(local, "b/받음.bin").readBytes())
        val cr = ctx.contentResolver
        // 다른 앱이 보는 것: 목록 · 중간부터 읽기 · 새로 쓰기 · 이름 · 지우기
        val tree = DocumentsContract.buildTreeDocumentUri(Net.auth, root.key)
        val names = cr.query(DocumentsContract.buildChildDocumentsUriUsingTree(tree, root.key), arrayOf("_display_name"), null, null, null)!!.use { c -> generateSequence { if (c.moveToNext()) c.getString(0) else null }.toList() }
        assertTrue(names.toString(), "큰 것.bin" in names)
        cr.openFileDescriptor(Net.uri(root / "큰 것.bin"), "r")!!.use { p -> assertEquals(big.size.toLong(), p.statSize); java.io.FileInputStream(p.fileDescriptor).use { i -> i.channel.position(15_000_123); val b = ByteArray(5000); java.io.DataInputStream(i).readFully(b); assertArrayEquals(big.copyOfRange(15_000_123, 15_005_123), b) } }
        val u = DocumentsContract.createDocument(cr, DocumentsContract.buildDocumentUriUsingTree(tree, root.key), "text/plain", "메모")!!
        cr.openOutputStream(u, "wt")!!.use { it.write("안녕하세요".toByteArray()) }
        wait { root.fs.list(root.path).any { it.name == "메모.txt" && it.size == 15L } }
        assertEquals("안녕하세요", cr.openInputStream(u)!!.use { it.readBytes().toString(Charsets.UTF_8) })
        val r = DocumentsContract.renameDocument(cr, u, "바꿈.txt")!!; assertNull((root / "메모.txt").stat()); assertTrue(DocumentsContract.deleteDocument(cr, r)); assertNull((root / "바꿈.txt").stat())
        // 원격 폴더에 바로 압축하고, 폴더처럼 열어 보고, 원격 폴더에 바로 풀기
        val zip = createIn(root, "묶음.zip"); val src = File(local, "s").apply { mkdirs() }; File(src, "하나.txt").writeText("1"); File(src, "in/둘.txt").apply { parentFile!!.mkdirs(); writeText("22") }
        runBlocking { compress(ctx, listOf(Pick(Uri.fromFile(src), "s", true, -1)), Fmt.ZIP, 1, null, zip, "묶음.zip", Prog()) }.let { assertTrue(it.title, it.ok) }
        wait { ((root / "묶음.zip").also { (root.fs as? CloudFs)?.reset() }.stat()?.size ?: 0) > 100 }
        val arc = Places.openArc(root / "묶음.zip", null); assertEquals(listOf("s"), arc.list("/").map { it.name }); assertEquals("22", arc.read("/s/in/둘.txt").use { it.readBytes().toString(Charsets.UTF_8) })
        runBlocking { extract(ctx, arc.info, null, destOf(ctx, root), null, "", Prog()) }.let { assertTrue(it.errors.toString(), it.ok) }
        assertEquals("1", (root / "s" / "하나.txt").let { it.fs.read(it.path).use { i -> i.readBytes().toString(Charsets.UTF_8) } })
        run(JobKind.DELETE, root / "s", null); assertNull((root / "s").stat())
        // 원격 폴더를 통째로 압축 (다른 곳에)
        (root / "d").let { it.fs.mkdir(it.path); it.fs.write((it / "x.txt").path, 3, 0).use { o -> o.write("abc".toByteArray()) } }
        val out = File(local, "d.zip"); runBlocking { compress(ctx, listOf(pickOf(root / "d", (root / "d").stat()!!)), Fmt.ZIP, 1, null, Uri.fromFile(out.apply { createNewFile() }), "d.zip", Prog()) }.let { assertTrue(it.title + it.errors, it.ok) }
        java.util.zip.ZipFile(out).use { z -> assertEquals("abc", z.getInputStream(z.getEntry("d/x.txt")).readBytes().toString(Charsets.UTF_8)) }
    }
    private fun wait(f: () -> Boolean) { val end = System.currentTimeMillis() + 20_000; while (!f()) { if (System.currentTimeMillis() > end) fail("timeout"); Thread.sleep(200) } }

    @Test fun engineAndProvider() {
        assumeTrue(Cloud.available)
        val a = cloud("alias", "remote" to dir.path); all(Net.start("cloud:" + a.id))
        val c = cloud("crypt", "remote" to a.id + ":enc", "password" to "비밀 1"); all(Net.start("cloud:" + c.id))
        assertTrue(File(dir, "enc").walkTopDown().none { "큰" in it.name })
        assertTrue(File(ctx.noBackupFilesDir, "cloud/clouds.conf").readText().startsWith("# Encrypted"))
        val roots = ctx.contentResolver.query(DocumentsContract.buildRootsUri(Net.auth), null, null, null, null)!!.use { it.count }; assertTrue("$roots", roots >= 2)
        assertTrue(Cloud.providers().size > 40)
    }
    private fun server(arg: String, proto: String, path: String = "") { val port = InstrumentationRegistry.getArguments().getString(arg); assumeTrue(port != null)
        val s = Site(proto = proto, host = "10.0.2.2", port = port!!.toInt(), user = "u", passEnc = Crypto.encrypt("p w"), path = path); sites += s; Sites.save(s); all(Net.start("net:" + s.id)) }
    @Test fun smb() = server("smb", "smb", "pub")
    @Test fun sftp() = server("sftp", "sftp")
    @Test fun ftp() = server("ftp", "ftp")
    @Test fun dav() = server("dav", "dav")
}
