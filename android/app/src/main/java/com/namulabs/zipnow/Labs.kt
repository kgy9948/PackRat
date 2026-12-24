package com.namulabs.zipnow

import android.content.Context
import android.content.SharedPreferences
import android.content.pm.PackageManager
import android.provider.Settings
import androidx.compose.runtime.mutableStateMapOf
import org.json.JSONObject

/** 실험실: 모두 기본 꺼짐. 꺼져 있으면 앱 동작에 영향이 없다. 키는 lab.<이름> */
object Labs {
    class Lab(val id: String, val name: String, val desc: String, val system: Boolean = false)

    fun warning() = t("실험 기능은 불안정하거나 예고 없이 바뀌거나 빠질 수 있습니다. 문제가 생기면 끄세요.",
        "Experimental features may be unstable, change or disappear without notice. Turn them off if something goes wrong.")

    fun all() = listOf(
        Lab("keepScreen", t("작업 중 화면 켜 두기", "Keep the screen on while working"),
            t("압축 · 풀기가 진행되는 동안 PackRat 화면이 꺼지지 않게 합니다 (작업이 끝나면 원래대로).", "While a job runs, PackRat keeps the screen from turning off (back to normal when it ends).")),
        Lab("usbOpen", t("USB · SD 를 꽂으면 바로 열기", "Open USB · SD as soon as it's plugged in"),
            t("PackRat 이 열려 있을 때 USB 저장소나 SD 카드를 연결하면 파일 탐색기가 그 저장소를 바로 엽니다.", "When a USB drive or SD card is connected while PackRat is open, the file browser jumps straight to it.")),
        Lab("similar", t("비슷한 사진 찾기", "Find similar photos"),
            t("공간 정리에 '비슷한 사진' 이 생깁니다. 크기나 압축만 다른 사진도 묶어 보여 줍니다. 사진이 많으면 몇 분 걸리고, 다른 사진이 섞일 수 있습니다.", "Adds 'Similar photos' to Clean up. Groups pictures that differ only in size or compression. Takes minutes with many photos, and may group different ones.")),
        Lab("shell", t("Shizuku · 루트로 Android/data 보기", "Android/data through Shizuku or root"),
            t("폰에 Shizuku 가 켜져 있거나 루팅돼 있을 때, 다른 앱의 전용 폴더(Android/data · obb)를 봅니다. 켜면 설정 › 저장소 접근에 나옵니다. 잘못 지우면 그 앱의 데이터가 사라집니다.", "On phones with Shizuku or root, opens other apps' private folders (Android/data, obb). Shows up in Settings › Storage access. Deleting the wrong thing there loses that app's data.")),
        Lab("syncBoth", t("두 폴더를 양쪽으로 맞추기", "Two-way folder sync"),
            t("두 폴더 비교에 '양쪽을 서로' 가 생깁니다. 한쪽에만 있는 것은 서로 채우고, 다르면 새것을 보냅니다. 지난번 상태를 기억하지 않아서, 한쪽에서 지운 파일이 다시 생길 수 있습니다.", "Adds 'Both ways' to folder compare: fills in what's missing on each side and sends the newer version. It doesn't remember last time, so a file deleted on one side comes back.")),
        Lab("now", t("SyncPier 찾기 · NOW 연결", "Find SyncPier · NOW link"),
            t("서버를 더할 때 같은 네트워크의 SyncPier 를 찾아 보여 주고, SyncPier 의 NOW 고속 연결을 고를 수 있습니다.", "When adding a server, shows SyncPier devices on your network and offers SyncPier's fast NOW link.")),
        Lab("fastAnim", t("화면 전환 빠르게 (시스템 설정)", "Faster transitions (system setting)"),
            t("폰 전체의 애니메이션 배율 3개를 0.5배로 줄여 파일 탐색 · 화면 전환이 빨라집니다. 원래 값을 저장해 두고, 끄면 정확히 되돌립니다.",
              "Halves the phone's three animation scales so browsing and screen changes feel faster. The original values are saved and restored exactly when turned off."), system = true),
    )

    private lateinit var p: SharedPreferences
    private val state = mutableStateMapOf<String, Boolean>()

    fun init(ctx: Context) {
        p = ctx.getSharedPreferences("zipnow", Context.MODE_PRIVATE)
        all().forEach { state[it.id] = p.getBoolean("lab." + it.id, false) }
        // 백업이 남아 있는데 꺼져 있으면(앱이 도중에 죽은 경우 등) 켜진 것으로 보고 되돌릴 수 있게 둔다
        if (SysAnim.hasBackup(p)) state["fastAnim"] = true
    }

    fun on(id: String) = state[id] == true

    fun set(id: String, v: Boolean) {
        state[id] = v
        p.edit().apply { if (v) putBoolean("lab.$id", true) else remove("lab.$id") }.apply()
    }

    /** 실험실 › 모두 되돌리기: 모든 실험 기능을 끄고, 바꾼 시스템 값을 원래대로. 남은 문제 목록 (빈 목록 = 다 됨) */
    fun resetAll(ctx: Context): List<String> {
        val errs = ArrayList<String>()
        if (SysAnim.hasBackup(p)) SysAnim.restore(ctx, p)?.let { errs += it }
        all().forEach { set(it.id, false) }
        return errs
    }

    internal fun prefs() = p
}

/**
 * 시스템 튜닝: 애니메이션 배율 (Settings.Global).
 * WRITE_SECURE_SETTINGS 가 있어야 함 — 폰에서 줄 수 없고 PC 의 adb 로만:
 *   adb shell pm grant com.namulabs.zipnow android.permission.WRITE_SECURE_SETTINGS
 * 바꾸기 전 값을 lab.fastAnim.backup 에 JSON 으로 저장 (없던 값은 null), 끄면 그대로 되돌린다.
 */
object SysAnim {
    val KEYS = listOf(Settings.Global.WINDOW_ANIMATION_SCALE, Settings.Global.TRANSITION_ANIMATION_SCALE, Settings.Global.ANIMATOR_DURATION_SCALE)
    const val VALUE = "0.5"
    private const val BK = "lab.fastAnim.backup"
    const val GRANT = "adb shell pm grant com.namulabs.zipnow android.permission.WRITE_SECURE_SETTINGS"

    fun canWrite(ctx: Context) = ctx.checkSelfPermission(android.Manifest.permission.WRITE_SECURE_SETTINGS) == PackageManager.PERMISSION_GRANTED
    fun hasBackup(p: SharedPreferences) = p.contains(BK)
    fun current(ctx: Context) = KEYS.associateWith { Settings.Global.getString(ctx.contentResolver, it) }

    /** 켜기. 실패 = 오류 문장 */
    fun apply(ctx: Context, p: SharedPreferences = Labs.prefs()): String? {
        if (!canWrite(ctx)) return t("권한이 없습니다 (WRITE_SECURE_SETTINGS)", "Permission missing (WRITE_SECURE_SETTINGS)")
        // 이미 백업이 있으면 그것이 진짜 원래 값 — 덮어쓰지 않는다
        if (!hasBackup(p)) {
            val o = JSONObject()
            current(ctx).forEach { (k, v) -> o.put(k, v ?: JSONObject.NULL) }
            if (!p.edit().putString(BK, o.toString()).commit()) return t("원래 값을 저장하지 못했습니다", "Couldn't save the original values")
        }
        return try {
            KEYS.forEach { Settings.Global.putString(ctx.contentResolver, it, VALUE) }
            null
        } catch (e: Exception) { restore(ctx, p); errorText(e) }
    }

    /** 끄기: 저장해 둔 원래 값으로. 실패 = 오류 문장 (백업은 남겨 둠) */
    fun restore(ctx: Context, p: SharedPreferences = Labs.prefs()): String? {
        val raw = p.getString(BK, null) ?: return null
        if (!canWrite(ctx)) return t("권한이 없어 되돌리지 못했습니다. 개발자 옵션에서 애니메이션 배율 3개를 원래대로 돌리거나, adb 로 권한을 다시 주고 '모두 되돌리기'를 누르세요.",
            "No permission to restore. Reset the three animation scales in Developer options, or grant the permission again with adb and tap 'Undo all'.")
        return try {
            val o = JSONObject(raw)
            KEYS.forEach { k ->
                // 원래 비어 있던 값은 시스템 기본(1배)으로
                val v = if (!o.has(k) || o.isNull(k)) "1.0" else o.getString(k)
                Settings.Global.putString(ctx.contentResolver, k, v)
            }
            p.edit().remove(BK).commit()
            null
        } catch (e: Exception) { errorText(e) }
    }

    fun backupText(p: SharedPreferences = Labs.prefs()): String? = p.getString(BK, null)
}
