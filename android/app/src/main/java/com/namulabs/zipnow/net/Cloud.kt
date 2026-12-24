package com.namulabs.zipnow.net

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.namulabs.zipnow.Log
import com.namulabs.zipnow.core.Cancelled
import com.namulabs.zipnow.core.w
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.util.concurrent.TimeUnit

/** 더한 클라우드 하나. id = 엔진 설정 안의 이름 (사용자에게는 name 만 보인다) */
data class Acct(val id: String, val type: String, val name: String, val readOnly: Boolean = false, val ownId: Boolean = false)

/** 처음부터 보여 주는 클라우드. login = 브라우저로 로그인 */
class CloudType(val type: String, val ko: String, val en: String, val login: Boolean, val noteKo: String = "", val noteEn: String = "") {
    val title get() = w(ko, en); val note get() = w(noteKo, noteEn)
}

/** 엔진이 묻는 것 하나 */
class Field(val name: String, val help: String, val def: String, val required: Boolean, val secret: Boolean, val exclusive: Boolean, val bool: Boolean, val examples: List<Pair<String, String>>, val provider: String, val advanced: Boolean) {
    /** S3 처럼 서비스마다 다른 칸: "AWS,Minio" 이면 그때만, "!AWS" 이면 그 밖일 때만 */
    fun fits(provider0: String) = provider.isEmpty() || provider0.isEmpty() || (if (provider.startsWith("!")) provider0 !in provider.drop(1).split(',') else provider0 in provider.split(','))
    companion object {
        fun of(o: JSONObject): Field {
            val ex = o.optJSONArray("Examples")
            return Field(o.optString("Name"), o.optString("Help"), o.optString("DefaultStr"), o.optBoolean("Required"), o.optBoolean("IsPassword"), o.optBoolean("Exclusive"), o.optString("Type") == "bool",
                if (ex == null) emptyList() else (0 until ex.length()).map { ex.getJSONObject(it).let { e -> e.optString("Value") to e.optString("Help") } }, o.optString("Provider"), o.optBoolean("Advanced"))
        }
    }
}

object Cloud {
    private lateinit var app: Context
    val accts = mutableStateListOf<Acct>()
    private val sp get() = app.getSharedPreferences("net", Context.MODE_PRIVATE)
    private val exe get() = File(app.applicationInfo.nativeLibraryDir, "librclone.so")
    /** 이 기기에서 돌아가는 엔진이 들어 있는가 (64비트 ARM · x86) */
    val available by lazy { exe.exists() }
    val rc by lazy { RcEngine(exe, File(app.noBackupFilesDir, "cloud"), File(app.cacheDir, "cloud"), ::lock) { Log.i("클라우드: $it") } }

    val types = listOf(
        CloudType("drive", "Google 드라이브", "Google Drive", true, "내 클라이언트 ID 가 필요합니다 (한 번만 만들면 됨)", "Needs your own client ID (made once)"),
        CloudType("onedrive", "OneDrive", "OneDrive", true), CloudType("dropbox", "Dropbox", "Dropbox", true), CloudType("box", "Box", "Box", true), CloudType("pcloud", "pCloud", "pCloud", true),
        CloudType("mega", "MEGA", "MEGA", false, "메일 주소와 비밀번호로", "With e-mail and password"),
        CloudType("s3", "S3 호환 저장소", "S3-compatible storage", false, "AWS · Cloudflare R2 · Wasabi · MinIO …", "AWS · Cloudflare R2 · Wasabi · MinIO …"),
        CloudType("b2", "Backblaze B2", "Backblaze B2", false, "키 ID 와 애플리케이션 키로", "With a key ID and application key"),
        CloudType("crypt", "암호화한 폴더", "Encrypted folder", false, "이미 더한 클라우드의 폴더를 암호화해서 씁니다", "Encrypts a folder on a cloud you already added"),
        CloudType("union", "여러 곳을 하나로", "Several places as one", false, "이미 더한 클라우드들을 한 폴더처럼 봅니다", "Shows clouds you already added as one folder"))
    fun typeName(t: String) = types.firstOrNull { it.type == t }?.title ?: t

    fun init(ctx: Context) {
        app = ctx.applicationContext
        runCatching { val a = JSONArray(sp.getString("clouds", "[]")); for (i in 0 until a.length()) a.getJSONObject(i).let { accts += Acct(it.getString("id"), it.getString("t"), it.getString("n"), it.optBoolean("ro"), it.optBoolean("own")) } }
    }
    private fun save() = sp.edit().putString("clouds", JSONArray().apply { accts.forEach { put(JSONObject().put("id", it.id).put("t", it.type).put("n", it.name).put("ro", it.readOnly).put("own", it.ownId)) } }.toString()).apply()
    fun get(id: String) = accts.firstOrNull { it.id == id }
    fun update(a: Acct) { val i = accts.indexOfFirst { it.id == a.id }; if (i >= 0) { accts[i] = a; save() } }
    fun newName(type: String): String { val b = typeName(type); var n = b; var i = 2; while (accts.any { it.name == n }) n = "$b ${i++}"; return n }

    /** 설정 파일을 잠그는 암호: 처음에 만들어 Android Keystore 의 열쇠로 감싸 둔다 */
    private fun lock(): String {
        val e = sp.getString("cloud.lock", null)
        if (e != null) return Crypto.decrypt(e).ifEmpty { throw IOException("lock") }
        val v = RcEngine.secret(32); if (!sp.edit().putString("cloud.lock", Crypto.encrypt(v)).commit()) throw IOException("lock"); return v
    }

    @Volatile private var provs: Map<String, Pair<String, List<Field>>>? = null
    /** 엔진이 아는 모든 종류 → (설명, 칸들) */
    fun providers(): Map<String, Pair<String, List<Field>>> = provs ?: rc.call("config/providers").getJSONArray("providers").let { a ->
        (0 until a.length()).map { a.getJSONObject(it) }.filter { !it.optBoolean("Hide") && it.optString("Name") !in SKIP }.associate { o ->
            val f = o.getJSONArray("Options"); o.getString("Name") to (o.optString("Description") to (0 until f.length()).map { f.getJSONObject(it) }.filter { it.optInt("Hide") == 0 && it.optString("Name") != "description" }.map { Field.of(it) })
        }.also { provs = it }
    }
    private val SKIP = setOf("local", "memory", "cache", "tardigrade", "http")
    fun needsLogin(type: String) = types.any { it.type == type && it.login } || providers()[type]?.second?.any { it.name == "token" } == true

    /**
     * 계정 만들기. ask = 엔진이 더 묻는 것 (공유 드라이브 · 여러 드라이브 가운데 고르기 등). 끝에 정말 열리는지 보고, 안 되면 지운다.
     * 다시 로그인할 때는 old 를 준다
     */
    fun create(type: String, name: String, params: Map<String, String>, readOnly: Boolean, old: Acct?, ask: (Field, String) -> String): Acct {
        val id = old?.id ?: ("c" + System.currentTimeMillis().toString(36))
        val opt = JSONObject().put("nonInteractive", true).put("obscure", true)
        val p = JSONObject(); params.forEach { (k, v) -> if (v.isNotEmpty()) p.put(k, v) }
        try {
            var r = if (old == null) rc.call("config/create", JSONObject().put("name", id).put("type", type).put("parameters", p).put("opt", opt), 120) else rc.call("config/update", JSONObject().put("name", id).put("parameters", p).put("opt", opt), 120)
            var n = 0
            while (r.optString("State").isNotEmpty()) {
                if (++n > 40) throw IOException("config")
                val o = r.optJSONObject("Option"); val err = r.optString("Error")
                val f = o?.let { Field.of(it) }
                val a = if (f == null) "" else auto(f, err) ?: ask(f, RcEngine.clean(err))
                r = rc.call("config/update", JSONObject().put("name", id).put("parameters", JSONObject()).put("opt", JSONObject(opt.toString()).put("continue", true).put("state", r.getString("State")).put("result", a)), 120)
            }
            runCatching { rc.call("fscache/clear") }
            val look = { rc.call("operations/list", JSONObject().put("fs", "$id:").put("remote", ""), 60) }
            try { look() } catch (e: java.io.FileNotFoundException) { if (type != "crypt") throw e; rc.call("operations/mkdir", JSONObject().put("fs", "$id:").put("remote", ""), 60); look() }      // 암호화할 폴더가 아직 없으면 만든다
        } catch (e: Throwable) { if (old == null) runCatching { rc.call("config/delete", JSONObject().put("name", id)) }; throw e }
        val a = Acct(id, type, name.ifBlank { newName(type) }, readOnly, params["client_id"]?.isNotBlank() ?: (old?.ownId == true))
        if (old == null) { accts += a; save() } else update(a)
        Log.i("클라우드 더함: $type"); return a
    }
    /** 뻔한 물음은 알아서. null = 사용자에게 */
    private fun auto(f: Field, err: String): String? = if (err.isNotEmpty()) null else when (f.name) {
        "config_shared_client_id" -> "true"
        "config_refresh_token", "config_change_team_drive", "config_fs_advanced" -> "false"
        "config_is_local" -> "false"
        "config_drive_ok" -> "true"
        "config_type" -> if (f.examples.any { it.first == "onedrive" }) "onedrive" else null
        "config_driveid" -> f.examples.singleOrNull()?.first ?: f.def.takeIf { f.examples.isEmpty() && it.isNotEmpty() }
        else -> null
    }

    /** 이 기기에서 지우고, 할 수 있으면 클라우드 쪽 허용도 거둔다 → 사용자에게 할 말 (null = 다 됨) */
    fun remove(a: Acct): String? {
        var left: String? = null
        runCatching {
            val c = rc.call("config/get", JSONObject().put("name", a.id))
            val tok = c.optString("token").takeIf { it.isNotEmpty() }?.let { JSONObject(it) }
            if (tok != null) left = if (runCatching { revoke(a.type, tok) }.getOrDefault(false)) null else where(a.type)
        }
        rc.call("config/delete", JSONObject().put("name", a.id)); runCatching { rc.call("fscache/clear") }
        accts.removeAll { it.id == a.id }; save()
        return left
    }
    private fun revoke(type: String, tok: JSONObject): Boolean = when (type) {
        "drive", "google photos" -> post("https://oauth2.googleapis.com/revoke", "token=" + URLEncoder.encode(tok.optString("refresh_token").ifEmpty { tok.optString("access_token") }, "UTF-8"), null)
        "dropbox" -> post("https://api.dropboxapi.com/2/auth/token/revoke", null, tok.optString("access_token"))
        else -> false
    }
    private fun post(u: String, body: String?, bearer: String?): Boolean {
        val c = URL(u).openConnection() as HttpURLConnection
        try { c.requestMethod = "POST"; c.connectTimeout = 10000; c.readTimeout = 10000; bearer?.let { c.setRequestProperty("Authorization", "Bearer $it") }; c.doOutput = true
            if (body != null) c.setRequestProperty("Content-Type", "application/x-www-form-urlencoded") else c.setFixedLengthStreamingMode(0)
            c.outputStream.use { o -> body?.let { o.write(it.toByteArray()) } }; return c.responseCode == 200 } finally { c.disconnect() }
    }
    private fun where(type: String) = when (type) {
        "drive" -> "myaccount.google.com/connections"; "onedrive" -> "account.live.com/consent/Manage"; "dropbox" -> "dropbox.com/account/connected_apps"; "box" -> "app.box.com/account/security"; else -> null
    }.let { w("이 기기에서는 지웠습니다. 클라우드 쪽 허용은 그 사이트의 '연결된 앱' 에서 지워 주세요", "Removed from this device. To withdraw the permission too, use the cloud's 'connected apps' page") + if (it != null) " ($it)" else "" }

    /* ── 브라우저 로그인 ── */
    @Volatile private var login: RcEngine.Login? = null
    var loggingIn by mutableStateOf(false); private set
    /** 로그인 창 주소를 open 에 넘기고, 끝날 때까지 기다려 토큰을 받는다 (작업 스레드에서). 5분이 지나면 그만둔다 */
    fun signIn(type: String, id: String, key: String, extra: Map<String, String>, open: (String) -> Unit): String {
        cancelSignIn(); loggingIn = true
        val l = rc.Login(type, id, key, extra); login = l
        try {
            open(try { l.url.get(60, TimeUnit.SECONDS) } catch (e: java.util.concurrent.ExecutionException) { throw e.cause ?: e })
            return try { l.token.get(5, TimeUnit.MINUTES) } catch (e: java.util.concurrent.ExecutionException) { throw e.cause ?: e } catch (e: java.util.concurrent.TimeoutException) { throw IOException(w("5분 동안 로그인이 끝나지 않아 멈췄습니다", "Stopped: sign-in wasn't finished within 5 minutes")) }
        } finally { l.cancel(); login = null; loggingIn = false }
    }
    fun cancelSignIn() { login?.cancel() }
}
