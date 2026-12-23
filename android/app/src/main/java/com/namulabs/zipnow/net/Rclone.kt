// 클라우드 엔진(rclone)과 이야기하기: 앱 전용 프로세스 하나를 127.0.0.1 의 임의 포트 · 임의 암호로 띄우고 rc API 로 부른다.
// Android 를 쓰지 않아 PC 의 rclone 으로도 시험할 수 있다
package com.namulabs.zipnow.net

import com.namulabs.zipnow.core.*
import okhttp3.Credentials
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody
import okhttp3.RequestBody.Companion.toRequestBody
import okio.BufferedSink
import org.json.JSONObject
import java.io.File
import java.io.FileNotFoundException
import java.io.FilterInputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.URLEncoder
import java.nio.channels.SeekableByteChannel
import java.security.SecureRandom
import java.time.OffsetDateTime
import java.util.concurrent.CompletableFuture
import java.util.concurrent.ExecutionException
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import java.util.concurrent.atomic.AtomicInteger

/** home = 설정(암호화됨)을 둘 폴더, pass = 설정을 잠그는 암호 (Android Keystore 로 감싸 둔 것) */
class RcEngine(private val exe: File, private val home: File, private val tmp: File, private val pass: () -> String, private val log: (String) -> Unit = {}) {
    val conf = File(home, "clouds.conf")
    private var proc: Process? = null
    private var base = ""; private var auth = ""
    private val busy = AtomicInteger(); @Volatile private var used = 0L
    private val http = OkHttpClient.Builder().connectTimeout(5, TimeUnit.SECONDS).readTimeout(0, TimeUnit.SECONDS).writeTimeout(0, TimeUnit.SECONDS).retryOnConnectionFailure(false).build()
    val running get() = synchronized(this) { proc?.isAlive == true }

    private fun base(cmd: List<String>, env: Map<String, String> = emptyMap()): Process {
        home.mkdirs(); tmp.mkdirs()
        return ProcessBuilder(listOf(exe.path) + cmd).directory(home).apply {
            environment().apply { keys.filter { it.startsWith("RCLONE_") }.forEach { remove(it) }; put("HOME", home.path); put("TMPDIR", tmp.path); put("XDG_CONFIG_HOME", home.path); put("XDG_CACHE_HOME", tmp.path); put("GOGC", "50"); putAll(env) }
        }.start()
    }

    /** 켜져 있지 않으면 켠다 → (주소, 인증 머리글) */
    private fun up(): Pair<String, String> = synchronized(this) {
        used = System.nanoTime()
        if (proc?.isAlive == true) return base to auth
        val user = secret(9); val pw = secret(32)
        val pid = File(home, "engine.pid"); stale(pid)
        val p = try {
            base(listOf("rcd", "--rc-addr", "127.0.0.1:0", "--rc-serve", "--config", conf.path, "--cache-dir", tmp.path, "--log-level", "NOTICE", "--buffer-size", "4M", "--transfers", "3", "--checkers", "4", "--contimeout", "20s", "--retries", "2", "--low-level-retries", "5"),
                mapOf("RCLONE_RC_USER" to user, "RCLONE_RC_PASS" to pw))
        } catch (e: IOException) { throw IOException(t("클라우드 엔진을 켤 수 없습니다", "The cloud engine couldn't start"), e) }
        val ready = CompletableFuture<String>()
        p.outputStream.close()
        Thread({
            runCatching { p.errorStream.bufferedReader().forEachLine { l ->
                val m = SERVING.find(l)
                if (m != null) ready.complete(m.groupValues[1].trimEnd('/')) else if ("ERROR" in l || "CRITICAL" in l || "Failed" in l) log(brief(l))
            } }
            ready.completeExceptionally(IOException("engine ended"))
        }, "rclone-log").apply { isDaemon = true }.start()
        Thread({ runCatching { p.inputStream.use { i -> val b = ByteArray(4096); while (i.read(b) >= 0) Unit } } }, "rclone-out").apply { isDaemon = true }.start()
        base = try { ready.get(60, TimeUnit.SECONDS) } catch (e: Exception) { p.destroy(); throw IOException(t("클라우드 엔진이 켜지지 않습니다", "The cloud engine didn't start"), e) }
        auth = Credentials.basic(user, pw); proc = p
        runCatching { pidOf(p)?.let { pid.writeText(it.toString()) } }
        try { send("config/unlock", JSONObject().put("configPassword", pass()), 20, base to auth); send("config/listremotes", JSONObject(), 20, base to auth) }
        catch (e: Throwable) { stop(); throw IOException(t("저장해 둔 클라우드 로그인을 열 수 없습니다", "The saved cloud sign-ins can't be opened"), e) }
        reap(); base to auth
    }
    private fun pidOf(p: Process): Long? = runCatching { p.javaClass.getMethod("pid").invoke(p) as Long }.getOrNull()
        ?: runCatching { p.javaClass.getDeclaredField("pid").apply { isAccessible = true }.getInt(p).toLong() }.getOrNull()
    /** 지난번에 앱만 꺼지고 남은 엔진 (이름을 확인한 것만) */
    private fun stale(f: File) = runCatching {
        val pid = f.readText().trim().toInt(); f.delete()
        if (exe.name in File("/proc/$pid/cmdline").readText()) Runtime.getRuntime().exec(arrayOf("kill", pid.toString())).waitFor()
    }
    private fun reap() { timer.schedule({ synchronized(this) { if (proc?.isAlive == true) { if (busy.get() == 0 && System.nanoTime() - used > IDLE) stop() else reap() } } }, 60, TimeUnit.SECONDS) }
    fun stop() = synchronized(this) { proc?.destroy(); proc = null; File(home, "engine.pid").delete(); Unit }

    fun call(cmd: String, arg: JSONObject = JSONObject(), seconds: Long = 90): JSONObject = using { send(cmd, arg, seconds, up()) }
    private inline fun <T> using(f: () -> T): T { busy.incrementAndGet(); try { return f() } finally { used = System.nanoTime(); busy.decrementAndGet() } }

    private fun send(cmd: String, arg: JSONObject, seconds: Long, at: Pair<String, String>): JSONObject {
        val c = http.newBuilder().callTimeout(seconds, TimeUnit.SECONDS).build().newCall(Request.Builder().url(at.first + "/" + cmd).header("Authorization", at.second).post(arg.toString().toRequestBody(JSON)).build())
        val (code, text) = try { c.execute().use { it.code to it.body!!.string() } } catch (e: IOException) { throw Lost(t("클라우드에서 응답이 없습니다", "The cloud isn't responding"), e) }
        val o = runCatching { JSONObject(text) }.getOrDefault(JSONObject())
        if (code != 200) throw error(o.optString("error").ifEmpty { "HTTP $code" }, code)      // 응답의 "input" 에는 암호가 있을 수 있어 쓰지 않는다
        return o
    }

    /** 오래 걸리는 일: 뒤에서 하게 하고 지켜본다. 멈추면 거기서도 멈춘다. onBytes = 지금까지 옮긴 바이트 */
    fun job(cmd: String, arg: JSONObject, ctl: Ctl? = null, onBytes: (Long) -> Unit = {}): JSONObject = using {
        val group = "zn" + SEQ.incrementAndGet()
        val id = call(cmd, arg.put("_async", true).put("_group", group)).getLong("jobid")
        var held = false; var miss = 0
        try {
            while (true) {
                Thread.sleep(200)
                if (ctl?.cancelled == true) { runCatching { call("job/stop", JSONObject().put("jobid", id), 10) }; throw Cancelled() }
                if (ctl != null && ctl.paused != held) { held = ctl.paused; runCatching { call("core/bwlimit", JSONObject().put("rate", if (held) "1k" else "off"), 10) } }
                val s = try { call("job/status", JSONObject().put("jobid", id), 30).also { miss = 0 } } catch (e: Lost) { if (++miss > 5 || !running) throw Lost(t("클라우드 엔진이 멈췄습니다", "The cloud engine stopped"), e); continue }
                runCatching { onBytes(call("core/stats", JSONObject().put("group", group).put("short", true), 10).optLong("bytes")) }
                if (s.optBoolean("finished")) { if (!s.optBoolean("success")) throw error(s.optString("error"), 500); return s.optJSONObject("output") ?: JSONObject() }
            }
            @Suppress("UNREACHABLE_CODE") JSONObject()
        } finally { if (held) runCatching { call("core/bwlimit", JSONObject().put("rate", "off"), 10) }; runCatching { call("core/stats-delete", JSONObject().put("group", group), 10) } }
    }

    /** 파일 하나 읽기 (from 부터) */
    fun open(remote: String, path: String, from: Long): InputStream {
        val at = up(); busy.incrementAndGet()
        val b = Request.Builder().url(at.first + "/" + enc("[$remote:]") + path.split('/').joinToString("/") { enc(it) }).header("Authorization", at.second)
        if (from > 0) b.header("Range", "bytes=$from-")
        try {
            val r = http.newCall(b.build()).execute()
            if (r.code != 200 && r.code != 206 || from > 0 && r.code != 206) { val m = r.use { runCatching { JSONObject(it.body!!.string()).optString("error") }.getOrDefault("") }; throw error(m.ifEmpty { "HTTP ${r.code}" }, r.code) }
            return object : FilterInputStream(r.body!!.byteStream()) {
                private var shut = false
                override fun read(): Int = net { super.read() }
                override fun read(b: ByteArray, off: Int, len: Int): Int = net { super.read(b, off, len) }
                private inline fun <T> net(f: () -> T): T = try { f() } catch (e: IOException) { throw Lost(t("클라우드에서 읽다가 끊겼습니다", "Reading from the cloud was cut off"), e) }
                override fun close() { if (shut) return; shut = true; used = System.nanoTime(); busy.decrementAndGet(); r.close() }
            }
        } catch (e: Throwable) { busy.decrementAndGet(); throw if (e is IOException && e !is Lost && e !is FileNotFoundException && e.javaClass != IOException::class.java) Lost(t("클라우드에서 응답이 없습니다", "The cloud isn't responding"), e) else e }
    }

    /** 흘려 보내며 올리기. size 만큼 오지 않으면 파일이 생기지 않는다 */
    fun upload(remote: String, dir: String, name: String, size: Long): OutputStream {
        val at = up(); busy.incrementAndGet()
        val pipe = Pipe(); val src = pipe.reader(); val end = CompletableFuture<Unit>()
        val part = object : RequestBody() {
            override fun contentType() = "application/octet-stream".toMediaType()
            override fun contentLength() = size
            override fun writeTo(sink: BufferedSink) { val b = ByteArray(1 shl 17); var n = 0L; while (true) { val k = src.read(b); if (k < 0) break; sink.write(b, 0, k); n += k }; if (n != size) throw IOException("size") }
        }
        val c = http.newCall(Request.Builder().url(at.first + "/operations/uploadfile?fs=" + enc("$remote:") + "&remote=" + enc(dir.trim('/'))).header("Authorization", at.second)
            .post(MultipartBody.Builder().setType(MultipartBody.FORM).addFormDataPart("file0", name, part).build()).build())
        pool.execute {
            try { c.execute().use { r -> if (r.code != 200) throw error(runCatching { JSONObject(r.body!!.string()).optString("error") }.getOrDefault("HTTP ${r.code}"), r.code) }; end.complete(Unit) }
            catch (e: Throwable) { end.completeExceptionally(e); runCatching { src.close() } }
            finally { used = System.nanoTime(); busy.decrementAndGet() }
        }
        return object : OutputStream() {
            private var n = 0L; private var shut = false
            override fun write(b: Int) = write(byteArrayOf(b.toByte()), 0, 1)
            override fun write(b: ByteArray, off: Int, len: Int) { try { pipe.put(b, off, len); n += len } catch (e: IOException) { throw why(e) } }
            private fun why(e: Throwable): Throwable = try { end.get(5, TimeUnit.SECONDS); e } catch (x: ExecutionException) { x.cause ?: e } catch (x: TimeoutException) { e }
            override fun close() {
                if (shut) return; shut = true
                if (n != size) { c.cancel(); pipe.fail(Cancelled()); return }
                pipe.end(); try { end.get() } catch (e: ExecutionException) { throw e.cause.let { if (it is IOException && it.javaClass != IOException::class.java && it !is Lost && it !is FileNotFoundException) Lost(t("올리다가 끊겼습니다", "Upload was cut off"), it) else it ?: e } }
            }
        }
    }

    /* ── 로그인: 사용자의 브라우저에서만. 돌아올 주소는 이 기기(127.0.0.1:53682) ── */

    inner class Login(type: String, id: String, key: String, extra: Map<String, String>) {
        private val p: Process; private val pid = File(home, "login.pid")
        val url = CompletableFuture<String>()
        val token = CompletableFuture<String>()
        init {
            val pre = "RCLONE_" + type.uppercase().replace(' ', '_') + "_"
            val env = HashMap<String, String>(); if (id.isNotBlank()) { env[pre + "CLIENT_ID"] = id.trim(); env[pre + "CLIENT_SECRET"] = key.trim() }
            extra.forEach { (k, v) -> env[pre + k.uppercase()] = v }
            stale(pid)      // 지난번에 앱이 꺼져 남은 로그인이 53682 포트를 쥐고 있으면 치운다
            p = base(listOf("authorize", type, "--auth-no-open-browser", "--config", File(tmp, "none.conf").path), env)
            runCatching { pidOf(p)?.let { pid.writeText(it.toString()) } }
            p.outputStream.close()
            val last = ArrayDeque<String>()
            Thread({ runCatching { p.errorStream.bufferedReader().forEachLine { l -> val m = LINK.find(l); if (m != null) url.complete(m.value) else if ("NOTICE" !in l && l.isNotBlank() && ("rror" in l || "ailed" in l || "in use" in l || "Only one usage" in l)) { last += l; if (last.size > 5) last.removeFirst() } } }
                val x = error(clean(last.joinToString("\n") { it.replace(Regex("""^\d{4}/\d\d/\d\d \d\d:\d\d:\d\d \w+\s*:?"""), "").trim() }).ifEmpty { t("로그인이 끝나지 않았습니다", "Sign-in didn't finish") }, 500)
                url.completeExceptionally(x); runCatching { token.get(3, TimeUnit.SECONDS) }; token.completeExceptionally(x) }, "login-err").apply { isDaemon = true }.start()
            Thread({ runCatching { val s = p.inputStream.bufferedReader().readText(); TOKEN.find(s)?.let { token.complete(it.groupValues[1].trim()) } } }, "login-out").apply { isDaemon = true }.start()
        }
        fun cancel() { p.destroy(); pid.delete(); token.completeExceptionally(Cancelled()); url.completeExceptionally(Cancelled()) }
    }

    companion object {
        private val JSON = "application/json".toMediaType()
        private const val IDLE = 240_000_000_000L
        private val SEQ = AtomicInteger()
        private val SERVING = Regex("""Serving remote control on (http://\S+)""")
        private val LINK = Regex("""http://127\.0\.0\.1:\d+/auth\?state=\S+""")
        private val TOKEN = Regex("""--->\s*(.*?)\s*<---""", RegexOption.DOT_MATCHES_ALL)
        private val pool = Executors.newCachedThreadPool { r -> Thread(r, "cloud").apply { isDaemon = true } }
        private val timer = Executors.newSingleThreadScheduledExecutor { r -> Thread(r, "cloud-idle").apply { isDaemon = true } }
        fun secret(n: Int): String = ByteArray(n).also { SecureRandom().nextBytes(it) }.joinToString("") { "%02x".format(it) }
        fun enc(s: String): String = URLEncoder.encode(s, "UTF-8").replace("+", "%20")

        /** 기록 · 화면에 내보내기 전에 토큰처럼 긴 글자 · 주소의 물음표 뒤를 지운다 */
        fun clean(s: String) = s.replace(Regex("""\?[^\s"]+"""), "?…").replace(Regex("""[A-Za-z0-9_\-.~+/=]{32,}"""), "…").trim()

        /** 기록에는 파일 이름이 들어가지 않게, 무엇을 하다 어떤 종류의 문제였는지만 */
        fun brief(l: String): String { val e = error(l, 500); return (Regex("""rc: "([a-z/]+)"""").find(l)?.groupValues?.get(1) ?: "engine") + ": " + if (e.javaClass != IOException::class.java || clean(l).take(240) != e.message) e.message?.substringBefore(": ") else "error" }

        /** 엔진의 영어 오류를 사람이 알아볼 말로 */
        fun error(m: String, code: Int): IOException {
            val l = m.lowercase()
            fun has(vararg k: String) = k.any { it in l }
            return when {
                has("context canceled") -> Cancelled()
                has("only one usage of each socket", "address already in use") -> IOException(t("다른 로그인이 아직 열려 있습니다 (53682 포트). 잠시 뒤 다시 해 주세요", "Another sign-in is still open (port 53682). Try again in a moment"))
                has("invalid_grant", "token expired", "invalid_client", "unauthorized_client", "couldn't fetch token", "empty token", "expired_access_token", "invalid_access_token", "deleted_client") -> IOException(t("로그인이 풀렸습니다. 이 클라우드의 설정에서 다시 로그인해 주세요", "Signed out. Sign in again from this cloud's settings"))
                has("storagequotaexceeded", "quotalimitreached", "insufficient_space", "insufficientstorage", "no space left", "quota exceeded for storage") -> IOException(t("클라우드 저장 공간이 가득 찼습니다", "The cloud storage is full"))
                has("no such host", "connection refused", "connection reset", "i/o timeout", "network is unreachable", "tls handshake timeout", "unexpected eof", "no route to host", "broken pipe", "client.timeout") -> Lost(t("인터넷 연결이 끊겼거나 클라우드가 응답하지 않습니다", "No internet, or the cloud isn't responding"))
                has("ratelimitexceeded", "too many requests", "activitylimitreached", "error 429") -> Lost(t("클라우드가 잠시 쉬라고 합니다 (요청이 너무 많음)", "The cloud asked to slow down (too many requests)"))
                has("object not found", "directory not found", "file does not exist") || code == 404 -> FileNotFoundException(t("파일이나 폴더가 없습니다", "File or folder not found"))
                has("permission denied", "access denied", "accessdenied", "insufficientfilepermissions", "error 403", "status 403") -> IOException(t("이 클라우드가 허용하지 않습니다: ", "The cloud refused: ") + clean(m).take(160))
                has("directory not empty") -> IOException(t("폴더가 비어 있지 않습니다", "The folder is not empty"))
                else -> IOException(clean(m).take(240))
            }
        }
        private fun t(ko: String, en: String) = w(ko, en)
    }
}

/** 클라우드 계정 하나를 커맨더의 저장소로. id = 엔진 설정 안의 이름 */
class CloudFs(override val key: String, val id: String, private val tmp: () -> File, private val readOnly: () -> Boolean, private val rc: () -> RcEngine) : Fs {
    override val remote get() = true
    override val atomic get() = true
    override val writable get() = !readOnly()
    private val memo = DirMemo(20_000)
    @Volatile private var about: Pair<Long, Space?>? = null
    private val fsName = "$id:"
    private fun rel(p: String) = p.trim('/')
    private fun arg(p: String) = JSONObject().put("fs", fsName).put("remote", rel(p))
    private fun change() { if (readOnly()) throw IOException(w("읽기 전용으로 둔 곳입니다. 클라우드 설정에서 바꿀 수 있습니다", "This place is set to read-only. You can change that in its settings")) }
    fun reset() { memo.clear(); about = null }

    private fun ent(o: JSONObject): Ent { val d = o.optBoolean("IsDir"); return Ent(o.optString("Name"), d, if (d) -1 else o.optLong("Size", -1), time(o.optString("ModTime"))) }
    private fun time(s: String) = runCatching { OffsetDateTime.parse(s).toInstant().toEpochMilli() }.getOrDefault(0L).let { if (it < 0) 0 else it }

    override fun list(path: String): List<Ent> {
        val a = rc().call("operations/list", arg(path).put("opt", JSONObject().put("noMimeType", true)), 180).optJSONArray("list")
        val l = if (a == null) emptyList() else (0 until a.length()).map { ent(a.getJSONObject(it)) }
        memo.set(path, l); return l
    }
    override fun stat(path: String): Ent? {
        if (path == "/") return Ent("", true, -1, 0)
        memo.get(path)?.let { return it[0] }
        return try { rc().call("operations/stat", arg(path)).optJSONObject("item")?.let { ent(it) } } catch (e: FileNotFoundException) { null }
    }
    override fun mkdir(path: String) { change(); rc().call("operations/mkdir", arg(path)); memo.put(path, Ent(path.substringAfterLast('/'), true, -1, System.currentTimeMillis())) }
    override fun delete(path: String) { change(); val e = stat(path) ?: return; rc().call(if (e.dir) "operations/rmdir" else "operations/deletefile", arg(path)); memo.drop(path); about = null }
    override fun purge(path: String): Boolean { change(); rc().job("operations/purge", arg(path)); memo.drop(path); about = null; return true }
    override fun move(from: String, to: String, replace: Boolean): Boolean {
        change()
        val e = stat(from) ?: throw FileNotFoundException(from.substringAfterLast('/'))
        val old = if (from.equals(to, true)) null else stat(to)
        if (old != null && (!replace || old.dir || e.dir)) throw Exists(to)
        if (e.dir) rc().job("sync/move", JSONObject().put("srcFs", fsName + rel(from)).put("dstFs", fsName + rel(to)).put("deleteEmptySrcDirs", true).put("createEmptySrcDirs", true))
        else rc().job("operations/movefile", JSONObject().put("srcFs", fsName).put("srcRemote", rel(from)).put("dstFs", fsName).put("dstRemote", rel(to)))
        memo.move(from, to); return true
    }
    override fun space(path: String): Space? {
        about?.let { if (System.nanoTime() - it.first < 120_000_000_000L) return it.second }
        val s = runCatching { val o = rc().call("operations/about", JSONObject().put("fs", fsName), 30); val total = o.optLong("total", -1); val used = o.optLong("used", -1); val free = o.optLong("free", if (total >= 0 && used >= 0) maxOf(0, total - used) else -1)
            if (free >= 0) Space(free, if (total > 0) total else free + maxOf(0, used)) else null }.getOrNull()
        about = System.nanoTime() to s; return s
    }

    override fun read(path: String): InputStream = read(path, 0)
    override fun read(path: String, from: Long): InputStream = rc().open(id, path, from)
    override fun seek(path: String): SeekableByteChannel? { val e = stat(path) ?: throw FileNotFoundException(path.substringAfterLast('/')); return if (e.size < 0) null else JumpReader(e.size) { read(path, it) } }

    override fun write(path: String): OutputStream = write(path, -1, 0)
    /** 작은 것 · 크기를 모르는 것은 임시 파일을 거쳐 (시각 보존 · 다시 해 보기), 큰 것은 흘려 보낸다 */
    override fun write(path: String, size: Long, time: Long): OutputStream {
        change()
        val name = path.substringAfterLast('/')
        if (size > (64 shl 20)) { val o = rc().upload(id, path.substringBeforeLast('/'), name, size); return object : java.io.FilterOutputStream(o) { override fun write(b: ByteArray, off: Int, len: Int) = out.write(b, off, len); override fun close() { out.close(); memo.put(path, Ent(name, false, size, System.currentTimeMillis())); about = null } } }
        return Spool(tmp()) { f ->
            if (size >= 0 && f.length() != size) return@Spool       // 도중에 그만둔 것
            if (time > 0) f.setLastModified(time)
            copy(f.parent!!.replace('\\', '/'), f.name, fsName, rel(path), null) {}
            memo.put(path, Ent(name, false, f.length(), if (time > 0) time else System.currentTimeMillis())); about = null
        }
    }
    private fun copy(sf: String, sr: String, df: String, dr: String, ctl: Ctl?, on: (Long) -> Unit) = rc().job("operations/copyfile", JSONObject().put("srcFs", sf).put("srcRemote", sr).put("dstFs", df).put("dstRemote", dr).put("_config", JSONObject().put("IgnoreTimes", true)), ctl, on)

    /** 기기의 파일 ↔ 클라우드, 클라우드 ↔ 클라우드는 엔진이 직접: 여러 갈래 전송 · 해시 확인 · 시각 보존 */
    override fun direct(src: VPath, dst: VPath, e: Ent, ctl: Ctl): Boolean {
        fun side(p: VPath): Pair<String, String>? = when (val f = p.fs) { LocalFs -> p.parent!!.path to p.name; is CloudFs -> f.fsName to f.rel(p.path); else -> null }
        val a = side(src) ?: return false; val b = side(dst) ?: return false
        (dst.fs as? CloudFs)?.change()
        val base = ctl.bytes.get()
        copy(a.first, a.second, b.first, b.second, ctl) { n -> ctl.bytes.set(base + if (e.size >= 0) minOf(n, e.size) else n) }
        if (e.size >= 0) ctl.bytes.set(base + e.size)
        (dst.fs as? CloudFs)?.let { it.memo.put(dst.path, Ent(dst.name, false, e.size, e.time)); it.about = null }
        return true
    }
}
