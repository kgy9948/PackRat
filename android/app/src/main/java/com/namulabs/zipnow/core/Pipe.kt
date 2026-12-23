package com.namulabs.zipnow.core

import java.io.IOException
import java.io.InputStream
import java.io.OutputStream

/** 밀어 넣는 쪽(내려받는 스레드)과 꺼내 가는 쪽을 잇는 통. 한쪽이 그만두면 다른 쪽이 바로 안다 */
class Pipe(cap: Int = 1 shl 20) {
    private val ring = ByteArray(cap); private var r = 0; private var n = 0
    private var ended = false; private var err: Throwable? = null; private var dropped = false
    private val lock = Object()
    /** 읽는 쪽이 끝까지 읽지 않고 닫았다 */
    val closedByReader get() = synchronized(lock) { dropped }

    fun fail(e: Throwable) = synchronized(lock) { if (!ended) { err = e; ended = true }; lock.notifyAll() }
    fun end() = synchronized(lock) { ended = true; lock.notifyAll() }

    fun put(b: ByteArray, off: Int, len: Int) {
        var o = off; var l = len
        while (l > 0) synchronized(lock) {
            while (n == ring.size && !dropped && !ended) lock.wait()
            if (dropped || ended) throw err?.let { IOException(it.message, it) } ?: IOException("pipe closed")
            val w = (r + n) % ring.size; val k = minOf(l, ring.size - n, ring.size - w)
            System.arraycopy(b, o, ring, w, k); n += k; o += k; l -= k; lock.notifyAll()
        }
    }
    val out = object : OutputStream() {
        override fun write(b: Int) = put(byteArrayOf(b.toByte()), 0, 1)
        override fun write(b: ByteArray, off: Int, len: Int) = put(b, off, len)
        override fun close() = end()
    }
    /** onClose: 닫을 때 한 번 (다 읽었는지) */
    fun reader(onClose: (Boolean) -> Unit = {}) = object : InputStream() {
        private var shut = false
        override fun read(): Int { val b = ByteArray(1); return if (read(b, 0, 1) < 0) -1 else b[0].toInt() and 0xff }
        override fun read(b: ByteArray, off: Int, len: Int): Int = synchronized(lock) {
            if (len == 0) return 0
            while (n == 0 && !ended && !dropped) lock.wait()
            if (dropped) throw IOException("closed")
            if (n == 0) { err?.let { throw it as? IOException ?: IOException(it.message, it) }; return -1 }
            val k = minOf(len, n, ring.size - r)
            System.arraycopy(ring, r, b, off, k); r = (r + k) % ring.size; n -= k; lock.notifyAll(); k
        }
        override fun available() = synchronized(lock) { n }
        override fun close() { val done: Boolean; synchronized(lock) { if (shut) return; shut = true; done = ended && n == 0 && err == null; dropped = true; lock.notifyAll() }; onClose(done) }
    }
}

/** 앞에서부터만 읽을 수 있는 것을 오가며 읽기: 조금 앞은 그냥 읽어 넘기고, 멀면 거기서부터 다시 연다. 마지막에 읽은 것은 기억해 둔다 */
class JumpReader(val size: Long, private val open: (Long) -> InputStream) : java.nio.channels.SeekableByteChannel {
    private var ins: InputStream? = null; private var at = 0L; private var pos = 0L; private var live = true
    private val skip = 512 shl 10
    // 뒤쪽 목차(ZIP)처럼 여기저기 조금씩 읽는 것을 위해 64KB 조각을 몇 개 기억한다
    private val memo = object : LinkedHashMap<Long, ByteArray>(32, 0.75f, true) { override fun removeEldestEntry(e: MutableMap.MutableEntry<Long, ByteArray>?) = size > 48 }

    private fun block(i: Long): ByteArray {
        memo[i]?.let { return it }
        val from = i * BLOCK; val want = minOf(BLOCK.toLong(), size - from).toInt()
        var s = ins
        if (s == null || at > from || from - at > skip) { runCatching { s?.close() }; ins = null; s = open(from); ins = s; at = from }
        val b = ByteArray(want)
        try {
            while (at < from) { val k = s.read(b, 0, minOf(b.size.toLong(), from - at).toInt()); if (k < 0) throw Lost(w("파일을 끝까지 읽지 못했습니다", "Couldn't read the whole file")); at += k }
            var n = 0
            while (n < want) { val k = s.read(b, n, want - n); if (k < 0) throw Lost(w("파일을 끝까지 읽지 못했습니다", "Couldn't read the whole file")); n += k; at += k }
        } catch (e: IOException) { runCatching { s.close() }; ins = null; throw e }
        memo[i] = b; return b
    }
    /** off 부터 (끊기면 한 번 다시 열어 본다). 끝이면 -1 */
    @Synchronized fun readAt(off: Long, b: ByteArray, o: Int, len: Int): Int {
        if (!live) throw java.nio.channels.ClosedChannelException()
        if (off >= size) return -1
        var n = 0
        while (n < len && off + n < size) {
            val i = (off + n) / BLOCK
            val x = try { block(i) } catch (e: Lost) { block(i) }
            val s = ((off + n) - i * BLOCK).toInt(); val k = minOf(len - n, x.size - s)
            System.arraycopy(x, s, b, o + n, k); n += k
        }
        return n
    }
    override fun read(dst: java.nio.ByteBuffer): Int { val b = ByteArray(minOf(dst.remaining(), 1 shl 20)); if (b.isEmpty()) return 0; val n = readAt(pos, b, 0, b.size); if (n > 0) { dst.put(b, 0, n); pos += n }; return n }
    override fun write(src: java.nio.ByteBuffer?): Int = throw java.nio.channels.NonWritableChannelException()
    override fun position() = pos
    override fun position(p: Long) = apply { pos = p }
    override fun size() = size
    override fun truncate(size: Long) = throw java.nio.channels.NonWritableChannelException()
    override fun isOpen() = live
    @Synchronized override fun close() { live = false; runCatching { ins?.close() }; ins = null; memo.clear() }
    private companion object { const val BLOCK = 64 shl 10 }
}

/** 방금 읽은 폴더 목록을 잠깐 기억한다 (파일마다 서버에 되묻지 않게). 우리가 바꾼 것은 바로 고쳐 둔다 */
class DirMemo(private val ttl: Long = 8000, private val now: () -> Long = { System.nanoTime() / 1_000_000 }) {
    private class Snap(val time: Long, val map: HashMap<String, Ent>)
    private val dirs = object : LinkedHashMap<String, Snap>(16, 0.75f, true) { override fun removeEldestEntry(e: MutableMap.MutableEntry<String, Snap>?) = size > 64 }
    private fun up(p: String) = p.substringBeforeLast('/').ifEmpty { "/" }
    private fun name(p: String) = p.substringAfterLast('/')
    @Synchronized fun set(dir: String, l: List<Ent>) { dirs[dir] = Snap(now(), HashMap<String, Ent>(l.size * 2).apply { l.forEach { put(it.name, it) } }) }
    /** 아는 폴더면 (있음 → 항목, 없음 → null) 을 담아서, 모르면 null */
    @Synchronized fun get(path: String): Array<Ent?>? { val s = dirs[up(path)] ?: return null; if (now() - s.time > ttl) { dirs.remove(up(path)); return null }; return arrayOf(s.map[name(path)]) }
    @Synchronized fun put(path: String, e: Ent) { dirs[up(path)]?.map?.put(e.name, e) }
    @Synchronized fun drop(path: String) { dirs[up(path)]?.map?.remove(name(path)); dirs.keys.removeAll { it == path || it.startsWith("$path/") } }
    @Synchronized fun move(from: String, to: String) { val e = dirs[up(from)]?.map?.get(name(from)); drop(from); drop(to); if (e != null) put(to, Ent(name(to), e.dir, e.size, e.time, e.link)) else dirs.remove(up(to)) }
    @Synchronized fun clear() = dirs.clear()
}
