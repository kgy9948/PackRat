// 앱 안에서 끝내는 업데이트: 확인 → 달라진 점 → 받기 → 파일 확인(크기 · SHA-256 · 패키지 · 서명) → 시스템 설치 창
//   확인 순서: 사이트의 releases.json (3시간 안에 만든 것) → GitHub API → 최신 릴리스 주소의 넘겨주기
package com.namulabs.zipnow

import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.FileProvider
import com.namulabs.zipnow.core.Release
import com.namulabs.zipnow.core.UpdateCore
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.SocketTimeoutException
import java.net.URL
import java.net.UnknownHostException
import java.security.MessageDigest
import kotlin.concurrent.thread

object Updater {
    sealed interface State {
        data object Idle : State
        data object Checking : State
        data object Latest : State
        data class Failed(val text: String, val again: Release? = null) : State
        data class Found(val r: Release) : State
        data class Getting(val r: Release, val done: Long, val total: Long) : State
        data class Ready(val r: Release, val file: File) : State
    }

    private lateinit var app: Context
    private lateinit var sp: SharedPreferences
    private val main = Handler(Looper.getMainLooper())
    var state by mutableStateOf<State>(State.Idle); private set
    /** 업데이트 창을 보여 줄지 */
    var open by mutableStateOf(false)
    var auto by mutableStateOf(true); private set
    /** 베타(사전 릴리스)도 받기. 기본 꺼짐 */
    var betas by mutableStateOf(false); private set
    /** 설치 허용 화면에서 돌아오면 이어서 설치 */
    var needPermission by mutableStateOf(false); private set
    @Volatile private var job = 0

    // 시험용 빌드(-PupdateBase=…)에서만 바뀜. 배포판은 늘 아래 주소
    private val base = BuildConfig.UPDATE_BASE
    private val site = base.ifEmpty { "https://kgy9948.github.io" }
    private val api = if (base.isEmpty()) "https://api.github.com" else "$base/api"
    private val web = if (base.isEmpty()) "https://github.com" else "$base/web"

    fun init(ctx: Context) {
        app = ctx.applicationContext
        sp = app.getSharedPreferences("update", Context.MODE_PRIVATE)
        auto = sp.getBoolean("auto", true); betas = sp.getBoolean("betas", false)
        // 전에 받아 둔 새 버전 (설치 허용을 켜면 Android 가 앱을 껐다 켜기도 함). 지금 버전 이하면 지움
        val v = sp.getString("ready", "") ?: ""; val f = file(v)
        if (v.isNotEmpty() && UpdateCore.newer(v, BuildConfig.VERSION_NAME) && f.exists())
            state = State.Ready(Release(v, sp.getString("notes", "") ?: "", "", sp.getLong("size", 0), sp.getString("sha", "") ?: ""), f)
        else thread { dir().listFiles()?.forEach { it.delete() } }
    }
    fun saveBetas(v: Boolean) { betas = v; sp.edit().putBoolean("betas", v).remove("last").apply(); if (state is State.Found || state is State.Latest || state is State.Failed) state = State.Idle }
    fun saveAuto(v: Boolean) { auto = v; sp.edit().putBoolean("auto", v).apply() }
    private fun dir() = File(app.cacheDir, "update").apply { mkdirs() }
    private fun file(v: String) = File(dir(), UpdateCore.assetName(v.ifEmpty { "0" }))
    private fun ui(j: Int, a: () -> Unit) { main.post { if (j == job) a() } }

    /** 앱을 열 때: 하루에 한 번만, 새 버전이 있을 때만 알림. 안 되면 조용히 넘어감 */
    fun quiet() {
        (state as? State.Ready)?.let { if (sp.getString("skip", "") != it.r.version) open = true; return }
        if (!auto || state != State.Idle) return
        val now = System.currentTimeMillis(); val last = sp.getLong("last", 0)
        if (now - last in 0 until 24 * 3600_000L) return
        check(true)
    }

    fun check(quiet: Boolean = false) {
        val s = state
        if (s is State.Checking || s is State.Getting) { if (!quiet) open = true; return }
        val j = ++job
        state = State.Checking; if (!quiet) open = true
        thread(name = "update-check") {
            sp.edit().putLong("last", System.currentTimeMillis()).apply()
            val r = runCatching { newest() }
            ui(j) {
                val v = r.getOrNull()
                when {
                    r.isFailure -> state = if (quiet) State.Idle else State.Failed(reason(r.exceptionOrNull()))
                    v == null || !UpdateCore.newer(v.version, BuildConfig.VERSION_NAME) -> state = if (quiet) State.Idle else State.Latest
                    quiet && sp.getString("skip", "") == v.version -> state = State.Idle
                    else -> { state = State.Found(v); open = true }
                }
            }
        }
    }

    /** 최신 릴리스. 이 앱의 APK 가 없는 릴리스면 null, 어디에도 닿지 못하면 예외 */
    private fun newest(): Release? {
        runCatching { UpdateCore.fromSite(text("$site/releases.json"), System.currentTimeMillis(), betas) }.getOrNull()?.let { return it }
        // 베타를 받을 때는 목록 전체에서, 아니면 최신 정식판만
        if (betas) return UpdateCore.best(JSONArray(text("$api/repos/kgy9948/ZipNow/releases?per_page=10")), true)
        val err: Throwable
        try { return latestFromApi() } catch (e: Throwable) { err = e }
        val c = connect("$web/kgy9948/ZipNow/releases/latest").apply { instanceFollowRedirects = false }
        try {
            if (c.responseCode in 300..399) return UpdateCore.fromRedirect(c.getHeaderField("Location") ?: "", web)
            if (c.responseCode == 404) return null
            throw err
        } finally { c.disconnect() }
    }
    private fun latestFromApi() = UpdateCore.release(JSONObject(text("$api/repos/kgy9948/ZipNow/releases/latest")))

    private fun connect(u: String): HttpURLConnection {
        if (base.isEmpty() && !u.startsWith("https://")) throw IOException("https only")
        return (URL(u).openConnection() as HttpURLConnection).apply {
            connectTimeout = 10_000; readTimeout = 20_000
            setRequestProperty("User-Agent", "ZipNow-Android/" + BuildConfig.VERSION_NAME)
            setRequestProperty("Accept", "application/json, */*")
        }
    }
    private fun text(u: String): String {
        val c = connect(u)
        try { if (c.responseCode != 200) throw IOException("HTTP ${c.responseCode}"); return c.inputStream.use { it.readBytes() }.toString(Charsets.UTF_8) } finally { c.disconnect() }
    }

    fun download(r0: Release) {
        val j = ++job
        needPermission = false
        state = State.Getting(r0, 0, r0.size)
        thread(name = "update-get") {
            var r = r0
            val out = file(r.version); val part = File(out.path + ".part")
            try {
                // releases.json 에는 SHA-256 이 없으므로 GitHub 에서 읽어 봄 (안 되면 크기 · 서명으로 확인)
                if (r.sha256.isEmpty()) runCatching { UpdateCore.release(JSONObject(text("$api/repos/kgy9948/ZipNow/releases/tags/v${r.version}"))) }.getOrNull()?.let { if (it.version == r.version) r = r.copy(sha256 = it.sha256, size = if (r.size > 0) r.size else it.size) }
                dir().listFiles()?.forEach { it.delete() }
                if (r.size > 0 && dir().usableSpace < r.size + (20L shl 20)) throw Problem(t("새 ZipNow 를 내려받을 공간이 모자랍니다. '공간 정리' 로 자리를 만든 뒤 다시 눌러 주세요.", "There isn't room for the new ZipNow. Make some with Clean up, then try again."))
                val c = connect(r.url)
                try {
                    if (c.responseCode != 200) throw IOException("HTTP ${c.responseCode}")
                    if (base.isEmpty() && c.url.protocol != "https") throw IOException("https only")
                    val total = if (r.size > 0) r.size else c.contentLengthLong
                    var done = 0L; var shown = 0L
                    c.inputStream.use { i -> part.outputStream().use { o ->
                        val b = ByteArray(1 shl 16)
                        while (true) {
                            if (j != job) return@thread
                            val n = i.read(b); if (n < 0) break
                            o.write(b, 0, n); done += n
                            if (total > 0 && done > total) throw Problem(say(UpdateCore.Bad.SIZE))
                            val now = System.currentTimeMillis()
                            if (now - shown > 120) { shown = now; val d = done; ui(j) { state = State.Getting(r, d, total) } }
                        }
                    } }
                    if (total > 0 && done != total) throw IOException("short")
                } finally { c.disconnect() }
                UpdateCore.checkFile(part, r)?.let { throw Problem(say(it)) }
                checkApk(part)?.let { throw Problem(say(it)) }
                if (!part.renameTo(out)) throw IOException("rename")
                sp.edit().putString("ready", r.version).putString("notes", r.notes).putString("sha", r.sha256.ifEmpty { UpdateCore.sha256(out) }).putLong("size", out.length()).apply()
                val ok = r
                ui(j) { state = State.Ready(ok, out) }
            } catch (e: Throwable) {
                ui(j) { state = State.Failed(if (e is Problem) e.message!! else reason(e), r0) }
            } finally { if (j == job || !out.exists()) part.delete() }
        }
    }
    fun cancel() { val s = state; job++; state = if (s is State.Getting) State.Found(s.r) else State.Idle }
    fun skip(r: Release) { sp.edit().putString("skip", r.version).apply(); forget(); open = false }
    private fun forget() { job++; state = State.Idle; needPermission = false; sp.edit().remove("ready").apply(); thread { dir().listFiles()?.forEach { it.delete() } } }

    /** 시스템 설치 창으로 넘김. 'ZipNow 의 앱 설치 허용' 이 꺼져 있으면 먼저 안내 */
    fun install(ctx: Context) {
        val s = state as? State.Ready ?: return
        if (!app.packageManager.canRequestPackageInstalls()) { needPermission = true; return }
        needPermission = false
        thread {
            // 받아 둔 뒤에 바뀌지 않았는지 다시 확인
            val sha = sp.getString("sha", "") ?: ""
            val bad = if (!s.file.exists()) UpdateCore.Bad.SIZE else UpdateCore.checkFile(s.file, s.r.copy(sha256 = sha)) ?: checkApk(s.file)
            main.post {
                if (bad != null) { forget(); state = State.Failed(say(bad)); return@post }
                val u = FileProvider.getUriForFile(app, app.packageName + ".files", s.file)
                val i = Intent(Intent.ACTION_VIEW).setDataAndType(u, "application/vnd.android.package-archive").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                runCatching { ctx.startActivity(i) }.onFailure { state = State.Failed(t("Android 설치 화면이 열리지 않았습니다.", "Android's installer didn't open.")) }
            }
        }
    }
    fun askPermission(ctx: Context) {
        val u = Uri.parse("package:" + app.packageName)
        runCatching { ctx.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, u)) }
            .onFailure { runCatching { ctx.startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, u)) } }
    }
    /** 설치 허용 화면에서 돌아왔을 때 */
    fun resumed(ctx: Context) { if (needPermission && app.packageManager.canRequestPackageInstalls()) install(ctx) }

    private class Problem(m: String) : Exception(m)

    private fun checkApk(f: File): UpdateCore.Bad? {
        val pm = app.packageManager
        val i = info { pm.getPackageArchiveInfo(f.path, it) }
        val me = info { pm.getPackageInfo(app.packageName, it) } ?: return UpdateCore.Bad.SIGNER
        return UpdateCore.checkApk(i?.packageName, i?.let(::code) ?: 0, signers(i), app.packageName, code(me), signers(me))
    }
    private fun info(get: (Int) -> PackageInfo?): PackageInfo? {
        if (Build.VERSION.SDK_INT >= 28) runCatching { get(PackageManager.GET_SIGNING_CERTIFICATES) }.getOrNull()?.let { if (signers(it).isNotEmpty()) return it }
        @Suppress("DEPRECATION") return runCatching { get(PackageManager.GET_SIGNATURES) }.getOrNull()
    }
    private fun code(p: PackageInfo) = @Suppress("DEPRECATION") if (Build.VERSION.SDK_INT >= 28) p.longVersionCode else p.versionCode.toLong()
    private fun signers(p: PackageInfo?): Set<String> {
        @Suppress("DEPRECATION") val s = (if (Build.VERSION.SDK_INT >= 28) p?.signingInfo?.apkContentsSigners else null) ?: p?.signatures ?: return emptySet()
        return s.map { x -> MessageDigest.getInstance("SHA-256").digest(x.toByteArray()).joinToString("") { "%02x".format(it) } }.toSet()
    }

    private fun reason(e: Throwable?): String = when (e) {
        is UnknownHostException, is java.net.ConnectException, is java.net.NoRouteToHostException -> t("지금은 인터넷이 없어 새 판이 있는지 알 수 없습니다.", "You're offline, so ZipNow can't tell if there's a new version.")
        is SocketTimeoutException -> t("받는 곳이 응답하지 않아 그만두었습니다. 조금 있다가 다시 눌러 주세요.", "The server didn't respond, so ZipNow stopped waiting. Try again shortly.")
        else -> t("새 판 소식을 읽지 못했습니다. 조금 있다가 다시 눌러 주세요.", "Couldn't read the release news. Try again shortly.") + (e?.message?.takeIf { it.startsWith("HTTP") }?.let { " ($it)" } ?: "")
    }
    private fun say(b: UpdateCore.Bad): String = when (b) {
        UpdateCore.Bad.SIZE, UpdateCore.Bad.HASH -> t("내려받은 묶음이 깨져 있어 버렸습니다. 한 번 더 받아 주세요.", "The download came in damaged and was thrown away. Please fetch it again.")
        UpdateCore.Bad.NOT_APK -> t("내려받은 것이 앱 파일이 아니어서 버렸습니다.", "What arrived isn't an app file, so it was thrown away.")
        UpdateCore.Bad.PACKAGE, UpdateCore.Bad.SIGNER -> t("서명이 지금 ZipNow 와 달라 설치하지 않고 버렸습니다.", "Its signature differs from this ZipNow, so it was thrown away, not installed.")
        UpdateCore.Bad.OLD -> t("이미 같거나 더 새 판을 쓰고 있어 버렸습니다.", "You already run this version or a newer one, so it was thrown away.")
    }
}
