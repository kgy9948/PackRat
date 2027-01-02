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
import com.namulabs.theme.Look
import com.namulabs.theme.NowThemes
import com.namulabs.theme.ThemeIds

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
fun t(ko: String, en: String) = if (isKo()) ko else com.namulabs.zipnow.core.one(en)
fun isKo() = when (Prefs.lang) { "ko" -> true; "en" -> false; else -> Locale.getDefault().language == "ko" }

const val SITE = "https://kgy9948.github.io/PackRat/"
const val GITHUB = "https://github.com/kgy9948/PackRat"
const val MAIL = "kgy9948@naver.com"
const val X_URL = "https://x.com/daenamu_Labs"
const val DONATE = "https://kgy9948.github.io/#support"

/** 최근 압축 파일 (연 것 · 만든 것) */
data class Recent(val uri: Uri, val name: String, val time: Long, val created: Boolean)

object Prefs {
    private lateinit var p: SharedPreferences
    var format by mutableStateOf(Fmt.ZIP)          // 기본 압축 형식
    var preset by mutableStateOf(Preset.AUTO)     // 기본 세기
    var ownLevel by mutableStateOf(6)             // '직접 고름' 의 단계 1~9
    var lang by mutableStateOf("auto")             // auto · ko · en
    /** 처음 설정을 봤는지 (열자마자 true — 중간에 나가도, 업데이트 뒤에도 다시 뜨지 않음) */
    var setupDone = false; private set
    val recents = mutableStateListOf<Recent>()

    fun init(ctx: Context) {
        p = ctx.getSharedPreferences("zipnow", Context.MODE_PRIVATE)
        initTheme(ctx)
        format = Fmt.creatable.firstOrNull { it.name == p.getString("format", null) } ?: Fmt.ZIP
        // 1.12 까지의 수준(0 · 1 · 2)을 바꿔 둔 사람은 그대로 '직접 고름'
        val old = p.getInt("level", 1); ownLevel = p.getInt("level.own", intArrayOf(1, 6, 9)[old.coerceIn(0, 2)]); preset = Preset.entries.firstOrNull { it.name == p.getString("preset", null) } ?: if (old == 1) Preset.AUTO else Preset.OWN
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

    /** 테마는 Now 앱 공통 코드(com.namulabs.theme)가 맡는다. 예전 값(system · light · dark · simple-*)은 처음 한 번 옮겨 온다 */
    private fun initTheme(ctx: Context) {
        NowThemes.init(ctx, Look.simple(false, 0x1F5BD8, sub = 0x5F6472, marker = 0xD9E4FA, good = 0x2A8A3C, warn = 0x9A6500, danger = 0xC92A20),
            Look.simple(true, 0x6993EA, onAccent = 0x101114, sub = 0xA2A4B1, marker = 0x26365C, danger = 0xFF7A74), old = p.getString("theme", null)) { isKo() }
        for ((k, dark) in listOf("theme.light" to false, "theme.dark" to true)) p.getString(k, null)?.let { NowThemes.chooseSide(dark, ThemeIds.canon(it)); p.edit().remove(k).apply() }
    }
    fun saveFormat(v: Fmt) { format = v; p.edit().putString("format", v.name).apply() }
    fun savePreset(v: Preset) { preset = v; p.edit().putString("preset", v.name).apply() }
    fun saveLevel(v: Int) { ownLevel = v; p.edit().putInt("level.own", v).apply() }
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
