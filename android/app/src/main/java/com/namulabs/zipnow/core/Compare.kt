package com.namulabs.zipnow.core

/** 두 폴더 비교 한 줄. rel = 두 폴더 기준 상대 경로 */
class DiffRow(val rel: String, val left: Ent?, val right: Ent?, val state: State) {
    enum class State { LEFT_ONLY, RIGHT_ONLY, LEFT_NEWER, RIGHT_NEWER, DIFFERENT, SAME }
    val dir get() = (left ?: right)!!.dir
}
enum class SyncMode { TO_RIGHT, TO_LEFT, BOTH }
enum class SyncAct { NONE, TO_RIGHT, TO_LEFT, DEL_LEFT, DEL_RIGHT }

object Compare {
    /** 한쪽에만 있는 폴더는 폴더 한 줄로 (안은 펼치지 않음). byContent = 크기 · 시간이 같아도 내용까지 */
    fun run(left: VPath, right: VPath, ctl: Ctl, byContent: Boolean = false, hidden: Boolean = true, sink: (DiffRow) -> Unit = {}): List<DiffRow> {
        val out = ArrayList<DiffRow>()
        fun put(r: DiffRow) { out += r; sink(r) }
        fun go(rel: String, l: VPath, r: VPath) {
            ctl.check(); ctl.cur = rel
            fun ls(p: VPath) = p.fs.list(p.path).filter { !it.link && !(Guard.TRASH.equals(it.name, true) && rel.isEmpty()) && !it.name.startsWith(Guard.PART) && (hidden || !it.hidden) }
            val a = ls(l); val b = ls(r).associateBy { it.name.lowercase() }.toMutableMap()
            val dirs = ArrayList<Pair<Ent, Ent>>()
            for (x in a.sortedWith(ORDER)) {
                ctl.check()
                val y = b.remove(x.name.lowercase())
                val p = if (rel.isEmpty()) x.name else "$rel/${x.name}"
                when {
                    y == null -> put(DiffRow(p, x, null, DiffRow.State.LEFT_ONLY))
                    x.dir && y.dir -> dirs += x to y
                    x.dir != y.dir -> put(DiffRow(p, x, y, DiffRow.State.DIFFERENT))
                    else -> put(DiffRow(p, x, y, state(x, y, l / x.name, r / y.name, byContent, ctl)))
                }
                ctl.files.incrementAndGet()
            }
            for (y in b.values.sortedWith(ORDER)) put(DiffRow(if (rel.isEmpty()) y.name else "$rel/${y.name}", null, y, DiffRow.State.RIGHT_ONLY))
            for ((x, y) in dirs) go(if (rel.isEmpty()) x.name else "$rel/${x.name}", l / x.name, r / y.name)
        }
        go("", left, right)
        return out
    }
    private val ORDER = compareBy<Ent>({ !it.dir }, { it.name.lowercase() })

    private fun state(x: Ent, y: Ent, a: VPath, b: VPath, byContent: Boolean, ctl: Ctl): DiffRow.State {
        val dt = x.time - y.time
        val near = kotlin.math.abs(dt) <= 2000 || x.time <= 0 || y.time <= 0      // FAT 는 2초 단위
        if (x.size == y.size) {
            if (byContent) return if (equal(a, b, ctl)) DiffRow.State.SAME else if (near) DiffRow.State.DIFFERENT else if (dt > 0) DiffRow.State.LEFT_NEWER else DiffRow.State.RIGHT_NEWER
            if (near) return DiffRow.State.SAME
        }
        return if (near) DiffRow.State.DIFFERENT else if (dt > 0) DiffRow.State.LEFT_NEWER else DiffRow.State.RIGHT_NEWER
    }
    private fun equal(a: VPath, b: VPath, ctl: Ctl): Boolean {
        val p = ByteArray(1 shl 17); val q = ByteArray(1 shl 17)
        fun fill(i: java.io.InputStream, z: ByteArray): Int { var r = 0; while (r < z.size) { val k = i.read(z, r, z.size - r); if (k < 0) break; r += k }; return r }
        a.fs.read(a.path).use { i -> b.fs.read(b.path).use { j -> while (true) { ctl.check(); val n = fill(i, p); if (n != fill(j, q)) return false; if (n == 0) return true; for (k in 0 until n) if (p[k] != q[k]) return false } } }
    }

    /**
     * 맞추기 계획. 한쪽으로: 다르거나 없는 것을 보낸다 (더 새것인 상대 파일은 mirror 가 아니면 건드리지 않음), mirror 면 받는 쪽에만 있는 것은 휴지통으로.
     * 양쪽으로: 없는 것은 서로 채우고, 다른 것은 새것으로. 어느 쪽이 새것인지 모르면(시간이 같은데 내용이 다름) 그대로 두고 표시한다
     */
    fun plan(r: DiffRow, mode: SyncMode, mirror: Boolean): SyncAct {
        val s = r.state
        if (s == DiffRow.State.SAME) return SyncAct.NONE
        if (r.left != null && r.right != null && r.left.dir != r.right.dir) return SyncAct.NONE     // 한쪽은 파일, 한쪽은 폴더: 사람이 정해야 함
        return when (mode) {
            SyncMode.TO_RIGHT -> when (s) { DiffRow.State.LEFT_ONLY, DiffRow.State.LEFT_NEWER, DiffRow.State.DIFFERENT -> SyncAct.TO_RIGHT
                DiffRow.State.RIGHT_ONLY -> if (mirror) SyncAct.DEL_RIGHT else SyncAct.NONE; DiffRow.State.RIGHT_NEWER -> if (mirror) SyncAct.TO_RIGHT else SyncAct.NONE; else -> SyncAct.NONE }
            SyncMode.TO_LEFT -> when (s) { DiffRow.State.RIGHT_ONLY, DiffRow.State.RIGHT_NEWER, DiffRow.State.DIFFERENT -> SyncAct.TO_LEFT
                DiffRow.State.LEFT_ONLY -> if (mirror) SyncAct.DEL_LEFT else SyncAct.NONE; DiffRow.State.LEFT_NEWER -> if (mirror) SyncAct.TO_LEFT else SyncAct.NONE; else -> SyncAct.NONE }
            SyncMode.BOTH -> when (s) { DiffRow.State.LEFT_ONLY, DiffRow.State.LEFT_NEWER -> SyncAct.TO_RIGHT; DiffRow.State.RIGHT_ONLY, DiffRow.State.RIGHT_NEWER -> SyncAct.TO_LEFT; else -> SyncAct.NONE }
        }
    }
    /** 이 줄에서 고를 수 있는 것 (눌러서 바꿀 때 도는 순서) */
    fun choices(r: DiffRow): List<SyncAct> = when {
        r.left == null -> listOf(SyncAct.NONE, SyncAct.TO_LEFT, SyncAct.DEL_RIGHT)
        r.right == null -> listOf(SyncAct.NONE, SyncAct.TO_RIGHT, SyncAct.DEL_LEFT)
        r.left.dir != r.right.dir -> listOf(SyncAct.NONE)
        else -> listOf(SyncAct.NONE, SyncAct.TO_RIGHT, SyncAct.TO_LEFT)
    }

    /** 계획 → 복사할 것 · 휴지통으로 보낼 것 */
    fun jobs(left: VPath, right: VPath, acts: List<Pair<DiffRow, SyncAct>>): Pair<List<JobItem>, List<JobItem>> {
        fun at(b: VPath, rel: String) = rel.split('/').fold(b) { p, s -> p / s }
        val copy = ArrayList<JobItem>(); val del = ArrayList<JobItem>()
        for ((r, a) in acts) when (a) {
            SyncAct.TO_RIGHT -> copy += JobItem(at(left, r.rel), at(right, r.rel), Policy.OVERWRITE)
            SyncAct.TO_LEFT -> copy += JobItem(at(right, r.rel), at(left, r.rel), Policy.OVERWRITE)
            SyncAct.DEL_LEFT -> del += JobItem(at(left, r.rel), null)
            SyncAct.DEL_RIGHT -> del += JobItem(at(right, r.rel), null)
            SyncAct.NONE -> {}
        }
        return copy to del
    }
}
