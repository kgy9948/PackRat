// 서버 하나(SFTP · FTP · WebDAV · SMB · NOW)를 커맨더의 저장소로. 연결은 몇 개를 돌려쓴다
package com.namulabs.zipnow.net

import com.namulabs.zipnow.core.*
import com.namulabs.zipnow.core.w as t
import java.io.EOFException
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.SocketException
import java.net.SocketTimeoutException
import java.net.UnknownHostException
import java.nio.channels.SeekableByteChannel
import java.util.concurrent.CompletableFuture
import java.util.concurrent.ExecutionException
import java.util.concurrent.Executors
import java.util.concurrent.Semaphore
import java.util.concurrent.TimeUnit

/** connect 를 따로 받아 시험에서는 가짜 서버로 바꿀 수 있다 */
class RemoteFs(override val key: String, private val tmp: () -> File, private val readOnly: () -> Boolean, private val connect: () -> Remote) : Fs {
    override val remote get() = true
    override val writable get() = !readOnly()

    private class Idle(val r: Remote, val since: Long)
    private val idle = ArrayDeque<Idle>()
    private val slots = Semaphore(MAX, true)
    private val memo = DirMemo()
    @Volatile private var homeDir: String? = null

    /** 처음 열 폴더 (연결해서 알아본다) */
    fun home(): String = homeDir ?: use { RPath.norm(it.home) }.also { homeDir = it }
    /** 설정이 바뀌었거나 지웠을 때: 놀고 있는 연결을 모두 닫는다 */
    fun reset() { val l = synchronized(idle) { val x = idle.toList(); idle.clear(); x }; memo.clear(); homeDir = null; pool.execute { l.forEach { runCatching { it.r.close() } } } }

    private fun borrow(fresh: Boolean): Pair<Remote, Boolean> {
        if (!slots.tryAcquire(60, TimeUnit.SECONDS)) throw Lost(t("이 서버로 하는 일이 너무 많습니다. 잠시 뒤 다시 해 주세요.", "Too much going on with this server. Try again in a moment."))
        try {
            if (!fresh) while (true) {
                val i = synchronized(idle) { idle.removeLastOrNull() } ?: break
                if (i.r.alive && System.nanoTime() - i.since < KEEP) return i.r to true
                runCatching { i.r.close() }
            }
            return connect() to false
        } catch (e: Throwable) { slots.release(); throw wrap(e, null) }
    }
    private fun give(r: Remote) { synchronized(idle) { idle.addLast(Idle(r, System.nanoTime())) }; slots.release(); sweep() }
    private fun drop(r: Remote) { slots.release(); pool.execute { runCatching { r.close() } } }
    private fun sweep() { timer.schedule({ val old = synchronized(idle) { val x = idle.filter { System.nanoTime() - it.since >= KEEP }; idle.removeAll(x.toSet()); x }; old.forEach { runCatching { it.r.close() } } }, KEEP + 1_000_000_000L, TimeUnit.NANOSECONDS) }

    private fun wrap(e: Throwable, r: Remote?): IOException = when {
        e is Cancelled || e is Fatal || e is Lost -> e as IOException
        broken(e) || r != null && !r.alive -> Lost(Remotes.friendly(e), e)
        e is IOException -> e
        else -> IOException(Remotes.friendly(e), e)
    }
    private fun broken(e: Throwable) = generateSequence(e) { it.cause }.any { it is SocketException || it is SocketTimeoutException || it is EOFException || it is UnknownHostException || it is javax.net.ssl.SSLException && it !is javax.net.ssl.SSLHandshakeException || it.message == "unexpected end of stream" }

    /** 짧은 일 하나. 놀던 연결이 그사이 끊겼으면 새로 이어 한 번 더 */
    private fun <T> use(f: (Remote) -> T): T {
        var fresh = false
        while (true) {
            val (r, old) = borrow(fresh)
            try { val v = f(r); give(r); return v }
            catch (e: Throwable) {
                val x = wrap(e, r)
                if (x is Lost) drop(r) else give(r)
                if (x is Lost && old && !fresh) { fresh = true; continue }
                throw x
            }
        }
    }
    private fun change() { if (readOnly()) throw IOException(t("읽기 전용으로 둔 곳입니다. 서버 설정에서 바꿀 수 있습니다", "This place is set to read-only. You can change that in its settings")) }

    private fun ent(i: RItem, name: String = i.name) = Ent(name, i.isDir, if (i.isDir) -1 else i.size, i.mtime)
    override fun list(path: String): List<Ent> = use { r -> r.list(path) }.map { ent(it) }.also { memo.set(path, it) }
    override fun stat(path: String): Ent? {
        if (path == "/") return Ent("", true, -1, 0)
        memo.get(path)?.let { return it[0] }
        return use { it.stat(path) }?.let { ent(it, path.substringAfterLast('/')) }
    }
    override fun mkdir(path: String) {
        change()
        try { use { it.mkdir(path) } } catch (e: IOException) { memo.drop(path); if (e is Lost || runCatching { use { it.stat(path) }?.isDir }.getOrNull() != true) throw e }
        memo.put(path, Ent(path.substringAfterLast('/'), true, -1, System.currentTimeMillis()))
    }
    override fun delete(path: String) {
        change()
        val e = stat(path) ?: return
        // 여러 서버가 폴더를 통째로 지워 버리므로, 비었는지 먼저 본다 (안의 것은 Transfer 가 하나씩 지운다)
        if (e.dir && use { it.list(path) }.isNotEmpty()) throw IOException(t("폴더가 비어 있지 않습니다: ", "Folder isn't empty: ") + e.name)
        use { it.delete(path, e.dir) }; memo.drop(path)
    }
    override fun purge(path: String): Boolean { change(); use { it.delete(path, true) }; memo.drop(path); return true }
    override fun move(from: String, to: String, replace: Boolean): Boolean {
        change()
        val old = if (from.equals(to, true)) null else use { it.stat(to) }
        if (old != null && (!replace || old.isDir)) throw Exists(to)
        // 있던 것은 옆으로 비켜 두었다가, 새것이 제 이름을 얻은 뒤에 지운다
        val aside = if (old != null) to.substringBeforeLast('/') + "/" + Guard.PART + "old-" + System.nanoTime().toString(36) else null
        if (aside != null) use { it.rename(to, aside) }
        try { use { it.rename(from, to) } }
        catch (e: Throwable) { if (aside != null) runCatching { use { it.rename(aside, to) } }; memo.clear(); throw e }
        if (aside != null) runCatching { use { it.delete(aside, false) } }
        memo.move(from, to); return true
    }
    override fun setTime(path: String, time: Long) { if (time > 0 && writable) runCatching { use { it.setTime(path, time) } } }

    override fun read(path: String): InputStream = read(path, 0)
    override fun read(path: String, from: Long): InputStream {
        val (r, _) = borrow(false)
        val pipe = Pipe()
        pool.execute {
            try { r.download(path, pipe.out, from) { !pipe.closedByReader }; if (pipe.closedByReader) drop(r) else give(r); pipe.end() }
            catch (e: Throwable) { val x = wrap(e, r); if (x is Lost || pipe.closedByReader) drop(r) else give(r); pipe.fail(x) }
        }
        return pipe.reader { done -> if (!done) r.abort() }
    }
    override fun seek(path: String): SeekableByteChannel? { val e = stat(path) ?: throw java.io.FileNotFoundException(path.substringAfterLast('/')); return JumpReader(e.size) { read(path, it) } }

    override fun write(path: String): OutputStream = write(path, -1, 0)
    override fun write(path: String, size: Long, time: Long): OutputStream { change(); return if (size < 0) Spool(tmp()) { f -> f.inputStream().use { i -> send(path, 0, f.length(), time).use { i.copyTo(it, 1 shl 18) } } } else send(path, 0, size, time) }
    override fun append(path: String, at: Long, size: Long, time: Long): OutputStream? {
        change(); if (size < 0) return null
        if (!use { it.canResumeUpload }) return null
        return send(path, at, size, time)
    }
    private fun send(path: String, at: Long, size: Long, time: Long): OutputStream {
        val (r, _) = borrow(false)
        val pipe = Pipe(); val end = CompletableFuture<Unit>()
        val src = pipe.reader()
        pool.execute {
            try {
                r.upload(At(src, at), path, at, size, time) { true }
                give(r); memo.put(path, Ent(path.substringAfterLast('/'), false, size, time)); end.complete(Unit)
            } catch (e: Throwable) { val x = wrap(e, r); drop(r); memo.drop(path); runCatching { src.close() }; end.completeExceptionally(x) }
        }
        return object : OutputStream() {
            private var n = at; private var shut = false
            override fun write(b: Int) = write(byteArrayOf(b.toByte()), 0, 1)
            override fun write(b: ByteArray, off: Int, len: Int) {
                if (n + len > size) throw IOException(t("올리는 동안 원본이 커졌습니다", "The source grew while uploading"))
                try { pipe.put(b, off, len) } catch (e: IOException) { throw cause(e) }
                n += len
            }
            private fun cause(e: Throwable): Throwable = try { end.get(5, TimeUnit.SECONDS); e } catch (x: ExecutionException) { x.cause ?: e } catch (x: Exception) { e }
            override fun close() {
                if (shut) return; shut = true
                if (n < size) { pipe.fail(Cancelled()); r.abort(); runCatching { end.get(10, TimeUnit.SECONDS) }; memo.drop(path); return }   // 도중에 그만둠: 쓰던 쪽이 이미 이유를 안다
                pipe.end()
                try { end.get() } catch (e: ExecutionException) { throw e.cause ?: e }
            }
        }
    }
    /** 이어 올릴 때 Remote 는 원본에서 앞부분을 건너뛰려 한다 → 우리는 이미 그 자리부터 넘기므로 건너뛴 척한다 */
    private class At(private val s: InputStream, private var skip: Long) : InputStream() {
        override fun read() = s.read()
        override fun read(b: ByteArray, off: Int, len: Int) = s.read(b, off, len)
        override fun skip(n: Long): Long = if (skip > 0) minOf(n, skip).also { skip -= it } else s.skip(n)
    }

    companion object {
        private const val MAX = 6
        private const val KEEP = 60_000_000_000L
        private val pool = Executors.newCachedThreadPool { r -> Thread(r, "net").apply { isDaemon = true } }
        private val timer = Executors.newSingleThreadScheduledExecutor { r -> Thread(r, "net-idle").apply { isDaemon = true } }
    }
}

/** 크기를 모르는 채 쓰는 것: 앱 임시 파일에 받아 두었다가 닫을 때 보낸다 */
class Spool(dir: File, private val send: (File) -> Unit) : OutputStream() {
    private val f = File.createTempFile("zn-up", ".tmp", dir); private val o = f.outputStream().buffered(1 shl 16); private var shut = false
    override fun write(b: Int) = o.write(b)
    override fun write(b: ByteArray, off: Int, len: Int) = o.write(b, off, len)
    override fun flush() = o.flush()
    override fun close() { if (shut) return; shut = true; try { o.close(); send(f) } finally { f.delete() } }
}
