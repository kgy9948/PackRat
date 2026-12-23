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
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import java.io.File

/* ───────────── 저장소 (내부 · SD 카드 · USB) ───────────── */

enum class VolKind { INTERNAL, SD, USB }

/** 저장소 하나. key = "primary" 또는 볼륨 UUID (SAF 문서 ID 의 앞부분과 같음) */
class Vol(val key: String, val name: String, val kind: VolKind, val dir: File?, val free: Long, val total: Long, val readOnly: Boolean, val sv: StorageVolume)

/** 연결 · 분리 알림 */
class VolEvent(val vol: Vol?, val name: String, val added: Boolean, val id: Long = System.nanoTime())

object Storage {
    /** 통째로 바꿔 끼움: 뒤에서 도는 검사 · 휴지통 정리가 읽는 중에 바뀌어도 안전하게 */
    var vols by mutableStateOf<List<Vol>>(emptyList()); private set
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
        vols = now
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
    fun label(v: Vol): String = if (v.total > 0) t("${sizeText(v.free)} 남음 / ${sizeText(v.total)}", "${sizeText(v.free)} free of ${sizeText(v.total)}") else ""
}
