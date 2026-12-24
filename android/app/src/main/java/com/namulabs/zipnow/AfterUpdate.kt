// 업데이트한 뒤 다시 켜기 (모든 Now 앱 공용 · 원본: NowKit/Android/AfterUpdate.kt, 쓰는 법은 옆의 README.md)
// 앱을 스스로 업데이트하면 Android 가 앱을 끄므로, 새 판이 깔린 뒤 앞에 있던 앱은 다시 열고 Android 가 막으면 알림의 '열기'로 돌아오게 한다.
package com.namulabs.zipnow

import android.app.Activity
import android.app.Application
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.ContextWrapper
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import java.util.Locale

object AfterUpdate {
    private const val NOTE = 7301
    /** 앱의 언어 설정이 따로 있으면 바꿔 끼움 */
    var korean: () -> Boolean = { Locale.getDefault().language == "ko" }
    fun t(ko: String, en: String) = if (korean()) ko else en
    private fun prefs(c: Context) = c.getSharedPreferences("after_update", Context.MODE_PRIVATE)

    /** 설정 '업데이트한 뒤 다시 켜기' (기본 켜짐) */
    fun on(c: Context) = prefs(c).getBoolean("on", true)
    fun setOn(c: Context, v: Boolean) = prefs(c).edit().putBoolean("on", v).apply()

    /** 이 앱의 새 APK 를 설치 화면이나 설치 세션에 넘기기 바로 전에 부름 */
    fun mark(c: Context) { prefs(c).edit().putLong("at", System.currentTimeMillis()).putInt("from", code(c)).putBoolean("ko", korean()).commit() }
    /** 업데이트 단추를 눌렀을 때: Android 13 부터는 알림 허용을 한 번만 물음 (거절해도 업데이트는 그대로) */
    fun ask(c: Context) {
        if (Build.VERSION.SDK_INT < 33 || !on(c) || prefs(c).getBoolean("asked", false) || c.checkSelfPermission("android.permission.POST_NOTIFICATIONS") == PackageManager.PERMISSION_GRANTED) return
        var a: Context? = c; while (a is ContextWrapper && a !is Activity) a = a.baseContext
        (a as? Activity)?.let { prefs(c).edit().putBoolean("asked", true).apply(); runCatching { it.requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), NOTE) } }
    }
    @Suppress("DEPRECATION") private fun code(c: Context) = runCatching { c.packageManager.getPackageInfo(c.packageName, 0).versionCode }.getOrDefault(0)

    /** 새 판이 깔린 직후 한 번 (UpdatedReceiver). 우리가 시작한 업데이트일 때만: 런처나 스토어가 한 것은 그쪽이 알려 줌 */
    internal fun replaced(c: Context, end: () -> Unit) {
        val p = prefs(c); val at = p.getLong("at", 0); val from = p.getInt("from", 0); p.edit().remove("at").remove("from").commit()
        val ko = p.getBoolean("ko", korean()); korean = { ko }   // 새 판이 화면 없이 켜졌을 때도 앱에서 고른 언어로
        if (!on(c) || System.currentTimeMillis() - at !in 0..30 * 60_000L || from == code(c)) return end()
        val open = c.packageManager.getLaunchIntentForPackage(c.packageName)?.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK) ?: return end()
        // 막히면 오류 없이 아무 일도 없으므로, 화면이 실제로 떴는지 보고 안 떴으면 알림
        var shown = false; val app = c.applicationContext as Application
        val watch = object : Application.ActivityLifecycleCallbacks {
            override fun onActivityCreated(a: Activity, s: Bundle?) { shown = true }
            override fun onActivityStarted(a: Activity) {}
            override fun onActivityResumed(a: Activity) {}
            override fun onActivityPaused(a: Activity) {}
            override fun onActivityStopped(a: Activity) {}
            override fun onActivitySaveInstanceState(a: Activity, s: Bundle) {}
            override fun onActivityDestroyed(a: Activity) {}
        }
        app.registerActivityLifecycleCallbacks(watch); runCatching { c.startActivity(open) }
        Handler(Looper.getMainLooper()).postDelayed({ app.unregisterActivityLifecycleCallbacks(watch); if (!shown) note(c, open); end() }, 2500)
    }

    /** '업데이트했습니다 · 열기' 알림 (알림이 허용되지 않았으면 조용히 넘어감) */
    private fun note(c: Context, open: Intent) {
        val n = c.getSystemService(NotificationManager::class.java) ?: return; if (!n.areNotificationsEnabled()) return
        n.createNotificationChannel(NotificationChannel("after_update", t("업데이트", "Updates"), NotificationManager.IMPORTANCE_DEFAULT).apply { setSound(null, null) })
        val go = PendingIntent.getActivity(c, NOTE, open, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val name = c.applicationInfo.loadLabel(c.packageManager)
        runCatching { n.notify(NOTE, Notification.Builder(c, "after_update").setSmallIcon(android.R.drawable.stat_sys_download_done).setContentTitle(t("$name 업데이트했습니다", "$name is updated")).setContentText(t("눌러서 다시 열기", "Tap to open it again")).setContentIntent(go).addAction(Notification.Action.Builder(null, t("열기", "Open"), go).build()).setAutoCancel(true).build()) }
    }
    /** 앱이 열리면 남은 알림을 거둠 (첫 화면의 onCreate) */
    fun seen(c: Context) { c.getSystemService(NotificationManager::class.java)?.cancel(NOTE) }
}

class UpdatedReceiver : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent) {
        if (i.action != Intent.ACTION_MY_PACKAGE_REPLACED) return
        val r = goAsync(); AfterUpdate.replaced(c) { r.finish() }
    }
}
