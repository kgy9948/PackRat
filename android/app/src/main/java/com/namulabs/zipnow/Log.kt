package com.namulabs.zipnow

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import androidx.core.content.FileProvider
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.Executors
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/** 앱 안에만 두는 짧은 기록 (버그 리포트 때 사용자가 직접 보낸다). 파일 이름 · 경로는 적을 때부터 가린다 */
object Log {
    private var f: File? = null
    private val ex = Executors.newSingleThreadExecutor { Thread(it, "log").apply { isDaemon = true } }
    fun init(ctx: Context) {
        f = File(ctx.filesDir, "log/zipnow.log").apply { parentFile?.mkdirs() }
        val old = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { th, e -> runCatching { write("앱이 멈춤 (${th.name}): " + e.stackTraceToString().take(4000)) }; old?.uncaughtException(th, e) }
    }
    fun i(s: String) { ex.execute { runCatching { write(s) } } }
    fun e(s: String, t: Throwable) = i("$s: ${t.javaClass.simpleName}: ${t.message}")
    @Synchronized private fun write(s: String) {
        val x = f ?: return
        if (x.length() > 256 * 1024) { x.copyTo(File(x.path + ".old"), overwrite = true); x.writeText("") }
        x.appendText(SimpleDateFormat("MM-dd HH:mm:ss.SSS", Locale.US).format(Date()) + " " + mask(s) + "\n")
    }

    /** 파일 이름 · 경로 · 메일 · 긴 번호를 가린다 */
    fun mask(s: String): String = s
        .replace(Regex("""[\w.+-]+@[\w-]+\.[\w.]+"""), "<메일>")
        .replace(Regex("""(content|file)://\S+"""), "<주소>")
        .replace(Regex("""/(storage|sdcard|data|mnt)/[^\n:]*"""), "<경로>")
        .replace(Regex("""[\p{L}\p{N} _()\[\].+-]+\.(\p{L}[\p{L}\p{N}]{1,4})(?=\s|$|:|—|,|')""")) { m -> if (m.value.contains("com.") || m.value.contains("java")) m.value else "<이름>." + m.groupValues[1] }
        .replace(Regex("""\d{7,}"""), "<번호>")

    fun device(ctx: Context) = "PackRat ${BuildConfig.VERSION_NAME} (${BuildConfig.VERSION_CODE}) · Android ${Build.VERSION.RELEASE} (${Build.VERSION.SDK_INT}) · ${Build.MANUFACTURER} ${Build.MODEL}\n" +
        "${ctx.resources.configuration.screenWidthDp}x${ctx.resources.configuration.screenHeightDp}dp · font ${ctx.resources.configuration.fontScale} · ${Locale.getDefault().toLanguageTag()} · allFiles=${Storage.allAccess} · vols=${Storage.vols.joinToString("/") { it.kind.name }}"

    /** 가린 기록 + 설정(값이 짧은 것만) ZIP → 메일 쓰기 화면 */
    fun report(ctx: Context, what: String) {
        val d = File(ctx.cacheDir, "report").apply { deleteRecursively(); mkdirs() }
        val zip = File(d, "PackRat-report-" + SimpleDateFormat("yyyyMMdd-HHmmss", Locale.US).format(Date()) + ".zip")
        val sum = "[PackRat ${BuildConfig.VERSION_NAME} Android]\n" + device(ctx) + "\n\n" + t("무엇을 하다가 · 어떤 문제가: ", "What happened: ") + mask(what.trim()).ifEmpty { "-" }
        ZipOutputStream(zip.outputStream()).use { z ->
            fun put(n: String, s: String) { z.putNextEntry(ZipEntry(n)); z.write(s.toByteArray()); z.closeEntry() }
            put("summary.txt", sum)
            listOf("zipnow.log.old", "zipnow.log").forEach { n -> File(f!!.parentFile, n).takeIf { it.exists() }?.let { put(n, it.readText()) } }
            put("settings.txt", ctx.getSharedPreferences("zipnow", Context.MODE_PRIVATE).all.filter { (k, v) -> !k.startsWith("saf.") && !k.startsWith("places.") && !k.startsWith("tabs") && k != "recents" && k != "undo" && v.toString().length < 60 }.toSortedMap().map { "${it.key}=${it.value}" }.joinToString("\n"))
        }
        val u = FileProvider.getUriForFile(ctx, ctx.packageName + ".files", zip)
        val i = Intent(Intent.ACTION_SEND).setType("application/zip").putExtra(Intent.EXTRA_EMAIL, arrayOf(MAIL)).putExtra(Intent.EXTRA_SUBJECT, "[ZipNow Android ${BuildConfig.VERSION_NAME}] " + t("버그 리포트", "Bug report"))
            .putExtra(Intent.EXTRA_TEXT, sum).putExtra(Intent.EXTRA_STREAM, u).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        i.selector = Intent(Intent.ACTION_SENDTO, Uri.parse("mailto:"))
        val ok = runCatching { ctx.startActivity(i) }.isSuccess
        if (!ok) { i.selector = null; ctx.startActivity(Intent.createChooser(i, null)) }
    }
}
