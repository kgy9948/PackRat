// 중복 파일: 크기 → 앞뒤 64KB → 전체 SHA-256. 비슷한 사진: 차이 해시(dHash)
package com.namulabs.zipnow.core

import java.io.InputStream
import java.security.MessageDigest
import java.util.concurrent.Callable
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger

class DupGroup(val size: Long, val files: List<Hit>) {
    /** 하나만 남길 때 줄어드는 크기 */
    val waste get() = files.sumOf { it.size } - files.maxOf { it.size }
}
enum class Keep { OLDEST, NEWEST, SHORTEST, FOLDER }

object Dupes {
    private const val EDGE = 64 * 1024

    fun find(files: List<Hit>, open: (String) -> InputStream, ctl: Ctl, threads: Int = 3, onGroup: (DupGroup) -> Unit = {}): List<DupGroup> {
        val sets = files.filter { it.size > 0 && !it.dir }.distinctBy { it.path }.groupBy { it.size }.values.filter { it.size > 1 }.sortedByDescending { it[0].size }
        ctl.phase = w("내용을 비교하는 중", "Comparing contents")
        ctl.filesTotal = sets.sumOf { it.size }; ctl.files.set(0)
        val out = java.util.Collections.synchronizedList(ArrayList<DupGroup>())
        val pool = Executors.newFixedThreadPool(threads) { r -> Thread(r, "dupes").apply { isDaemon = true } }
        val done = AtomicInteger()
        try {
            val jobs = sets.map { set -> pool.submit(Callable {
                val size = set[0].size
                for (q in set.groupBy { hash(it.path, size, true, open, ctl) }) {
                    if (q.key == null || q.value.size < 2) continue
                    val full = if (size <= 2 * EDGE) listOf(q.value) else q.value.groupBy { hash(it.path, size, false, open, ctl) }.filter { it.key != null }.values
                    for (g in full) if (g.size > 1) DupGroup(size, g.sortedBy { it.time }).let { out += it; onGroup(it) }
                }
                ctl.files.set(done.addAndGet(set.size))
            }) }
            jobs.forEach { try { it.get() } catch (e: java.util.concurrent.ExecutionException) { if (e.cause is Cancelled) throw e.cause!! } }
        } finally { pool.shutdownNow() }
        return out.sortedByDescending { it.waste }
    }

    private fun hash(path: String, size: Long, quick: Boolean, open: (String) -> InputStream, ctl: Ctl): String? = try {
        ctl.check(); ctl.cur = path
        val md = MessageDigest.getInstance("SHA-256")
        open(path).use { i ->
            val b = ByteArray(EDGE)
            if (quick) {
                md.update(b, 0, fill(i, b))
                if (size > 2 * EDGE) { var skip = size - 2 * EDGE; while (skip > 0) { val k = i.skip(skip); if (k <= 0) { if (i.read() < 0) break; skip-- } else skip -= k } }
                if (size > EDGE) md.update(b, 0, fill(i, b))
            } else { val big = ByteArray(1 shl 18); var n = 0L; while (true) { ctl.check(); val k = i.read(big); if (k < 0) break; md.update(big, 0, k); n += k }; if (n != size) return null }
        }
        md.digest().joinToString("") { "%02x".format(it) }
    } catch (e: Cancelled) { throw e } catch (e: Exception) { null }
    private fun fill(i: InputStream, b: ByteArray): Int { var r = 0; while (r < b.size) { val k = i.read(b, r, b.size - r); if (k < 0) break; r += k }; return r }

    /** 남길 파일 하나 */
    fun keeper(g: DupGroup, rule: Keep, folder: String = ""): Hit = when (rule) {
        Keep.OLDEST -> g.files.minWith(compareBy({ it.time }, { it.path.length }, { it.path }))
        Keep.NEWEST -> g.files.minWith(compareBy({ -it.time }, { it.path.length }, { it.path }))
        Keep.SHORTEST -> g.files.minWith(compareBy({ it.path.count { c -> c == '/' } }, { it.path.length }, { it.path }))
        Keep.FOLDER -> g.files.minWith(compareBy({ if (folder.isNotEmpty() && Paths2.isIn(it.path, folder)) 0 else 1 }, { it.time }, { it.path }))
    }
    /** 자동으로 고르기: 묶음마다 하나는 반드시 남는다 */
    fun autoSelect(groups: List<DupGroup>, rule: Keep, folder: String = ""): Set<String> {
        val out = HashSet<String>()
        for (g in groups) { val k = keeper(g, rule, folder); g.files.forEach { if (it.path != k.path) out += it.path } }
        return out
    }
    /** 고른 것 중 한 묶음이 통째로 들어 있는 것 (모두 지워질 위험) */
    fun wholeGroups(groups: List<DupGroup>, sel: Set<String>) = groups.filter { g -> g.files.all { it.path in sel } }

    /** 해시가 dist 비트 안으로 비슷한 것끼리 묶기. 한 가지 색 그림(0 · 모두 1)은 서로 다 닮아 보이므로 뺀다 */
    fun similar(items: List<Pair<Hit, Long>>, dist: Int, ctl: Ctl = Ctl()): List<DupGroup> {
        val l = items.filter { it.second != 0L && it.second != -1L }
        val parent = IntArray(l.size) { it }
        fun find(x0: Int): Int { var x = x0; while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x] }; return x }
        for (a in l.indices) {
            if (a and 255 == 0) ctl.check()
            val h = l[a].second
            for (b in a + 1 until l.size) if (java.lang.Long.bitCount(h xor l[b].second) <= dist) { val x = find(a); val y = find(b); if (x != y) parent[y] = x }
        }
        return l.indices.groupBy { find(it) }.values.filter { it.size > 1 }.map { g -> val f = g.map { l[it].first }.sortedByDescending { it.size }; DupGroup(f[0].size, f) }.sortedByDescending { it.waste }
    }
    /** 9×8 회색 그림에서 옆 칸보다 밝으면 1 */
    fun dHash(gray: IntArray): Long { var h = 0L; for (y in 0 until 8) for (x in 0 until 8) h = (h shl 1) or (if (gray[y * 9 + x] > gray[y * 9 + x + 1]) 1L else 0L); return h }
}
