// 커맨더의 상태: 두 창 · 탭 · 고른 것 · 창(대화 상자). 화면(CommanderScreen.kt)은 이것을 그리기만 한다
package com.namulabs.zipnow

import android.annotation.SuppressLint
import android.content.Context
import android.content.SharedPreferences
import android.os.SystemClock
import android.widget.Toast
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject

enum class Sort { NAME, EXT, SIZE, DATE }

/** 목록 한 줄. at = 지금 폴더가 아닌 곳에 있는 것 (찾기 결과) */
class FRow(val ent: Ent, val at: VPath? = null) {
    val key: String get() = at?.key ?: ent.name
    val isArchive get() = !ent.dir && isArchiveName(ent.name)
}
private val ARCHIVE_EXT = listOf(".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".xz", ".txz", ".bz2", ".tbz2", ".tbz", ".jar", ".cbz", ".apks", ".xapk")
fun isArchiveName(n: String) = ARCHIVE_EXT.any { n.endsWith(it, true) }

class Tab(at: VPath?) {
    val id = NEXT++
    var at by mutableStateOf(at)
    /** 찾기 결과를 폴더처럼 보여 주는 중 */
    var results by mutableStateOf<List<FRow>?>(null)
    var resultsTitle = ""
    val back = ArrayDeque<String>(); val fore = ArrayDeque<String>()
    /** 폴더마다 보던 자리 */
    val scroll = HashMap<String, Pair<Int, Int>>()
    companion object { private var NEXT = 1 }
}

class Pane(val index: Int) {
    val tabs = mutableStateListOf<Tab>()
    var cur by mutableIntStateOf(0)
    val tab: Tab? get() = tabs.getOrNull(cur) ?: tabs.firstOrNull()
    val at: VPath? get() = tab?.at
    /** 정렬 · 거르기까지 끝난 목록 (null = 읽는 중) */
    var rows by mutableStateOf<List<FRow>?>(null)
    var loading by mutableStateOf(false)
    var error by mutableStateOf<String?>(null)
    var filter by mutableStateOf("")
    var sel by mutableStateOf<Set<String>>(emptySet())
    /** 키보드로 움직이는 자리 */
    var cursor by mutableIntStateOf(-1)
    val sizes = mutableStateMapOf<String, Long>()
    var space by mutableStateOf<Space?>(null)
    private var raw: List<FRow> = emptyList()
    private var job: Job? = null
    private var sizeJob: Job? = null
    /** 그 이름으로 화면을 옮겨 보여 준다 */
    var reveal by mutableStateOf<String?>(null)

    fun chosen(): List<FRow> { val s = sel; return if (s.isEmpty()) emptyList() else rows.orEmpty().filter { it.key in s } }
    fun path(r: FRow): VPath = r.at ?: (at!! / r.ent.name)
    fun toggle(r: FRow) { sel = if (r.key in sel) sel - r.key else sel + r.key }

    /** 다른 폴더로 */
    fun go(p: VPath, record: Boolean = true, focus: String? = null) {
        val t = tab ?: Tab(null).also { tabs += it; cur = 0 }
        if (record) t.at?.let { if (it.key != p.key) { t.back.addLast(it.key); if (t.back.size > 60) t.back.removeFirst(); t.fore.clear() } }
        t.at = p; t.results = null; sel = emptySet(); filter = ""; cursor = -1; reveal = focus
        if (p.fs !is ArchiveFs) Places.visit(p)
        Cmd.saveTabs(); load(fresh = true)
    }
    fun show(title: String, l: List<FRow>) { val t = tab ?: return; t.results = l; t.resultsTitle = title; sel = emptySet(); filter = ""; load(fresh = true) }
    fun up(): Boolean {
        val t = tab ?: return false
        if (t.results != null) { t.results = null; load(fresh = true); return true }
        val a = t.at ?: return false
        val p = Places.parent(a) ?: return false
        go(p, focus = if (a.fs is ArchiveFs && a.isRoot) a.fs.box?.name else a.name); return true
    }
    fun backward(): Boolean { val t = tab ?: return false; val k = t.back.removeLastOrNull() ?: return false; val p = Places.find(k) ?: return backward(); t.at?.let { t.fore.addLast(it.key) }; go(p, false); return true }
    fun forward(): Boolean { val t = tab ?: return false; val k = t.fore.removeLastOrNull() ?: return false; val p = Places.find(k) ?: return forward(); t.at?.let { t.back.addLast(it.key) }; go(p, false); return true }
    fun newTab(p: VPath? = at) { tabs += Tab(p); cur = tabs.size - 1; sel = emptySet(); Cmd.saveTabs(); load(fresh = true) }
    fun closeTab(i: Int) { if (tabs.size <= 1) return; tabs.removeAt(i); if (cur >= tabs.size || cur > i) cur = (cur - 1).coerceAtLeast(0); sel = emptySet(); Cmd.saveTabs(); load(fresh = true) }
    fun pick(i: Int) { if (i == cur) return; cur = i; sel = emptySet(); filter = ""; Cmd.saveTabs(); load(fresh = true) }

    /** 목록 읽기: 큰 폴더는 읽히는 대로 먼저 보여 준다 */
    fun load(fresh: Boolean = false) {
        job?.cancel(); sizeJob?.cancel()
        val t = tab ?: return; val p = t.at
        if (fresh) { rows = null; raw = emptyList(); sizes.clear() }
        error = null
        t.results?.let { r -> raw = r; loading = true; job = Queue.scope.launch { val l = withContext(Dispatchers.IO) { r.mapNotNull { x -> x.at!!.stat()?.let { FRow(it, x.at) } } }; raw = l; publish(true) }; return }
        if (p == null) { rows = emptyList(); return }
        loading = true
        job = Queue.scope.launch {
            try {
                val got = ArrayList<FRow>()
                withContext(Dispatchers.IO) {
                    var last = SystemClock.elapsedRealtime()
                    p.fs.each(p.path) { l ->
                        ensureActive()
                        l.forEach { if (it.name != Guard.TRASH && !it.name.startsWith(Guard.PART)) got += FRow(it) }
                        val now = SystemClock.elapsedRealtime()
                        if (fresh && now - last > 350 && got.size > 300) { last = now; val part = ArrayList(got); Queue.scope.launch { if (loading && tab === t && t.at === p) { raw = part; publish(false) } } }
                    }
                }
                raw = got; publish(true)
                space = withContext(Dispatchers.IO) { runCatching { p.fs.space(p.path) }.getOrNull() }
                if (Cmd.folderSizes) measure()
            } catch (e: CancellationException) { throw e }
            catch (e: Throwable) { Log.e("목록", e); error = Transfer.reason(e); rows = emptyList(); loading = false }
        }
    }
    private suspend fun publish(end: Boolean) {
        val r = raw
        val l = withContext(Dispatchers.Default) { Cmd.arrange(r, filter) }
        rows = l; if (end) { loading = false; if (sel.isNotEmpty()) { val have = l.mapTo(HashSet()) { it.key }; sel = sel.filterTo(HashSet()) { it in have } } }
    }
    /** 정렬 · 거르기만 바뀜 */
    fun rearrange() { Queue.scope.launch { publish(false) } }

    /** 폴더 크기 재기 (고른 것 또는 모두) */
    fun measure(only: List<FRow>? = null) {
        val p = at ?: return
        sizeJob?.cancel()
        sizeJob = Queue.scope.launch {
            for (r in (only ?: rows.orEmpty()).filter { it.ent.dir && !it.ent.link && it.key !in sizes }) {
                val v = path(r)
                sizes[r.key] = -2
                sizes[r.key] = withContext(Dispatchers.IO) { runCatching { val c = Ctl(); val job = coroutineContext[Job]; var s = 0L
                    fun go(q: VPath) { if (job?.isActive == false) c.cancel(); c.check(); val sub = ArrayList<String>(); q.fs.each(q.path) { l -> l.forEach { if (it.dir && !it.link) sub += it.name else s += it.size.coerceAtLeast(0) } }; sub.forEach { n -> runCatching { go(q / n) }.onFailure { if (it is Cancelled) throw it } } }
                    go(v); s }.getOrDefault(-1L) }
                if (at !== p) return@launch
            }
        }
    }
}

/** 열려 있는 대화 상자 */
sealed interface Dlg {
    class CopyTo(val items: List<VPath>, val move: Boolean, val to: VPath) : Dlg
    class Drop(val items: List<VPath>, val to: VPath) : Dlg
    class Delete(val items: List<Pair<VPath, Ent>>) : Dlg
    class Rename(val p: VPath, val ent: Ent) : Dlg
    class NewItem(val at: VPath, val folder: Boolean) : Dlg
    data class Select(val add: Boolean) : Dlg
    class Props(val items: List<Pair<VPath, Ent>>) : Dlg
    class Sums(val p: VPath) : Dlg
    class Split(val p: VPath, val size: Long, val to: VPath) : Dlg
    class Join(val p: VPath) : Dlg
    class Convert(val p: VPath) : Dlg
    data object GoTo : Dlg
    data object Places : Dlg
    data object Queue : Dlg
}

@SuppressLint("StaticFieldLeak")
object Cmd {
    val panes = listOf(Pane(0), Pane(1))
    var active by mutableIntStateOf(0)
    val pane get() = panes[active]
    val other get() = panes[1 - active]
    var split by mutableFloatStateOf(0.5f)
    /** auto = 넓으면 나란히, 좁으면 하나씩 · both = 늘 두 창 (좁으면 위아래) · one = 늘 하나씩 */
    var layout by mutableStateOf("auto")
    var sort by mutableStateOf(Sort.NAME)
    var desc by mutableStateOf(false)
    var hidden by mutableStateOf(false)
    var folderSizes by mutableStateOf(false)
    var thumbs by mutableStateOf(true)
    var dense by mutableStateOf(false)
    var verify by mutableStateOf(false)
    var useBin by mutableStateOf(true)
    var binDays by mutableIntStateOf(30)
    var dlg by mutableStateOf<Dlg?>(null)
    /** 키보드로 움직이는 중 (화면을 만지면 꺼짐). 그때만 고르지 않은 줄에도 할 일을 시킨다 */
    var byKey by mutableStateOf(false)
    /** 방금 휴지통으로 보낸 것 (되돌리기) */
    var undo by mutableStateOf<List<Pair<String, String>>?>(null)
    /** 작업이 끝나면 올려서 보이는 목록을 다시 읽게 한다 */
    var tick by mutableIntStateOf(0)
    private lateinit var app: Context
    private val sp: SharedPreferences get() = app.getSharedPreferences("zipnow", Context.MODE_PRIVATE)

    fun init(ctx: Context) {
        app = ctx.applicationContext
        // 1.8 까지의 설정 이름을 그대로 이어받는다 (browser.sort · browser.hidden · lab.folderSize)
        sort = runCatching { Sort.valueOf(sp.getString("browser.sort", "NAME")!!) }.getOrDefault(Sort.NAME)
        desc = sp.getBoolean("browser.desc", false)
        hidden = sp.getBoolean("browser.hidden", false)
        folderSizes = sp.getBoolean("browser.folderSize", sp.getBoolean("lab.folderSize", false))
        thumbs = sp.getBoolean("browser.thumbs", true); dense = sp.getBoolean("browser.dense", false)
        layout = sp.getString("cmd.layout", "auto") ?: "auto"; split = sp.getFloat("cmd.split", 0.5f).coerceIn(0.2f, 0.8f)
        verify = sp.getBoolean("cmd.verify", false); useBin = sp.getBoolean("cmd.bin", true); binDays = sp.getInt("cmd.binDays", 30)
    }
    fun save() = sp.edit().putString("browser.sort", sort.name).putBoolean("browser.desc", desc).putBoolean("browser.hidden", hidden).putBoolean("browser.folderSize", folderSizes).putBoolean("browser.thumbs", thumbs).putBoolean("browser.dense", dense)
        .putString("cmd.layout", layout).putFloat("cmd.split", split).putBoolean("cmd.verify", verify).putBoolean("cmd.bin", useBin).putInt("cmd.binDays", binDays).apply()
    fun sortBy(s: Sort) { if (sort == s) desc = !desc else { sort = s; desc = false }; save(); panes.forEach { it.rearrange() } }
    fun toggleHidden(v: Boolean = !hidden) { hidden = v; save(); panes.forEach { it.rearrange() } }

    fun arrange(l: List<FRow>, filter: String): List<FRow> {
        val m = filter.trim().takeIf { it.isNotEmpty() }?.let { NameMatch(it) }
        val x = l.filter { (hidden || !it.ent.hidden) && (m == null || m.ok(it.ent.name)) }.map { Triple(it.ent.name.lowercase(), if (sort == Sort.EXT) Paths2.ext(it.ent.name) else "", it) }
        // 크기 · 날짜는 큰 것 · 새것부터가 기본
        val byName = Comparator<Triple<String, String, FRow>> { a, b -> Natural.compare(a.first, b.first) }
        val c = when (sort) {
            Sort.NAME -> byName
            Sort.EXT -> compareBy<Triple<String, String, FRow>> { it.second }.then(byName)
            Sort.SIZE -> compareByDescending<Triple<String, String, FRow>> { it.third.ent.size }.then(byName)
            Sort.DATE -> compareByDescending<Triple<String, String, FRow>> { it.third.ent.time }.then(byName)
        }
        val d = if (desc) c.reversed() else c
        return x.sortedWith(compareBy<Triple<String, String, FRow>> { !it.third.ent.dir }.then(d)).map { it.third }
    }

    /** 탭 저장 · 되살리기 (압축 파일 안을 보던 탭은 그 폴더로) */
    fun saveTabs() {
        val a = JSONArray()
        panes.forEach { p -> val l = JSONArray(); p.tabs.forEach { t -> val x = t.at; val y = if (x?.fs is ArchiveFs) x.fs.box?.parent else x; l.put(y?.key ?: "") }; a.put(JSONObject().put("tabs", l).put("cur", p.cur)) }
        sp.edit().putString("tabs", a.toString()).putInt("tabs.active", active).apply()
    }
    /** 커맨더를 처음 열 때: 지난번 자리, 없으면 내부 저장소와 Download */
    fun ensure() {
        if (panes.all { it.tabs.isNotEmpty() && it.at != null }) return
        val a = runCatching { JSONArray(sp.getString("tabs", "[]")) }.getOrDefault(JSONArray())
        val home = Storage.vols.firstNotNullOfOrNull { Places.ofVol(it) }
        panes.forEachIndexed { i, p ->
            if (p.tabs.isNotEmpty() && p.at != null) return@forEachIndexed
            p.tabs.clear()
            val o = a.optJSONObject(i)
            o?.optJSONArray("tabs")?.let { l -> for (k in 0 until l.length()) Places.find(l.getString(k))?.takeIf { usable(it) }?.let { p.tabs += Tab(it) } }
            p.cur = (o?.optInt("cur") ?: 0).coerceIn(0, maxOf(0, p.tabs.size - 1))
            if (p.tabs.isEmpty() && home != null) p.tabs += Tab(if (i == 1) (home / "Download").takeIf { it.fs === LocalFs && it.exists() } ?: home else home)
            if (p.tabs.isNotEmpty()) p.load(fresh = true)
        }
        active = sp.getInt("tabs.active", 0).coerceIn(0, 1)
    }
    private fun usable(p: VPath) = when (p.fs) { LocalFs -> Storage.allAccess; is SafFs -> app.contentResolver.persistedUriPermissions.any { it.uri == p.fs.tree }; else -> p.fs.remote }

    /** 어느 화면에서든 이 폴더를 커맨더로 */
    fun open(p: VPath, focus: String? = null, pane: Int = active) { ensure(); active = pane; panes[pane].go(p, focus = focus); if (Ui.screen != Scr.FILES) Ui.go(Scr.FILES) }
    fun openVol(v: Vol): Boolean { val p = Places.ofVol(v) ?: return false; open(p); return true }

    internal fun say(s: String) = Toast.makeText(app, s, Toast.LENGTH_SHORT).show()

    /* ── 할 일을 줄에 넣기 ── */
    fun transfer(items: List<VPath>, to: VPath, move: Boolean, policy: Policy, check: Boolean) {
        if (items.isEmpty()) return
        val n = if (items.size == 1) "'${items[0].name}'" else t("${items.size}개", "${items.size} items")
        val names = HashSet<String>()
        val l = items.map { s ->   // 찾기 결과처럼 여러 폴더에서 온 것끼리 이름이 겹치면 번호를 붙인다
            JobItem(s, to / Paths2.unique(s.name) { x -> x.lowercase() in names }.also { names += it.lowercase() })
        }
        Queue.add(if (move) JobKind.MOVE else JobKind.COPY, l, (if (move) t("$n 이동", "Move $n") else t("$n 복사", "Copy $n")) + " → " + Places.title(to), policy, check)
        panes.forEach { it.sel = emptySet() }
    }
    /** 휴지통으로 (안 되는 곳은 완전히 지우기). 지울 곳은 미리 확인 창에서 알려 준다 */
    fun remove(items: List<VPath>, bin: Boolean, why: String = "", onEnd: ((JobResult) -> Unit)? = null) {
        if (items.isEmpty()) return
        val n = if (items.size == 1) "'${items[0].name}'" else t("${items.size}개", "${items.size} items")
        Queue.add(if (bin) JobKind.TRASH else JobKind.DELETE, items.map { JobItem(it, null) }, if (bin) t("$n 휴지통으로", "Move $n to the bin") else t("$n 완전히 지우기", "Delete $n for good"), why = why) { r ->
            if (r.trashed.isNotEmpty() && why.isEmpty()) undo = r.trashed
            onEnd?.invoke(r)
        }
        panes.forEach { it.sel = emptySet() }
    }
    fun canBin(items: List<VPath>) = items.all { Places.trash(it) != null }

    fun restore(l: List<Pair<String, String>>, done: (Int, List<String>) -> Unit = { _, _ -> }) {
        Queue.scope.launch {
            var n = 0; val errs = ArrayList<String>()
            withContext(Dispatchers.IO) {
                l.groupBy({ it.first }, { it.second }).forEach { (root, ids) ->
                    val tr = Trash(Places.find(root) ?: return@forEach); val all = tr.list().associateBy { it.id }
                    ids.forEach { id -> val i = all[id] ?: return@forEach; try { val at = tr.restore(i, Places.top(tr.root) / "Download"); n++; if (at.fs === LocalFs) android.media.MediaScannerConnection.scanFile(app, arrayOf(at.path), null, null) } catch (e: Exception) { errs += i.name + " — " + Transfer.reason(e) } }
                }
            }
            tick++; done(n, errs)
            if (errs.isNotEmpty()) say(errs[0]) else if (n > 0) say(t("${n}개를 되돌렸습니다", "$n restored"))
        }
    }

    /** 폴더 안의 압축 파일을 폴더처럼 열기 */
    fun enterArchive(ctx: Context, pane: Pane, box: VPath, password: String? = null) {
        Work.start(ctx, t("압축 파일 여는 중", "Opening archive")) { p ->
            try { val f = Places.openArc(box, password, p); Outcome(true, "", then = { pane.go(VPath(f, "/")) }) }
            catch (e: NeedPassword) { pwOutcome(e) { enterArchive(ctx, pane, box, it) } }
            catch (e: Unsupported) { failOutcome(e) }
        }
    }

    /** 이름 바꾸기 되돌리기 (마지막 20번) */
    class RenameUndo(val dir: String, val pairs: List<Pair<String, String>>, val time: Long)
    fun undos(): List<RenameUndo> = runCatching { val a = JSONArray(sp.getString("undo", "[]")); (0 until a.length()).map { i -> a.getJSONObject(i).let { o -> val l = o.getJSONArray("p"); RenameUndo(o.getString("d"), (0 until l.length()).map { k -> l.getJSONArray(k).let { it.getString(0) to it.getString(1) } }, o.getLong("t")) } } }.getOrDefault(emptyList())
    fun saveUndos(l: List<RenameUndo>) { val a = JSONArray(); l.take(20).forEach { u -> val p = JSONArray(); u.pairs.forEach { p.put(JSONArray().put(it.first).put(it.second)) }; a.put(JSONObject().put("d", u.dir).put("t", u.time).put("p", p)) }; sp.edit().putString("undo", a.toString()).apply() }
}
