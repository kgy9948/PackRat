// 저장 공간 검사: 폴더 나무 한 번 읽기 → 지도 · 큰 파일 · 안 쓰는 파일 · 빈 폴더 · 정크가 모두 이것을 함께 쓴다
package com.namulabs.zipnow.core

import java.util.concurrent.ConcurrentLinkedDeque
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong

class FileRec(val name: String, val size: Long, val time: Long)
class DirNode(val name: String, val parent: DirNode?, val time: Long) {
    @Volatile var files: List<FileRec> = emptyList()
    @Volatile var dirs: List<DirNode> = emptyList()
    var size = 0L; var count = 0; var dirCount = 0
    /** 읽지 못했거나 일부러 건너뛴 폴더 (비었다고 보면 안 됨) */
    @Volatile var closed = false
    /** 링크처럼 세지 않은 것이 들어 있음 */
    @Volatile var other = false
    val path: String get() = if (parent == null) name else Paths2.join(parent.path, this.name)
}
class Hit(val path: String, val size: Long, val time: Long, val dir: Boolean = false, val files: Int = 1, val note: String = "") {
    val name get() = path.substringAfterLast('/')
}

object Scanner {
    class Live { val files = AtomicInteger(); val bytes = AtomicLong(); @Volatile var cur = ""
        /** 맨 위 폴더마다 지금까지 센 크기 (검사하는 동안 지도에 보여 줌) */
        val top = java.util.concurrent.ConcurrentHashMap<String, AtomicLong>() }

    /** 링크는 따라가지 않는다. skip(경로) = 들어가지 않을 폴더 */
    fun scan(root: VPath, ctl: Ctl, live: Live = Live(), threads: Int = 4, skip: (String) -> Boolean = Guard::skipScan): DirNode {
        val top = DirNode(root.path, null, root.stat()?.time ?: 0)
        class Todo(val node: DirNode, val path: String, val key: String?)
        val queue = ConcurrentLinkedDeque<Todo>().apply { add(Todo(top, root.path, null)) }
        val left = AtomicInteger(1)
        val fatal = java.util.concurrent.atomic.AtomicReference<Throwable?>()
        fun work() {
            while (left.get() > 0 && fatal.get() == null) {
                val t = queue.pollLast()
                if (t == null) { Thread.sleep(1); continue }
                try {
                    ctl.check()
                    live.cur = t.path
                    val fs = ArrayList<FileRec>(); val ds = ArrayList<DirNode>()
                    var sum = 0L
                    for (e in root.fs.list(t.path)) {
                        if (e.link) { t.node.other = true; continue }
                        if (e.dir) ds += DirNode(e.name, t.node, e.time)
                        else { fs += FileRec(e.name, e.size.coerceAtLeast(0), e.time); sum += e.size.coerceAtLeast(0) }
                    }
                    t.node.files = fs; t.node.dirs = ds
                    live.files.addAndGet(fs.size); live.bytes.addAndGet(sum)
                    if (t.key != null) live.top.getOrPut(t.key) { AtomicLong() }.addAndGet(sum)
                    for (d in ds) {
                        val p = Paths2.join(t.path, d.name)
                        if (skip(p)) { d.closed = true; continue }
                        left.incrementAndGet(); queue.add(Todo(d, p, t.key ?: d.name))
                    }
                } catch (e: Cancelled) { fatal.compareAndSet(null, e) }
                catch (e: Exception) { t.node.closed = true; if (t.node === top) fatal.compareAndSet(null, e) }
                finally { left.decrementAndGet() }
            }
        }
        val n = if (root.fs === LocalFs) threads else 2
        val ts = (1 until n).map { Thread({ work() }, "scan-$it").apply { isDaemon = true; start() } }
        work(); ts.forEach { it.join() }
        fatal.get()?.let { throw it }
        total(top)
        return top
    }

    private fun total(d: DirNode) {
        var s = 0L; var c = 0; var n = 0
        for (f in d.files) { s += f.size; c++ }
        for (k in d.dirs) { total(k); s += k.size; c += k.count; n += k.dirCount + 1 }
        d.size = s; d.count = c; d.dirCount = n
    }

    fun each(d: DirNode, f: (DirNode, FileRec) -> Unit) { for (x in d.files) f(d, x); for (k in d.dirs) each(k, f) }
    private fun hit(d: DirNode, f: FileRec) = Hit(Paths2.join(d.path, f.name), f.size, f.time)

    /** 큰 파일: 위에서부터 top 개 */
    fun large(tree: DirNode, min: Long, top: Int = 1000, ok: (String) -> Boolean = { true }): List<Hit> {
        val q = java.util.PriorityQueue<Pair<DirNode, FileRec>>(compareBy { it.second.size })
        each(tree) { d, f -> if (f.size >= min && (q.size < top || f.size > q.peek()!!.second.size)) { q.add(d to f); if (q.size > top) q.poll() } }
        return q.map { hit(it.first, it.second) }.filter { ok(it.path) }.sortedByDescending { it.size }
    }

    /** 안 쓰는 파일: 마지막으로 바뀐 지 오래된 것 (휴대폰 저장소는 연 시간을 기록하지 않는다) */
    fun unused(tree: DirNode, before: Long, min: Long, top: Int = 5000, ok: (String) -> Boolean = { true }): List<Hit> {
        val out = ArrayList<Hit>()
        fun go(d: DirNode) {
            if (d.parent != null && d.name.startsWith(".")) return
            for (f in d.files) if (f.time in 1 until before && f.size >= min && !f.name.startsWith(".")) out += hit(d, f)
            d.dirs.forEach { go(it) }
        }
        go(tree)
        return out.filter { ok(it.path) }.sortedByDescending { it.size }.take(top)
    }

    /** 빈 폴더: 파일이 하나도 없는 폴더 (빈 폴더만 든 것 포함) 가운데 가장 바깥 것. 숨김 · 표준 폴더 · 못 읽은 폴더는 빼고 */
    fun empty(tree: DirNode, ok: (String) -> Boolean = { true }): List<Hit> {
        val out = ArrayList<Hit>()
        fun keep(d: DirNode): Boolean = d.name.startsWith(".") || d.closed || d.other || !ok(d.path)
        fun isEmpty(d: DirNode): Boolean = d.files.isEmpty() && !keep(d) && d.dirs.all { isEmpty(it) }
        fun go(d: DirNode) { for (k in d.dirs) if (isEmpty(k)) out += Hit(k.path, 0, k.time, true, k.dirCount) else if (!k.name.startsWith(".")) go(k) }
        go(tree)
        return out.sortedBy { it.path.lowercase() }
    }
}

/** 정크 종류. auto = 처음부터 골라 둠 (다시 만들어지는 것 · 필요 없는 것이 확실할 때만) */
class JunkCat(val id: String, val auto: Boolean, val items: List<Hit>) {
    val size get() = items.sumOf { it.size }
    val name get() = when (id) {
        "thumbs" -> w("미리보기 그림", "Thumbnails"); "cache" -> w("앱이 남긴 캐시 폴더", "Cache folders"); "temp" -> w("받다 만 파일 · 임시 파일", "Unfinished downloads · temp files")
        "apk" -> w("이미 설치한 앱의 설치 파일", "Installers of installed apps"); "apkold" -> w("설치하지 않은 앱의 설치 파일", "Installers not installed"); "log" -> w("오래된 로그", "Old logs")
        "trashed" -> w("갤러리 휴지통에 남은 파일", "Left in the gallery's bin"); else -> id
    }
    val desc get() = when (id) {
        "thumbs" -> w("갤러리가 필요할 때 다시 만듭니다", "The gallery makes them again when needed")
        "cache" -> w("이름이 cache 인 폴더. 앱이 다시 만듭니다", "Folders named cache; apps recreate them")
        "temp" -> w("3일 넘게 그대로인 .tmp · .part · .crdownload 등", "Untouched for 3 days: .tmp, .part, .crdownload…")
        "apk" -> w("같거나 더 새 버전이 이미 깔려 있습니다", "The same or a newer version is installed")
        "apkold" -> w("나중에 설치하려고 받아 둔 것일 수 있습니다", "You may have kept these for later")
        "log" -> w("30일 넘게 바뀌지 않은 .log 파일", ".log files unchanged for 30 days")
        "trashed" -> w("갤러리에서 지운 사진 · 동영상 (30일 안에는 갤러리에서 되돌릴 수 있음)", "Deleted in the gallery (restorable there for 30 days)")
        else -> ""
    }
}
object Junk {
    private const val DAY = 86400_000L
    private val TEMP = setOf("tmp", "temp", "part", "partial", "crdownload", "download", "opdownload", "aria2")
    enum class Apk { INSTALLED, NOT, UNKNOWN }

    fun find(tree: DirNode, now: Long, ok: (String) -> Boolean = { true }, apk: (String) -> Apk = { Apk.UNKNOWN }): List<JunkCat> {
        val m = LinkedHashMap<String, ArrayList<Hit>>()
        listOf("thumbs", "cache", "temp", "apk", "apkold", "trashed", "log").forEach { m[it] = ArrayList() }
        fun go(d: DirNode) {
            val n = d.name.lowercase()
            if (d.parent != null && d.count > 0 && !d.closed) {
                val k = when (n) { ".thumbnails", ".thumbcache", ".thumb" -> "thumbs"; "cache", ".cache", "caches" -> "cache"; else -> null }
                // 폴더를 통째로 (휴지통에 한 덩어리로 들어가 되돌리기도 쉽다)
                if (k != null && ok(d.path)) { m[k]!! += Hit(d.path, d.size, d.time, true, d.count); return }
            }
            for (f in d.files) {
                val x = Paths2.ext(f.name); val age = now - f.time
                val k = when {
                    f.name.startsWith(".trashed-") -> "trashed"
                    f.name.startsWith(Guard.PART) || f.name.startsWith(".pending-") -> if (age > 3 * DAY) "temp" else null
                    x in TEMP && age > 3 * DAY -> "temp"
                    x == "log" && age > 30 * DAY -> "log"
                    x == "apk" -> when (apk(Paths2.join(d.path, f.name))) { Apk.INSTALLED -> "apk"; Apk.NOT -> "apkold"; Apk.UNKNOWN -> null }
                    else -> null
                } ?: continue
                val p = Paths2.join(d.path, f.name)
                if (ok(p)) m[k]!! += Hit(p, f.size, f.time)
            }
            d.dirs.forEach { go(it) }
        }
        go(tree)
        val auto = setOf("thumbs", "cache", "temp", "apk")
        return m.filter { it.value.isNotEmpty() }.map { (k, v) -> JunkCat(k, k in auto, v.sortedByDescending { it.size }) }
    }
}

/** 지운 것을 나무에서 빼고 위쪽 크기를 고친다 (다시 검사하지 않아도 되게). 뺐으면 true */
fun prune(tree: DirNode, path: String): Boolean {
    if (!Paths2.isIn(path, tree.path) || path == tree.path) return false
    val parts = path.removePrefix(if (tree.path == "/") "" else tree.path).trim('/').split('/')
    var d = tree
    for (n in parts.dropLast(1)) d = d.dirs.firstOrNull { it.name == n } ?: return false
    val f = d.files.firstOrNull { it.name == parts.last() }; val k = d.dirs.firstOrNull { it.name == parts.last() }
    val (s, c, n) = when { f != null -> { d.files = d.files - f; Triple(f.size, 1, 0) }; k != null -> { d.dirs = d.dirs - k; Triple(k.size, k.count, k.dirCount + 1) }; else -> return false }
    var u: DirNode? = d
    while (u != null) { u.size -= s; u.count -= c; u.dirCount -= n; u = u.parent }
    return true
}
fun find(tree: DirNode, path: String): DirNode? {
    if (path == tree.path) return tree
    if (!Paths2.isIn(path, tree.path)) return null
    var d = tree
    for (n in path.removePrefix(if (tree.path == "/") "" else tree.path).trim('/').split('/')) d = d.dirs.firstOrNull { it.name == n } ?: return null
    return d
}
