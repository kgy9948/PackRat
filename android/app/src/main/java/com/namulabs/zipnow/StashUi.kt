// 나눠 두기 · 조각 모으기 · 조심할 것 · 메모 · 미리 재 보기 (1.12.0). 조각의 모양은 core/Stash.kt
package com.namulabs.zipnow

import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.*
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.namulabs.zipnow.core.Ctl
import com.namulabs.zipnow.core.LocalFs
import com.namulabs.zipnow.core.Piece
import com.namulabs.zipnow.core.Stash
import com.namulabs.zipnow.core.VPath
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.File
import java.io.IOException

object StashUi {
    class Job(val uri: Uri, val name: String, val size: Long, val here: VPath?)
    class Found(val list: List<Pair<Uri, Piece>>, val here: VPath?) { val z get() = list[0].second }
    var split by mutableStateOf<Job?>(null)
    var found by mutableStateOf<Found?>(null)
    private var noteOf by mutableStateOf<Pair<ArchiveInfo, VPath>?>(null)

    /** 새 파일을 만드는 곳: 고른 폴더(SAF) · 지금 폴더 */
    private fun maker(ctx: Context, tree: Uri): (String) -> Uri = { n -> DocumentsContract.createDocument(ctx.contentResolver, DocumentsContract.buildDocumentUriUsingTree(tree, DocumentsContract.getTreeDocumentId(tree)), "application/octet-stream", n) ?: throw IOException(t("만들 수 없음: ", "Can't create: ") + n) }
    private fun drop(ctx: Context, u: Uri) { runCatching { if (u.scheme == "file") File(u.path!!).delete() else DocumentsContract.deleteDocument(ctx.contentResolver, u) } }
    private fun out(ctx: Context, u: Uri) = BufferedOutputStream(ctx.contentResolver.openOutputStream(u, "w") ?: throw IOException(t("쓸 수 없음", "Can't write")), 1 shl 17)

    private fun start(ctx: Context, j: Job, all: Int, lost: Int, make: (String) -> Uri) = Work.start(ctx, t("나누는 중", "Splitting") + " · " + j.name) { p ->
        val made = ArrayList<Uri>(); var good = false; val open = { BufferedInputStream(ctx.contentResolver.openInputStream(j.uri) ?: throw IOException(j.name), 1 shl 17) }
        try {
            val time = (if (j.uri.scheme == "file") File(j.uri.path!!).lastModified() else System.currentTimeMillis()) / 1000
            p.total = if (j.size > 0) j.size * 2 else -1; p.phase = t("읽는 중", "Reading"); val ps = Stash.plan(open, j.name, time, all - lost, lost) { p.add(it) }
            p.phase = t("나누는 중", "Splitting"); for (x in ps) made += make(Stash.nameOf(j.name, x.index, all)); val outs = ArrayList<BufferedOutputStream>()
            try { for (u in made) outs += out(ctx, u); Stash.split(open, ps, outs) { p.add(it) }; outs.forEach { it.close() } } finally { outs.forEach { runCatching { it.close() } } }
            // 모두 다시 읽어 확인: 하나라도 틀리면 모두 지운다
            p.phase = t("다시 읽어 확인하는 중", "Reading back"); p.bytes.set(0); p.total = ps.sumOf { it.stripes * it.block }
            for ((i, u) in made.withIndex()) openSeek(ctx, u, null).use { s -> val q = Stash.read(s.ch); if (q == null || q.id != ps[i].id || Stash.damaged(q, s.ch) { p.add(it) } > 0) throw IOException(t("만든 조각을 다시 읽어 보니 달라서 모두 지웠습니다", "A piece read back differently, so all new pieces were removed")) }
            good = true; Cmd.tick++
            Outcome(true, t("조각 ${all}개를 만들었습니다", "Made $all pieces"), t("모두 다시 읽어 확인했습니다. 아무거나 ${all - lost}개만 있으면 되살립니다.\n\n서로 다른 곳(SD 카드 · PC · 클라우드)에 옮겨 두세요. 조각은 암호가 아닙니다.", "All were read back and checked. Any ${all - lost} of them restore the file.\n\nMove them to different places (SD card, PC, cloud). Pieces are not encrypted."))
        } finally { if (!good) made.forEach { drop(ctx, it) } }
    }

    /** 고른 조각을 읽음. 진짜 폴더에 있으면 형제 조각도 */
    fun find(ctx: Context, uris: List<Uri>, more: List<Pair<Uri, Piece>> = emptyList()) = Work.start(ctx, t("조각 찾는 중", "Looking for pieces")) { p ->
        val all = LinkedHashSet(uris); uris.filter { it.scheme == "file" }.mapNotNull { File(it.path!!).parentFile }.distinct().forEach { d -> d.listFiles { f -> f.name.endsWith(Stash.EXT, true) }.orEmpty().sortedBy { it.name }.forEach { all += Uri.fromFile(it) } }
        val l = ArrayList(more); for (u in all) { p.check(); val x = runCatching { openSeek(ctx, u, null).use { Stash.read(it.ch) } }.getOrNull() ?: continue; if ((l.isEmpty() || l[0].second.id == x.id) && l.none { it.second.index == x.index }) l += u to x }
        if (l.isEmpty()) Outcome(false, t("조각이 아닙니다", "Not a piece"), t("PackRat 조각(.stash)이 아니거나 머리가 상한 파일입니다.", "This is not a PackRat piece (.stash), or its header is damaged."))
        else { val at = l[0].first.takeIf { it.scheme == "file" }?.path?.let { VPath(LocalFs, it).parent }; Outcome(true, "", then = { found = Found(l.sortedBy { it.second.index }, at) }) }
    }

    private fun join(ctx: Context, f: Found, make: (String) -> Uri) = Work.start(ctx, t("되살리는 중", "Restoring") + " · " + f.z.name) { p ->
        val seeks = ArrayList<Seek>(); var to: Uri? = null; var good = false
        try {
            p.total = f.z.size; val l = f.list.mapNotNull { (u, x) -> runCatching { openSeek(ctx, u, null) }.getOrNull()?.let { seeks += it; x to it.ch } }; if (l.isEmpty()) throw IOException(t("조각을 읽을 수 없습니다", "The pieces can't be read"))
            to = make(cleanPath(f.z.name)?.substringAfterLast('/') ?: "file"); val n = out(ctx, to).use { o -> Stash.join(l, o) { p.add(it) } }; if (to.scheme == "file") File(to.path!!).setLastModified(f.z.time * 1000); good = true; Cmd.tick++; val u = to
            Outcome(true, t("되살렸습니다", "Restored"), f.z.name + "\n" + t("원본과 똑같은지 SHA-256 으로 확인했습니다.", "Checked with SHA-256: identical to the original.") + if (n > 0) t("\n상한 곳 ${n}군데를 다른 조각으로 고쳤습니다.", "\nRepaired $n damaged spots with the other pieces.") else "", action = t("열어 보기", "Open"), onAction = { openArchive(ctx, u) })
        } finally { seeks.forEach { it.close() }; if (!good) to?.let { drop(ctx, it) } }
    }

    @Composable fun HomeRow(act: MainActivity) {
        val ctx = LocalContext.current; val one = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { u -> if (u != null) { val (n, s) = displayName(ctx, u); split = Job(u, n, s, null) } }
        val many = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { l -> if (l.isNotEmpty()) { act.askNotif(); find(ctx, l) } }
        Box2(pad = 14.dp) {
            SectionTitle(t("나눠 두기", "Stash in pieces")); Hint(t("파일을 조각으로 나눠 여러 곳에 둡니다. 몇 개를 잃어도 되살립니다.", "Splits a file into pieces for several places. It comes back even if some are lost."))
            FlowRow(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { SubButton(t("파일 나누기", "Split a file"), enabled = !Work.running) { one.launch(arrayOf("*/*")) }; SubButton(t("조각 모으기", "Gather pieces"), enabled = !Work.running) { many.launch(arrayOf("*/*")) } }
        }
    }

    @Composable fun Sheets(act: MainActivity) {
        split?.let { SplitSheet(act, it) }; found?.let { FoundSheet(act, it) }; noteOf?.let { (i, at) -> NoteSheet(i, at) }
    }

    @Composable private fun SplitSheet(act: MainActivity, j: Job) {
        val ctx = LocalContext.current; var all by remember { mutableIntStateOf(5) }; var lost by remember { mutableIntStateOf(2) }; val p = LocalPal.current
        val pick = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { u -> if (u != null) { split = null; act.askNotif(); start(ctx, j, all, lost, maker(ctx, u)) } }
        Sheet(onDismiss = { split = null }) {
            SheetTitle(t("나눠 두기", "Stash in pieces"), Icons.Outlined.Widgets); Hint(j.name + if (j.size > 0) " · " + sizeText(j.size) else "")
            Text(t("조각 수", "Pieces"), fontSize = 13.sp, color = p.sub); Chips(listOf(2, 3, 4, 5, 6, 8, 10, 12).map { "$it" to "$it" }, "$all") { all = it.toInt(); lost = minOf(lost, all - 1) }
            Text(t("잃어도 되는 수", "May be lost"), fontSize = 13.sp, color = p.sub); Chips((0 until minOf(all, 7)).map { "$it" to "$it" }, "$lost") { lost = it.toInt() }
            Hint(t("${all}개 가운데 아무거나 ${all - lost}개만 있으면 됩니다", "Any ${all - lost} of the $all pieces are enough") + if (j.size > 0) t(" · 조각 하나 ", " · each ") + sizeText(j.size / (all - lost)) else "", p.text); Hint(t("조각은 암호가 아닙니다. 비밀은 암호 ZIP 으로 만든 뒤 나누세요.", "Pieces are not encrypted. Put secrets into a ZIP with a password first."))
            SheetButtons { QuietButton(t("취소", "Cancel")) { split = null }; val h = j.here?.takeIf { it.fs.writable }; if (h != null) SubButton(t("다른 곳에…", "Elsewhere…")) { pick.launch(null) }; MainButton(if (h != null) t("여기에 나누기", "Split here") else t("둘 곳 고르기", "Choose a folder")) { if (h != null) { split = null; act.askNotif(); start(ctx, j, all, lost) { n -> createIn(h, n) } } else pick.launch(null) } }
        }
    }

    @Composable private fun FoundSheet(act: MainActivity, f: Found) {
        val ctx = LocalContext.current; val z = f.z; val n = z.k + z.m; val enough = f.list.size >= z.k; val p = LocalPal.current
        val pick = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { u -> if (u != null) { found = null; act.askNotif(); join(ctx, f, maker(ctx, u)) } }
        val more = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { l -> if (l.isNotEmpty()) { found = null; find(ctx, l, f.list) } }
        Sheet(onDismiss = { found = null }) {
            SheetTitle(t("조각 모으기", "Gather pieces"), Icons.Outlined.Widgets); Text((cleanPath(z.name) ?: "file") + " · " + sizeText(z.size), color = p.text)
            Hint(t("조각 ${n}개 가운데 ${f.list.size}개를 찾았습니다 (번호 ${f.list.joinToString(" · ") { "${it.second.index + 1}" }}). ${z.k}개가 있으면 됩니다.", "Found ${f.list.size} of $n pieces (number ${f.list.joinToString(", ") { "${it.second.index + 1}" }}). ${z.k} are enough."), if (enough) p.text else p.warn)
            SheetButtons { QuietButton(t("취소", "Cancel")) { found = null }; SubButton(t("조각 더 고르기", "Add pieces")) { more.launch(arrayOf("*/*")) }; val h = f.here?.takeIf { Storage.allAccess && it.fs.writable }; if (enough) MainButton(if (h != null) t("여기에 되살리기", "Restore here") else t("되살리기", "Restore")) { if (h != null) { found = null; act.askNotif(); join(ctx, f) { createIn(h, it) } } else pick.launch(null) } }
        }
    }

    /** 압축 파일 화면 위: 조심할 것 · 메모 (눌러서 펼침) */
    @Composable internal fun Finds(info: ArchiveInfo, here: VPath?) {
        val p = LocalPal.current; var open by remember(info) { mutableStateOf(false) }; val bad = info.finds.isNotEmpty(); val first = if (bad) info.finds[0].substringBefore('\n') else t("메모: ", "Note: ") + info.note.lineSequence().first()
        Box2(Modifier.padding(horizontal = 16.dp, vertical = 4.dp), onClick = { open = !open }, pad = 12.dp) {
            if (!open) Text((if (bad) t("조심할 것 ${info.finds.size}가지 · ", (if (info.finds.size == 1) "1 thing to check · " else "${info.finds.size} things to check · ")) else "") + first, color = if (bad) p.warn else p.text, fontSize = 13.sp, maxLines = 2)
            else {
                info.finds.forEach { Text(it, color = p.text, fontSize = 13.sp, modifier = Modifier.padding(bottom = 6.dp)) }; if (bad) Hint(t("이름과 목록만 본 것입니다. 바이러스 검사는 아닙니다.", "Only names and the list were looked at. This is not a virus scan."))
                if (info.note.isNotEmpty()) Text(t("메모: ", "Note: ") + info.note.take(2000), color = p.text, fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp))
            }
        }
    }
    internal fun canNote(info: ArchiveInfo, here: VPath?) = info.fmt == Fmt.ZIP && !info.encrypted && info.broken == null && here != null && here.fs === LocalFs && here.fs.writable
    internal fun editNote(info: ArchiveInfo, here: VPath) { noteOf = info to here }
    @Composable private fun NoteSheet(info: ArchiveInfo, here: VPath) {
        val ctx = LocalContext.current; var s by remember { mutableStateOf(info.note) }
        Sheet(onDismiss = { noteOf = null }) {
            SheetTitle(t("메모", "Note"), Icons.Outlined.EditNote); Hint(t("ZIP 안에 함께 적히는 글입니다. 다른 압축 앱에서도 보입니다. 암호가 걸리지 않으니 비밀은 적지 마세요.", "Text stored inside the ZIP. Other archivers show it too. It is not encrypted, so don't write secrets here."))
            Input(s, { s = it.take(20000) }, single = false)
            SheetButtons { QuietButton(t("취소", "Cancel")) { noteOf = null }; MainButton(t("저장", "Save"), enabled = s != info.note) { noteOf = null; Work.start(ctx, t("메모", "Note")) { p -> val c = Ctl(); ArchiveFs(ctx, here / info.name, info.uri, info).setNote(s, c); val now = list(ctx, info.uri, null, p); Outcome(true, "", then = { Ui.show(now, here) }) } } }
        }
    }
}

/** 모두 이어 붙였다고 보고 고른 간격으로 뽑아 src 폴더에. 돌려줌 = 뽑은 바이트 */
internal fun sampleTo(ctx: Context, files: List<Src>, src: File, chunk: Long, parts: Int, p: Prog): Long {
    val sum = files.sumOf { it.size.coerceAtLeast(0) }; if (sum <= 0) return 0; val whole = sum <= chunk * parts; val step = if (whole) chunk else sum / parts; var at = 0L; var next = 0L; var left = chunk; var took = 0L; var k = 0; val buf = ByteArray(1 shl 16)
    for (f in files) {
        p.check(); val size = f.size.coerceAtLeast(0); val end = at + size; if (end <= next) { at = end; continue }
        ctx.contentResolver.openInputStream(f.uri!!)?.use { i ->
            var pos = 0L
            while (next < end) {
                val from = maxOf(0, next - at); while (pos < from) { p.check(); val s = i.skip(from - pos); if (s <= 0) break; pos += s }
                val n = minOf(left, size - from); File(src, "${k++}." + f.path.substringAfterLast('/').substringAfterLast('.', "bin").filter { it.isLetterOrDigit() }.take(8)).outputStream().use { o -> var g = n; while (g > 0) { val r = i.read(buf, 0, minOf(g, buf.size.toLong()).toInt()); if (r <= 0) break; o.write(buf, 0, r); g -= r; pos += r; took += r } }
                next += n; left -= n; if (left == 0L) { left = chunk; if (!whole) next += step - chunk }
            }
        }
        at = end
    }
    return took
}

/** 미리 재 보기: 고르게 뽑은 조각(많아야 6 MB)을 형식마다 정말로 압축해 보고 어림 */
fun startGuess(ctx: Context, picks: List<Pick>, plan: Plan) = Work.start(ctx, t("미리 재 보는 중", "Estimating")) { p ->
    val tmp = File(ctx.cacheDir, "zn-guess-" + System.nanoTime()); val src = File(tmp, "s").apply { mkdirs() }
    try {
        val files = gather(ctx, picks, p).filter { !it.dir }; val sum = files.sumOf { it.size.coerceAtLeast(0) }; if (sum <= 0) return@start Outcome(false, t("잴 것이 없습니다", "Nothing to estimate"), t("크기를 알 수 있는 파일이 없습니다.", "No files with a known size."))
        p.phase = t("고르는 중", "Sampling"); val took = sampleTo(ctx, files, src, 128 * 1024L, 48, p)
        if (took == 0L) throw IOException(t("읽을 수 없습니다", "Can't read the files")); val times = sum / took.toDouble(); val rows = ArrayList<Triple<Fmt, Long, Double>>()
        for (f in listOf(Fmt.ZIP, Fmt.SEVENZ, Fmt.TGZ, Fmt.TXZ)) { p.check(); val o = File(tmp, "g." + f.ext); val t0 = System.nanoTime(); p.bytes.set(0); compress(ctx, listOf(Pick(Uri.fromFile(src), "s", true, -1)), f, plan, null, Uri.fromFile(o), f.label, p); rows += Triple(f, (o.length() * times).toLong(), (System.nanoTime() - t0) / 1e9 * times); o.delete() }
        val min = rows.minOf { it.second }
        Outcome(true, t("미리 재 보기", "Estimate"), rows.joinToString("\n") { (f, s, d) -> "${f.label}: ${sizeText(s)} (${maxOf(0, 100 - s * 100 / sum)}% ${t("줄어듦", "smaller")}) · ${Presets.span(d)}" + if (s == min) " · " + t("가장 작음", "smallest") else "" } + "\n\n" + t("${sizeText(sum)} 가운데 ${sizeText(took)} 를 압축해 보고 어림했습니다. 실제와 다를 수 있습니다.", "Estimated by compressing ${sizeText(took)} of ${sizeText(sum)}. The real result may differ."))
    } finally { tmp.deleteRecursively() }
}
