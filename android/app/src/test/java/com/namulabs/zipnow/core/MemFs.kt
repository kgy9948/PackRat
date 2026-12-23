package com.namulabs.zipnow.core

import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream

/** 시험용 저장소: 메모리 안. 대소문자를 가리지 않는다 (폰 저장소처럼) */
class MemFs(override val key: String = "mem", var free: Long = Long.MAX_VALUE, val canMove: Boolean = true) : Fs {
    class N(var name: String, val dir: Boolean, var data: ByteArray = ByteArray(0), var time: Long = 1_000_000L, val link: Boolean = false)
    val m = java.util.TreeMap<String, N>().apply { put("/", N("", true)) }
    var corrupt = false
    private fun k(p: String) = p.lowercase()
    private fun par(p: String) = p.substringBeforeLast('/').ifEmpty { "/" }
    private fun ent(n: N) = Ent(n.name, n.dir, if (n.dir) -1 else n.data.size.toLong(), n.time, n.link)
    override fun list(path: String): List<Ent> { val d = m[k(path)] ?: throw IOException("none $path"); if (!d.dir) throw IOException("not dir"); return m.entries.filter { it.key != "/" && par(it.key) == k(path) }.map { ent(it.value) } }
    override fun stat(path: String) = m[k(path)]?.let { ent(it) }
    override fun read(path: String): InputStream = ByteArrayInputStream((m[k(path)] ?: throw java.io.FileNotFoundException(path)).data)
    override fun write(path: String): OutputStream {
        if (m[k(par(path))]?.dir != true) throw IOException("no parent $path")
        val n = m[k(path)]?.also { if (it.dir) throw IOException("is dir") } ?: N(path.substringAfterLast('/'), false).also { m[k(path)] = it }
        n.data = ByteArray(0); n.time = 5_000_000L
        return object : ByteArrayOutputStream() {
            override fun write(b: ByteArray, off: Int, len: Int) { if (used() + len > free) throw IOException("write failed: ENOSPC (No space left on device)"); super.write(b, off, len); n.data = toByteArray() }
            override fun close() { n.data = toByteArray().also { if (corrupt && it.isNotEmpty()) it[0] = (it[0] + 1).toByte() } }
        }
    }
    fun used() = m.values.sumOf { it.data.size.toLong() }
    override fun mkdir(path: String) { if (m[k(path)] != null) { if (!m[k(path)]!!.dir) throw IOException("exists"); return }; if (m[k(par(path))]?.dir != true) throw IOException("no parent"); m[k(path)] = N(path.substringAfterLast('/'), true) }
    override fun delete(path: String) { if (m.keys.any { it != k(path) && it != "/" && par(it) == k(path) }) throw IOException("not empty $path"); m.remove(k(path)) }
    override fun move(from: String, to: String, replace: Boolean): Boolean {
        if (!canMove) return false
        val a = k(from); val b = k(to); val n = m[a] ?: throw java.io.FileNotFoundException(from)
        if (a != b && m[b] != null) { if (!replace || m[b]!!.dir) throw Exists(to); m.remove(b) }
        val sub = m.entries.filter { it.key == a || it.key.startsWith("$a/") }.map { it.key to it.value }
        sub.forEach { m.remove(it.first) }; sub.forEach { m[b + it.first.substring(a.length)] = it.second }
        n.name = to.substringAfterLast('/'); return true
    }
    override fun setTime(path: String, time: Long) { m[k(path)]?.time = time }
    override fun space(path: String) = Space(free - used(), free)

    fun put(path: String, text: String, time: Long = 1_000_000L) { mkdirs(par(path)); m[k(path)] = N(path.substringAfterLast('/'), false, text.toByteArray(), time) }
    fun mkdirs(p: String) { if (p == "/" || m[k(p)] != null) return; mkdirs(par(p)); mkdir(p) }
    fun text(p: String) = m[k(p)]?.data?.toString(Charsets.UTF_8)
    /** 파일만: 경로 → 내용 */
    fun files() = m.filter { !it.value.dir && Guard.TRASH !in it.key }.map { it.key to String(it.value.data) }.toMap()
}

/** 바꾸는 일을 n 번 하고 나면 전원이 꺼진 것처럼 그 뒤로 아무것도 안 됨 (정리도 못 함) */
class KillFs(val inner: MemFs, val life: java.util.concurrent.atomic.AtomicInteger) : Fs by inner {
    class Killed : Error("killed")
    private fun op() { if (life.decrementAndGet() < 0) throw Killed() }
    override fun write(path: String): OutputStream { op(); val o = inner.write(path); return object : OutputStream() {
        override fun write(b: Int) { op(); o.write(b) }
        override fun write(b: ByteArray, off: Int, len: Int) { if (life.get() <= 0) { o.write(b, off, len / 2); o.flush() }; op(); o.write(b, off, len) }
        override fun close() { if (life.get() >= 0) o.close() }
    } }
    override fun write(path: String, size: Long, time: Long) = write(path)
    override fun mkdir(path: String) { op(); inner.mkdir(path) }
    override fun delete(path: String) { op(); inner.delete(path) }
    override fun move(from: String, to: String, replace: Boolean): Boolean { op(); return inner.move(from, to, replace) }
    override fun setTime(path: String, time: Long) { op(); inner.setTime(path, time) }
}

class Host(val journal: Journal? = null, val life: java.util.concurrent.atomic.AtomicInteger? = null, val answer: (Conflict) -> Answer = { throw AssertionError("asked " + it.dst) }) : JobHost {
    var asked = 0
    private fun op() { if (life != null && life.decrementAndGet() < 0) throw KillFs.Killed() }
    override fun ask(c: Conflict): Answer { asked++; return answer(c) }
    override fun done(src: VPath, dst: VPath?) { op(); journal?.done(src, dst) }
    override fun doneAt(src: VPath) = journal?.doneAt(src)
    override fun plan(src: VPath, dst: VPath) { op(); journal?.plan(src, dst) }
    override fun plannedAt(src: VPath) = journal?.plannedAt(src)
    override fun part(p: VPath?) { journal?.part(p) }
    override fun trash(p: VPath) = Trash(VPath(p.fs, "/" + Guard.TRASH))
}
