package com.namulabs.zipnow

import android.app.Application
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.namulabs.zipnow.core.Say
import org.json.JSONArray
import org.json.JSONObject
import java.util.Locale

class App : Application() {
    override fun onCreate() {
        super.onCreate()
        Log.init(this)
        Say.ko = ::isKo
        Prefs.init(this)
        Labs.init(this)
        com.namulabs.zipnow.net.Net.init(this)
        Places.init(this)
        Cmd.init(this)
        Clean.init(this)
        Updater.init(this)
        Storage.refresh(this)
        Queue.init(this)
        // 지난번에 남은 임시 파일 정리
        kotlin.concurrent.thread { cacheDir.listFiles()?.filter { it.name.startsWith("zn-") || it.name == "open" || it.name == "report" }?.forEach { it.deleteRecursively() } }
    }
}

/** 한국어 · English: 설정의 언어 (자동 = 폰 언어를 따름) */
fun t(ko: String, en: String) = if (isKo()) ko else en
fun isKo() = when (Prefs.lang) { "ko" -> true; "en" -> false; else -> Locale.getDefault().language == "ko" }

const val SITE = "https://kgy9948.github.io/ZipNow/"
const val GITHUB = "https://github.com/kgy9948/ZipNow"
const val MAIL = "kgy9948@naver.com"
const val X_URL = "https://x.com/daenamu_Labs"
const val DONATE = "https://kgy9948.github.io/#support"

/** 최근 압축 파일 (연 것 · 만든 것) */
data class Recent(val uri: Uri, val name: String, val time: Long, val created: Boolean)

object Prefs {
    private lateinit var p: SharedPreferences
    /** auto · simple-light · simple-dark · claude-light · claude-dark (1.8 까지의 system · light · dark 도 읽는다) */
    var theme by mutableStateOf("auto")
    /** 자동일 때 밝은 쪽 · 어두운 쪽 */
    var autoLight by mutableStateOf("simple-light"); private set
    var autoDark by mutableStateOf("simple-dark"); private set
    var format by mutableStateOf(Fmt.ZIP)          // 기본 압축 형식
    var level by mutableStateOf(1)                 // 0 빠르게 · 1 보통 · 2 작게
    var lang by mutableStateOf("auto")             // auto · ko · en
    /** 처음 설정을 봤는지 (열자마자 true — 중간에 나가도, 업데이트 뒤에도 다시 뜨지 않음) */
    var setupDone = false; private set
    val recents = mutableStateListOf<Recent>()

    fun init(ctx: Context) {
        p = ctx.getSharedPreferences("zipnow", Context.MODE_PRIVATE)
        theme = when (val v = p.getString("theme", "auto")) { null, "system" -> "auto"; "light" -> "simple-light"; "dark" -> "simple-dark"; else -> v }
        autoLight = p.getString("theme.light", "simple-light") ?: "simple-light"; autoDark = p.getString("theme.dark", "simple-dark") ?: "simple-dark"
        format = Fmt.creatable.firstOrNull { it.name == p.getString("format", null) } ?: Fmt.ZIP
        level = p.getInt("level", 1).coerceIn(0, 2)
        lang = p.getString("lang", "auto") ?: "auto"
        // 처음 설정이 생기기 전부터 쓰던 사람 (저장된 값이 있음) → 업데이트 뒤에 처음 설정을 띄우지 않음
        if (!p.contains("setup.done") && p.all.isNotEmpty()) p.edit().putBoolean("setup.done", true).apply()
        setupDone = p.getBoolean("setup.done", false)
        runCatching {
            val a = JSONArray(p.getString("recents", "[]"))
            for (i in 0 until a.length()) a.getJSONObject(i).let {
                recents += Recent(Uri.parse(it.getString("u")), it.getString("n"), it.getLong("t"), it.optBoolean("c"))
            }
        }
    }

    fun saveTheme(v: String) { theme = v; p.edit().putString("theme", v).apply() }
    fun saveAutoSide(dark: Boolean, v: String) { if (dark) autoDark = v else autoLight = v; p.edit().putString(if (dark) "theme.dark" else "theme.light", v).apply() }
    private fun palOf(id: String) = when (id) { "simple-light" -> SimpleLight; "claude-light" -> ClaudeLight; "claude-dark" -> ClaudeDark; else -> SimpleDark }
    @androidx.compose.runtime.Composable internal fun pal(): Pal = palOf(if (theme == "auto") (if (androidx.compose.foundation.isSystemInDarkTheme()) autoDark else autoLight) else theme)
    fun darkNow(ctx: Context) = if (theme == "auto") NowBoot.systemDark(ctx) else palOf(theme).dark
    fun saveFormat(v: Fmt) { format = v; p.edit().putString("format", v.name).apply() }
    fun saveLevel(v: Int) { level = v; p.edit().putInt("level", v).apply() }
    fun saveLang(v: String) { lang = v; p.edit().apply { if (v == "auto") remove("lang") else putString("lang", v) }.apply() }
    fun markSetupDone() { setupDone = true; p.edit().putBoolean("setup.done", true).apply() }

    fun addRecent(ctx: Context, uri: Uri, name: String, created: Boolean) {
        // 다음에도 열 수 있게 권한을 붙잡아 둔다 (고르기 화면에서 온 것만 가능)
        runCatching { ctx.contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION) }
        recents.removeAll { it.uri == uri }
        recents.add(0, Recent(uri, name, System.currentTimeMillis(), created))
        while (recents.size > 30) recents.removeAt(recents.size - 1)
        saveRecents()
    }

    fun removeRecent(r: Recent) { recents.remove(r); saveRecents() }
    fun clearRecents() { recents.clear(); saveRecents() }

    private fun saveRecents() {
        val a = JSONArray()
        recents.forEach { a.put(JSONObject().put("u", it.uri.toString()).put("n", it.name).put("t", it.time).put("c", it.created)) }
        p.edit().putString("recents", a.toString()).apply()
    }
}
