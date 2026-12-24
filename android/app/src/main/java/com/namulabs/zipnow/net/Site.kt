package com.namulabs.zipnow.net

import com.namulabs.zipnow.core.w as t
import android.content.Context
import android.content.SharedPreferences
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.security.KeyStore
import java.security.MessageDigest
import java.util.Locale
import java.util.UUID
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

// ═══════════ 사이트 ═══════════
data class Site(
    val id: String = UUID.randomUUID().toString(),
    val name: String = "",
    val proto: String = "sftp",     // sftp · ftp · ftpes · ftps · dav · davs · smb · now
    val host: String = "",
    val port: Int = 0,
    val user: String = "",
    val passEnc: String = "",       // Android Keystore AES-GCM 으로 암호화 (base64)
    val path: String = "",          // 시작 폴더 (SMB 는 공유/하위 폴더)
    val keyFile: String = "",       // SFTP 개인 키 (앱 안 파일 이름)
    val readOnly: Boolean = false,  // 올리기 · 지우기 · 이름 바꾸기를 막음
) {
    val realPort get() = if (port > 0) port else defaultPort(proto)
    val password: String get() = Crypto.open(passEnc)
    fun title() = name.ifBlank { host }
    fun url() = if (proto == "smb") "\\\\" + host + (if (path.isNotBlank()) "\\" + path.trim('/', '\\').replace('/', '\\') else "")
                else "$proto://" + (if (user.isNotEmpty()) "$user@" else "") + host + (if (port > 0 && port != defaultPort(proto)) ":$port" else "") + (if (path.isNotBlank()) "/" + path.trimStart('/') else "")

    fun toJson() = JSONObject().put("id", id).put("name", name).put("proto", proto).put("host", host).put("port", port).put("user", user)
        .put("pass", passEnc).put("path", path).put("key", keyFile).put("ro", readOnly)

    companion object {
        val Protos = listOf("sftp", "now", "ftp", "ftpes", "ftps", "dav", "davs", "smb")
        fun defaultPort(p: String) = when (p) { "sftp" -> 22; "ftp", "ftpes" -> 21; "ftps" -> 990; "dav" -> 80; "davs" -> 443; "smb" -> 445; "now" -> 7980; else -> 0 }
        fun label(p: String) = when (p) {
            "sftp" -> "SFTP"; "ftp" -> "FTP"; "ftpes" -> t("FTPS (명시적)", "FTPS (explicit)"); "ftps" -> t("FTPS (암묵적)", "FTPS (implicit)")
            "dav" -> "WebDAV"; "davs" -> "WebDAV (HTTPS)"; "smb" -> t("SMB (Windows 공유)", "SMB (Windows share)"); "now" -> t("NOW 고속 연결", "NOW fast link"); else -> p
        }
        /** 목록처럼 좁은 곳에 쓰는 짧은 이름 */
        fun short(p: String) = if (p == "now") "NOW" else label(p)
        fun fromJson(o: JSONObject) = Site(
            id = o.optString("id").ifBlank { UUID.randomUUID().toString() }, name = o.optString("name"), proto = o.optString("proto", "sftp"),
            host = o.optString("host"), port = o.optInt("port"), user = o.optString("user"), passEnc = o.optString("pass"),
            path = o.optString("path"), keyFile = o.optString("key"), readOnly = o.optBoolean("ro"))
    }
}

/** 비밀번호 암호화: Android Keystore 안의 AES 키 (기기 밖으로 못 나감) */
object Crypto {
    private const val ALIAS = "zipnow_net"
    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val g = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        g.init(KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).setKeySize(256).build())
        return g.generateKey()
    }
    fun encrypt(s: String): String {
        if (s.isEmpty()) return ""
        val c = Cipher.getInstance("AES/GCM/NoPadding"); c.init(Cipher.ENCRYPT_MODE, key())
        return Base64.encodeToString(c.iv + c.doFinal(s.toByteArray()), Base64.NO_WRAP)
    }
    /** 시험에서는 바꿔 끼운다 */
    @Volatile var open: (String) -> String = ::decrypt
    fun decrypt(s: String): String {
        if (s.isEmpty()) return ""
        return try {
            val b = Base64.decode(s, Base64.NO_WRAP)
            val c = Cipher.getInstance("AES/GCM/NoPadding"); c.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, b, 0, 12))
            String(c.doFinal(b, 12, b.size - 12))
        } catch (_: Exception) { "" }
    }
}

// ═══════════ 저장한 서버 ═══════════
object Sites {
    private lateinit var p: SharedPreferences
    lateinit var app: Context
    val all = mutableStateListOf<Site>()

    fun init(ctx: Context) {
        app = ctx.applicationContext
        p = ctx.getSharedPreferences("net", Context.MODE_PRIVATE)
        all.clear()
        runCatching { JSONArray(p.getString("sites", "[]")).let { a -> for (i in 0 until a.length()) all += Site.fromJson(a.getJSONObject(i)) } }
    }
    fun save(s: Site) { val i = all.indexOfFirst { it.id == s.id }; if (i >= 0) all[i] = s else all += s; persist() }
    fun remove(s: Site) {
        all.removeAll { it.id == s.id }
        if (s.keyFile.isNotEmpty() && all.none { it.keyFile == s.keyFile }) keyDir().resolve(s.keyFile).delete()
        persist()
    }
    fun get(id: String) = all.firstOrNull { it.id == id }
    private fun persist() { p.edit().putString("sites", JSONArray().apply { all.forEach { put(it.toJson()) } }.toString()).apply() }
    fun keyDir() = app.noBackupFilesDir.resolve("keys").apply { mkdirs() }
    fun text(k: String) = p.getString(k, "") ?: ""
    fun put(k: String, v: String) = p.edit().putString(k, v).apply()
}

// ═══════════ 처음 본 서버 키 · 인증서 (known_hosts 와 같은 방식) ═══════════
object Trust {
    class Ask(val host: String, val fp: String, val old: String?) {
        internal val latch = CountDownLatch(1)
        @Volatile internal var ok = false
        fun answer(v: Boolean) { ok = v; latch.countDown() }
    }
    /** 화면에 띄울 확인 창 (UI 가 보고 answer()) */
    var pending by mutableStateOf<Ask?>(null)
    /** 앱 화면이 보이는 중인가 */
    @Volatile var visible = false
    /** 시험용: 물어보지 않고 정한다 */
    @Volatile var auto: ((String) -> Boolean)? = null

    private val prefs get() = Sites.app.getSharedPreferences("net_trust", Context.MODE_PRIVATE)
    fun key(proto: String, host: String, port: Int) = proto + "://" + host.lowercase() + ":" + port
    fun get(key: String): String? = prefs.getString(key, null)
    fun set(key: String, fp: String) { prefs.edit().putString(key, fp).apply() }
    fun all(): List<Pair<String, String>> = prefs.all.map { it.key to (it.value as? String ?: "") }.sortedBy { it.first }
    fun remove(key: String) { prefs.edit().remove(key).apply() }

    /** 작업 스레드에서 부름: 아는 지문이면 통과, 처음 · 바뀐 지문이면 사용자에게 물음 (최대 3분) */
    fun check(proto: String, host: String, port: Int, fp: String): Boolean {
        auto?.let { return it(fp) }
        val k = key(proto, host, port)
        if (get(k) == fp) return true
        synchronized(this) {
            val old = get(k)
            // 화면이 없을 때(다른 앱의 파일 고르기 등)는 물을 수 없다 → 믿지 않는다
            if (!visible) throw RemoteException(if (old == null) t("처음 잇는 서버입니다. PackRat 에서 한 번 열어 서버 키를 확인해 주세요", "New server. Open it once in PackRat to check its key") else t("서버 키가 바뀌었습니다. PackRat 에서 열어 확인해 주세요", "The server's key changed. Open it in PackRat to check"))
            if (old == fp) return true      // 기다리는 동안 다른 연결에서 받아들임
            val a = Ask("$host:$port", fp, old)
            pending = a
            val answered = a.latch.await(3, TimeUnit.MINUTES)
            if (pending === a) pending = null
            if (!answered || !a.ok) return false
        }
        set(k, fp)
        return true
    }

    /** "SHA256 AA:BB:…" — SNCNow 설정 화면과 같은 형식 */
    fun tlsFp(der: ByteArray) = "SHA256 " + MessageDigest.getInstance("SHA-256").digest(der).joinToString(":") { "%02X".format(it) }
    /** "ED25519 SHA256:base64" — OpenSSH · PC SNCNow 와 같은 형식 */
    fun sshFp(blob: ByteArray): String {
        val type = try {
            val n = (blob[0].toInt() and 0xff shl 24) or (blob[1].toInt() and 0xff shl 16) or (blob[2].toInt() and 0xff shl 8) or (blob[3].toInt() and 0xff)
            String(blob, 4, n, Charsets.US_ASCII)
        } catch (_: Exception) { "?" }
        val t = when { type == "ssh-rsa" -> "RSA"; type == "ssh-ed25519" -> "ED25519"; type.startsWith("ecdsa") -> "ECDSA"; else -> type }
        return t + " SHA256:" + java.util.Base64.getEncoder().encodeToString(MessageDigest.getInstance("SHA-256").digest(blob)).trimEnd('=')
    }
}
