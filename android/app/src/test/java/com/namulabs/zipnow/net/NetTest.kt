package com.namulabs.zipnow.net

import com.namulabs.zipnow.core.*
import org.json.JSONObject
import org.junit.*
import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.net.SocketException
import java.nio.ByteBuffer
import java.util.Random
import java.util.concurrent.ConcurrentHashMap

/** 끊어지는 서버 흉내. cut = 이만큼 주고받을 때마다 연결이 끊긴다 */
private class Shaky(val files: ConcurrentHashMap<String, ByteArray>, val cut: () -> Long, val resume: Boolean = true, val refuse: Boolean = false) : Remote {
    override val home = "/"; override var alive = true; override val canResumeUpload = resume
    private var left = cut()
    private fun use(n: Int) { left -= n; if (left < 0) { alive = false; throw SocketException("Connection reset") } }
    private fun dirs() = files.keys.filter { it.endsWith("/") }
    override fun list(path: String): List<RItem> { use(1); val d = path.trimEnd('/') + "/"; return files.keys.filter { it.startsWith(d) && it != d && it.drop(d.length).trimEnd('/').none { c -> c == '/' } }.map { RItem(it.drop(d.length).trimEnd('/'), it.endsWith("/"), files[it]!!.size.toLong(), 1_000_000) } }
    override fun stat(path: String): RItem? { use(1); val f = files[path]; return if (f != null) RItem(RPath.name(path), false, f.size.toLong(), 1_000_000) else if ("$path/" in dirs()) RItem(RPath.name(path), true, 0, 1) else null }
    override fun download(path: String, dst: OutputStream, offset: Long, p: Progress) { val f = files[path] ?: throw Remotes.notFound(); var i = offset.toInt(); while (i < f.size) { val n = minOf(65536, f.size - i); use(n); dst.write(f, i, n); i += n; if (!p.add(n.toLong())) throw Cancelled() } }
    override fun upload(src: InputStream, path: String, offset: Long, total: Long, mtime: Long, p: Progress) {
        if (offset > 0 && refuse) throw java.io.IOException("Illegal seek")
        if (offset > 0) { var l = offset; while (l > 0) l -= src.skip(l) }
        val b = ByteArray(65536); files[path] = files[path]?.copyOf(offset.toInt()) ?: ByteArray(0)
        while (true) { val n = src.read(b); if (n < 0) break; use(n); files[path] = files[path]!! + b.copyOf(n) }
    }
    override fun mkdir(path: String) { files["$path/"] = ByteArray(0) }
    override fun delete(path: String, isDir: Boolean) { if (isDir) files.keys.removeAll { it.startsWith("$path/") } else files.remove(path) }
    override fun rename(from: String, to: String) { use(1); files[to] = files.remove(from) ?: throw Remotes.notFound() }
    override fun close() { alive = false }
}

class NetTest {
    private val root = File("build/nettest/" + System.nanoTime()).absoluteFile
    private fun lp(f: File) = f.path.replace('\\', '/').substringAfter(':')      // 같은 드라이브의 경로로
    private fun rnd(n: Int, seed: Long = 7) = ByteArray(n).also { Random(seed).nextBytes(it) }
    private val host = object : JobHost { override fun ask(c: Conflict) = Answer(Policy.OVERWRITE, true); override fun trash(p: VPath): Trash? = null }
    private fun copy(a: VPath, b: VPath, kind: JobKind = JobKind.COPY, verify: Boolean = false) = Transfer(JobSpec("t1", kind, listOf(JobItem(a, b)), Policy.OVERWRITE, verify), host, Ctl()).run()

    @Before fun up() { root.mkdirs(); Guard.extraRoots = listOf(lp(root)); Transfer.waitScale = 1; Say.ko = { false }; Trust.auto = { true }; Crypto.open = { it } }
    @After fun down() { Transfer.waitScale = 100; Guard.extraRoots = emptyList(); Say.ko = { true }; root.deleteRecursively() }

    @Test fun pipeAndJump() {
        val d = rnd(3_000_000); val p = Pipe(10_000)
        Thread { p.put(d, 0, d.size); p.end() }.start()
        assertArrayEquals(d, p.reader().readBytes())
        var opens = 0
        val j = JumpReader(d.size.toLong()) { f -> opens++; d.inputStream().apply { skip(f) } }
        val r = Random(3); repeat(200) { val at = r.nextInt(d.size - 5000); val b = ByteBuffer.allocate(1 + r.nextInt(4999)); j.position(at.toLong()); while (b.hasRemaining()) j.read(b); assertArrayEquals(d.copyOfRange(at, at + b.capacity()), b.array()) }
        opens = 0; j.position(0); val all = java.nio.channels.Channels.newInputStream(j).readBytes(); assertArrayEquals(d, all); assertTrue("$opens", opens <= 4)
    }

    /** 자꾸 끊겨도 받기 · 올리기가 이어지고 내용이 같다 */
    @Test fun resumesAfterCuts() {
        val big = rnd(9_000_000); val files = ConcurrentHashMap<String, ByteArray>().apply { put("/a.bin", big); put("/d/", ByteArray(0)) }
        val fs = RemoteFs("net:x", { root }, { false }) { Shaky(files, { 2_500_000 }) }
        val down = VPath(LocalFs, lp(File(root, "a.bin")))
        copy(VPath(fs, "/a.bin"), down).let { assertEquals(it.errors.toString(), 1, it.files) }
        assertArrayEquals(big, File(root, "a.bin").readBytes())
        copy(down, VPath(fs, "/d/b.bin"), verify = false).let { assertEquals(it.errors.toString(), 1, it.files) }
        assertArrayEquals(big, files["/d/b.bin"]); assertTrue(files.keys.none { Guard.PART in it })
        // 있는 파일 위에 옮기기: 원본은 끝난 뒤에만 사라진다
        copy(down, VPath(fs, "/a.bin"), JobKind.MOVE).let { assertEquals(it.errors.toString(), 1, it.files) }
        assertFalse(File(root, "a.bin").exists()); assertArrayEquals(big, files["/a.bin"])
    }
    /** 이어 쓰기를 못 하는 서버: 끊긴 뒤 처음부터 다시 올린다 */
    @Test fun startsOverWhenAppendFails() {
        val big = rnd(6_000_000); val files = ConcurrentHashMap<String, ByteArray>().apply { put("/d/", ByteArray(0)) }; val n = java.util.concurrent.atomic.AtomicInteger()
        val fs = RemoteFs("net:x", { root }, { false }) { val k = n.incrementAndGet(); Shaky(files, { if (k == 1) 2_500_000L else 50_000_000L }, refuse = true) }
        File(root, "a.bin").writeBytes(big)
        copy(VPath(LocalFs, lp(File(root, "a.bin"))), VPath(fs, "/d/b.bin")).let { assertEquals(it.errors.toString(), 1, it.files) }
        assertArrayEquals(big, files["/d/b.bin"]); assertTrue(n.get() > 1); assertTrue(files.keys.none { Guard.PART in it })
    }
    /** 앱이 꺼졌다 켜진 뒤: 쓰다 만 것이 맞으면 거기서부터, 원본이 달라졌으면 처음부터 */
    @Test fun resumesAfterRestart() {
        val big = rnd(6_000_000); val files = ConcurrentHashMap<String, ByteArray>().apply { put("/a.bin", big) }
        var got = 0L
        val fs = RemoteFs("net:x", { root }, { false }) { object : Remote by Shaky(files, { Long.MAX_VALUE }) { override fun download(path: String, dst: OutputStream, offset: Long, p: Progress) { got += big.size - offset; Shaky(files, { Long.MAX_VALUE }).download(path, dst, offset, p) } } }
        val dst = VPath(LocalFs, lp(File(root, "a.bin"))); val e = fs.stat("/a.bin")!!
        val part = File(root, Transfer.netPart("t1", dst, e)); part.writeBytes(big.copyOf(5_000_000))
        val spec = JobSpec("t1", JobKind.COPY, listOf(JobItem(VPath(fs, "/a.bin"), dst)), resumed = true)
        assertEquals(1, Transfer(spec, host, Ctl()).run().files); assertArrayEquals(big, File(root, "a.bin").readBytes())
        assertTrue("$got", got < 3_000_000)
        File(root, "a.bin").delete(); part.writeBytes(rnd(5_000_000, 99))
        assertEquals(1, Transfer(spec, host, Ctl()).run().files); assertArrayEquals(big, File(root, "a.bin").readBytes())
    }
    @Test fun readOnlyAndMissing() {
        val files = ConcurrentHashMap<String, ByteArray>().apply { put("/a", ByteArray(3)) }
        val fs = RemoteFs("net:x", { root }, { true }) { Shaky(files, { Long.MAX_VALUE }) }
        listOf({ fs.delete("/a") }, { fs.mkdir("/b") }, { fs.move("/a", "/b"); Unit }, { fs.write("/c").close() }).forEach { f -> assertThrows(IOException::class.java) { f() } }
        assertEquals(1, files.size); assertNull(fs.stat("/zz"))
        assertThrows(IOException::class.java) { fs.read("/zz").readBytes() }
    }
    @Test fun pasteAddress() {
        val s = NetUi.parse("sftp://me@10.0.0.2:2222/home/me", Site())!!; assertEquals(listOf("sftp", "me", "10.0.0.2", 2222, "home/me"), listOf(s.proto, s.user, s.host, s.port, s.path))
        assertEquals("smb/nas/Public/Photos", NetUi.parse("\\\\nas\\Public\\Photos", Site())!!.run { "$proto/$host/$path" })
        assertEquals("davs", NetUi.parse("https://c.example.com/remote.php/dav/files/me/", Site())!!.proto)
    }
    @Test fun errorsHideSecrets() {
        val m = RcEngine.error("Get \"https://x.y/z?access_token=abc\": bad token ya29.A0ARrdaM9sdkfjhsdkfjhsdkfjhsdkfjhsdkfjh", 500).message!!
        assertFalse(m, "abc" in m || "A0ARr" in m)
        assertTrue(RcEngine.error("dial tcp: lookup www.googleapis.com: no such host", 500) is Lost)
    }

    /* ── 진짜 엔진 · 진짜 서버 (127.0.0.1). PC 의 rclone 이 있을 때만: 환경 변수 ZN_RCLONE ── */
    private val exe get() = System.getenv("ZN_RCLONE")?.let { File(it) }?.takeIf { it.exists() }
    private fun port() = ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { it.localPort }

    private fun serve(kind: String, f: (Int) -> Unit) {
        assumeTrue(exe != null); val dir = File(root, "srv").apply { mkdirs() }; val port = port()
        val p = ProcessBuilder(exe!!.path, "serve", kind, dir.path, "--addr", "127.0.0.1:$port", "--user", "u", "--pass", "p w", "--config", File(root, "none").path, "--vfs-cache-mode", "writes", "--cache-dir", File(root, "vc").path, "--vfs-write-back", "0s", "--dir-cache-time", "0s").redirectErrorStream(true).redirectOutput(File(root, "srv.log")).start()
        try { for (i in 0..600) { if (runCatching { java.net.Socket("127.0.0.1", port).close() }.isSuccess) break; Thread.sleep(100) }; f(port) } finally { p.destroy(); p.waitFor() }
    }
    private fun roundTrip(fs: Fs) {
        val big = rnd(7_000_000); val src = File(root, "큰 파일.bin").apply { writeBytes(big); setLastModified(1_600_000_000_000) }
        fs.mkdir("/폴더 하나"); assertTrue(fs.stat("/폴더 하나")!!.dir)
        val up = VPath(fs, "/폴더 하나/큰 #파일 100%.bin")
        copy(VPath(LocalFs, lp(src)), up).let { assertEquals(it.errors.toString(), 1, it.files) }
        assertEquals(listOf("큰 #파일 100%.bin"), fs.list("/폴더 하나").map { it.name }); assertEquals(big.size.toLong(), fs.stat(up.path)!!.size)
        val ch = fs.seek(up.path)!!; ch.position(6_500_000); val b = ByteBuffer.allocate(1000); while (b.hasRemaining()) ch.read(b); ch.close(); assertArrayEquals(big.copyOfRange(6_500_000, 6_501_000), b.array())
        fs.write("/작은.txt").use { it.write("안녕".toByteArray()) }; assertEquals("안녕", fs.read("/작은.txt").use { it.readBytes().toString(Charsets.UTF_8) })
        assertThrows(Exists::class.java) { fs.move("/작은.txt", up.path) }
        assertTrue(fs.move("/작은.txt", "/폴더 하나/이름.txt")); assertNull(fs.stat("/작은.txt"))
        assertTrue(fs.move("/폴더 하나", "/옮긴 폴더")); assertEquals(2, fs.list("/옮긴 폴더").size)
        copy(VPath(fs, "/옮긴 폴더"), VPath(LocalFs, lp(File(root, "받은 것"))), verify = true).let { assertEquals(it.errors.toString(), 2, it.files) }
        assertArrayEquals(big, File(root, "받은 것/큰 #파일 100%.bin").readBytes())
        assertThrows(IOException::class.java) { fs.delete("/옮긴 폴더") }
        val r = Transfer(JobSpec("d", JobKind.DELETE, listOf(JobItem(VPath(fs, "/옮긴 폴더"), null))), host, Ctl()).run(); assertTrue(r.errors.toString(), r.errors.isEmpty())
        assertTrue(fs.list("/").none { it.name == "옮긴 폴더" })
    }
    /** ZN_SMB = 공유 pub 가 있는 시험용 SMB 서버의 포트 (smbtest, u / p w) */
    @Test fun smb() { val port = System.getenv("ZN_SMB")?.toIntOrNull(); assumeTrue(port != null); roundTrip(RemoteFs("net:t", { root }, { false }) { Remotes.connect(Site(proto = "smb", host = "127.0.0.1", port = port!!, user = "u", passEnc = "p w", path = "pub")) }) }
    private fun server(proto: String, port: Int) = RemoteFs("net:t", { root }, { false }) { Remotes.connect(Site(proto = proto, host = "127.0.0.1", port = port, user = "u", passEnc = "p w")) }
    @Test fun sftp() = serve("sftp") { roundTrip(server("sftp", it)) }
    @Test fun ftp() = serve("ftp") { roundTrip(server("ftp", it)) }
    @Test fun webdav() = serve("webdav") { port -> roundTrip(server("dav", port)); assertThrows(IOException::class.java) { Remotes.connect(Site(proto = "dav", host = "127.0.0.1", port = port, user = "u", passEnc = "bad")) } }

    private fun engine(f: (RcEngine) -> Unit) { assumeTrue(exe != null); val e = RcEngine(exe!!, File(root, "eng"), File(root, "etmp"), { "lock-1" }) { println("log: $it") }; try { f(e) } finally { e.stop(); Thread.sleep(300) } }
    private fun make(e: RcEngine, name: String, type: String, vararg p: Pair<String, String>) = e.call("config/create", JSONObject().put("name", name).put("type", type).put("parameters", JSONObject(p.toMap())).put("opt", JSONObject().put("nonInteractive", true).put("obscure", true)))
    @Test fun cloudEngine() = engine { e ->
        val dir = File(root, "cloud").apply { mkdirs() }
        make(e, "c1", "alias", "remote" to dir.path); make(e, "c2", "crypt", "remote" to "c1:enc", "password" to "비밀")
        roundTrip(CloudFs("cloud:c1", "c1", { root }, { false }) { e })
        roundTrip(CloudFs("cloud:c2", "c2", { root }, { false }) { e })
        // 설정은 늘 잠겨 있고, 껐다 켜도 열린다
        assertTrue(e.conf.readText().startsWith("# Encrypted rclone")); e.stop(); Thread.sleep(300)
        assertEquals(2, e.call("config/listremotes").getJSONArray("remotes").length())
        assertTrue(File(dir, "enc").walkTopDown().none { "파일" in it.name })
        // 큰 것을 흘려 올리다 그만두면 아무것도 남지 않는다
        val fs = CloudFs("cloud:c1", "c1", { root }, { false }) { e }; val n = 70L shl 20
        fs.write("/s.bin", n, 0).use { it.write(ByteArray(1 shl 20)) }; Thread.sleep(500); assertFalse(File(dir, "s.bin").exists())
        fs.write("/s.bin", n, 0).use { o -> val b = ByteArray(1 shl 20); repeat(70) { o.write(b) } }; assertEquals(n, File(dir, "s.bin").length())
        val ro = CloudFs("cloud:c1", "c1", { root }, { true }) { e }; assertThrows(IOException::class.java) { ro.delete("/s.bin") }; assertTrue(File(dir, "s.bin").exists())
    }
    /** 가짜 로그인 사이트로 브라우저 로그인 흐름을 끝까지 */
    @Test fun login() = engine { e ->
        val srv = ServerSocket(0, 5, InetAddress.getLoopbackAddress()); var id = ""
        Thread { runCatching { while (true) srv.accept().use { c ->
            val r = c.getInputStream().bufferedReader(); val line = r.readLine() ?: return@use; var len = 0
            while (true) { val h = r.readLine() ?: break; if (h.isEmpty()) break; if (h.startsWith("Content-Length:", true)) len = h.substringAfter(':').trim().toInt() }
            repeat(len) { r.read() }
            val out = if (line.startsWith("GET /auth")) { val q = line.split(' ')[1].substringAfter('?').split('&').associate { it.substringBefore('=') to java.net.URLDecoder.decode(it.substringAfter('='), "UTF-8") }; id = q["client_id"]!!; "HTTP/1.1 302 Found\r\nLocation: ${q["redirect_uri"]}?code=C0DE&state=${q["state"]}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n" }
                else { val b = """{"access_token":"AT","token_type":"Bearer","refresh_token":"RT","expires_in":3600}"""; "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: ${b.length}\r\nConnection: close\r\n\r\n$b" }
            c.getOutputStream().apply { write(out.toByteArray()); flush() }
        } } }.apply { isDaemon = true }.start()
        val base = "http://127.0.0.1:${srv.localPort}"
        try {
            val l = e.Login("dropbox", "MY-ID", "MY-SECRET", mapOf("auth_url" to "$base/auth", "token_url" to "$base/token"))
            try { java.net.URL(l.url.get(60, java.util.concurrent.TimeUnit.SECONDS)).openStream().use { it.readBytes() }
            val t = JSONObject(l.token.get(60, java.util.concurrent.TimeUnit.SECONDS)); assertEquals("AT", t.getString("access_token")); assertEquals("RT", t.getString("refresh_token")); assertEquals("MY-ID", id) } finally { l.cancel() }
        } finally { srv.close() }
    }
}
