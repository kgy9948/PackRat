package com.namulabs.zipnow

import android.content.Context
import android.net.Uri
import androidx.compose.foundation.layout.*
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import java.util.Random

/** 성능 테스트: 지어낸 자료를 형식 · 세기마다 정말로 압축하고 다시 읽어 잼. 임시 자료는 앱의 캐시에 두고 끝나면 지움 */
object BenchUi {
    class Row_(val fmt: Fmt, val kind: Preset, val pack: Double, val unpack: Double, val percent: Double)
    var open by mutableStateOf(false); val rows = mutableStateListOf<Row_>(); private var note by mutableStateOf("")

    /** 지어낸 1 MB: 0 글 · 1 소스 · 2 표 · 3 프로그램 같은 것 · 4 줄지 않는 것 */
    internal fun made(kind: Int, seed: Int): ByteArray {
        val r = Random(seed * 31L + kind); val b = ByteArray(1 shl 20); if (kind == 4) { r.nextBytes(b); return b }
        if (kind == 3) { var i = 0; while (i < b.size) { val op = r.nextInt(100); val n = if (op < 30) 3 else if (op < 45) 5 else 2; for (k in 0 until n) if (i < b.size) b[i++] = (if (op < 30) intArrayOf(0x8B, 0x40 + r.nextInt(8) * 8, r.nextInt(24) * 4)[k] else if (op < 60) 0 else if (op < 75) intArrayOf(0x48, 0x80 + r.nextInt(16))[k] else r.nextInt(256)).toByte() }; return b }
        val w = Random(77); val sy = "ka lo mi re su ta no vi er an in or es de li co po ra te ing ment tion ly the and for".split(' '); val words = Array(1800) { (0..w.nextInt(3)).joinToString("") { sy[w.nextInt(sy.size)] } }; fun x(): String { val d = r.nextDouble(); return words[(d * d * d * words.size).toInt()] }; val s = StringBuilder(b.size + 400); var line = 0
        while (s.length < b.size) { line++; when (kind) { 0 -> s.append(x()).append(if (r.nextInt(9) == 0) ".\n" else " "); 1 -> s.append("    ".repeat(r.nextInt(4))).append(if (r.nextInt(2) == 0) "val ${x()} = ${x()}(${x()}, ${r.nextInt(100)})" else "if (${x()} == null) return ${x()}.${x()}").append('\n'); else -> s.append("$line,2026-${1 + r.nextInt(12)}-${1 + r.nextInt(28)},${x()},${r.nextInt(100000) / 100.0},${if (r.nextInt(3) == 0) "ok" else "wait"}\n") } }; return s.substring(0, b.size).toByteArray()
    }
    private val ORDER = intArrayOf(0, 1, 4, 3, 2, 1, 4, 0, 3, 4)
    internal suspend fun run(ctx: Context, long: Boolean, p: Prog, got: suspend (Row_) -> Unit) {
        val dir = File(ctx.cacheDir, "zn-bench-" + System.nanoTime()); val src = File(dir, "s").apply { mkdirs() }; val fm = if (long) listOf(Fmt.ZIP, Fmt.SEVENZ, Fmt.TGZ, Fmt.TXZ) else listOf(Fmt.ZIP, Fmt.SEVENZ, Fmt.TGZ); val slot = (if (long) 52.0 else 12.0) / (fm.size * 3)
        try {
            p.phase = t("자료를 만드는 중", "Making data"); var ready = 0; fun need(n: Int) { while (ready < n) { p.check(); File(src, "$ready.bin").writeBytes(made(ORDER[ready % 10], ready % 40)); ready++ } }; val base = if (long) 5 else 3; need(base); p.total = fm.size * 3L; var k = 0
            for (f in fm) for (kind in Presets.THREE) {
                p.phase = f.label + " · " + kind.label; p.bytes.set(k.toLong())
                suspend fun once(mb: Int): Row_ { val q = Prog(p); val picks = (0 until mb).map { File(src, "$it.bin") }.map { Pick(Uri.fromFile(it), it.name, false, it.length()) }; val o = File(dir, "x." + f.ext); var t0 = System.nanoTime(); compress(ctx, picks, f, Presets.of(kind), null, Uri.fromFile(o), f.label, q); val a = (System.nanoTime() - t0) / 1e9; val size = o.length(); val i = list(ctx, Uri.fromFile(o), null, q); q.bytes.set(0); q.countOut = true; t0 = System.nanoTime(); read(ctx, i, null, { true }, q) { _, pump -> pump(NullOut) }; val u = (System.nanoTime() - t0) / 1e9; o.delete(); return Row_(f, kind, mb / a.coerceAtLeast(.001), mb / u.coerceAtLeast(.001), size * 100.0 / (mb.toLong() shl 20)) }
                val first = once(base); val more = (first.pack * slot * .7).toInt().coerceAtMost(if (long) 96 else 32); val r = if (more > base + 1) { need(more); once(more).let { Row_(f, kind, it.pack, it.unpack, first.percent) } } else first; got(r); k++
            }
        } finally { dir.deleteRecursively() }
    }
    private fun start(ctx: Context, long: Boolean) { open = false; rows.clear(); Work.start(ctx, t("성능 테스트", "Speed test")) { p -> withContext(Dispatchers.Main) { Work.pausable = true }; val t0 = System.nanoTime(); run(ctx, long, p) { withContext(Dispatchers.Main) { rows += it } }; note = t("${((System.nanoTime() - t0) / 1e9).toInt()}초 걸렸습니다. 임시 자료는 지웠습니다.", "Took ${((System.nanoTime() - t0) / 1e9).toInt()} s. The temporary data has been deleted."); Outcome(true, "", then = { open = true }) } }
    internal fun demo() { rows.clear(); val v = doubleArrayOf(95.0, 210.0, 41.2, 48.0, 205.0, 38.9, 21.0, 200.0, 38.4, 14.0, 60.0, 37.5, 5.1, 66.0, 34.0, 2.2, 64.0, 32.9); var i = 0; for (f in listOf(Fmt.ZIP, Fmt.SEVENZ)) for (k in Presets.THREE) { rows += Row_(f, k, v[i], v[i + 1], v[i + 2]); i += 3 } }
    private fun r1(v: Double) = if (v < 10) "%.1f".format(v) else v.toInt().toString()
    fun table() = t("PackRat 성능 테스트", "PackRat speed test") + " · " + android.os.Build.MODEL + "\n" + rows.joinToString("\n") { "${it.fmt.label} ${it.kind.label}: ${t("압축", "pack")} ${r1(it.pack)} MB/s · ${t("풀기", "unpack")} ${r1(it.unpack)} MB/s · ${"%.1f".format(it.percent)}%" } + "\n" + best()
    private fun best(): String { if (rows.isEmpty()) return ""; val n = { x: Row_ -> x.fmt.label + " " + x.kind.label }; return t("빨리: ", "Fastest: ") + n(rows.maxBy { it.pack }) + " · " + t("고르게: ", "Balanced: ") + n(rows.minBy { Math.log(it.percent.coerceAtLeast(.01)) * 6.6 - Math.log(it.pack.coerceAtLeast(.1)) }) + " · " + t("가장 작게: ", "Smallest: ") + n(rows.minBy { it.percent }) }

    @Composable fun Sheets(act: MainActivity) {
        if (!open) return; val ctx = LocalContext.current; val p = LocalPal.current; var long by remember { mutableStateOf(false) }
        Sheet(onDismiss = { open = false }) {
            SheetTitle(t("성능 테스트", "Speed test")); Hint(t("지어낸 자료(글 · 소스 · 표 50%, 프로그램 20%, 줄지 않는 것 30%)를 형식과 세기마다 압축하고 다시 읽어 잽니다. 뜨겁거나 다른 앱이 바쁘면 느리게 나옵니다.", "Packs and reads back made-up data (text, source, tables 50%, programs 20%, incompressible 30%) with each format and strength. A hot or busy phone gives slower results."))
            Chips(listOf("s" to t("짧게 (15초쯤)", "Short (about 15 s)"), "l" to t("꼼꼼히 (1분쯤)", "Thorough (about 1 min)")), if (long) "l" else "s") { long = it == "l" }
            if (rows.isNotEmpty()) SheetBody {
                Column(Modifier.fillMaxWidth()) { @Composable fun cells(l: List<String>, head: Boolean) { Row(Modifier.fillMaxWidth()) { l.forEachIndexed { i, s -> Text(s, Modifier.weight(floatArrayOf(1f, 1.3f, 1.45f, 1.45f, 1.1f)[i]).padding(vertical = 3.dp), color = if (head) p.sub else p.text, fontSize = 13.sp, textAlign = if (i < 2) TextAlign.Start else TextAlign.End, fontWeight = if (head) FontWeight.SemiBold else null) } } }
                    cells(listOf(t("형식", "Format"), t("세기", "Strength"), t("압축", "Pack"), t("풀기", "Unpack"), t("크기", "Size")), true); rows.forEach { cells(listOf(it.fmt.label, it.kind.label, r1(it.pack) + " MB/s", r1(it.unpack) + " MB/s", "%.1f%%".format(it.percent)), false) } }
                Text(best(), color = p.text, fontSize = 13.sp); if (note.isNotEmpty()) Hint(note)
            }
            SheetButtons { QuietButton(t("닫기", "Close")) { open = false }; if (rows.isNotEmpty()) SubButton(t("표 복사", "Copy table")) { (ctx.getSystemService(Context.CLIPBOARD_SERVICE) as android.content.ClipboardManager).setPrimaryClip(android.content.ClipData.newPlainText("PackRat", table())) }; MainButton(t("시작", "Start"), enabled = !Work.running) { act.askNotif(); start(ctx, long) } }
        }
    }
}
