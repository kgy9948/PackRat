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
import org.json.JSONArray
import org.json.JSONObject
import java.util.Locale

class App : Application() {
    override fun onCreate() {
        super.onCreate()
        Prefs.init(this)
        Labs.init(this)
        // 지난번에 남은 임시 파일 정리
        cacheDir.listFiles()?.filter { it.name.startsWith("zn-") }?.forEach { it.deleteRecursively() }
    }
}

/** 한국어 · English: 설정의 언어 (자동 = 폰 언어를 따름) */
fun t(ko: String, en: String) = if (isKo()) ko else en
fun isKo() = when (Prefs.lang) { "ko" -> true; "en" -> false; else -> Locale.getDefault().language == "ko" }

const val SITE = "https://kgy9948.github.io/ZipNow/"
const val GITHUB = "https://github.com/kgy9948/ZipNow"
const val MAIL = "kgy9948@naver.com"

/** 최근 압축 파일 (연 것 · 만든 것) */
data class Recent(val uri: Uri, val name: String, val time: Long, val created: Boolean)

object Prefs {
    private lateinit var p: SharedPreferences
    var theme by mutableStateOf("system")          // system · light · dark
    var format by mutableStateOf(Fmt.ZIP)          // 기본 압축 형식
    var level by mutableStateOf(1)                 // 0 빠르게 · 1 보통 · 2 작게
    var lang by mutableStateOf("auto")             // auto · ko · en
    /** 처음 설정을 봤는지 (열자마자 true — 중간에 나가도, 업데이트 뒤에도 다시 뜨지 않음) */
    var setupDone = false; private set
    val recents = mutableStateListOf<Recent>()

    fun init(ctx: Context) {
        p = ctx.getSharedPreferences("zipnow", Context.MODE_PRIVATE)
        theme = p.getString("theme", "system") ?: "system"
        format = Fmt.creatable.firstOrNull { it.name == p.getString("format", null) } ?: Fmt.ZIP
        level = p.getInt("level", 1).coerceIn(0, 2)
        lang = p.getString("lang", "auto") ?: "auto"
        Browser.sort = runCatching { Sort.valueOf(p.getString("browser.sort", "NAME")!!) }.getOrDefault(Sort.NAME)
        Browser.hidden = p.getBoolean("browser.hidden", false)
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
    fun saveFormat(v: Fmt) { format = v; p.edit().putString("format", v.name).apply() }
    fun saveLevel(v: Int) { level = v; p.edit().putInt("level", v).apply() }
    fun saveLang(v: String) { lang = v; p.edit().apply { if (v == "auto") remove("lang") else putString("lang", v) }.apply() }
    fun saveSort(v: Sort) { Browser.sort = v; p.edit().apply { if (v == Sort.NAME) remove("browser.sort") else putString("browser.sort", v.name) }.apply() }
    fun saveHidden(v: Boolean) { Browser.hidden = v; p.edit().apply { if (v) putBoolean("browser.hidden", true) else remove("browser.hidden") }.apply() }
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
