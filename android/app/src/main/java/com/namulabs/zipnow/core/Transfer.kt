package com.namulabs.zipnow.core

import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.FileNotFoundException
import java.io.IOException
import java.io.OutputStream
import java.security.MessageDigest
import java.util.zip.CRC32

enum class JobKind { COPY, MOVE, TRASH, DELETE }
/** 같은 이름이 있을 때. NEWER = 더 새것일 때만 덮어쓰기 */
enum class Policy { ASK, SKIP, OVERWRITE, RENAME, NEWER }

class JobItem(val src: VPath, val dst: VPath?, val policy: Policy? = null)
class JobSpec(val id: String, val kind: JobKind, val items: List<JobItem>, val policy: Policy = Policy.ASK, val verify: Boolean = false,
              val title: String = "", val time: Long = System.currentTimeMillis(), val why: String = "", val resumed: Boolean = false)

class Conflict(val src: VPath, val srcEnt: Ent, val dst: VPath, val dstEnt: Ent)
class Answer(val policy: Policy, val all: Boolean)

/** 작업이 바깥(화면 · 기록)과 만나는 곳 */
interface JobHost {
    /** 화면에 묻고 답이 올 때까지 기다린다. 취소면 Cancelled */
    fun ask(c: Conflict): Answer
    /** 항목 하나를 끝냈다 (다시 켜졌을 때 건너뛰도록 적어 둔다) */
    fun done(src: VPath, dst: VPath?) {}
    /** 끊기기 전에 끝낸 것이면 어디에 두었는지 ("" = 자리 없음), 아니면 null */
    fun doneAt(src: VPath): String? = null
    /** 이제 여기에 쓰려고 한다 (끊기면 완성된 것인지 다시 볼 수 있게) */
    fun plan(src: VPath, dst: VPath) {}
    fun plannedAt(src: VPath): String? = null
    /** 지금 쓰는 임시 파일 (null = 없음) */
    fun part(p: VPath?) {}
    /** 이 자리의 휴지통. 없으면 null (바로 지워야 함) */
    fun trash(p: VPath): Trash?
}

class JobResult(val files: Int, val skipped: Int, val bytes: Long, val errors: List<String>, val cancelled: Boolean, val trashed: List<Pair<String, String>>)

/**
 * 복사 · 이동 · 휴지통 · 지우기.
 * 안전 규칙: 받는 쪽에는 임시 이름(.zn-part-…)으로 다 쓴 뒤 제 이름으로 바꾸고, 이동은 저장 장치에 내려간 것을 확인한 다음에만 원본을 지운다.
 * 그래서 어느 순간에 꺼져도 원본이나 완성본 가운데 하나는 반드시 남는다.
 */
class Transfer(private val spec: JobSpec, private val host: JobHost, private val ctl: Ctl) {
    private val errors = ArrayList<String>()
    private var files = 0
    private var skipped = 0
    private var all: Policy? = null
    private val trashed = ArrayList<Pair<String, String>>()
    private val move get() = spec.kind == JobKind.MOVE
    private val buf = ByteArray(1 shl 20)

    fun run(): JobResult {
        var stopped = false
        try {
            when (spec.kind) {
                JobKind.COPY, JobKind.MOVE -> transfer()
                JobKind.TRASH -> toTrash()
                JobKind.DELETE -> erase()
            }
        } catch (e: Cancelled) { stopped = true }
        catch (e: Fatal) { errors.add(0, e.message ?: "") }
        return JobResult(files, skipped, ctl.bytes.get(), errors, stopped, trashed)
    }

    private fun fail(name: String, e: Throwable) { errors += name + " — " + reason(e) }
    private inline fun guard(name: String, f: () -> Boolean): Boolean = try { f() } catch (e: Cancelled) { throw e } catch (e: Fatal) { throw e }
        catch (e: Exception) { if (full(e)) throw Fatal(w("저장 공간이 가득 찼습니다. 남은 것은 옮기지 않았습니다.", "Storage is full. The rest was left where it was."), e); fail(name, e); false }

    /* ── 복사 · 이동 ── */

    private class Todo(val item: JobItem, val ent: Ent, val dst: VPath)

    private fun transfer() {
        ctl.phase = w("준비하는 중", "Preparing")
        val todo = ArrayList<Todo>()
        for (it in spec.items) {
            ctl.check()
            guard(it.src.name) {
                val e = it.src.stat() ?: if (spec.resumed && (host.doneAt(it.src) != null || (move && it.dst?.exists() == true))) return@guard true   // 끊기기 전에 이미 옮긴 것
                    else throw FileNotFoundException(w("원본이 없습니다", "The source is gone"))
                var dst = it.dst ?: throw IOException("dst")
                if (move) Guard.blocked(it.src)?.let { r -> throw IOException(r) }
                if (e.dir && !e.link && !dst.same(it.src) && dst.isIn(it.src)) throw IOException(w("폴더를 자기 안으로 넣을 수 없습니다", "Can't put a folder inside itself"))
                if (dst.same(it.src)) { if (move && dst.path == it.src.path) return@guard true; if (!move) dst = dst.parent!! / Paths2.uniqueIn(dst.parent!!, dst.name) }
                dst.parent?.let { p -> if (dst.fs !is Packed) Trash.mkdirs(p) }
                // 같은 저장소 안의 이동은 이름만 바꾸면 끝 (폴더 통째로)
                if (move && it.src.fs.key == dst.fs.key && it.src.fs !is Packed && (dst.stat() == null || dst.same(it.src)) && it.src.fs.move(it.src.path, dst.path)) {
                    ctl.cur = it.src.path; files++; ctl.files.incrementAndGet(); host.done(it.src, dst); return@guard true
                }
                todo += Todo(it, e, dst); true
            }
        }
        if (todo.isEmpty()) return
        // 얼마나 되는지 세기
        ctl.phase = w("크기를 재는 중", "Measuring")
        var n = 0; var b = 0L
        for (t in todo) guard(t.item.src.name) { walk(t.item.src, t.ent) { e -> n++; b += e.size.coerceAtLeast(0) }; true }
        ctl.filesTotal = n + files; ctl.total = b
        space(todo, b)
        ctl.phase = if (move) w("옮기는 중", "Moving") else w("복사하는 중", "Copying")
        val packed = todo.filter { it.dst.fs is Packed }
        val bulk = todo.filter { it.dst.fs !is Packed && it.item.src.fs is Bulk }
        for (g in packed.groupBy { it.dst.fs.key }.values) guard(g[0].dst.name) { pack(g); true }
        for (g in bulk.groupBy { it.item.src.fs.key }.values) guard(g[0].item.src.name) { unpack(g); true }
        for (t in todo) if (t.dst.fs !is Packed && t.item.src.fs !is Bulk) guard(t.item.src.name) { node(t.item.src, t.ent, t.dst, t.item.policy) }
    }

    private fun walk(p: VPath, e: Ent, f: (Ent) -> Unit) {
        ctl.check()
        if (!e.dir || e.link) { f(e); return }
        ctl.cur = p.path
        p.fs.each(p.path) { l -> for (c in l) if (c.dir && !c.link) walk(p / c.name, c, f) else f(c) }
    }

    private fun sameVolume(a: VPath, b: VPath) = a.fs.key == b.fs.key && (a.fs !== LocalFs || Guard.volRoot(a.path) == Guard.volRoot(b.path))
    /** 이름만 바꾸면 되는 것 · 건너뛸 수 있는 것은 빼고, 모자라면 시작하기 전에 알린다 */
    private fun space(todo: List<Todo>, all: Long) {
        if (spec.resumed || spec.policy == Policy.SKIP || spec.policy == Policy.NEWER) return
        val dst = todo[0].dst
        val need = if (move && todo.all { sameVolume(it.item.src, it.dst) }) return else all
        val s = runCatching { dst.fs.space(dst.parent!!.path) }.getOrNull() ?: return
        if (need > s.free) throw Fatal(w("받는 곳의 공간이 모자랍니다: ${size(need)} 필요, ${size(s.free)} 남음", "Not enough space: needs ${size(need)}, ${size(s.free)} free"))
    }

    /** 끝까지 다 옮겼으면 true (빠진 것이 있으면 원본 폴더를 남긴다) */
    private fun node(src: VPath, e: Ent, dst: VPath, pol: Policy?): Boolean {
        ctl.check()
        ctl.cur = src.path
        return if (e.link) link(src, e, dst, pol) else if (e.dir) dir(src, dst, e, pol) else file(src, e, dst, pol)
    }

    private fun decide(src: VPath, e: Ent, dst: VPath, old: Ent, pol: Policy?): Policy {
        val p = pol?.takeIf { it != Policy.ASK } ?: all ?: spec.policy
        if (p != Policy.ASK) return p
        val a = host.ask(Conflict(src, e, dst, old))
        ctl.check()
        val r = if (a.policy == Policy.ASK) Policy.SKIP else a.policy
        if (a.all) all = r
        return r
    }

    /** 있는 이름을 어떻게 할지 → (쓸 경로, 덮어쓰기인지). null = 건너뜀 */
    private fun place(src: VPath, e: Ent, dst: VPath, old: Ent, pol: Policy?): Pair<VPath, Boolean>? {
        fun other() = dst.parent!!.let { it / Paths2.uniqueIn(it, dst.name) } to false
        return when (decide(src, e, dst, old, pol)) {
            Policy.OVERWRITE -> if (old.dir || e.dir) other() else dst to true
            Policy.RENAME -> other()
            Policy.NEWER -> if (e.time > old.time + 2000 && !old.dir && !e.dir) dst to true else null   // FAT 는 2초 단위
            else -> null
        }
    }

    private fun dir(src: VPath, dst0: VPath, e: Ent, pol: Policy?): Boolean {
        var dst = dst0
        var old = dst.stat()
        if (old != null && !old.dir) { dst = (place(src, e, dst, old, pol) ?: run { skip(src, e); return false }).first; old = dst.stat() }
        if (old == null) {
            if (move && src.fs.key == dst.fs.key && src.fs.move(src.path, dst.path)) { walk(dst, e) { files++; ctl.files.incrementAndGet(); ctl.bytes.addAndGet(it.size.coerceAtLeast(0)) }; return true }
            dst.fs.mkdir(dst.path)
        }
        var whole = true
        for (c in src.fs.list(src.path)) whole = guard(c.name) { node(src / c.name, c, dst / c.name, pol) } && whole
        if (old == null) dst.fs.setTime(dst.path, e.time)
        if (move && whole) guard(src.name) { src.fs.delete(src.path); true }
        return whole
    }

    private fun skip(src: VPath, e: Ent) { walk(src, e) { skipped++; ctl.files.incrementAndGet(); ctl.bytes.addAndGet(it.size.coerceAtLeast(0)) } }

    private fun link(src: VPath, e: Ent, dst: VPath, pol: Policy?): Boolean {
        // 링크가 가리키는 곳을 따라가면 엉뚱한 것을 옮기거나 끝없이 돌 수 있다 → 같은 저장소 이동만, 나머지는 남겨 두고 알린다
        if (move && src.fs.key == dst.fs.key && dst.stat() == null && src.fs.move(src.path, dst.path)) { files++; return true }
        errors += src.name + " — " + w("바로 가기(링크)라서 그대로 두었습니다", "is a link, left as it is"); skipped++
        return false
    }

    private fun file(src: VPath, e: Ent, dst0: VPath, pol: Policy?): Boolean {
        if (spec.resumed) host.doneAt(src)?.let { at ->
            if (!move) { ctl.bytes.addAndGet(e.size.coerceAtLeast(0)); files++; return true }
            // 완성본이 그대로 있으면 지우다 만 원본만 마저 지운다
            val d = at.substringAfter('|', "").ifEmpty { null }?.let { VPath(dst0.fs, it) }
            if (d != null && d.stat()?.size == e.size) return finish(src, e, d)
        }
        // 제 이름까지 붙였지만 '끝냄' 을 적기 전에 꺼진 것
        if (spec.resumed) host.plannedAt(src)?.substringAfter('|', "")?.ifEmpty { null }?.let { VPath(dst0.fs, it) }?.let { d -> val x = d.stat(); if (x != null && !x.dir && x.size == e.size && sameContent(src, d)) return finish(src, e, d) }
        var dst = dst0; var replace = false
        val old = dst.stat()
        if (old != null) {
            // 끊긴 작업을 이어 할 때: 이미 다 복사된 것은 묻지 않고 마무리만
            if (spec.resumed && !old.dir && old.size == e.size && sameContent(src, dst)) return finish(src, e, dst)
            val p = place(src, e, dst, old, pol) ?: run { skip(src, e); return false }
            dst = p.first; replace = p.second
        }
        if (move && src.fs.key == dst.fs.key && src.fs.move(src.path, dst.path, replace)) { ctl.bytes.addAndGet(e.size.coerceAtLeast(0)); files++; ctl.files.incrementAndGet(); host.done(src, dst); return true }
        host.plan(src, dst)
        if (src.fs.remote || dst.fs.remote) copyNet(src, e, dst, replace) else copyFile(src, e, dst, replace)
        files++; ctl.files.incrementAndGet()
        if (!move) { host.done(src, dst); return true }
        val now = src.stat()
        if (now == null || now.size != e.size || now.time != e.time) throw IOException(w("옮기는 동안 원본이 바뀌어 원본을 남겨 두었습니다", "The original changed while moving, so it was kept"))
        host.done(src, dst)
        src.fs.delete(src.path)
        return true
    }
    private fun finish(src: VPath, e: Ent, dst: VPath): Boolean {
        ctl.bytes.addAndGet(e.size.coerceAtLeast(0)); files++; ctl.files.incrementAndGet(); host.done(src, dst)
        if (move) src.fs.delete(src.path)
        return true
    }

    private fun copyFile(src: VPath, e: Ent, dst: VPath, replace: Boolean) =
        put(dst, replace, e.time) { out ->
            val n = src.fs.read(src.path).use { i -> var t = 0L; while (true) { val k = i.read(buf); if (k < 0) break; out.write(buf, 0, k); t += k; ctl.add(k.toLong()) }; t }
            if (e.size >= 0 && n < e.size) throw IOException(w("원본을 끝까지 읽지 못했습니다", "Couldn't read the whole file"))
        }

    /* ── 서버 · 클라우드: 끊기면 다시 연결해 이어서, 앱이 꺼졌다 켜져도 쓰다 만 데부터 ── */

    private fun copyNet(src: VPath, e: Ent, dst: VPath, replace: Boolean) {
        val whole = dst.fs.atomic && e.size >= 0       // 다 올라가야 보이는 곳은 제 이름으로 바로
        val part = if (whole) dst else dst.parent!! / netPart(spec.id, dst, e)
        if (!whole) host.part(part)
        var keep = false
        try {
            val base = ctl.bytes.get()
            if (!dst.fs.direct(src, part, e, ctl) && !src.fs.direct(src, part, e, ctl)) {
                var at = if (whole || !spec.resumed) 0L else resumeAt(src, part, e)
                var tries = 0; var again = false; val label = ctl.phase
                while (true) {
                    ctl.bytes.set(base + at)
                    val from = at
                    try { stream(src, e, part, at); break }
                    catch (x: IOException) {
                        if (x is Cancelled || x is Fatal || full(x)) throw x
                        if (!lost(x)) { if (from == 0L || again) throw x; again = true; at = 0; continue }      // 이어 쓰기를 못 하는 서버: 처음부터 다시
                        if (ctl.bytes.get() - base > from + (1 shl 20)) tries = 0      // 그사이 나아갔으면 처음부터 다시 센다
                        if (++tries > WAITS.size) { keep = !whole; throw x }
                        ctl.phase = lostText()
                        val until = System.nanoTime() + WAITS[tries - 1] * 1_000_000_000L * waitScale / 100
                        while (System.nanoTime() < until) { ctl.check(); Thread.sleep(50) }
                        ctl.phase = label
                        at = if (whole || again) 0 else runCatching { part.stat()?.size }.getOrNull()?.takeIf { it in 1..maxOf(0, e.size) } ?: 0
                    }
                }
            }
            if (e.size >= 0) part.stat().let { if (it == null || it.size >= 0 && it.size != e.size) throw IOException(w("옮긴 크기가 원본과 다릅니다. 다시 해 주세요", "The copy has a different size. Please try again")) }
            if (spec.verify) {
                ctl.phase = w("같은지 확인하는 중", "Verifying")
                val same = sameContent(src, part)
                ctl.phase = if (move) w("옮기는 중", "Moving") else w("복사하는 중", "Copying")
                if (!same) throw IOException(w("복사한 내용이 원본과 다릅니다. 다시 해 주세요", "The copy doesn't match the original. Please try again"))
            }
            part.fs.setTime(part.path, e.time)
            if (!whole && !dst.fs.move(part.path, dst.path, replace)) throw IOException(w("이름을 바꾸지 못했습니다", "Couldn't rename the finished copy"))
        } catch (x: Throwable) { if (!keep && !whole) runCatching { if (part.exists()) dst.fs.delete(part.path) }; throw x }
        finally { host.part(null) }
    }

    private fun stream(src: VPath, e: Ent, part: VPath, at: Long) {
        val out = if (at > 0) part.fs.append(part.path, at, e.size, e.time) else part.fs.write(part.path, e.size, e.time)
        if (out == null) { ctl.bytes.addAndGet(-at); return stream(src, e, part, 0) }
        out.use { o ->
            var n = at
            (if (at > 0) src.fs.read(src.path, at) else src.fs.read(src.path)).use { i -> while (true) { val k = i.read(buf); if (k < 0) break; o.write(buf, 0, k); n += k; ctl.add(k.toLong()) } }
            if (e.size >= 0 && n < e.size) throw Lost(w("원본을 끝까지 읽지 못했습니다", "Couldn't read the whole file"))
            if (move) part.fs.sync(o)
        }
    }

    /** 지난번에 쓰다 만 것이 이 원본의 앞부분이 맞으면 그 크기. 끝 256KB 를 서로 견주어 본다 */
    private fun resumeAt(src: VPath, part: VPath, e: Ent): Long = runCatching {
        val n = part.stat()?.size ?: return 0
        if (n < (1 shl 20) || n > e.size) return 0
        val from = n - (256 shl 10); val a = ByteArray(256 shl 10); val b = ByteArray(256 shl 10)
        val x = part.fs.read(part.path, from).use { full(it, a) }; val y = src.fs.read(src.path, from).use { full(it, b) }
        if (x == a.size && y == b.size && a.contentEquals(b)) n else 0
    }.getOrElse { if (it is Cancelled) throw it; 0L }

    /** 임시 이름으로 쓰고 → (확인) → 제 이름으로 */
    private fun put(dst: VPath, replace: Boolean, time: Long, pump: (OutputStream) -> Unit) {
        val md = if (spec.verify) MessageDigest.getInstance("SHA-256") else null
        fun write(at: VPath) {
            val out = dst.fs.write(at.path, -1, time)
            out.use { o ->
                pump(if (md == null) o else object : OutputStream() {
                    override fun write(b: Int) { md.update(b.toByte()); o.write(b) }
                    override fun write(b: ByteArray, off: Int, len: Int) { md.update(b, off, len); o.write(b, off, len) }
                })
                if (move || spec.verify) dst.fs.sync(o)
            }
            if (md != null) {
                ctl.phase = w("같은지 확인하는 중", "Verifying")
                val want = md.digest(); val got = MessageDigest.getInstance("SHA-256")
                dst.fs.read(at.path).use { i -> while (true) { ctl.check(); val k = i.read(buf); if (k < 0) break; got.update(buf, 0, k) } }
                ctl.phase = if (move) w("옮기는 중", "Moving") else w("복사하는 중", "Copying")
                if (!want.contentEquals(got.digest())) throw IOException(w("복사한 내용이 원본과 다릅니다. 다시 해 주세요", "The copy doesn't match the original. Please try again"))
            }
        }
        val part = dst.parent!! / partName(spec.id, dst)
        host.part(part)
        try {
            write(part)
            dst.fs.setTime(part.path, time)
            if (!dst.fs.move(part.path, dst.path, replace)) {
                // 이름을 바꿀 수 없는 저장소: 다 쓴 임시 파일에서 제 이름으로 한 번 더 복사
                try {
                    dst.fs.write(dst.path).use { o -> dst.fs.read(part.path).use { i -> while (true) { ctl.check(); val k = i.read(buf); if (k < 0) break; o.write(buf, 0, k) } }; if (move) dst.fs.sync(o) }
                } catch (e: Throwable) { if (!replace) runCatching { dst.fs.delete(dst.path) }; throw e }
                runCatching { dst.fs.delete(part.path) }
            }
        } catch (e: Throwable) { runCatching { if (part.exists()) dst.fs.delete(part.path) }; throw e }
        finally { host.part(null) }
    }

    private fun sameContent(a: VPath, b: VPath): Boolean = runCatching {
        a.fs.read(a.path).buffered(1 shl 16).use { x -> b.fs.read(b.path).buffered(1 shl 16).use { y ->
            val p = ByteArray(1 shl 16); val q = ByteArray(1 shl 16)
            while (true) { ctl.check(); val n = full(x, p); val m = full(y, q); if (n != m) return@runCatching false; if (n == 0) return@runCatching true; for (i in 0 until n) if (p[i] != q[i]) return@runCatching false }
            @Suppress("UNREACHABLE_CODE") true
        } }
    }.getOrElse { if (it is Cancelled) throw it; false }
    private fun full(i: java.io.InputStream, b: ByteArray): Int { var r = 0; while (r < b.size) { val k = i.read(b, r, b.size - r); if (k < 0) break; r += k }; return r }

    /* ── 압축 파일에서 꺼내기: 한 번에 앞에서부터 ── */

    private fun unpack(g: List<Todo>) {
        val fs = g[0].item.src.fs
        val map = HashMap<String, Triple<VPath, Boolean, Ent>>()
        val times = ArrayList<Pair<VPath, Long>>()
        fun plan(src: VPath, e: Ent, dst0: VPath, pol: Policy?) {
            ctl.check()
            if (host.doneAt(src) != null) return
            var dst = dst0
            val old = dst.stat()
            if (e.dir) {
                if (old != null && !old.dir) dst = (place(src, e, dst, old, pol) ?: run { skip(src, e); return }).first
                if (dst.stat() == null) dst.fs.mkdir(dst.path)
                times += dst to e.time
                for (c in fs.list(src.path)) guard(c.name) { plan(src / c.name, c, dst / c.name, pol); true }
            } else {
                val p = if (old == null) dst to false else place(src, e, dst, old, pol) ?: run { skip(src, e); return }
                map[src.path] = Triple(p.first, p.second, e)
            }
        }
        for (t in g) guard(t.item.src.name) { plan(t.item.src, t.ent, t.dst, t.item.policy); true }
        if (map.isEmpty()) return
        (fs as Bulk).readAll({ it in map }, { path, pump ->
            val (dst, rep, e) = map.remove(path) ?: return@readAll
            ctl.cur = path
            guard(dst.name) {
                put(dst, rep, e.time) { o -> pump(object : OutputStream() {
                    override fun write(b: Int) { o.write(b); ctl.add(1) }
                    override fun write(b: ByteArray, off: Int, len: Int) { o.write(b, off, len); ctl.add(len.toLong()) }
                }) }
                files++; ctl.files.incrementAndGet(); host.done(VPath(fs, path), dst); true
            }
        }, ctl)
        map.keys.forEach { errors += it.substringAfterLast('/') + " — " + w("압축 파일에서 찾지 못했습니다", "not found in the archive") }
        times.asReversed().forEach { (p, t) -> p.fs.setTime(p.path, t) }
        if (move && errors.isEmpty() && skipped == 0 && fs.writable && fs is Packed) {
            val gone = g.map { it.item.src.path }.toSet()
            if (fs.hides(gone)) errors += w("꺼내지 못한 것(같은 이름 · 링크)이 있어 압축 파일 안의 것은 그대로 두었습니다", "Some things couldn't be taken out (same name, links), so the ones in the archive were kept")
            else fs.edit(emptyList(), gone, emptyMap(), ctl)
        }
    }

    /* ── 압축 파일에 넣기 ── */

    private fun pack(g: List<Todo>) {
        val fs = g[0].dst.fs
        if (!fs.writable) throw IOException(w("이 압축 파일에는 넣을 수 없습니다 (읽기 전용)", "This archive is read-only"))
        val add = ArrayList<Packed.Add>(); val remove = HashSet<String>(); val from = ArrayList<Pair<VPath, Ent>>()
        fun plan(src: VPath, e: Ent, dst0: VPath, pol: Policy?) {
            ctl.check()
            if (e.link) { errors += src.name + " — " + w("바로 가기(링크)라서 넣지 않았습니다", "is a link, not added"); return }
            var dst = dst0
            val old = dst.stat()
            if (e.dir) {
                if (old != null && !old.dir) dst = (place(src, e, dst, old, pol) ?: run { skip(src, e); return }).first
                if (dst.stat() == null) add += Packed.Add(null, dst.path, true, 0, e.time)
                for (c in src.fs.list(src.path)) guard(c.name) { plan(src / c.name, c, dst / c.name, pol); true }
            } else {
                if (old != null) { val p = place(src, e, dst, old, pol) ?: run { skip(src, e); return }; if (p.second) remove += dst.path; dst = p.first }
                add += Packed.Add(src, dst.path, false, e.size, e.time); from += src to e
            }
        }
        for (t in g) guard(t.item.src.name) { plan(t.item.src, t.ent, t.dst, t.item.policy); true }
        if (add.isEmpty()) return
        ctl.phase = w("압축 파일에 넣는 중", "Adding to the archive")
        (fs as Packed).edit(add, remove, emptyMap(), ctl, verify = move || spec.verify)
        files += from.size; ctl.files.addAndGet(from.size)
        if (move) {
            // 압축 파일이 완성된 뒤에만, 그동안 바뀌지 않은 원본만 지운다
            for ((p, e) in from) guard(p.name) { val now = p.stat(); if (now == null || now.size != e.size || now.time != e.time) throw IOException(w("그동안 원본이 바뀌어 남겨 두었습니다", "Changed meanwhile, kept")); p.fs.delete(p.path); true }
            if (skipped == 0 && errors.isEmpty()) for (t in g) if (t.ent.dir) guard(t.item.src.name) { emptyDirs(t.item.src); true }
        }
    }
    private fun emptyDirs(p: VPath) { for (c in p.fs.list(p.path)) if (c.dir && !c.link) emptyDirs(p / c.name); p.fs.delete(p.path) }

    /* ── 휴지통 · 지우기 ── */

    private fun toTrash() {
        ctl.phase = w("휴지통으로 옮기는 중", "Moving to the bin"); ctl.filesTotal = spec.items.size
        for (it in spec.items) {
            ctl.check(); ctl.cur = it.src.path
            if (host.doneAt(it.src) != null) { ctl.files.incrementAndGet(); continue }
            guard(it.src.name) {
                Guard.blocked(it.src)?.let { r -> throw IOException(r) }
                val e = it.src.stat() ?: return@guard true
                val tr = host.trash(it.src) ?: throw IOException(w("이 저장소에는 휴지통을 만들 수 없습니다", "This storage has no bin"))
                if (it.src.isIn(tr.root)) throw IOException(w("이미 휴지통에 있습니다", "Already in the bin"))
                var n = 0; var b = 0L
                walk(it.src, e) { c -> n++; b += c.size.coerceAtLeast(0) }
                val slot = tr.slot(it.src, e, b, n, spec.why)
                try {
                    if (!it.src.fs.move(it.src.path, slot.path)) throw IOException(w("휴지통으로 옮기지 못해 그대로 두었습니다", "Couldn't be moved to the bin, left in place"))
                } catch (x: Throwable) { tr.drop(slot); throw x }
                files += maxOf(1, n); ctl.files.incrementAndGet(); ctl.bytes.addAndGet(b)
                trashed += tr.root.key to slot.parent!!.name
                host.done(it.src, slot); true
            }
        }
    }

    private fun erase() {
        ctl.phase = w("지우는 중", "Deleting")
        for (g in spec.items.filter { it.src.fs is Packed }.groupBy { it.src.fs.key }.values) guard(g[0].src.name) {
            (g[0].src.fs as Packed).edit(emptyList(), g.map { it.src.path }.toSet(), emptyMap(), ctl); files += g.size; true
        }
        for (it in spec.items) if (it.src.fs !is Packed) guard(it.src.name) {
            Guard.blocked(it.src)?.let { r -> throw IOException(r) }
            eraseTree(it.src, it.src.stat() ?: return@guard true); host.done(it.src, null); true
        }
    }
    /** 하나가 안 지워져도 나머지는 계속 */
    private fun eraseTree(p: VPath, e: Ent): Boolean {
        ctl.check(); ctl.cur = p.path
        if (e.dir && !e.link && p.fs.remote && p.fs.purge(p.path)) { files++; ctl.files.incrementAndGet(); return true }
        var ok = true
        if (e.dir && !e.link) for (c in p.fs.list(p.path)) ok = guard(c.name) { eraseTree(p / c.name, c) } && ok
        if (!ok) return false
        p.fs.delete(p.path)
        if (!e.dir) { files++; ctl.files.incrementAndGet(); ctl.bytes.addAndGet(e.size.coerceAtLeast(0)) }
        return true
    }

    companion object {
        fun partName(id: String, dst: VPath) = Guard.PART + id + "-" + java.lang.Long.toHexString(CRC32().apply { update(dst.path.toByteArray()) }.value)
        /** 끊겼을 때 다시 잇기까지 기다리는 초. 시험에서는 waitScale(%) 로 줄인다 */
        fun lostText() = w("연결이 끊겨 다시 잇는 중", "Connection lost, reconnecting")
        private val WAITS = longArrayOf(1, 3, 8, 15, 30)
        @Volatile var waitScale = 100L
        private fun crc(s: String) = java.lang.Long.toHexString(CRC32().apply { update(s.toByteArray()) }.value)
        /** 이어 받을 수 있는 임시 파일: 원본의 크기 · 시각이 이름에 들어 있어, 원본이 바뀌면 다른 파일이 된다 */
        fun netPart(id: String, dst: VPath, e: Ent) = partName(id, dst) + "-n" + crc("${e.size}/${e.time}")
        private val NET = Regex(""".*-n[0-9a-f]{1,8}$""")
        fun isNetPart(name: String) = name.startsWith(Guard.PART) && NET.matches(name)
        fun lost(e: Throwable) = generateSequence(e) { it.cause }.any { it is Lost }
        fun full(e: Throwable) = generateSequence(e) { it.cause }.any { x -> x.message?.let { "ENOSPC" in it || "No space left" in it || "EDQUOT" in it } == true }
        fun reason(e: Throwable): String {
            val m = generateSequence(e) { it.cause }.mapNotNull { it.message }.joinToString(" ")
            return when {
                "EFBIG" in m || "File too large" in m -> w("파일이 너무 커서 이 저장소에 넣을 수 없습니다 (FAT32 는 4GB 까지)", "Too big for this storage (FAT32 allows up to 4 GB)")
                "EROFS" in m || "Read-only file system" in m -> w("읽기 전용 저장소입니다", "The storage is read-only")
                "EACCES" in m || "Permission denied" in m || e is SecurityException -> w("접근할 권한이 없습니다", "No permission")
                "EIO" in m || "ENODEV" in m || "I/O error" in m -> w("저장소를 읽거나 쓰지 못했습니다 (빠졌거나 고장)", "The storage couldn't be read or written (removed or failing)")
                e is FileNotFoundException -> e.message?.takeIf { !it.startsWith("/") } ?: w("파일이 없거나 접근할 수 없습니다", "Missing or not accessible")
                else -> e.message ?: e.javaClass.simpleName
            }
        }
        fun size(b: Long): String { var v = b.toDouble(); var i = 0; val u = listOf("B", "KB", "MB", "GB", "TB"); while (v >= 1024 && i < 4) { v /= 1024; i++ }; return if (i == 0) "$b B" else String.format(java.util.Locale.US, if (v >= 100) "%.0f %s" else "%.1f %s", v, u[i]) }
    }
}

/** 작업 기록: 앱이 꺼져도 다시 켜서 이어 할 수 있게 (앱 전용 폴더의 파일 두 개: 할 일 · 한 일) */
class Journal(private val dir: File, val id: String) {
    private val spec = File(dir, "$id.json"); private val log = File(dir, "$id.log")
    private var out: java.io.FileWriter? = null
    private val done = HashMap<String, String>(); private val plan = HashMap<String, String>()

    fun start(s: JobSpec) {
        dir.mkdirs()
        if (s.resumed) { load(); return }
        val a = JSONArray(); s.items.forEach { a.put(JSONObject().put("s", it.src.key).put("d", it.dst?.key ?: JSONObject.NULL).apply { if (it.policy != null) put("p", it.policy.name) }) }
        val o = JSONObject().put("id", s.id).put("kind", s.kind.name).put("policy", s.policy.name).put("verify", s.verify).put("title", s.title).put("time", s.time).put("why", s.why).put("items", a)
        val tmp = File(dir, "$id.tmp"); tmp.writeText(o.toString()); if (!tmp.renameTo(spec)) throw IOException("journal")
    }
    private fun load() { if (log.exists()) log.forEachLine { val m = if (it.startsWith("D ")) done else if (it.startsWith("T ")) plan else return@forEachLine; val p = it.substring(2).split('\t'); if (p.size == 2) m[dec(p[0])] = dec(p[1]) } }
    @Synchronized private fun line(s: String) { val w = out ?: java.io.FileWriter(log, true).also { out = it }; w.write(s + "\n"); w.flush() }
    fun done(src: VPath, dst: VPath?) = line("D " + enc(src.key) + "\t" + enc(dst?.key ?: ""))
    fun doneAt(src: VPath): String? = done[src.key]
    fun plan(src: VPath, dst: VPath) = line("T " + enc(src.key) + "\t" + enc(dst.key))
    fun plannedAt(src: VPath): String? = plan[src.key]
    fun part(p: VPath?) { if (p != null) line("P " + enc(p.key)) }
    /** 쓰다 만 임시 파일들 */
    fun parts(): List<String> = if (log.exists()) log.readLines().filter { it.startsWith("P ") }.map { dec(it.substring(2)) }.distinct().takeLast(1) else emptyList()
    fun close(delete: Boolean) { runCatching { out?.close() }; out = null; if (delete) { spec.delete(); log.delete() } }

    companion object {
        private fun enc(s: String) = s.replace("\\", "\\\\").replace("\n", "\\n").replace("\t", "\\t")
        private fun dec(s: String): String { val b = StringBuilder(); var i = 0; while (i < s.length) { if (s[i] == '\\' && i + 1 < s.length) { b.append(when (s[i + 1]) { 'n' -> '\n'; 't' -> '\t'; else -> s[i + 1] }); i += 2 } else b.append(s[i++]) }; return b.toString() }
        /** 끝나지 못한 작업들. find: 저장해 둔 위치 글자 → 위치 (저장소가 없으면 null) */
        fun pending(dir: File, find: (String) -> VPath?): List<Pair<String, JobSpec?>> = dir.listFiles { f -> f.name.endsWith(".json") }.orEmpty().sortedBy { it.lastModified() }.map { f ->
            val id = f.name.removeSuffix(".json")
            id to runCatching {
                val o = JSONObject(f.readText()); val a = o.getJSONArray("items")
                val items = (0 until a.length()).map { i -> a.getJSONObject(i).let { x -> JobItem(find(x.getString("s"))!!, if (x.isNull("d")) null else find(x.getString("d"))!!, x.optString("p").ifEmpty { null }?.let { Policy.valueOf(it) }) } }
                JobSpec(id, JobKind.valueOf(o.getString("kind")), items, Policy.valueOf(o.getString("policy")), o.optBoolean("verify"), o.optString("title"), o.optLong("time"), o.optString("why"), resumed = true)
            }.getOrNull()
        }
        fun forget(dir: File, id: String) { File(dir, "$id.json").delete(); File(dir, "$id.log").delete(); File(dir, "$id.tmp").delete() }
    }
}
