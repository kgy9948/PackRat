// 서버 · 클라우드를 앱의 나머지(커맨더 · 압축 · 작업 줄)와 잇는 곳
package com.namulabs.zipnow.net

import android.content.Context
import android.net.ConnectivityManager
import android.net.Uri
import android.provider.DocumentsContract
import com.namulabs.zipnow.Clash
import com.namulabs.zipnow.Dest
import com.namulabs.zipnow.Log
import com.namulabs.zipnow.Work
import com.namulabs.zipnow.core.*
import java.io.File
import java.io.IOException
import java.io.OutputStream
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

object Net {
    private lateinit var app: Context
    val ready = CountDownLatch(1)
    private val servers = ConcurrentHashMap<String, RemoteFs>()
    private val clouds = ConcurrentHashMap<String, CloudFs>()
    val auth get() = app.packageName + ".places"
    private val sp get() = app.getSharedPreferences("net", Context.MODE_PRIVATE)

    fun init(ctx: Context) {
        app = ctx.applicationContext
        Sites.init(app); Cloud.init(app)
        tmp().listFiles()?.forEach { if (System.currentTimeMillis() - it.lastModified() > 86_400_000) it.delete() }
        outbox().listFiles()?.forEach { if (System.currentTimeMillis() - it.lastModified() > 7 * 86_400_000L) it.deleteRecursively() }
        ready.countDown()
    }
    fun tmp() = File(app.cacheDir, "net").apply { mkdirs() }
    /** 다른 앱이 저장한 것을 보내기 전까지 두는 곳 (앱이 꺼져도 남는다) */
    fun outbox() = File(app.filesDir, "outbox").apply { mkdirs() }

    fun isNet(key: String) = key.startsWith("net:") || key.startsWith("cloud:")
    fun fs(key: String): Fs? = when {
        key.startsWith("net:") -> { val id = key.drop(4); if (Sites.get(id) == null) null else servers.getOrPut(key) { RemoteFs(key, ::tmp, { Sites.get(id)?.readOnly == true }) { Remotes.connect(Sites.get(id) ?: throw IOException(w("지운 서버입니다", "This server was removed"))) } } }
        key.startsWith("cloud:") -> { val id = key.drop(6); if (Cloud.get(id) == null) null else clouds.getOrPut(key) { CloudFs(key, id, ::tmp, { Cloud.get(id)?.readOnly == true }) { Cloud.rc } } }
        else -> null
    }
    fun title(key: String): String = if (key.startsWith("net:")) Sites.get(key.drop(4))?.title() ?: "?" else Cloud.get(key.drop(6))?.name ?: "?"
    /** 처음 열 자리. 서버는 정해 둔 폴더나 그 서버의 내 폴더 (연결하므로 작업 스레드에서) */
    fun start(key: String): VPath {
        val f = fs(key) ?: throw IOException(w("지운 곳입니다", "This place was removed"))
        if (f !is RemoteFs) return VPath(f, "/")
        val s = Sites.get(key.drop(4))!!
        return VPath(f, if (s.path.isNotBlank() && s.proto !in setOf("smb", "dav", "davs")) RPath.norm(s.path) else f.home())
    }
    fun changed(key: String) { servers.remove(key)?.reset(); clouds.remove(key)?.reset(); roots() }
    fun reset(f: Fs) { (f as? CloudFs)?.reset() }

    /* ── 다른 앱의 파일 고르기에 보이기 ── */
    var shown: Boolean
        get() = sp.getBoolean("provider", true)
        set(v) { sp.edit().putBoolean("provider", v).apply(); roots() }
    fun roots() = runCatching { app.contentResolver.notifyChange(DocumentsContract.buildRootsUri(auth), null) }
    /** 앱 안에서 쓰는 주소 (폴더 통째로 다룰 수 있게 트리로) */
    fun uri(p: VPath): Uri = DocumentsContract.buildDocumentUriUsingTree(DocumentsContract.buildTreeDocumentUri(auth, p.fs.key + "|/"), p.key)
    /** 다른 앱에 건네는 주소 (이 파일 하나만) */
    fun share(p: VPath): Uri = DocumentsContract.buildDocumentUri(auth, p.key)

    /** 데이터 요금이 들지 않는 연결인가 */
    fun free(): Boolean = runCatching { !app.getSystemService(ConnectivityManager::class.java).isActiveNetworkMetered }.getOrDefault(false)

    fun friendly(e: Throwable): String = generateSequence(e) { it.cause }.firstOrNull { it is Lost || it is RemoteException }?.message ?: Transfer.reason(e)

    /** 다른 앱 · 압축이 쓴 임시 파일을 작업 줄로 올린다 (끊기면 이어서, 앱이 꺼지면 다음에) */
    fun send(f: File, to: VPath) {
        android.os.Handler(android.os.Looper.getMainLooper()).post {
            com.namulabs.zipnow.Queue.add(JobKind.COPY, listOf(JobItem(VPath(LocalFs, f.path), to, Policy.OVERWRITE)), w("'${to.name}' 올리기", "Upload '${to.name}'") + " → " + title(to.fs.key), Policy.OVERWRITE) { r ->
                if (r.errors.isEmpty() && !r.cancelled) { f.delete(); runCatching { f.parentFile?.delete() } } else Log.i("올리지 못한 파일을 남겨 둠")
                runCatching { app.contentResolver.notifyChange(DocumentsContract.buildChildDocumentsUri(auth, (to.parent ?: to).key), null) }
            }
        }
    }
    fun await() = ready.await(10, TimeUnit.SECONDS)
}

/** 압축 풀 곳이 서버 · 클라우드일 때: 하나씩 임시 파일로 풀어 바로 올린다 */
class NetDest(private val root: VPath) : Dest {
    private var always: Clash? = null
    override var written = 0; private set
    override var skipped = 0; private set
    private val made = HashMap<String, VPath>().apply { put("", root) }
    private fun at(path: String): VPath = made.getOrPut(path) {
        val up = at(path.substringBeforeLast('/', "")); var d = up / path.substringAfterLast('/')
        val e = d.stat()
        if (e != null && !e.dir) d = up / Paths2.uniqueIn(up, d.name)
        if (e?.dir != true) d.fs.mkdir(d.path)
        d
    }
    override fun dir(path: String) { at(path) }
    override fun newDir(name: String): String { val n = Paths2.uniqueIn(root, name); at(n); return n }
    override suspend fun file(path: String): OutputStream? {
        val up = at(path.substringBeforeLast('/', "")); var f = up / path.substringAfterLast('/')
        val e = f.stat()
        if (e != null) {
            val c = always ?: Work.askClash(path).let { (c, all) -> if (all) always = c; c }
            when (c) { Clash.SKIP -> { skipped++; return null }; Clash.OVERWRITE -> if (e.dir) f = up / Paths2.uniqueIn(up, f.name); Clash.RENAME -> f = up / Paths2.uniqueIn(up, f.name) }
        }
        val tmp = File.createTempFile("zn-x", ".tmp", Net.tmp()); cur = tmp to f
        return tmp.outputStream()
    }
    private var cur: Pair<File, VPath>? = null
    override fun end(ok: Boolean, time: Long) {
        val (tmp, f) = cur ?: return; cur = null
        try {
            if (!ok) return
            if (time > 0) tmp.setLastModified(time)
            var tries = 0
            while (true) try { put(tmp, f, if (time > 0) time else System.currentTimeMillis()); break } catch (e: Lost) { if (++tries > 3) throw IOException(f.name + " — " + Net.friendly(e), e); Thread.sleep(2000L * tries) }
            written++
        } finally { tmp.delete() }
    }
    /** 다 올라간 뒤에만 제 이름으로 → 도중에 끊겨도 있던 파일이 남는다 */
    private fun put(tmp: File, f: VPath, time: Long) {
        val src = VPath(LocalFs, tmp.path); val n = tmp.length()
        if (f.fs.direct(src, f, Ent(f.name, false, n, time), Ctl())) return
        val part = f.parent!! / (Guard.PART + "x-" + System.nanoTime().toString(36))
        try { f.fs.write(part.path, n, time).use { o -> tmp.inputStream().use { it.copyTo(o, 1 shl 17) } }; f.fs.setTime(part.path, time); f.fs.move(part.path, f.path, replace = true) }
        catch (e: Throwable) { runCatching { f.fs.delete(part.path) }; throw e }
    }
}
