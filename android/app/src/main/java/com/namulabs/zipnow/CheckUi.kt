package com.namulabs.zipnow

import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.FactCheck
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.*
import java.io.BufferedInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException

/** 검사한 압축 파일 하나 */
class CheckRow(val uri: Uri, val name: String, val size: Long, val place: VPath? = null, val parts: List<Uri> = listOf(uri), val missing: List<String> = emptyList(), val kind: String = "") {
    var state by mutableStateOf(Health.WAIT); var why = ""; var fmt = ""; var files = 0; var bytes = 0L; var seconds = 0.0; var bad: List<BadItem> = emptyList(); var finds: List<String> = emptyList(); var inner: List<CheckRow> = emptyList(); var sums: List<SumHit> = emptyList(); var password: String? = null; var stash: Uri? = null
    val broken: Boolean get() = state == Health.DAMAGED || state == Health.CUT || state == Health.MISSING || sums.any { !it.same } || inner.any { it.broken }
    @Volatile internal var prog: Prog? = null
}
class BadItem(val name: String, val why: String)
class SumHit(val algo: String, val from: String, val want: String, val got: String) { val same get() = want == got }

/** 압축 파일 검사: 여러 개를 나란히, 읽기만 함 */
object Checks {
    val rows = mutableStateListOf<CheckRow>(); var nested by mutableStateOf(false); var seconds by mutableDoubleStateOf(0.0); private var paste by mutableStateOf<CheckRow?>(null); private var given: List<String> = emptyList()

    fun piece(n: String) = Parts.of(n, emptyList()).split || n.endsWith(".001") || Regex("""\.(part\d+\.rar|r\d\d|z\d\d+)$""", RegexOption.IGNORE_CASE).containsMatchIn(n)
    private fun looks(n: String) = isArchiveName(n) || piece(n)

    /** 파일 화면에서: 폴더는 안을 모두 뒤짐 */
    fun startPaths(ctx: Context, ps: List<VPath>) = run(ctx, null) { p ->
        val out = LinkedHashMap<String, CheckRow>(); val names = HashMap<String, List<String>>()
        fun add(f: VPath) { val dir = f.parent; val sib = dir?.let { names.getOrPut(it.key) { runCatching { it.fs.list(it.path).filter { e -> !e.dir }.map { e -> e.name } }.getOrDefault(emptyList()) } } ?: emptyList(); val s = Parts.of(f.name, sib); val at = if (dir != null) dir / s.first else f; if (at.key in out) return; val us = s.files.map { if (dir != null) dir / it else f }; out[at.key] = CheckRow(Places.uriOf(at), s.first, us.sumOf { it.stat()?.size ?: 0 }, at, us.map { Places.uriOf(it) }, s.missing, s.kind) }
        fun go(d: VPath, depth: Int) { p.check(); if (depth > 30) return; for (e in runCatching { d.fs.list(d.path) }.getOrDefault(emptyList()).sortedBy { it.name.lowercase() }) { if (e.link) continue; if (e.dir) go(d / e.name, depth + 1) else if (looks(e.name)) add(d / e.name) } }
        for (x in ps) if (x.stat()?.dir == true) go(x, 0) else add(x); out.values.toList()
    }
    /** 고른 파일(주소)만: 옆 파일은 볼 수 없으므로, 함께 고른 것에서 조각을 찾음 */
    fun start(ctx: Context, uris: List<Uri>, here: VPath? = null, passwords: List<String> = emptyList()) {
        if (uris.all { it.scheme == "file" } && Storage.allAccess) { given = passwords; startPaths(ctx, uris.map { VPath(LocalFs, it.path!!) }); return }
        run(ctx, passwords) { _ -> val l = uris.map { u -> val (n, s) = displayName(ctx, u); Triple(u, n, s) }; val done = HashSet<String>(); l.mapNotNull { (u, n, _) -> val s = Parts.of(n, l.map { it.second }); if (!done.add(s.first)) null else { val us = s.files.mapNotNull { f -> l.firstOrNull { it.second == f } }; CheckRow(us.firstOrNull()?.first ?: u, s.first, us.sumOf { it.third }, here?.let { it / n }?.takeIf { uris.size == 1 }, us.map { it.first }, s.missing, s.kind) } } }
    }
    fun again(ctx: Context, l: List<CheckRow>, passwords: List<String>) { run(ctx, passwords, l) { rows.toList() } }

    private fun run(ctx: Context, passwords: List<String>?, only: List<CheckRow>? = null, collect: (Prog) -> List<CheckRow>) {
        val pw = passwords ?: given; given = emptyList()
        Work.start(ctx, t("압축 파일 검사", "Testing archives")) { p ->
            p.phase = t("압축 파일을 찾는 중", "Looking for archives"); val all = collect(p); if (all.isEmpty()) return@start Outcome(false, t("압축 파일이 없습니다", "No archives"), t("고른 곳에서 압축 파일을 찾지 못했습니다.", "No archives were found there."))
            val todo = only ?: all; withContext(Dispatchers.Main) { Work.pausable = true; if (only == null) { rows.clear(); rows.addAll(all); Ui.go(Scr.CHECK) }; todo.forEach { it.state = Health.WAIT } }
            p.total = todo.sumOf { it.size }.coerceAtLeast(1); val t0 = System.nanoTime(); val gate = kotlinx.coroutines.sync.Semaphore((Runtime.getRuntime().availableProcessors() / 2).coerceIn(1, 3)); val n = java.util.concurrent.atomic.AtomicInteger()
            try {
                coroutineScope {
                    val tick = launch { while (true) { delay(200); p.bytes.set(todo.sumOf { r -> if (r.state > Health.BUSY) r.size else r.prog?.let { q -> val f = if (q.total > 0) (q.bytes.get().toDouble() / q.total).coerceIn(0.0, 1.0) else 0.0; (r.size * f).toLong() } ?: 0L }) } }
                    todo.map { r -> launch(Dispatchers.IO) { gate.acquire(); try { p.check(); val q = Prog(p); r.prog = q; set(r, Health.BUSY); p.cur = r.name; p.phase = "${n.get()} / ${todo.size}"; val s0 = System.nanoTime(); val h = try { one(ctx, r, q, pw) } catch (e: CancelledIO) { throw e } catch (e: Throwable) { if (p.cancelled) throw CancelledIO(); if (e is OutOfMemoryError) { r.why = t("메모리가 모자라 검사하지 못했습니다", "Not enough memory to test it"); Health.UNREADABLE } else { r.why = errorText(e); Health.UNREADABLE } }; r.seconds = (System.nanoTime() - s0) / 1e9; r.prog = null; n.incrementAndGet(); set(r, h) } finally { gate.release() } } }.joinAll(); tick.cancel()
                }
            } finally { withContext(NonCancellable + Dispatchers.Main) { todo.forEach { if (it.state <= Health.BUSY) { it.why = ""; it.state = Health.STOPPED } }; seconds = (System.nanoTime() - t0) / 1e9 } }
            Outcome(true, "", then = { })
        }
    }
    private suspend fun set(r: CheckRow, h: Health) = withContext(Dispatchers.Main) { r.state = h }

    private fun head(ctx: Context, u: Uri) = openIn(ctx, u).use { i -> val b = ByteArray(1 shl 16); var r = 0; while (r < b.size) { val k = i.read(b, r, b.size - r); if (k <= 0) break; r += k }; b.copyOf(r) }

    /** 하나 검사. internal: 시험에서 바로 부름 */
    internal suspend fun one(ctx: Context, r: CheckRow, q: Prog, passwords: List<String>, depth: Int = 0): Health {
        r.bad = emptyList(); r.inner = emptyList(); r.sums = emptyList(); r.why = ""; r.files = 0; r.bytes = 0
        if (r.missing.isNotEmpty()) { r.why = t("조각이 빠졌습니다: ", "Parts are missing: ") + r.missing.take(4).joinToString() + if (r.missing.size > 4) " …" else ""; return Health.MISSING }
        if (r.parts.size > 1 && r.kind == "rar") { r.why = t("조각은 모두 있습니다. 나뉜 RAR 의 내용은 PC 의 PackRat 에서 검사할 수 있습니다", "All parts are here. The contents of split RAR files can be tested with PackRat on a PC"); return Health.UNREADABLE }
        val u = if (r.parts.size > 1) Joined.put(Joined.Set(r.name.removeSuffix(".001"), r.parts, r.kind == "z01", null)) else r.uri
        try {
            val h = head(ctx, u)
            when (Odd.of(h)) {
                "empty" -> { r.why = t("빈 파일입니다 (0바이트). 다운로드가 시작하자마자 끊긴 것일 수 있습니다", "Empty file (0 bytes). The download may have stopped right at the start"); return Health.NOT_ARCHIVE }
                "zeros" -> { r.why = t("내용이 모두 0 입니다. 자리만 잡아 두고 받지 못한 파일입니다", "Nothing but zeros: the space was reserved but the data never arrived"); return Health.NOT_ARCHIVE }
                "html" -> { r.why = t("웹 페이지가 압축 파일 이름으로 저장된 것입니다. 로그인이 풀렸거나 주소가 만료됐을 때 이렇게 됩니다", "A web page saved under an archive name. It happens when you were signed out or the link had expired"); return Health.NOT_ARCHIVE }
                "json" -> { r.why = t("압축 파일이 아니라 글(JSON)입니다. 서버의 오류 답일 수 있습니다", "Text (JSON), not an archive. It may be an error message from the server"); return Health.NOT_ARCHIVE }
                "pdf" -> { r.why = t("PDF 문서입니다", "It is a PDF document"); return Health.NOT_ARCHIVE }
            }
            val want = Odd.sevenSize(h); if (want > r.size && r.size > 0) { r.fmt = "7z"; r.why = t("전체 ${sizeText(want)} 가운데 ${sizeText(r.size)} 까지만 있습니다 (다운로드가 덜 끝남)", "Only ${sizeText(r.size)} of ${sizeText(want)} are here (incomplete download)"); near(r); return Health.CUT }
            var info: ArchiveInfo? = null; var last: Throwable? = null; for (pw in listOf<String?>(null) + passwords) try { info = list(ctx, u, pw, q); break } catch (e: NeedPassword) { last = e } catch (e: Unsupported) { r.why = e.message ?: ""; return if (detect(ctx, u, r.name) == Fmt.UNKNOWN) Health.NOT_ARCHIVE else Health.UNREADABLE } catch (e: CancelledIO) { throw e } catch (e: Exception) { if (q.cancelled) throw CancelledIO(); last = e; break }
            val i = info ?: run { if (last is NeedPassword) { r.why = pwWhy(passwords); return Health.PASSWORD }; near(r); val cut = isCut(last) || h.size > 4 && h[0] == 0x50.toByte() && h[1] == 0x4B.toByte() && h[2] == 3.toByte() && runCatching { openSeek(ctx, u, null).use { zipCount(it.ch) < 0 } }.getOrDefault(false); r.why = if (cut) CUT() else t("앞부분이나 목록이 깨져 열 수 없습니다", "The beginning or the file list is damaged, so it cannot be opened"); return if (cut) Health.CUT else Health.DAMAGED }
            r.fmt = i.fmt.label; r.finds = i.finds; if (i.encrypted && i.password == null) { var ok = false; for (pw in passwords) if (fits(ctx, i, pw, q)) { i.password = pw; ok = true; break }; if (!ok) { r.why = pwWhy(passwords); return Health.PASSWORD } }; r.password = i.password
            if (i.files == 0 && i.broken == null) { r.why = t("안에 파일이 없습니다", "There are no files in it"); return Health.EMPTY }
            q.bytes.set(0); q.countOut = true; q.total = i.unpacked.takeIf { it > 0 } ?: -1; val bad = ArrayList<BadItem>(); val inner = ArrayList<Pair<String, ByteArray>>(); var n = 0; var bytes = 0L; var tail: Throwable? = null; val cap = Runtime.getRuntime().maxMemory() / 8
            try {
                read(ctx, i, i.password, { true }, q) { e, pump ->
                    if (e.dir) return@read; val keep = if (nested && depth < 2 && looks(e.path) && e.size in 1..cap && inner.sumOf { it.second.size.toLong() } + e.size < cap * 2) ByteArrayOutputStream(e.size.toInt()) else null; var got = 0L
                    try { pump(object : java.io.OutputStream() { override fun write(b: Int) { got++; keep?.write(b); if (q.countOut) q.add(1) }; override fun write(b: ByteArray, o: Int, l: Int) { got += l; keep?.write(b, o, l); if (q.countOut) q.add(l.toLong()) else q.check() } }); n++; bytes += got; keep?.let { inner += e.path to it.toByteArray() } }
                    catch (x: NeedPassword) { throw x } catch (x: CancelledIO) { throw x } catch (x: IOException) { if (q.cancelled) throw CancelledIO(); bad += BadItem(e.path, if (isCut(x)) CUT() else t("내용이 처음과 다릅니다 (손상)", "The contents have changed (damaged)")) }
                }
            } catch (x: NeedPassword) { r.why = pwWhy(passwords); return Health.PASSWORD } catch (x: CancelledIO) { throw x } catch (x: Exception) { if (q.cancelled) throw CancelledIO(); tail = x }
            r.files = n; r.bytes = bytes; r.bad = bad; if (depth == 0) r.sums = compare(ctx, r, q)
            if (bad.isEmpty() && tail == null && i.broken == null && n >= i.files) { r.inner = inner.map { (p, b) -> val m = Joined.put(Joined.Set(p.substringAfterLast('/'), emptyList(), false, b)); val c = CheckRow(m, p, b.size.toLong()); try { c.state = one(ctx, c, Prog(q), passwords, depth + 1) } finally { Joined.drop(m) }; c }; if (i.fmt == Fmt.TAR) { r.why = t("이 형식에는 내용의 확인 값이 없어 구조만 확인했습니다", "This format has no checksums for the contents, so only the structure was tested"); return Health.SHAPE }; return Health.FINE }
            near(r); val cut = isCut(tail) || bad.isNotEmpty() && bad.all { it.why == CUT() } || i.broken != null && i.fmt == Fmt.ZIP && openSeek(ctx, u, null).use { zipCount(it.ch) < 0 }; r.why = if (bad.isNotEmpty()) t("문제 있는 항목 ${bad.size}개", "Damaged items: ${bad.size}") else if (cut) CUT() else i.broken ?: if (tail != null) t("뒤쪽을 읽지 못했습니다 (파일 ${n}개까지 확인)", "The rest could not be read (files checked: $n)") else t("파일 ${i.files}개 중 ${n}개만 확인했습니다", "Only $n of ${i.files} files could be checked"); return if (cut) Health.CUT else Health.DAMAGED
        } finally { if (r.parts.size > 1) Joined.drop(u) }
    }
    private fun CUT() = t("뒷부분이 없습니다 (다운로드가 덜 됐거나 손상됨)", "The end is missing (incomplete download or damage)")
    private fun isCut(e: Throwable?): Boolean { var x = e; while (x != null) { val m = x.message.orEmpty(); if (x is java.io.EOFException || m.contains("unexpected end", true) || m.contains("truncated", true) || m.contains("premature", true)) return true; x = x.cause.takeIf { it !== x } }; return false }
    private fun pwWhy(l: List<String>) = if (l.isEmpty()) t("암호가 있어야 내용을 확인할 수 있습니다", "The contents can only be tested with the password") else t("넣은 암호가 맞지 않습니다", "The password given is wrong")
    private suspend fun fits(ctx: Context, i: ArchiveInfo, pw: String, q: Prog): Boolean { val e = i.entries.filter { it.encrypted && !it.dir }.minByOrNull { if (it.size < 0) Long.MAX_VALUE else it.size } ?: return true; return try { read(ctx, i, pw, { it.path == e.path }, Prog(q)) { _, pump -> pump(NullOut) }; true } catch (x: CancelledIO) { throw x } catch (x: Exception) { false } }
    /** 옆에 나눠 둔 조각(.stash)이 있는지 */
    private fun near(r: CheckRow) { val f = r.place?.takeIf { it.fs === LocalFs } ?: return; r.stash = File(f.path).parentFile?.listFiles { x -> x.name.startsWith(r.name + ".") && x.name.endsWith(Stash.EXT, true) }?.firstOrNull()?.let { Uri.fromFile(it) } }
    /** 옆에 있는 확인 값 파일과 견줌 (폴더를 볼 수 있을 때) */
    private fun compare(ctx: Context, r: CheckRow, q: Prog): List<SumHit> {
        val at = r.place ?: return emptyList(); val dir = at.parent ?: return emptyList(); val want = ArrayList<Pair<SumText.Line, String>>(); for (e in runCatching { dir.fs.list(dir.path) }.getOrDefault(emptyList())) { if (e.dir || e.size > 1 shl 20) continue; val (yes, own) = SumText.near(at.name, e.name); if (!yes) continue; val txt = runCatching { dir.fs.read((dir / e.name).path).use { it.readBytes().toString(Charsets.UTF_8) } }.getOrNull() ?: continue; SumText.pick(SumText.parse(txt), at.name, own).forEach { want += it to e.name } }
        return if (want.isEmpty()) emptyList() else hits(ctx, r, want.take(3), q)
    }
    internal fun hits(ctx: Context, r: CheckRow, want: List<Pair<SumText.Line, String>>, q: Prog): List<SumHit> { val c = Ctl(); val got = openIn(ctx, r.uri).use { i -> Sums.of(object : java.io.FilterInputStream(BufferedInputStream(i, 1 shl 17)) { override fun read(b: ByteArray, o: Int, l: Int): Int { q.check(); return super.read(b, o, l) } }, want.map { it.first.algo }.distinct(), c) }; return want.map { (w, f) -> SumHit(w.algo, f, w.hex, got[w.algo]!!) } }

    // ── 말 ──
    fun word(h: Health) = when (h) { Health.WAIT -> t("기다림", "Waiting"); Health.BUSY -> t("검사 중", "Testing"); Health.FINE -> t("이상 없음", "Fine"); Health.SHAPE -> t("구조 이상 없음", "Structure is fine"); Health.DAMAGED -> t("손상됨", "Damaged"); Health.CUT -> t("잘림", "Cut off"); Health.PASSWORD -> t("암호 필요", "Password needed"); Health.MISSING -> t("조각 없음", "Parts missing"); Health.NOT_ARCHIVE -> t("압축 파일 아님", "Not an archive"); Health.UNREADABLE -> t("읽지 못함", "Could not be read"); Health.EMPTY -> t("비어 있음", "Empty"); Health.STOPPED -> t("멈춤", "Stopped") }
    fun advice(r: CheckRow) = when {
        (r.state == Health.FINE || r.state == Health.SHAPE) && r.sums.any { !it.same } -> t("압축 파일은 온전하지만 옆에 적힌 확인 값과 다릅니다. 다른 파일이거나 옛 판일 수 있으니 다시 받아 보세요.", "The archive is fine, but it does not match the checksum next to it. It may be a different or older file. Try downloading it again.")
        r.state == Health.FINE && r.inner.any { it.broken } -> t("겉은 온전하지만 안에 든 압축 파일이 깨져 있습니다. 넣기 전부터 깨져 있던 것이니, 그 파일을 준 곳에서 다시 받으세요.", "The outside is fine, but an archive inside is damaged. It was already damaged when it was packed, so get a new copy.")
        r.state == Health.FINE -> t("모든 파일의 내용이 압축할 때와 똑같습니다.", "Every file is exactly as it was when it was packed.")
        r.state == Health.SHAPE -> t("열리고 끝까지 읽히지만, 내용이 그대로인지까지는 증명하지 못합니다. 올린 곳에 SHA-256 이 적혀 있으면 견줘 보세요.", "It opens and can be read to the end, but that does not prove the contents are unchanged. If the publisher lists a SHA-256, compare it.")
        r.state == Health.DAMAGED -> if (r.stash != null) t("내용이 바뀌었습니다. 옆에 있는 조각(.stash)으로 원본을 되살릴 수 있습니다.", "The contents have changed. The pieces (.stash) next to it can restore the original.") else t("다시 받는 것이 가장 확실합니다. 다시 받을 수 없으면 '온전한 것만 꺼내기' 로 멀쩡한 파일을 구하세요.", "Downloading it again is the surest fix. If you cannot, 'Rescue the good files' saves what is still whole.")
        r.state == Health.CUT -> t("다운로드나 복사가 중간에 끊긴 것이니 다시 받으세요. '온전한 것만 꺼내기' 로 앞부분의 파일은 구할 수 있습니다.", "The download or copy was interrupted, so get it again. 'Rescue the good files' can save the files at the beginning.")
        r.state == Health.PASSWORD -> t("암호를 넣으면 내용까지 확인합니다.", "With the password the contents are tested too.")
        r.state == Health.MISSING -> t("없는 조각을 받아 같은 폴더에 두고 다시 검사하세요.", "Get the missing parts, put them in the same folder and test again.")
        r.state == Health.NOT_ARCHIVE -> t("이름만 압축 파일입니다. 내려받은 곳에서 다시 받아 보세요.", "It is an archive in name only. Try downloading it again.")
        else -> ""
    }
    fun summary(): String { val fine = rows.count { (it.state == Health.FINE || it.state == Health.SHAPE) && !it.broken }; val bad = rows.count { it.broken }; val pw = rows.count { it.state == Health.PASSWORD }; val other = rows.size - fine - bad - pw; return listOfNotNull(t("이상 없음 $fine", "Fine: $fine"), if (bad > 0) t("문제 $bad", "Problems: $bad") else null, if (pw > 0) t("암호 필요 $pw", "Password needed: $pw") else null, if (other > 0) t("그 밖 $other", "Other: $other") else null).joinToString(" · ") }
    private fun clean(s: String) = s.filterNot { it < ' ' || com.namulabs.zipnow.core.Look.turns(it) }.takeLast(200)
    fun detail(r: CheckRow, most: Int = 30): String = buildString {
        append(word(r.state)); if (r.why.isNotEmpty()) append(" — " + r.why); advice(r).takeIf { it.isNotEmpty() }?.let { append("\n" + it) }; if (r.fmt.isNotEmpty()) append("\n" + r.fmt + " · " + sizeText(r.size) + " · " + t("파일 ${r.files}개 · 풀면 ", nf(r.files) + " · unpacked ") + sizeText(r.bytes)); if (r.parts.size > 1) append("\n" + t("조각 ${r.parts.size}개를 이어서 봄", "Read as one from ${r.parts.size} parts"))
        if (r.missing.isNotEmpty()) append("\n\n" + t("없는 조각", "Missing parts") + "\n" + r.missing.take(most).joinToString("\n") { "  $it" }); if (r.bad.isNotEmpty()) append("\n\n" + t("문제 있는 항목", "Damaged items") + "\n" + r.bad.take(most).joinToString("\n") { "  " + clean(it.name) + " — " + it.why } + if (r.bad.size > most) "\n  …" else "")
        if (r.sums.isNotEmpty()) append("\n\n" + t("확인 값", "Checksums") + "\n" + r.sums.joinToString("\n") { "  ${it.algo} " + (if (it.same) t("같음", "matches") else t("다름", "differs")) + " · " + it.from }); if (r.inner.isNotEmpty()) append("\n\n" + t("안에 든 압축 파일", "Archives inside") + "\n" + r.inner.take(most).joinToString("\n") { "  " + clean(it.name) + " — " + word(it.state) + if (it.why.isNotEmpty()) " · " + it.why else "" })
        if (r.finds.isNotEmpty()) append("\n\n" + t("조심할 것 (손상과는 다른 이야기)", "Watch out (this is not about damage)") + "\n" + r.finds.joinToString("\n") + "\n" + t("이름과 목록만 본 것입니다. 바이러스 검사는 아닙니다.", "Only names and the list were looked at. This is not a virus scan."))
    }
    fun report() = t("PackRat 압축 파일 검사", "PackRat archive test") + " · " + dateText(System.currentTimeMillis()) + "\n" + t("${rows.size}개 · ", "${rows.size} · ") + summary() + "\n\n" + rows.sortedBy { if (it.broken) 0 else if (it.state == Health.FINE) 2 else 1 }.joinToString("\n\n") { "■ " + it.name + "\n" + detail(it, 500) } + "\n"

    // ── 그다음에 할 일 ──
    private fun rescue(ctx: Context, r: CheckRow, dest: () -> Dest) = Work.start(ctx, t("온전한 것만 꺼내는 중", "Rescuing the good files") + " · " + r.name) { p ->
        val u = if (r.parts.size > 1) Joined.put(Joined.Set(r.name.removeSuffix(".001"), r.parts, r.kind == "z01", null)) else r.uri
        try { val i = list(ctx, u, r.password, p); p.bytes.set(0); p.countOut = true; val d = dest(); val x = extract(ctx, i, r.password, d, null, "", p); Cmd.tick++; Outcome(true, t("온전한 파일을 꺼냈습니다", "Rescued the good files"), x.message + if (x.errors.isNotEmpty()) "\n" + t("깨진 것은 넣지 않았습니다.", "Damaged files were left out.") else "", x.errors.take(50)) } catch (e: BigArchive) { Outcome(false, t("꺼내지 않았습니다", "Nothing was rescued"), e.message ?: "") } finally { if (r.parts.size > 1) Joined.drop(u) }
    }
    /** 손상된 것을 그 폴더 안의 '손상된 압축 파일' 로. 지우지 않음 */
    private fun moveBad(ctx: Context) { val l = rows.filter { (it.state == Health.DAMAGED || it.state == Health.CUT) && it.place?.fs?.writable == true }; Work.start(ctx, t("옮기는 중", "Moving")) { p -> var n = 0; val errs = ArrayList<String>(); for (r in l) { p.check(); val dir = r.place!!.parent ?: continue; val to = dir / t("손상된 압축 파일", "Damaged archives"); if (!to.exists()) to.fs.mkdir(to.path); var ok = true; for (u in r.parts.map { it.lastPathSegment!!.substringAfterLast('/') }) { val from = dir / u; if (!runCatching { from.fs.move(from.path, (to / Paths2.uniqueIn(to, u)).path) }.getOrDefault(false)) { ok = false; errs += u } }; if (ok) n++ }; withContext(Dispatchers.Main) { Cmd.tick++; rows.removeAll(l.filter { r -> errs.none { e -> r.parts.any { it.lastPathSegment!!.endsWith(e) } } }) }; Outcome(errs.isEmpty(), if (errs.isEmpty()) t("옮겼습니다", "Moved") else t("일부를 옮기지 못했습니다", "Some could not be moved"), t("${n}개를 그 폴더 안의 '손상된 압축 파일' 로 옮겼습니다. 지운 것은 없습니다.", "Moved to the folder 'Damaged archives' beside them: $n. Nothing was deleted."), errs) } }

    @Composable fun HomeRow(act: MainActivity) {
        val ctx = LocalContext.current; val many = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { l -> if (l.isNotEmpty()) { act.askNotif(); start(ctx, l) } }; val tree = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { u -> if (u != null) { act.askNotif(); startTree(ctx, u) } }
        Box2(pad = 14.dp) {
            SectionTitle(t("압축 파일 검사", "Test archives")); Hint(t("깨지거나 잘린 곳, 빠진 조각을 찾습니다. 여러 개도, 폴더째도 됩니다.", "Finds damage, cut-off files and missing parts. Many at once or whole folders."))
            FlowRow(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { SubButton(t("파일 고르기", "Pick files"), icon = Icons.AutoMirrored.Outlined.FactCheck, enabled = !Work.running) { many.launch(arrayOf("*/*")) }; SubButton(t("폴더 고르기", "Pick a folder"), enabled = !Work.running) { tree.launch(null) }; if (rows.isNotEmpty()) SubButton(t("지난 결과", "Last results")) { Ui.go(Scr.CHECK) } }
        }
    }
    /** 고른 폴더(SAF) 안의 압축 파일 모두 */
    private fun startTree(ctx: Context, tree: Uri) = run(ctx, emptyList()) { p ->
        class F(val u: Uri, val n: String, val s: Long); val out = ArrayList<CheckRow>(); fun go(id: String, depth: Int) {
            p.check(); if (depth > 30) return; val files = ArrayList<F>(); val dirs = ArrayList<String>(); ctx.contentResolver.query(DocumentsContract.buildChildDocumentsUriUsingTree(tree, id), arrayOf(DocumentsContract.Document.COLUMN_DOCUMENT_ID, DocumentsContract.Document.COLUMN_DISPLAY_NAME, DocumentsContract.Document.COLUMN_MIME_TYPE, DocumentsContract.Document.COLUMN_SIZE), null, null, null)?.use { c -> while (c.moveToNext()) if (c.getString(2) == DocumentsContract.Document.MIME_TYPE_DIR) dirs += c.getString(0) else files += F(DocumentsContract.buildDocumentUriUsingTree(tree, c.getString(0)), c.getString(1) ?: "", c.getLong(3)) }
            val names = files.map { it.n }; val done = HashSet<String>(); for (f in files.sortedBy { it.n.lowercase() }) { if (!looks(f.n)) continue; val s = Parts.of(f.n, names); if (!done.add(s.first)) continue; val l = s.files.mapNotNull { n -> files.firstOrNull { it.n == n } }; out += CheckRow(l.firstOrNull()?.u ?: f.u, s.first, l.sumOf { it.s }, null, l.map { it.u }, s.missing, s.kind) }; dirs.forEach { go(it, depth + 1) }
        }; go(DocumentsContract.getTreeDocumentId(tree), 0); out
    }

    @Composable fun Sheets(act: MainActivity) { paste?.let { PasteSheet(it) } }
    @Composable private fun PasteSheet(r: CheckRow) {
        val ctx = LocalContext.current; var s by remember { mutableStateOf("") }; var odd by remember { mutableStateOf(false) }
        Sheet(onDismiss = { paste = null }) {
            SheetTitle(t("확인 값 견주기", "Compare checksum")); Hint(t("올린 곳에 적힌 SHA-256 · SHA-1 · MD5 · CRC32 값을 붙여 넣으세요.", "Paste the SHA-256, SHA-1, MD5 or CRC32 value from the publisher.")); Input(s, { s = it.take(20000); odd = false }, single = false); if (odd) Hint(t("확인 값을 찾지 못했습니다.", "No checksum found."), LocalPal.current.bad)
            SheetButtons { QuietButton(t("취소", "Cancel")) { paste = null }; MainButton(t("견주기", "Compare"), enabled = s.isNotBlank()) { val l = SumText.parse(s); val w = SumText.pick(l, r.name, false).ifEmpty { l.filter { it.name == null || l.size == 1 } }; if (w.isEmpty()) odd = true else { paste = null; Work.start(ctx, t("확인 값 견주기", "Compare checksum")) { p -> p.total = r.size; val h = hits(ctx, r, w.map { it to t("붙여 넣은 값", "pasted value") }, p); val ok = h.groupBy { it.algo }.values.all { g -> g.any { it.same } }; withContext(Dispatchers.Main) { r.sums = h.groupBy { it.algo }.values.map { g -> g.firstOrNull { it.same } ?: g[0] }; val k = r.state; r.state = Health.WAIT; r.state = k }; Outcome(ok, if (ok) t("똑같습니다", "It matches") else t("다릅니다", "It differs"), if (ok) t("올린 사람이 만든 그 파일입니다.", "This is exactly the file that was published.") else t("다운로드가 잘못됐거나 다른 파일입니다.", "The download went wrong, or it is a different file.") + "\n\n" + h.first { !it.same }.let { it.algo + "\n" + it.want + "\n" + it.got }) } } } }
        }
    }

    @Composable internal fun Screen(act: MainActivity) {
        val p = LocalPal.current; val ctx = LocalContext.current; BackHandler { Ui.back() }; var open by remember { mutableStateOf<CheckRow?>(null) }; var askPw by remember { mutableStateOf(false) }; val over = !Work.running
        val pick = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { u -> val r = open; if (u != null && r != null) { act.askNotif(); rescue(ctx, r) { SafDest(ctx, u) } } }
        LaunchedEffect(over) { if (over && rows.size == 1) open = rows[0] }
        Page(t("압축 파일 검사", "Test archives"), if (rows.isEmpty()) t("아직 검사한 것이 없습니다.", "Nothing tested yet.") else if (over) t("${rows.size}개 · ${"%.1f".format(seconds)}초 · ", "${rows.size} · ${"%.1f".format(seconds)} s · ") + summary() else t("검사하는 중…", "Testing…"), { Ui.back() }, full = true) {
            LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(start = 16.dp, end = 16.dp, bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                item { HomeRow(act) }
                item { CheckLine(t("안에 든 압축 파일도 (느려질 수 있음)", "Archives inside too (may be slower)"), nested) { nested = it } }
                if (rows.isNotEmpty() && over) item {
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (rows.any { it.state == Health.PASSWORD }) MainButton(t("암호 넣기", "Enter password")) { askPw = true }
                        SubButton(t("보고서 공유", "Share report")) { ctx.startActivity(android.content.Intent.createChooser(android.content.Intent(android.content.Intent.ACTION_SEND).setType("text/plain").putExtra(android.content.Intent.EXTRA_TEXT, report().take(200_000)), null)) }
                        SubButton(t("보고서 복사", "Copy report")) { (ctx.getSystemService(Context.CLIPBOARD_SERVICE) as android.content.ClipboardManager).setPrimaryClip(android.content.ClipData.newPlainText("PackRat", report().take(200_000))) }
                        if (rows.any { (it.state == Health.DAMAGED || it.state == Health.CUT) && it.place?.fs?.writable == true }) SubButton(t("손상된 것 옮기기", "Move damaged ones")) { moveBad(ctx) }
                    }
                }
                items(rows.toList()) { r ->
                    val ink = if (r.broken) p.bad else if (r.state == Health.FINE) p.good else if (r.state in listOf(Health.PASSWORD, Health.NOT_ARCHIVE, Health.UNREADABLE, Health.EMPTY)) p.warn else p.sub; val on = open === r
                    Box2(onClick = { open = if (on) null else r }, pad = 12.dp) {
                        Row(verticalAlignment = Alignment.CenterVertically) { Text(r.name, Modifier.weight(1f), color = p.text, fontWeight = FontWeight.SemiBold, maxLines = if (on) 4 else 1, overflow = TextOverflow.Ellipsis); Spacer(Modifier.width(8.dp)); Text(word(r.state), color = ink, fontSize = 13.sp, fontWeight = FontWeight.SemiBold) }
                        if (!on) Text(listOfNotNull(sizeText(r.size), r.fmt.ifEmpty { null }, r.why.ifEmpty { null } ?: if (r.state == Health.FINE) t("파일 ${r.files}개", nf(r.files)) else null, if (r.finds.isNotEmpty() && r.state != Health.WAIT) t("조심할 것", "watch out") else null).joinToString(" · "), color = p.sub, fontSize = 12.sp, lineHeight = 16.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
                        else if (r.state > Health.BUSY) {
                            Text(detail(r), color = p.text, fontSize = 13.sp, lineHeight = 19.sp, modifier = Modifier.padding(vertical = 6.dp)); if (over) FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                                r.stash?.let { s -> MainButton(t("조각으로 되살리기", "Restore from pieces")) { StashUi.find(ctx, listOf(s)) } }
                                if (r.state == Health.DAMAGED || r.state == Health.CUT) SubButton(t("온전한 것만 꺼내기", "Rescue the good files")) { val at = r.place?.parent?.takeIf { it.fs.writable }; if (at != null) { act.askNotif(); rescue(ctx, r) { val d = at / Paths2.uniqueIn(at, baseName(r.name) + t(" (구한 파일)", " (rescued)")); d.fs.mkdir(d.path); destOf(ctx, d) } } else pick.launch(null) }
                                if (r.state == Health.MISSING) SubButton(t("다시 검사", "Test again")) { r.place?.let { startPaths(ctx, listOf(it)) } ?: start(ctx, listOf(r.uri)) }
                                if (r.state == Health.FINE || r.state == Health.SHAPE) SubButton(t("열기", "Open")) { openArchive(ctx, r.uri, r.password, r.place?.parent) }; if (r.parts.size == 1) SubButton(t("확인 값 견주기", "Compare checksum")) { paste = r }
                            }
                        }
                    }
                }
            }
        }
        if (askPw) PasswordDialog(false, onCancel = { askPw = false }) { pw -> askPw = false; again(ctx, rows.filter { it.state == Health.PASSWORD }, listOf(pw)) }
    }
}
@Composable internal fun CheckScreen(act: MainActivity) = Checks.Screen(act)
