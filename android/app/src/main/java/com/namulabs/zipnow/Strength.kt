package com.namulabs.zipnow

import android.content.Context
import android.net.Uri
import android.os.BatteryManager
import android.os.PowerManager
import com.namulabs.zipnow.core.Look
import java.util.zip.Deflater

/** 압축 세기: 넉넉하게 · 자동 · 빡빡하게 · 직접 고름 */
enum class Preset { LOOSE, AUTO, TIGHT, OWN;
    val label get() = when (this) { LOOSE -> t("넉넉하게", "Loose"); AUTO -> t("자동", "Auto"); TIGHT -> t("빡빡하게", "Tight"); OWN -> t("직접 고름", "Custom") }
    val say get() = when (this) { LOOSE -> t("빨리 끝나고 파일은 조금 큼", "Quick, slightly larger file"); AUTO -> t("내용과 이 폰을 보고 알맞게", "Picks what suits the contents and this phone"); TIGHT -> t("가장 작게. 오래 걸리고 메모리를 더 씀", "Smallest. Slower, uses more memory"); OWN -> t("단계를 직접 고름", "Choose the level yourself") }
}

/** level 1~9 = deflate · bzip2, xz = LZMA 단계, mix = ZIP 에서 파일마다 알맞게, tight = 이름만 보고 저장하지 않음 */
class Plan(val kind: Preset, val level: Int, val xz: Int, val threads: Int, val mix: Boolean = false, val tight: Boolean = false, val why: String = "")

object Presets {
    val THREE = listOf(Preset.LOOSE, Preset.AUTO, Preset.TIGHT)
    private val cores get() = Runtime.getRuntime().availableProcessors().coerceIn(1, 8)
    /** LZMA 단계마다 드는 메모리(MB): 앱이 쓸 수 있는 메모리의 반을 넘지 않는 가장 센 단계로 */
    private val NEED = intArrayOf(3, 10, 17, 32, 48, 94, 94, 186, 370, 674)
    fun fit(want: Int): Int { val r = Runtime.getRuntime(); val room = (r.maxMemory() - (r.totalMemory() - r.freeMemory())) / 2 shr 20; var l = want.coerceIn(0, 9); while (l > 1 && NEED[l] > room) l--; return l }
    fun of(k: Preset, level: Int = 6): Plan = when (k) {
        Preset.LOOSE -> Plan(k, 1, 1, (cores / 2).coerceAtLeast(1)); Preset.AUTO -> Plan(k, 6, fit(4), cores, mix = true); Preset.TIGHT -> Plan(k, 9, fit(8), cores, tight = true); Preset.OWN -> Plan(k, level.coerceIn(1, 9), fit(level), cores)
    }
    /** 예전 수준(0 빠르게 · 1 보통 · 2 작게) */
    fun old(level: Int) = when (level) { 0 -> Plan(Preset.OWN, 1, 1, cores); 2 -> Plan(Preset.OWN, 9, fit(6), cores); else -> Plan(Preset.OWN, 6, fit(4), cores) }

    private val TEXT = setOf("txt", "md", "log", "csv", "tsv", "json", "xml", "html", "htm", "css", "js", "ts", "cs", "c", "h", "cpp", "java", "kt", "py", "rs", "go", "php", "sh", "sql", "yml", "yaml", "ini", "toml", "svg", "srt", "smi", "vtt", "rtf", "eml")
    fun isText(path: String) = path.substringAfterLast('/').substringAfterLast('.', "").lowercase() in TEXT
    /** ZIP 안의 이 파일을 몇 단계로 (0 = 저장만) */
    fun each(p: Plan, path: String): Int = if (isStored(path) && !(p.tight && loose(path))) 0 else if (!p.mix) p.level else if (isText(path)) p.level.let { if (it >= 6) 9 else it } else p.level
    /** 이름으로는 압축된 것이지만 조금 더 줄기도 하는 것 */
    private fun loose(path: String) = path.substringAfterLast('.', "").lowercase() in setOf("png", "docx", "xlsx", "pptx", "hwpx", "odt", "ods", "odp", "epub", "apk", "jar", "aac", "avi")

    /** 자동: 큰 파일 24개까지 32 KB 씩 눌러 보고, 코어 · 메모리 · 배터리를 보고 고름 */
    internal fun auto(ctx: Context, fmt: Fmt, srcs: List<Src>, p: Prog?): Plan {
        val files = srcs.filter { !it.dir }; val sum = Look.total(files.map { it.size }); var packed = 0L; var seen = 0L; var made = 0.0; val b = ByteArray(32 * 1024); val z = ByteArray(40 * 1024)
        for (s in files.sortedByDescending { it.size }.take(24)) {
            p?.check(); val w = s.size.coerceAtLeast(1); if (isStored(s.path)) { packed += w; seen += w; made += w; continue }
            val n = runCatching { ctx.contentResolver.openInputStream(s.uri!!)!!.use { i -> var r = 0; while (r < b.size) { val k = i.read(b, r, b.size - r); if (k <= 0) break; r += k }; r } }.getOrDefault(0); if (n <= 0) continue
            val d = Deflater(1, true); d.setInput(b, 0, n); d.finish(); var o = 0; while (!d.finished()) { val k = d.deflate(z); if (k == 0) break; o += k }; d.end(); val q = o / n.toDouble(); seen += w; made += w * minOf(1.0, q); if (q > .96) packed += w
        }
        val share = if (seen > 0) packed / seen.toDouble() else 0.0; val ratio = if (seen > 0) made / seen else 1.0; val zip = fmt == Fmt.ZIP; var lv = 6; var x = 4; val why = ArrayList<String>()
        if (share > .8) { if (!zip) { lv = 1; x = 1 }; why += if (zip) t("대부분 이미 압축된 것이라 저장만", "mostly compressed already, so just stored") else t("대부분 이미 압축된 것이라 빠르게", "mostly compressed already, so quickly") }
        else if (share > .25) why += if (zip) t("사진 · 동영상은 저장만, 글은 세게", "photos and videos just stored, text strongly") else t("섞여 있어 보통으로", "mixed contents, so normally")
        else if (ratio < .5) { if (!zip && sum < 200L shl 20) x = 6; why += if (zip) t("글이 많아 세게", "lots of text, so strongly") else t("잘 줄어드는 내용이라 세게", "shrinks well, so strongly") } else why += t("보통으로", "normally")
        // 폰은 늘 배터리로 쓰므로, 얼마 남지 않았거나 절전 중일 때만 가볍게
        val bm = ctx.getSystemService(Context.BATTERY_SERVICE) as? BatteryManager; val low = bm != null && !bm.isCharging && bm.getIntProperty(BatteryManager.BATTERY_PROPERTY_CAPACITY) in 1..25 || (ctx.getSystemService(Context.POWER_SERVICE) as? PowerManager)?.isPowerSaveMode == true
        if (low) { lv = minOf(lv, 4); x = minOf(x, 2); why += t("배터리가 적어 가볍게", "battery is low, so lightly") }; val f = fit(x); if (!zip && f < x) why += t("남은 메모리에 맞춰", "to fit the free memory"); return Plan(Preset.AUTO, lv, f, if (low) (cores / 2).coerceAtLeast(1) else cores, mix = true, why = why.joinToString(" · "))
    }

    class Est(val kind: Preset, val size: Long, val seconds: Double, val why: String)
    fun span(s: Double) = if (s < 1) t("1초 안팎", "about a second") else if (s < 90) t("약 ${s.toInt() + 1}초", "about ${s.toInt() + 1} s") else t("약 ${(s / 60).toInt() + 1}분", "about ${(s / 60).toInt() + 1} min")
    /** 시작하기 전에: 고르게 뽑은 조각(많아야 4 MB)을 세 가지로 정말 압축해 보고 어림 */
    suspend fun three(ctx: Context, picks: List<Pick>, fmt: Fmt, p: Prog, got: (Est, Long, Boolean) -> Unit) {
        val tmp = java.io.File(ctx.cacheDir, "zn-three-" + System.nanoTime()); val src = java.io.File(tmp, "s").apply { mkdirs() }
        try {
            val files = gather(ctx, picks, p).filter { !it.dir }; val sum = Look.total(files.map { it.size }); if (sum <= 0) return; val took = sampleTo(ctx, files, src, 128 * 1024L, 32, p); if (took <= 0) return; val times = sum / took.toDouble()
            for (k in THREE) { p.check(); val o = java.io.File(tmp, "g." + fmt.ext); val plan = if (k == Preset.AUTO) auto(ctx, fmt, files, p) else of(k); val t0 = System.nanoTime(); compress(ctx, listOf(Pick(Uri.fromFile(src), "s", true, -1)), fmt, plan, null, Uri.fromFile(o), fmt.label, p); got(Est(k, (o.length() * times).toLong(), (System.nanoTime() - t0) / 1e9 * times, plan.why), sum, took >= sum); o.delete() }
        } finally { tmp.deleteRecursively() }
    }
}
