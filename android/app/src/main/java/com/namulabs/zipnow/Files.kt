package com.namulabs.zipnow

import android.Manifest
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.os.StatFs
import android.os.storage.StorageManager
import android.os.storage.StorageVolume
import android.provider.DocumentsContract
import android.provider.Settings
import android.webkit.MimeTypeMap
import android.widget.Toast
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import java.io.File

/* ───────────── 저장소 (내부 · SD 카드 · USB) ───────────── */

enum class VolKind { INTERNAL, SD, USB }

/** 저장소 하나. key = "primary" 또는 볼륨 UUID (SAF 문서 ID 의 앞부분과 같음) */
class Vol(val key: String, val name: String, val kind: VolKind, val dir: File?, val free: Long, val total: Long, val readOnly: Boolean, val sv: StorageVolume)

/** 연결 · 분리 알림 */
class VolEvent(val vol: Vol?, val name: String, val added: Boolean, val id: Long = System.nanoTime())

object Storage {
    val vols = mutableStateListOf<Vol>()
    /** 진짜 파일 경로로 볼 수 있는지 (Android 11+: 모든 파일 접근, 그 아래: 저장소 권한) */
    var allAccess by mutableStateOf(false); private set
    var event by mutableStateOf<VolEvent?>(null)
    private var receiver: BroadcastReceiver? = null
    private var callback: Any? = null

    fun hasAllAccess(ctx: Context): Boolean =
        if (Build.VERSION.SDK_INT >= 30) Environment.isExternalStorageManager()
        else ContextCompat.checkSelfPermission(ctx, Manifest.permission.READ_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED

    /** 모든 파일 접근 설정 화면 (Android 11+) */
    fun allAccessIntent(ctx: Context): Intent =
        Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, Uri.parse("package:" + ctx.packageName))

    private fun dirOf(ctx: Context, sv: StorageVolume, legacy: Map<String, File>): File? {
        if (Build.VERSION.SDK_INT >= 30) return sv.directory
        if (sv.isPrimary) return Environment.getExternalStorageDirectory()
        return legacy[sv.uuid ?: return null]
    }

    fun refresh(ctx: Context) {
        allAccess = hasAllAccess(ctx)
        val sm = ctx.getSystemService(StorageManager::class.java) ?: return
        // Android 10 이하: 앱 폴더 경로에서 각 저장소의 맨 위 경로를 알아낸다
        val legacy = HashMap<String, File>()
        if (Build.VERSION.SDK_INT < 30) runCatching {
            ctx.getExternalFilesDirs(null).filterNotNull().forEach { f ->
                val root = File(f.path.substringBefore("/Android/data/"))
                sm.getStorageVolume(root)?.uuid?.let { legacy[it] = root }
            }
        }
        val old = vols.associate { it.key to it.name }
        val now = sm.storageVolumes.filter { it.state == Environment.MEDIA_MOUNTED || it.state == Environment.MEDIA_MOUNTED_READ_ONLY }.map { sv ->
            val dir = dirOf(ctx, sv, legacy)
            val desc = runCatching { sv.getDescription(ctx) }.getOrNull().orEmpty()
            val kind = when {
                sv.isPrimary -> VolKind.INTERNAL
                desc.contains("usb", true) || desc.contains("otg", true) -> VolKind.USB
                else -> VolKind.SD
            }
            val name = when (kind) {
                VolKind.INTERNAL -> t("내부 저장소", "Internal storage")
                else -> desc.ifBlank { if (kind == VolKind.USB) t("USB 저장소", "USB storage") else t("SD 카드", "SD card") }
            }
            val st = dir?.let { d -> runCatching { StatFs(d.path) }.getOrNull() }
            Vol(sv.uuid ?: "primary", name, kind, dir, st?.availableBytes ?: -1, st?.totalBytes ?: -1, sv.state == Environment.MEDIA_MOUNTED_READ_ONLY, sv)
        }.sortedBy { it.kind.ordinal }
        vols.clear(); vols.addAll(now)
        if (seeded) {
            now.filter { it.key !in old }.forEach { event = VolEvent(it, it.name, true) }
            (old.keys - now.map { it.key }.toSet()).forEach { k -> event = VolEvent(null, old[k] ?: k, false) }
        }
        seeded = true
    }
    private var seeded = false

    /** USB · SD 를 꽂거나 뽑으면 목록을 다시 만든다 (화면이 보이는 동안) */
    fun watch(ctx: Context) {
        if (receiver != null) return
        val app = ctx.applicationContext
        val r = object : BroadcastReceiver() { override fun onReceive(c: Context, i: Intent) { refresh(app) } }
        val f = IntentFilter().apply {
            listOf(Intent.ACTION_MEDIA_MOUNTED, Intent.ACTION_MEDIA_UNMOUNTED, Intent.ACTION_MEDIA_REMOVED, Intent.ACTION_MEDIA_BAD_REMOVAL, Intent.ACTION_MEDIA_EJECT).forEach(::addAction)
            addDataScheme("file")
        }
        ContextCompat.registerReceiver(app, r, f, ContextCompat.RECEIVER_EXPORTED)
        receiver = r
        if (Build.VERSION.SDK_INT >= 30) runCatching {
            val sm = app.getSystemService(StorageManager::class.java)
            val cb = object : StorageManager.StorageVolumeCallback() { override fun onStateChanged(volume: StorageVolume) { refresh(app) } }
            sm.registerStorageVolumeCallback(ContextCompat.getMainExecutor(app), cb)
            callback = cb
        }
        refresh(app)
    }

    fun unwatch(ctx: Context) {
        val app = ctx.applicationContext
        receiver?.let { runCatching { app.unregisterReceiver(it) } }; receiver = null
        if (Build.VERSION.SDK_INT >= 30) (callback as? StorageManager.StorageVolumeCallback)?.let { cb ->
            runCatching { app.getSystemService(StorageManager::class.java).unregisterStorageVolumeCallback(cb) }
        }
        callback = null
    }

    /* 모든 파일 접근이 없을 때: 저장소마다 SAF 로 고른 폴더 (영구 권한) */
    private fun sp(ctx: Context) = ctx.getSharedPreferences("zipnow", Context.MODE_PRIVATE)
    fun safTree(ctx: Context, key: String): Uri? {
        val u = sp(ctx).getString("saf.$key", null)?.let(Uri::parse) ?: return null
        val ok = ctx.contentResolver.persistedUriPermissions.any { it.uri == u && it.isReadPermission }
        return if (ok) u else null
    }
    /** 고른 트리를 저장 → 그 트리가 속한 저장소 key */
    fun saveSafTree(ctx: Context, tree: Uri): String {
        runCatching { ctx.contentResolver.takePersistableUriPermission(tree, Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION) }
            .onFailure { runCatching { ctx.contentResolver.takePersistableUriPermission(tree, Intent.FLAG_GRANT_READ_URI_PERMISSION) } }
        val id = DocumentsContract.getTreeDocumentId(tree)
        val key = id.substringBefore(':').ifEmpty { "primary" }
        sp(ctx).edit().putString("saf.$key", tree.toString()).apply()
        return key
    }
    /** 저장소 고르기 화면 (Android 10+ 는 그 저장소에서 바로 시작) */
    fun safIntent(v: Vol): Intent =
        if (Build.VERSION.SDK_INT >= 29) v.sv.createOpenDocumentTreeIntent()
        else Intent(Intent.ACTION_OPEN_DOCUMENT_TREE)

    fun byKey(key: String?) = vols.firstOrNull { it.key == key }
}

/* ───────────── 파일 탐색기 ───────────── */

/** 지금 보는 폴더: 진짜 경로(file) 또는 SAF 트리 안 문서(tree + docId) */
data class Place(val volKey: String?, val title: String, val file: File? = null, val tree: Uri? = null, val docId: String? = null) {
    val uri: Uri get() = file?.let { Uri.fromFile(it) } ?: DocumentsContract.buildDocumentUriUsingTree(tree, docId)
    fun child(it: FItem) = Place(volKey, it.name, file = it.file, tree = tree, docId = it.docId)
    /** 풀 곳으로 */
    fun dest(ctx: Context): Dest = if (file != null) FileDest(file) else SafDest(ctx, tree!!, docId)
}

class FItem(val name: String, val dir: Boolean, val size: Long, val time: Long, val uri: Uri, val file: File? = null, val docId: String? = null) {
    val key get() = uri.toString()
    val isArchive get() = isArchiveName(name)
}

private val ARCHIVE_EXT = listOf(".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".xz", ".txz", ".bz2", ".tbz2", ".tbz")
fun isArchiveName(n: String) = ARCHIVE_EXT.any { n.endsWith(it, true) }

enum class Sort { NAME, DATE, SIZE }

object Browser {
    val stack = mutableStateListOf<Place>()
    val selected = mutableStateListOf<String>()
    var sort by mutableStateOf(Sort.NAME)
    var hidden by mutableStateOf(false)
    /** 작업이 끝나면 올려서 목록을 다시 읽게 한다 */
    var tick by mutableIntStateOf(0)
    val place get() = stack.lastOrNull()

    fun open(p: Place) { stack.clear(); stack += p; selected.clear(); Ui.screen = Scr.FILES }
    fun push(p: Place) { stack += p; selected.clear() }
    fun pop(): Boolean { if (stack.size <= 1) return false; stack.removeAt(stack.size - 1); selected.clear(); return true }

    /** 저장소 열기: 모든 파일 접근이면 경로로, 아니면 그 저장소에 골라 둔 SAF 폴더로. 둘 다 없으면 false */
    fun openVol(ctx: Context, v: Vol): Boolean {
        if (Storage.allAccess && v.dir != null && v.dir.canRead()) { open(Place(v.key, v.name, file = v.dir)); return true }
        val tree = Storage.safTree(ctx, v.key) ?: return false
        open(Place(v.key, v.name, tree = tree, docId = DocumentsContract.getTreeDocumentId(tree)))
        return true
    }

    fun list(ctx: Context, p: Place): List<FItem> {
        val out = ArrayList<FItem>()
        if (p.file != null) {
            p.file.listFiles()?.forEach { f ->
                if (!hidden && f.name.startsWith(".")) return@forEach
                out += FItem(f.name, f.isDirectory, if (f.isDirectory) -1 else f.length(), f.lastModified(), Uri.fromFile(f), file = f)
            }
        } else {
            val tree = p.tree!!
            val q = DocumentsContract.buildChildDocumentsUriUsingTree(tree, p.docId)
            runCatching {
                ctx.contentResolver.query(q, arrayOf(DocumentsContract.Document.COLUMN_DOCUMENT_ID, DocumentsContract.Document.COLUMN_DISPLAY_NAME,
                    DocumentsContract.Document.COLUMN_MIME_TYPE, DocumentsContract.Document.COLUMN_SIZE, DocumentsContract.Document.COLUMN_LAST_MODIFIED), null, null, null)?.use { c ->
                    while (c.moveToNext()) {
                        val name = c.getString(1) ?: continue
                        if (!hidden && name.startsWith(".")) continue
                        val dir = c.getString(2) == DocumentsContract.Document.MIME_TYPE_DIR
                        val id = c.getString(0)
                        out += FItem(name, dir, if (dir || c.isNull(3)) -1 else c.getLong(3), if (c.isNull(4)) 0 else c.getLong(4),
                            DocumentsContract.buildDocumentUriUsingTree(tree, id), docId = id)
                    }
                }
            }
        }
        val by = when (sort) {
            Sort.NAME -> compareBy<FItem>({ !it.dir }, { it.name.lowercase() })
            Sort.DATE -> compareBy<FItem>({ !it.dir }, { -it.time })
            Sort.SIZE -> compareBy<FItem>({ !it.dir }, { -it.size }, { it.name.lowercase() })
        }
        return out.sortedWith(by)
    }

    /** 폴더 크기 (실험실) — 진짜 경로일 때만, 너무 오래 걸리면 멈춤 */
    fun folderSize(f: File, deadline: Long): Long {
        var sum = 0L
        val stack = ArrayDeque<File>().apply { add(f) }
        while (stack.isNotEmpty()) {
            if (System.currentTimeMillis() > deadline) return -1
            val d = stack.removeLast()
            d.listFiles()?.forEach { if (it.isDirectory) stack.add(it) else sum += it.length() }
        }
        return sum
    }

    /** 압축 파일이 아닌 파일: 다른 앱으로 열기 */
    fun openWith(ctx: Context, it: FItem) {
        val uri = it.file?.let { f -> FileProvider.getUriForFile(ctx, ctx.packageName + ".files", f) } ?: it.uri
        val ext = it.name.substringAfterLast('.', "").lowercase()
        val mime = MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext) ?: "*/*"
        val i = Intent(Intent.ACTION_VIEW).setDataAndType(uri, mime).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        try { ctx.startActivity(Intent.createChooser(i, it.name).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
        catch (e: Exception) { Toast.makeText(ctx, t("열 수 있는 앱이 없습니다", "No app can open this"), Toast.LENGTH_SHORT).show() }
    }

    /** '여기에 저장' 할 새 파일 만들기 (같은 이름이 있으면 "이름 (2)") */
    fun createIn(ctx: Context, p: Place, name: String, mime: String): Uri {
        if (p.file != null) {
            var f = File(p.file, name)
            if (f.exists()) {
                val base = name.substringBefore('.').ifEmpty { name }; val ext = if (name.contains('.')) name.substring(name.indexOf('.')) else ""
                var i = 2
                while (f.exists()) { f = File(p.file, "$base ($i)$ext"); i++ }
            }
            if (!f.createNewFile()) throw java.io.IOException(t("만들 수 없음: ", "Can't create: ") + f.path)
            return Uri.fromFile(f)
        }
        return DocumentsContract.createDocument(ctx.contentResolver, p.uri, mime, name) ?: throw java.io.IOException(t("만들 수 없음: ", "Can't create: ") + name)
    }

    fun volLabel(v: Vol): String = if (v.total > 0) t("${sizeText(v.free)} 남음 / ${sizeText(v.total)}", "${sizeText(v.free)} free of ${sizeText(v.total)}") else ""
}

