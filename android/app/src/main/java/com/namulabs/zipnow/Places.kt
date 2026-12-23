package com.namulabs.zipnow

import android.annotation.SuppressLint
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.DocumentsContract
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.getValue
import com.namulabs.zipnow.core.Fs
import com.namulabs.zipnow.core.Guard
import com.namulabs.zipnow.core.LocalFs
import com.namulabs.zipnow.core.Trash
import com.namulabs.zipnow.core.VPath
import com.namulabs.zipnow.net.Net
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.concurrent.ConcurrentHashMap

/** 직접 더한 폴더 (다른 앱 · 클라우드 · 앱 폴더) */
class Extra(val tree: Uri, val name: String)
/** 즐겨찾기 */
class Mark(val key: String, val name: String)

/** 위치 이름표: 저장해 둔 글자 ↔ 위치, 맨 위 폴더, 보여 줄 이름 */
@SuppressLint("StaticFieldLeak")
object Places {
    private lateinit var app: Context
    private val sp get() = app.getSharedPreferences("zipnow", Context.MODE_PRIVATE)
    private val safs = ConcurrentHashMap<String, SafFs>()
    private val arcs = ConcurrentHashMap<String, ArchiveFs>()
    private val safNames = ConcurrentHashMap<String, String>()
    var extras by mutableStateOf<List<Extra>>(emptyList()); private set
    val marks = mutableStateListOf<Mark>()
    val history = mutableStateListOf<String>()

    fun init(ctx: Context) {
        app = ctx.applicationContext
        runCatching { val a = JSONArray(sp.getString("places.extra", "[]")); for (i in 0 until a.length()) a.getJSONObject(i).let { extras += Extra(Uri.parse(it.getString("u")), it.getString("n")) } }
        runCatching { val a = JSONArray(sp.getString("places.marks", "[]")); for (i in 0 until a.length()) a.getJSONObject(i).let { marks += Mark(it.getString("k"), it.getString("n")) } }
        runCatching { val a = JSONArray(sp.getString("places.history", "[]")); for (i in 0 until a.length()) history += a.getString(i) }
    }

    fun saf(tree: Uri): SafFs = safs.getOrPut(tree.toString()) { SafFs(app, tree) }
    val shizuku: Fs by lazy { ShellFs("sh:shizuku") { Priv.shizukuProcess(it) } }
    val root: Fs by lazy { ShellFs("sh:root") { Runtime.getRuntime().exec(arrayOf("su", "-c", it)) } }
    fun archive(fs: ArchiveFs) { arcs[fs.key] = fs }

    fun fs(key: String): Fs? = when {
        key == "file" -> LocalFs
        key.startsWith("saf:") -> saf(Uri.parse(key.removePrefix("saf:")))
        key.startsWith("arc:") -> arcs[key] ?: find(Uri.decode(key.removePrefix("arc:")))?.let { b -> runCatching { openArc(b, null) }.getOrNull() }
        key == "sh:shizuku" -> shizuku.takeIf { Labs.on("shell") }
        key == "sh:root" -> root.takeIf { Labs.on("shell") }
        else -> Net.fs(key)
    }
    fun find(k: String): VPath? = runCatching { val i = k.indexOf('|'); if (i < 0) null else fs(k.substring(0, i))?.let { VPath(it, k.substring(i + 1)) } }.getOrNull()

    /** 압축 파일을 열어 폴더처럼 (작업 스레드에서). 암호가 필요하면 NeedPassword */
    fun openArc(box: VPath, password: String?, prog: Prog = Prog()): ArchiveFs {
        val uri: Uri; var nested = false
        if (box.fs is ArchiveFs || box.fs is ShellFs) { uri = Uri.fromFile(cacheCopy(box)); nested = true }     // 압축 파일 안의 압축 파일: 꺼내서 보기만
        else uri = uriOf(box)
        val info = list(app, uri, password, prog)
        if (info.encrypted && password == null) throw NeedPassword(false)
        return ArchiveFs(app, box, uri, info, nested).also { archive(it) }
    }

    fun uriOf(p: VPath): Uri = when (val f = p.fs) { LocalFs -> Uri.fromFile(File(p.path)); is SafFs -> f.uri(p.path); else -> if (f.remote) Net.uri(p) else throw java.io.IOException(p.name) }
    /** 다른 앱 · 뷰어에 줄 수 있도록 앱 임시 폴더에 복사 */
    fun cacheCopy(p: VPath): File {
        val e = p.stat() ?: throw java.io.FileNotFoundException(p.name)
        val d = File(app.cacheDir, "open/" + Integer.toHexString((p.key + e.size + e.time).hashCode())).apply { mkdirs() }
        val f = File(d, p.name)
        if (!f.exists() || f.length() != e.size) p.fs.read(p.path).use { i -> f.outputStream().use { i.copyTo(it, 1 shl 18) } }
        return f
    }
    fun canAsk(p: VPath) = p.fs === LocalFs || p.fs is SafFs || p.fs.remote

    /** 진짜 경로 (모든 파일 접근) 또는 골라 둔 폴더로. 둘 다 없으면 null */
    fun ofVol(v: Vol): VPath? {
        if (Storage.allAccess && v.dir != null && v.dir.canRead()) return VPath(LocalFs, v.dir.path)
        return Storage.safTree(app, v.key)?.let { VPath(saf(it), "/") }
    }
    fun vol(p: VPath): Vol? = when (val f = p.fs) {
        is SafFs -> Storage.byKey(f.volKey)
        is ArchiveFs -> f.box?.let { vol(it) }
        else -> if (f.remote) null else Storage.vols.firstOrNull { v -> v.dir != null && VPath(p.fs, p.path).isIn(VPath(p.fs, v.dir.path)) }
    }
    /** 이 위치가 속한 맨 위 */
    fun top(p: VPath): VPath = if (p.fs !== LocalFs) VPath(p.fs, "/") else VPath(p.fs, Guard.volRoot(p.path) ?: "/")
    fun parent(p: VPath): VPath? {
        val f = p.fs
        if (f is ArchiveFs && p.isRoot) return f.box?.parent
        if (p.path == top(p).path) return null
        return p.parent
    }
    fun crumbs(p: VPath): List<VPath> {
        val f = p.fs; val t = top(p)
        val here = generateSequence(p) { x -> if (x.path.equals(t.path, true)) null else x.parent }.toList().asReversed()
        return if (f is ArchiveFs && f.box != null) crumbs(f.box.parent!!) + here else here
    }
    fun title(p: VPath): String {
        val f = p.fs
        if (p.path == top(p).path || p.isRoot) return when (f) {
            is ArchiveFs -> f.info.name
            is SafFs -> safNames.getOrPut(f.key) { f.volKey?.takeIf { f.rootId.endsWith(":") }?.let { Storage.byKey(it)?.name } ?: runCatching { displayName(app, DocumentsContract.buildDocumentUriUsingTree(f.tree, f.rootId)).first }.getOrNull() ?: "SAF" }
            is ShellFs -> t("기기 전체", "Whole device")
            else -> if (f.remote) Net.title(f.key) else vol(p)?.name ?: p.path
        }
        return p.name
    }
    /** 사람이 읽을 한 줄 경로 */
    fun show(p: VPath): String = crumbs(p).joinToString(" › ") { title(it) }
    fun show(key: String): String = find(key)?.let { show(it) } ?: key.substringAfter('|')
    fun access(p: VPath) = when (p.fs.key) { "sh:shizuku" -> "Shizuku"; "sh:root" -> t("루트", "Root"); else -> null }

    /** 이 자리의 휴지통 (저장소마다 하나). 압축 파일 안 · 셸로 보는 곳은 없음 */
    fun trash(p: VPath): Trash? = when (p.fs) {
        LocalFs -> Guard.volRoot(p.path)?.let { Trash(VPath(LocalFs, it) / Guard.TRASH) }
        is SafFs -> Trash(VPath(p.fs, "/") / Guard.TRASH)
        else -> null
    }
    /** 지금 볼 수 있는 휴지통 모두 */
    fun trashes(): List<Trash> = Storage.vols.mapNotNull { v -> ofVol(v)?.let { Trash(it / Guard.TRASH) } } + extras.filter { ok(it) }.map { Trash(VPath(saf(it.tree), "/") / Guard.TRASH) }

    fun ok(e: Extra) = app.contentResolver.persistedUriPermissions.any { it.uri == e.tree && it.isReadPermission }
    fun addExtra(tree: Uri): VPath {
        val rw = Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION
        runCatching { app.contentResolver.takePersistableUriPermission(tree, rw) }.onFailure { runCatching { app.contentResolver.takePersistableUriPermission(tree, Intent.FLAG_GRANT_READ_URI_PERMISSION) } }
        val p = VPath(saf(tree), "/")
        extras = extras.filterNot { it.tree == tree } + Extra(tree, title(p)); saveExtras()
        return p
    }
    fun removeExtra(e: Extra) { extras = extras - e; runCatching { app.contentResolver.releasePersistableUriPermission(e.tree, Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION) }; saveExtras() }
    private fun saveExtras() { val a = JSONArray(); extras.forEach { a.put(JSONObject().put("u", it.tree.toString()).put("n", it.name)) }; sp.edit().putString("places.extra", a.toString()).apply() }

    fun marked(p: VPath) = marks.any { it.key == p.key }
    fun mark(p0: VPath, on: Boolean) { val p = if (p0.fs is ArchiveFs) p0.fs.box?.parent ?: return else p0; marks.removeAll { it.key == p.key }; if (on) marks += Mark(p.key, title(p)); val a = JSONArray(); marks.forEach { a.put(JSONObject().put("k", it.key).put("n", it.name)) }; sp.edit().putString("places.marks", a.toString()).apply() }
    fun visit(p: VPath) { if (history.firstOrNull() == p.key) return; history.remove(p.key); history.add(0, p.key); while (history.size > 40) history.removeAt(history.size - 1); saveHistory() }
    fun clearHistory() { history.clear(); saveHistory() }
    private fun saveHistory() = sp.edit().putString("places.history", JSONArray(history.toList()).toString()).apply()

    /** 적은 경로로 가기: "/storage/…", "내부 저장소 기준 상대 경로" 모두 */
    fun parse(s: String, from: VPath): VPath? = runCatching {
        val x = s.trim().removePrefix("file://")
        when {
            x.startsWith("/sdcard") -> Storage.byKey("primary")?.let { ofVol(it) }?.let { r -> x.removePrefix("/sdcard").split('/').filter { it.isNotEmpty() }.fold(r) { p, n -> p / n } }
            x.startsWith("/") && from.fs !is SafFs && from.fs !is ArchiveFs -> VPath(from.fs, x)
            x.startsWith("/") && Storage.allAccess -> VPath(LocalFs, x)
            else -> x.split('/').filter { it.isNotEmpty() }.fold(if (x.startsWith("/")) top(from) else from) { p, n -> if (n == "..") parent(p) ?: p else p / n }
        }
    }.getOrNull()
}
