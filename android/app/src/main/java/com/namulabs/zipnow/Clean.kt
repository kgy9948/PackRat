// 공간 정리의 상태와 일: 한 번 검사한 폴더 나무로 정크 · 큰 파일 · 안 쓰는 파일 · 빈 폴더 · 지도를 만들고, 지울 때는 늘 휴지통을 거친다
package com.namulabs.zipnow

import android.annotation.SuppressLint
import android.app.AppOpsManager
import android.app.usage.StorageStatsManager
import android.app.usage.UsageStatsManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Build
import android.os.Process
import android.os.storage.StorageManager
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject

enum class Cat { MAP, JUNK, DUPES, LARGE, UNUSED, EMPTY, SIMILAR, APPS, HISTORY }
class AppSize(val pkg: String, val label: String, val app: Long, val data: Long, val cache: Long, val last: Long, val system: Boolean) { val total get() = app + data }
/** freed = 휴지통까지 비워 정말로 생긴 공간, 아니면 휴지통으로 옮긴 것 */
class Hist(val time: Long, val what: String, val files: Int, val bytes: Long, val freed: Boolean)

@SuppressLint("StaticFieldLeak")
object Clean {
    private lateinit var app: Context
    private val sp get() = app.getSharedPreferences("zipnow", Context.MODE_PRIVATE)
    var root by mutableStateOf<VPath?>(null)
    var tree by mutableStateOf<DirNode?>(null)
    /** 나무에서 뺀 뒤 화면을 다시 그리게 */
    var rev by mutableIntStateOf(0)
    var scanning by mutableStateOf(false)
    var scanTime by mutableLongStateOf(0L)
    var error by mutableStateOf<String?>(null)
    var liveFiles by mutableIntStateOf(0); var liveBytes by mutableLongStateOf(0L); var liveCur by mutableStateOf("")
    var liveTop by mutableStateOf<List<Pair<String, Long>>>(emptyList())
    private var ctl: Ctl? = null; private var job: Job? = null
    /** 나무를 훑는 일(뒤에서)과 지운 것을 빼는 일이 겹치지 않게 */
    private val treeLock = kotlinx.coroutines.sync.Mutex()

    var cat by mutableStateOf<Cat?>(null)
    var junk by mutableStateOf<List<JunkCat>?>(null)
    var large by mutableStateOf<List<Hit>?>(null)
    var unused by mutableStateOf<List<Hit>?>(null)
    var empty by mutableStateOf<List<Hit>?>(null)
    var dupes by mutableStateOf<List<DupGroup>?>(null)
    var similar by mutableStateOf<List<DupGroup>?>(null)
    var apps by mutableStateOf<List<AppSize>?>(null)
    var mapAt by mutableStateOf("")
    /** 오래 걸리는 비교 (중복 · 비슷한 사진)의 진행 */
    var busy by mutableStateOf<String?>(null); var busyPart by mutableStateOf<Float?>(null)
    private var busyCtl: Ctl? = null

    var exclude by mutableStateOf<List<String>>(emptyList())
    var largeMin by mutableLongStateOf(100L shl 20); var days by mutableIntStateOf(365); var unusedMin by mutableLongStateOf(10L shl 20); var dupMin by mutableLongStateOf(1L shl 20)
    var keep by mutableStateOf(Keep.OLDEST); var keepDir by mutableStateOf("")
    val history = mutableStateListOf<Hist>()

    fun init(ctx: Context) {
        app = ctx.applicationContext
        runCatching { val a = JSONArray(sp.getString("clean.exclude", "[]")); for (i in 0 until a.length()) exclude += a.getString(i) }
        runCatching { val a = JSONArray(sp.getString("clean.history", "[]")); for (i in 0 until a.length()) a.getJSONObject(i).let { history += Hist(it.getLong("t"), it.getString("w"), it.getInt("n"), it.getLong("b"), it.optBoolean("f")) } }
        largeMin = sp.getLong("clean.largeMin", largeMin); days = sp.getInt("clean.days", days); unusedMin = sp.getLong("clean.unusedMin", unusedMin); dupMin = sp.getLong("clean.dupMin", dupMin)
        keep = runCatching { Keep.valueOf(sp.getString("clean.keep", "OLDEST")!!) }.getOrDefault(Keep.OLDEST); keepDir = sp.getString("clean.keepDir", "") ?: ""
    }
    fun save() = sp.edit().putString("clean.exclude", JSONArray(exclude.toList()).toString()).putLong("clean.largeMin", largeMin).putInt("clean.days", days).putLong("clean.unusedMin", unusedMin).putLong("clean.dupMin", dupMin).putString("clean.keep", keep.name).putString("clean.keepDir", keepDir).apply()
    private fun log(h: Hist) {
        history.add(0, h); while (history.size > 200) history.removeAt(history.size - 1)
        val a = JSONArray(); history.forEach { a.put(JSONObject().put("t", it.time).put("w", it.what).put("n", it.files).put("b", it.bytes).put("f", it.freed)) }
        sp.edit().putString("clean.history", a.toString()).apply()
    }
    fun catName(id: String) = when (id) { "junk" -> t("정크 파일", "Junk"); "dupes" -> t("중복 파일", "Duplicates"); "large" -> t("큰 파일", "Large files"); "unused" -> t("안 쓰는 파일", "Unused files"); "empty" -> t("빈 폴더", "Empty folders"); "similar" -> t("비슷한 사진", "Similar photos"); "map" -> t("저장 공간 지도", "Storage map"); "bin" -> t("휴지통 비움", "Emptied the bin"); "auto" -> t("오래된 휴지통 자동 비움", "Old bin items emptied automatically"); else -> id }

    private fun ok(p: String): Boolean { val r = root ?: return false; return Guard.cleanable(VPath(r.fs, p), exclude) }

    fun scan(at: VPath) {
        stop()
        root = at; tree = null; error = null; junk = null; large = null; unused = null; empty = null; dupes = null; similar = null; mapAt = at.path
        val c = Ctl(); ctl = c; val live = Scanner.Live()
        scanning = true; liveFiles = 0; liveBytes = 0; liveTop = emptyList()
        job = Queue.scope.launch {
            val tick = launch { while (isActive) { delay(250); liveFiles = live.files.get(); liveBytes = live.bytes.get(); liveCur = live.cur; liveTop = live.top.entries.map { it.key to it.value.get() }.sortedByDescending { it.second }.take(12) } }
            try {
                val ex = exclude.toList()
                val r = withContext(Dispatchers.IO) { Scanner.scan(at, c, live) { p -> Guard.skipScan(p) || ex.any { Paths2.isIn(p, it) } } }
                tree = r; scanTime = System.currentTimeMillis(); sift()
            } catch (e: Cancelled) {} catch (e: kotlinx.coroutines.CancellationException) { throw e } catch (e: Throwable) { error = Transfer.reason(e); Log.e("검사", e) }
            finally { tick.cancel(); if (ctl === c) scanning = false }
        }
    }
    fun stop() { ctl?.cancel(); job?.cancel(); scanning = false; stopBusy() }
    fun stopBusy() { busyCtl?.cancel(); busy = null }

    /** 검사한 나무에서 목록들을 뽑는다 (기준을 바꾸면 다시) */
    suspend fun sift() { treeLock.lock(); try { siftNow() } finally { treeLock.unlock() } }
    private suspend fun siftNow() {
        val tr = tree ?: return; val now = System.currentTimeMillis(); val local = root?.fs === LocalFs
        val r = withContext(Dispatchers.Default) {
            listOf(Junk.find(tr, now, ::ok) { if (local) apk(it) else Junk.Apk.UNKNOWN }, Scanner.large(tr, largeMin, ok = ::ok), Scanner.unused(tr, now - days * 86400_000L, unusedMin, ok = ::ok), Scanner.empty(tr, ::ok))
        }
        if (tree !== tr) return      // 그사이 다시 검사를 시작했다
        @Suppress("UNCHECKED_CAST") run { junk = r[0] as List<JunkCat>; large = r[1] as List<Hit>; unused = r[2] as List<Hit>; empty = r[3] as List<Hit> }
    }
    fun resift() { save(); Queue.scope.launch { sift() } }

    private fun apk(path: String): Junk.Apk {
        val pm = app.packageManager
        @Suppress("DEPRECATION") fun code(p: android.content.pm.PackageInfo) = if (Build.VERSION.SDK_INT >= 28) p.longVersionCode else p.versionCode.toLong()
        val a = runCatching { pm.getPackageArchiveInfo(path, 0) }.getOrNull() ?: return Junk.Apk.UNKNOWN
        val i = runCatching { pm.getPackageInfo(a.packageName, 0) }.getOrNull() ?: return Junk.Apk.NOT
        return if (code(i) >= code(a)) Junk.Apk.INSTALLED else Junk.Apk.NOT
    }

    private suspend fun <T> locked(f: () -> T): T { treeLock.lock(); try { return f() } finally { treeLock.unlock() } }
    private fun all(min: Long, pick: (FileRec) -> Boolean = { true }): List<Hit> { val o = ArrayList<Hit>(); tree?.let { tr -> Scanner.each(tr) { d, f -> if (f.size >= min && pick(f)) o += Hit(Paths2.join(d.path, f.name), f.size, f.time) } }; return o.filter { ok(it.path) } }

    fun findDupes() {
        val fs = root?.fs ?: return; val c = Ctl(); stopBusy(); busyCtl = c; busy = t("같은 크기끼리 모으는 중", "Grouping by size"); busyPart = null; dupes = null
        Queue.scope.launch {
            val tick = launch { while (isActive) { delay(250); if (c.filesTotal > 0) { busyPart = c.files.get().toFloat() / c.filesTotal; busy = t("내용 비교 ${c.files.get()} / ${c.filesTotal}", "Comparing ${c.files.get()} / ${c.filesTotal}") } } }
            try { val l = withContext(Dispatchers.IO) { Dupes.find(locked { all(maxOf(1, dupMin)) }, { fs.read(it) }, c, if (fs === LocalFs) 4 else 2) }; if (busyCtl === c) dupes = l }
            catch (e: Cancelled) {} catch (e: Exception) { Log.e("중복", e); error = Transfer.reason(e) }
            finally { tick.cancel(); if (busyCtl === c) busy = null }
        }
    }
    fun findSimilar() {
        val fs = root?.fs ?: return; val c = Ctl(); stopBusy(); busyCtl = c; busy = t("사진 고르는 중", "Picking photos"); busyPart = null; similar = null
        Queue.scope.launch {
            try {
                val l = withContext(Dispatchers.IO) {
                    val exts = setOf("jpg", "jpeg", "png", "webp", "heic", "heif", "bmp", "avif")
                    val f = locked { all(8L shl 10) { Paths2.ext(it.name) in exts && it.size < (80L shl 20) } }.take(30000)
                    val out = java.util.Collections.synchronizedList(ArrayList<Pair<Hit, Long>>()); val n = java.util.concurrent.atomic.AtomicInteger()
                    val pool = java.util.concurrent.Executors.newFixedThreadPool(4)
                    try { f.map { h -> pool.submit { if (!c.cancelled) { gray { fs.read(h.path) }?.let { out += h to Dupes.dHash(it) }; val k = n.incrementAndGet(); if (k and 15 == 0) { busyPart = k.toFloat() / f.size; busy = t("사진 $k / ${f.size}", "Photo $k / ${f.size}") } } } }.forEach { it.get() } } finally { pool.shutdownNow() }
                    c.check(); Dupes.similar(out.sortedBy { it.first.path }, 6, c)
                }
                if (busyCtl === c) similar = l
            } catch (e: Cancelled) {} catch (e: Exception) { Log.e("비슷한 사진", e); error = Transfer.reason(e) }
            finally { if (busyCtl === c) busy = null }
        }
    }
    /** 9×8 회색으로 줄이기 */
    private fun gray(open: () -> java.io.InputStream): IntArray? = runCatching {
        val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        open().use { BitmapFactory.decodeStream(it, null, o) }
        if (o.outWidth <= 0) return null
        var s = 1; while (o.outWidth / (s * 2) >= 64 && o.outHeight / (s * 2) >= 64) s *= 2
        val b = open().use { BitmapFactory.decodeStream(it, null, BitmapFactory.Options().apply { inSampleSize = s }) } ?: return null
        val m = Bitmap.createScaledBitmap(b, 9, 8, true); val px = IntArray(72); m.getPixels(px, 0, 9, 0, 0, 9, 8)
        for (i in px.indices) { val c = px[i]; px[i] = ((c shr 16 and 255) * 299 + (c shr 8 and 255) * 587 + (c and 255) * 114) / 1000 }
        if (m !== b) m.recycle(); b.recycle(); px
    }.getOrNull()

    /** 휴지통으로. 묶음(중복 · 비슷한 사진)이면 남길 파일이 그대로 있는지 바로 앞에서 다시 본다 */
    fun remove(kind: String, hits: List<Hit>, groups: List<DupGroup>? = null) {
        val fs = root?.fs ?: return
        Queue.scope.launch {
            val sel = hits.mapTo(HashSet()) { it.path }
            val safe = withContext(Dispatchers.IO) {
                fun same(h: Hit): Boolean { val e = fs.stat(h.path) ?: return false; return h.dir || (e.size == h.size && e.time == h.time) }
                val bad = HashSet<String>()
                groups?.forEach { g -> val go = g.files.filter { it.path in sel }; if (go.isNotEmpty() && g.files.none { it.path !in sel && same(it) }) bad += go.map { it.path } }
                hits.filter { it.path !in bad && ok(it.path) && same(it) }
            }
            if (safe.size < hits.size) android.widget.Toast.makeText(app, t("그동안 바뀐 ${hits.size - safe.size}개는 뺐습니다", "Left out ${hits.size - safe.size} that changed meanwhile"), android.widget.Toast.LENGTH_LONG).show()
            if (safe.isEmpty()) return@launch
            val bytes = safe.associate { it.path to it.size }
            Cmd.remove(safe.map { VPath(fs, it.path) }, bin = true, why = kind) { r ->
                Queue.scope.launch {
                    val gone = withContext(Dispatchers.IO) { safe.map { it.path }.filter { fs.stat(it) == null } }
                    if (gone.isEmpty()) return@launch
                    log(Hist(System.currentTimeMillis(), kind, r.files, gone.sumOf { bytes[it] ?: 0 }, false))
                    val g = gone.toHashSet(); treeLock.lock(); try { tree?.let { tr -> gone.forEach { prune(tr, it) } } } finally { treeLock.unlock() }; rev++
                    dupes = dupes?.mapNotNull { x -> x.files.filter { it.path !in g }.takeIf { it.size > 1 }?.let { DupGroup(x.size, it) } }
                    similar = similar?.mapNotNull { x -> x.files.filter { it.path !in g }.takeIf { it.size > 1 }?.let { DupGroup(x.size, it) } }
                    sift()
                }
            }
        }
    }

    /* ── 휴지통 ── */
    var bin by mutableStateOf<List<Trash.Item>?>(null)
    suspend fun loadBin() { bin = withContext(Dispatchers.IO) { Places.trashes().flatMap { tr -> runCatching { tr.list() }.getOrDefault(emptyList()) }.sortedByDescending { it.time } } }
    fun purge(items: List<Trash.Item>) {
        val c = Ctl(); stopBusy(); busyCtl = c; busy = t("비우는 중", "Emptying"); busyPart = 0f
        Queue.scope.launch {
            var n = 0; var b = 0L; var err: String? = null
            withContext(Dispatchers.IO) { items.forEachIndexed { i, it -> if (!c.cancelled) try { Trash(it.data.parent!!.parent!!).purge(it, c); n += maxOf(1, it.files); b += it.size } catch (e: Cancelled) {} catch (e: Exception) { err = it.name + " — " + Transfer.reason(e) }; busyPart = (i + 1f) / items.size } }
            if (n > 0) log(Hist(System.currentTimeMillis(), "bin", n, b, true))
            busy = null; loadBin(); Storage.refresh(app); Cmd.tick++
            err?.let { android.widget.Toast.makeText(app, it, android.widget.Toast.LENGTH_LONG).show() }
        }
    }
    /** 정한 날이 지난 휴지통 비우기 (앱을 켤 때 뒤에서) */
    fun autoEmpty() {
        val d = Cmd.binDays; if (d <= 0) return
        Queue.scope.launch {
            val r = withContext(Dispatchers.IO) { Places.trashes().map { runCatching { it.purgeOlder(d) }.getOrDefault(0 to 0L) } }
            val n = r.sumOf { it.first }; if (n > 0) log(Hist(System.currentTimeMillis(), "auto", n, r.sumOf { it.second }, true))
        }
    }
    fun clearHistory() { history.clear(); sp.edit().remove("clean.history").apply() }

    /* ── 앱 크기 ── */
    fun hasUsage(): Boolean { val m = app.getSystemService(AppOpsManager::class.java)
        @Suppress("DEPRECATION") return (if (Build.VERSION.SDK_INT >= 29) m.unsafeCheckOpNoThrow(AppOpsManager.OPSTR_GET_USAGE_STATS, Process.myUid(), app.packageName) else m.checkOpNoThrow(AppOpsManager.OPSTR_GET_USAGE_STATS, Process.myUid(), app.packageName)) == AppOpsManager.MODE_ALLOWED }
    suspend fun loadApps() { apps = withContext(Dispatchers.IO) {
        val pm = app.packageManager; val ss = app.getSystemService(StorageStatsManager::class.java)
        val used = runCatching { val now = System.currentTimeMillis(); app.getSystemService(UsageStatsManager::class.java).queryAndAggregateUsageStats(now - 730L * 86400_000, now) }.getOrDefault(emptyMap())
        pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER), 0).map { it.activityInfo.applicationInfo }.distinctBy { it.packageName }.mapNotNull { a -> runCatching {
            val s = ss.queryStatsForPackage(a.storageUuid ?: StorageManager.UUID_DEFAULT, a.packageName, Process.myUserHandle())
            AppSize(a.packageName, a.loadLabel(pm).toString(), s.appBytes, s.dataBytes, s.cacheBytes, used[a.packageName]?.lastTimeUsed ?: 0, a.flags and android.content.pm.ApplicationInfo.FLAG_SYSTEM != 0)
        }.getOrNull() }.sortedByDescending { it.total }
    } }
}
