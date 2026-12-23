package com.namulabs.zipnow

import android.widget.Toast
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.*
import androidx.compose.material.icons.filled.*
import androidx.compose.material.icons.outlined.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

@Composable
internal fun CmdDialogs(act: MainActivity) {
    val d = Cmd.dlg ?: return
    val close = { Cmd.dlg = null }
    when (d) {
        is Dlg.CopyTo -> CopyDialog(d, close)
        is Dlg.Drop -> DropDialog(d, close)
        is Dlg.Delete -> DeleteDialog(d, close)
        is Dlg.Rename -> NameDialog(t("이름 바꾸기", "Rename"), d.p.name, t("바꾸기", "Rename"), !d.ent.dir, close) { n ->
            if (n == d.p.name) null else Paths2.badName(n) ?: withContext(Dispatchers.IO) { runCatching {
                val to = d.p.parent!! / n
                if (!n.equals(d.p.name, true) && to.exists()) throw Exists(to.path)
                if (!d.p.fs.move(d.p.path, to.path)) throw java.io.IOException(t("이 저장소에서는 이름을 바꿀 수 없습니다", "This storage can't rename"))
            }.exceptionOrNull()?.let { Transfer.reason(it) } }.also { if (it == null) { Cmd.pane.sel = emptySet(); Cmd.pane.reveal = n; Cmd.tick++ } }
        }
        is Dlg.NewItem -> NameDialog(if (d.folder) t("새 폴더", "New folder") else t("새 파일", "New file"), if (d.folder) t("새 폴더", "New folder") else t("새 파일", "New file") + ".txt", t("만들기", "Create"), !d.folder, close) { n ->
            // "가/나/다" 처럼 적으면 폴더를 차례로 만든다
            val parts = if (d.folder) n.split('/').map { it.trim() }.filter { it.isNotEmpty() } else listOf(n)
            parts.firstNotNullOfOrNull { Paths2.badName(it) } ?: (if (parts.isEmpty()) Paths2.badName("") else null) ?: withContext(Dispatchers.IO) { runCatching {
                val at = parts.fold(d.at) { p, x -> p / x }
                if (at.exists()) throw Exists(at.path)
                if (d.folder) Trash.mkdirs(at) else at.fs.write(at.path).close()
            }.exceptionOrNull()?.let { Transfer.reason(it) } }.also { if (it == null) { Cmd.pane.reveal = parts[0]; Cmd.pane.cursor = -1; Cmd.tick++ } }
        }
        is Dlg.Select -> SelectDialog(d.add, close)
        is Dlg.Props -> PropsDialog(d, close)
        is Dlg.Sums -> SumsDialog(d.p, close)
        is Dlg.Split -> SplitDialog(d, close)
        is Dlg.Join -> JoinDialog(d.p, close)
        is Dlg.Convert -> Sheet(close) {
            SheetTitle(t("형식 바꾸기", "Convert to"))
            Hint(t("'${d.p.name}' 을(를) 새 형식으로 같은 폴더에 만듭니다 (원본은 그대로).", "Makes a new copy of '${d.p.name}' in this folder (the original stays)."))
            Chips(Fmt.creatable.filter { !d.p.name.endsWith("." + it.ext, true) }.map { it.name to it.label }, "") { close(); act.askNotif(); convert(act, d.p, Fmt.valueOf(it)) }
            Hint(t("RAR 로 만들기는 지원하지 않습니다 (RAR 은 압축 방식이 공개되지 않은 형식).", "Making RAR isn't supported (RAR is a closed format)."))
            SheetButtons { QuietButton(t("취소", "Cancel"), onClick = close) }
        }
        Dlg.GoTo -> GoDialog(close)
        Dlg.Places -> PlacesDialog(act, close)
        Dlg.Queue -> QueueDialog(close)
    }
}

internal fun policyNames() = listOf(Policy.ASK to t("그때 묻기", "Ask me"), Policy.SKIP to t("건너뛰기", "Skip"), Policy.OVERWRITE to t("덮어쓰기", "Overwrite"), Policy.NEWER to t("더 새것만 덮어쓰기", "Overwrite if newer"), Policy.RENAME to t("둘 다 두기", "Keep both"))
private var lastPolicy by mutableStateOf(Policy.ASK)

/** 고른 것의 크기 (파일은 바로, 폴더는 뒤에서 더함) */
@Composable
private fun sizeOfAll(items: List<VPath>): State<Pair<Long, Int>?> = produceState<Pair<Long, Int>?>(null, items) {
    val c = Ctl()
    try { value = withContext(Dispatchers.IO) { var b = 0L; var n = 0
        fun go(p: VPath, e: Ent) { c.check(); if (e.dir && !e.link) p.fs.list(p.path).forEach { go(p / it.name, it) } else { b += e.size.coerceAtLeast(0); n++ } }
        items.forEach { p -> runCatching { p.stat()?.let { go(p, it) } }.onFailure { if (it is Cancelled) throw it } }; b to n } } finally { c.cancel() }
}

@Composable
private fun CopyDialog(d: Dlg.CopyTo, close: () -> Unit) {
    val p = LocalPal.current; val move = d.move
    var verify by remember { mutableStateOf(Cmd.verify) }; var to by remember { mutableStateOf(d.to) }; var pick by remember { mutableStateOf(false) }
    var more by remember { mutableStateOf(lastPolicy != Policy.ASK) }
    val sz by sizeOfAll(d.items)
    val space by produceState<Space?>(null, to) { value = null; value = withContext(Dispatchers.IO) { runCatching { to.fs.space(to.path) }.getOrNull() } }
    val same = d.items.all { it.parent?.same(to) == true }; val inside = d.items.any { to.isIn(it) }
    if (pick) { FolderPick(Places.top(to), { pick = false }, start = to, top = true) { to = it; pick = false }; return }
    Sheet(close) {
        SheetTitle((if (move) t("이동: ", "Move ") else t("복사: ", "Copy ")) + if (d.items.size == 1) d.items[0].name else t("${d.items.size}개", "${d.items.size} items"), if (move) Icons.AutoMirrored.Outlined.DriveFileMove else Icons.Outlined.ContentCopy)
        SheetBody {
            Row(verticalAlignment = Alignment.CenterVertically) { Column(Modifier.weight(1f)) { Hint(t("받는 곳", "To")); Body(Places.show(to), bold = true) }; if (Places.canAsk(to)) QuietButton(t("바꾸기", "Change")) { pick = true } }
            Hint((sz?.let { t("파일 ${it.second}개 · ${sizeText(it.first)}", "${it.second} files · ${sizeText(it.first)}") } ?: t("크기를 재는 중…", "Measuring…")) + (space?.let { t(" · 받는 곳에 ${sizeText(it.free)} 남음", " · ${sizeText(it.free)} free there") } ?: ""),
                if (space != null && sz != null && sz!!.first > space!!.free && !move) p.bad else p.sub)
            if (inside) Hint(t("폴더를 자기 안으로 넣을 수 없습니다. 받는 곳을 바꿔 주세요.", "A folder can't go inside itself. Change the destination."), p.bad)
            else if (same) Hint(if (move) t("이미 이 폴더에 있습니다. 받는 곳을 바꿔 주세요.", "It's already in this folder. Change the destination.") else t("같은 폴더라 이름에 번호를 붙인 사본을 만듭니다.", "Same folder: makes a numbered copy."), if (move) p.bad else p.sub)
            if (to.fs is ArchiveFs) Hint(t("압축 파일에 넣습니다. 새 압축 파일을 다 만든 뒤에 바꾸므로 그만큼 빈 공간이 필요합니다.", "Goes into the archive. A new archive is built first, so that much free space is needed."))
            if (more) {
                Hint(t("같은 이름이 있으면", "If a name is taken")); Chips(policyNames().map { it.first.name to it.second }, lastPolicy.name) { lastPolicy = Policy.valueOf(it) }
                CheckLine(t("복사한 뒤 내용 확인", "Verify after copying"), verify, t("다시 읽어 원본과 같은지 봅니다", "Reads the copy back and compares it")) { verify = it }
            }
        }
        SheetButtons { if (!more) QuietButton(t("자세히", "Options")) { more = true }; QuietButton(t("취소", "Cancel"), onClick = close); MainButton(if (move) t("이동", "Move") else t("복사", "Copy"), enabled = to.fs.writable && !inside && !(same && move)) { close(); Cmd.transfer(d.items, to, move, lastPolicy, verify) } }
    }
}

/** 끌어다 놓았을 때: 복사인지 이동인지 */
@Composable
private fun DropDialog(d: Dlg.Drop, close: () -> Unit) = Sheet(close) {
    SheetTitle(if (d.items.size == 1) d.items[0].name else t("${d.items.size}개 항목", "${d.items.size} items"))
    Hint(t("받는 곳: ", "To: ") + Places.show(d.to))
    if (!d.to.fs.writable) Body(t("여기는 읽기 전용이라 넣을 수 없습니다.", "This place is read-only."), color = LocalPal.current.bad)
    SheetButtons {
        QuietButton(t("취소", "Cancel"), onClick = close)
        SubButton(t("이동", "Move"), enabled = d.to.fs.writable && d.items[0].fs.writable) { close(); Cmd.transfer(d.items, d.to, true, Policy.ASK, Cmd.verify) }
        MainButton(t("복사", "Copy"), enabled = d.to.fs.writable) { close(); Cmd.transfer(d.items, d.to, false, Policy.ASK, Cmd.verify) }
    }
}

@Composable
private fun DeleteDialog(d: Dlg.Delete, close: () -> Unit) {
    val p = LocalPal.current; val paths = remember(d) { d.items.map { it.first } }
    val can = remember(d) { Cmd.canBin(paths) }
    var bin by remember(d) { mutableStateOf(can && Cmd.useBin) }
    val blocked = remember(d) { paths.firstNotNullOfOrNull { Guard.blocked(it) } }
    val sz by sizeOfAll(paths)
    Sheet(close) {
        SheetTitle(if (d.items.size == 1) t("'${d.items[0].second.name}' 삭제", "Delete '${d.items[0].second.name}'") else t("${d.items.size}개 삭제", "Delete ${d.items.size} items"), Icons.Outlined.Delete, p.bad)
        if (blocked != null) { Body(blocked, color = p.bad); SheetButtons { MainButton(t("확인", "OK"), onClick = close) }; return@Sheet }
        SheetBody {
            d.items.take(6).forEach { (_, e) -> Row(verticalAlignment = Alignment.CenterVertically) { Icon(if (e.dir) Icons.Filled.Folder else fileIcon(e.name), null, Modifier.size(20.dp), tint = p.sub); Spacer(Modifier.width(8.dp)); Text(e.name, Modifier.weight(1f), color = p.text, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis); if (!e.dir) Hint(sizeText(e.size)) } }
            if (d.items.size > 6) Hint(t("… 외 ${d.items.size - 6}개", "… and ${d.items.size - 6} more"))
            Hint(sz?.let { t("모두 파일 ${it.second}개 · ${sizeText(it.first)}", "${it.second} files · ${sizeText(it.first)} in total") } ?: t("크기를 재는 중…", "Measuring…"))
            if (can) CheckLine(t("휴지통으로 보내기", "Move to the bin"), bin, if (Cmd.binDays > 0) t("${Cmd.binDays}일 안에 되돌릴 수 있습니다", "Can be restored for ${Cmd.binDays} days") else t("휴지통에서 되돌릴 수 있습니다", "Can be restored from the bin")) { bin = it }
            if (!bin) Body(if (!can) t("이 자리에는 휴지통이 없어 완전히 지웁니다. 되돌릴 수 없습니다.", "There's no bin here, so it's deleted for good. This can't be undone.") else t("완전히 지웁니다. 되돌릴 수 없습니다.", "Deleted for good. This can't be undone."), color = p.bad)
        }
        SheetButtons { QuietButton(t("취소", "Cancel"), onClick = close); MainButton(if (bin) t("휴지통으로", "Move to bin") else t("완전히 지우기", "Delete for good"), danger = !bin) { close(); Cmd.remove(paths, bin) } }
    }
}

/** 이름 하나 받기. done 은 문제가 있으면 그 말을 돌려준다 */
@Composable
internal fun NameDialog(title: String, initial: String, ok: String, stem: Boolean, close: () -> Unit, done: suspend (String) -> String?) {
    val p = LocalPal.current; val scope = rememberCoroutineScope()
    var v by remember { mutableStateOf(androidx.compose.ui.text.input.TextFieldValue(initial, androidx.compose.ui.text.TextRange(0, if (stem) Paths2.split(initial).first.length else initial.length))) }
    var err by remember { mutableStateOf<String?>(null) }; var busy by remember { mutableStateOf(false) }
    val focus = remember { androidx.compose.ui.focus.FocusRequester() }
    LaunchedEffect(Unit) { delay(60); runCatching { focus.requestFocus() } }
    fun go() { if (busy) return; busy = true; scope.launch { err = done(v.text.trim()); busy = false; if (err == null) close() } }
    Sheet(close) {
        SheetTitle(title)
        androidx.compose.foundation.text.BasicTextField(v, { v = it; err = null }, Modifier.fillMaxWidth().clip(Btn).background(p.surface2).padding(12.dp).focusRequester(focus), singleLine = true, textStyle = androidx.compose.ui.text.TextStyle(color = p.text, fontSize = 16.sp), cursorBrush = androidx.compose.ui.graphics.SolidColor(p.accent),
            keyboardOptions = KeyboardOptions(imeAction = androidx.compose.ui.text.input.ImeAction.Done), keyboardActions = androidx.compose.foundation.text.KeyboardActions(onDone = { go() }))
        err?.let { Hint(it, p.bad) }
        SheetButtons { QuietButton(t("취소", "Cancel"), onClick = close); MainButton(ok, enabled = !busy && v.text.isNotBlank()) { go() } }
    }
}

@Composable
private fun SelectDialog(add: Boolean, close: () -> Unit) {
    var pat by remember { mutableStateOf("") }; var rx by remember { mutableStateOf(false) }; var dirs by remember { mutableStateOf(false) }
    val kinds = remember { mutableStateListOf<Kind>() }
    val err = NameMatch.error(pat, rx); val rows = Cmd.pane.rows.orEmpty()
    val hit = if (err != null || pat.isBlank() && kinds.isEmpty()) emptyList() else { val m = NameMatch(pat, rx); rows.filter { r -> (dirs || !r.ent.dir) && m.ok(r.ent.name) && (kinds.isEmpty() || !r.ent.dir && Kind.of(r.ent.name) in kinds) } }
    Sheet(close) {
        SheetTitle(if (add) t("이름 · 종류로 고르기", "Select by pattern or type") else t("이름 · 종류로 빼기", "Deselect by pattern or type"))
        SheetBody {
            Input(pat, { pat = it }, hint = if (rx) "^IMG_\\d+" else "*.jpg;*.png", error = err)
            CheckLine(t("정규식", "Regular expression"), rx) { rx = it }
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { Kind.entries.forEach { k -> Chip(k.label(), k in kinds) { if (k in kinds) kinds.remove(k) else kinds.add(k) } } }
            CheckLine(t("폴더도 함께", "Folders too"), dirs) { dirs = it }
        }
        SheetButtons { QuietButton(t("취소", "Cancel"), onClick = close); MainButton(if (add) t("${hit.size}개 고르기", "Select ${hit.size}") else t("${hit.size}개 빼기", "Deselect ${hit.size}"), enabled = hit.isNotEmpty()) { val k = hit.mapTo(HashSet()) { it.key }; Cmd.pane.sel = if (add) Cmd.pane.sel + k else Cmd.pane.sel - k; close() } }
    }
}

@Composable
private fun Line(k: String, v: String) = Row(Modifier.fillMaxWidth()) { Hint(k, modifier = Modifier.width(96.dp)); androidx.compose.foundation.text.selection.SelectionContainer(Modifier.weight(1f)) { Text(v, fontSize = 14.sp, lineHeight = 19.sp, color = LocalPal.current.text) } }

@Composable
private fun PropsDialog(d: Dlg.Props, close: () -> Unit) {
    val one = d.items.singleOrNull(); val sz by sizeOfAll(remember(d) { d.items.map { it.first } })
    Sheet(close) {
        SheetTitle(one?.let { Places.title(it.first) } ?: t("${d.items.size}개 항목", "${d.items.size} items"), Icons.Outlined.Info)
        SheetBody {
            if (one != null) {
                val (p, e) = one
                Line(t("종류", "Kind"), if (e.link) t("바로 가기 (링크)", "Link") else if (e.dir) t("폴더", "Folder") else Kind.of(e.name).label() + " · " + mimeOf(e.name))
                Line(t("자리", "Location"), p.parent?.let { Places.show(it) } ?: "—"); Line(t("경로", "Path"), p.path)
                if (e.time > 0) Line(t("바뀐 때", "Modified"), dateText(e.time))
                if (p.fs === LocalFs) java.io.File(p.path).let { f -> Line(t("권한", "Access"), listOfNotNull(if (f.canRead()) t("읽기", "read") else null, if (f.canWrite()) t("쓰기", "write") else null).joinToString(" · ")) }
                if (Kind.of(e.name) == Kind.IMAGE && Places.canAsk(p) && !e.dir) { val dim by produceState("", p.key) { value = withContext(Dispatchers.IO) { runCatching { val o = android.graphics.BitmapFactory.Options().apply { inJustDecodeBounds = true }; p.fs.read(p.path).use { android.graphics.BitmapFactory.decodeStream(it, null, o) }; if (o.outWidth > 0) "${o.outWidth} × ${o.outHeight}" else "" }.getOrDefault("") } }; if (dim.isNotEmpty()) Line(t("그림 크기", "Dimensions"), dim) }
            }
            Line(t("크기", "Size"), sz?.let { sizeText(it.first) + " (" + "%,d".format(it.first) + " B)" } ?: t("재는 중…", "Measuring…"))
            if (one == null || one.second.dir) Line(t("든 것", "Contents"), sz?.let { t("파일 ${it.second}개", "${it.second} files") } ?: "…")
        }
        SheetButtons { MainButton(t("닫기", "Close"), onClick = close) }
    }
}

@Composable
private fun SumsDialog(p: VPath, close: () -> Unit) {
    val c = LocalPal.current; val ctx = LocalContext.current
    var res by remember { mutableStateOf<Map<String, String>?>(null) }; var err by remember { mutableStateOf<String?>(null) }; var part by remember { mutableFloatStateOf(0f) }; var want by remember { mutableStateOf("") }
    val ctl = remember { Ctl() }
    LaunchedEffect(p) {
        val total = (p.stat()?.size ?: 1).coerceAtLeast(1)
        val tick = launch { while (true) { part = (ctl.bytes.get().toFloat() / total).coerceIn(0f, 1f); delay(200) } }
        try { res = withContext(Dispatchers.IO) { p.fs.read(p.path).use { Sums.of(it, Sums.ALL, ctl) } } } catch (e: Exception) { if (e !is Cancelled) err = Transfer.reason(e) } finally { tick.cancel() }
    }
    DisposableEffect(Unit) { onDispose { ctl.cancel() } }
    Sheet(close) {
        SheetTitle(t("확인 값", "Checksums"), Icons.Outlined.Fingerprint); Hint(p.name)
        val r = res
        SheetBody {
            if (err != null) Body(err!!, color = c.bad) else if (r == null) Bar(part)
            else {
                r.forEach { (k, v) -> Hint(k + t(" · 누르면 복사", " · tap to copy")); Box(Modifier.clickable { ctx.getSystemService(android.content.ClipboardManager::class.java)?.setPrimaryClip(android.content.ClipData.newPlainText(k, v)); Toast.makeText(ctx, t("복사했습니다", "Copied"), Toast.LENGTH_SHORT).show() }) { Text(v, Modifier.fillMaxWidth().clip(RoundedCornerShape(8.dp)).background(c.surface2).padding(10.dp), fontSize = 12.sp, color = c.text, fontFamily = androidx.compose.ui.text.font.FontFamily.Monospace) } }
                val w = want.trim().lowercase().replace(" ", "")
                Input(want, { want = it }, label = t("받은 값과 비교 (붙여 넣기)", "Compare with a value (paste it)"), mono = true)
                if (w.length >= 8) { val m = r.entries.firstOrNull { it.value == w }; Body(if (m != null) t("${m.key} 값과 같습니다. 파일이 온전합니다.", "Matches ${m.key}. The file is intact.") else t("맞는 값이 없습니다. 파일이 다르거나 손상됐습니다.", "No match. The file differs or is damaged."), bold = true, color = if (m != null) c.good else c.bad) }
            }
        }
        SheetButtons { MainButton(t("닫기", "Close"), onClick = close) }
    }
}

/** 나누기 · 합치기처럼 하나씩 하는 일을 진행 창과 함께 */
private fun toolJob(ctx: android.content.Context, title: String, f: (Ctl) -> String) = Work.start(ctx, title) { p ->
    val c = Ctl()
    val watch = Thread { while (!p.cancelled && !Thread.currentThread().isInterrupted) { p.bytes.set(c.bytes.get()); p.total = c.total; p.cur = c.cur; p.phase = c.phase; try { Thread.sleep(150) } catch (e: InterruptedException) { return@Thread } }; if (p.cancelled) c.cancel() }.apply { isDaemon = true; start() }
    try { val m = f(c); Outcome(true, t("다 됐습니다", "Done"), m) } catch (e: Cancelled) { throw e } catch (e: Exception) { Outcome(false, t("하지 못했습니다", "That didn't work"), Transfer.reason(e)) } finally { watch.interrupt(); Cmd.tick++ }
}

@Composable
private fun SplitDialog(d: Dlg.Split, close: () -> Unit) {
    val ctx = LocalContext.current; var mb by remember { mutableStateOf("100") }
    val part = (mb.toDoubleOrNull() ?: 0.0).let { (it * 1048576).toLong() }; val n = if (part > 0) ((d.size + part - 1) / part) else 0
    Sheet(close) {
        SheetTitle(t("조각으로 나누기", "Split into parts"), Icons.AutoMirrored.Outlined.CallSplit); Hint("${d.p.name} · ${sizeText(d.size)}")
        Input(mb, { mb = it.filter { c -> c.isDigit() || c == '.' } }, label = t("조각 하나의 크기", "Size of each part"), suffix = "MB", keys = KeyboardOptions(keyboardType = KeyboardType.Decimal))
        Chips(listOf("10" to "10 MB", "25" to t("25 MB (메일)", "25 MB (email)"), "100" to "100 MB", "700" to "700 MB", "4095" to "4 GB (FAT32)"), mb) { mb = it }
        Hint(if (n in 1..999) t("${n}조각이 받는 창(${Places.title(d.to)})에 만들어집니다. Total Commander 로도 합칠 수 있습니다.", "Makes $n parts in the target pane (${Places.title(d.to)}). Total Commander can join them too.") else t("조각은 1개에서 999개까지 만들 수 있습니다.", "Between 1 and 999 parts."))
        SheetButtons { QuietButton(t("취소", "Cancel"), onClick = close); MainButton(t("나누기", "Split"), enabled = n in 1..999) { close(); toolJob(ctx, t("나누는 중", "Splitting") + " · " + d.p.name) { c -> val l = Split.split(d.p, d.to, part, c); t("조각 ${l.size - 1}개와 확인 파일(.crc)을 만들었습니다.", "Made ${l.size - 1} parts and a .crc file.") } } }
    }
}
@Composable
private fun JoinDialog(p: VPath, close: () -> Unit) {
    val ctx = LocalContext.current; val base = p.name.removeSuffix(".001")
    NameDialog(t("조각 합치기", "Join parts"), base, t("합치기", "Join"), true, close) { n -> Paths2.badName(n) ?: withContext(Dispatchers.IO) { if ((p.parent!! / n).exists()) t("같은 이름이 이미 있습니다", "That name is taken") else null }.also { if (it == null) toolJob(ctx, t("합치는 중", "Joining") + " · " + n) { c -> if (Split.join(p, p.parent!! / n, c)) t("'$n' 을(를) 만들었고, 확인 값도 맞습니다.", "Made '$n', and its checksum is right.") else t("'$n' 을(를) 만들었습니다 (.crc 파일이 없어 확인은 하지 못했습니다).", "Made '$n' (no .crc file to check against).") } } }
}

@Composable
private fun GoDialog(close: () -> Unit) {
    val at = Cmd.pane.at ?: return
    NameDialog(t("경로로 가기", "Go to a path"), if (at.fs is SafFs) "" else at.path, t("가기", "Go"), false, close) { s ->
        val x = Places.parse(s, at) ?: return@NameDialog t("경로를 알아볼 수 없습니다", "That isn't a path")
        withContext(Dispatchers.IO) { runCatching { x.stat() }.getOrNull() }.let { e -> if (e == null) t("그런 자리가 없습니다", "Nothing there") else { if (e.dir) Cmd.pane.go(x) else Cmd.pane.go(x.parent!!, focus = x.name); null } }
    }
}

@Composable
private fun PlacesDialog(act: MainActivity, close: () -> Unit) {
    val p = LocalPal.current; val pn = Cmd.pane; val ctx = LocalContext.current
    Sheet(close) {
        SheetBody {
            @Composable fun Go(icon: androidx.compose.ui.graphics.vector.ImageVector, title: String, sub: String?, end: (@Composable () -> Unit)? = null, f: () -> Unit) = Row(Modifier.fillMaxWidth().clip(Btn).clickable(onClick = f).heightIn(min = 48.dp).padding(horizontal = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(icon, null, tint = p.accent); Spacer(Modifier.width(12.dp)); Column(Modifier.weight(1f)) { Text(title, fontSize = 15.sp, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis); if (!sub.isNullOrEmpty()) Text(sub, fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis) }; end?.invoke()
            }
            SectionTitle(t("저장소", "Storages"))
            Storage.vols.forEach { v -> Go(volIcon(v.kind), v.name, Storage.label(v)) { close(); val x = Places.ofVol(v); if (x != null) pn.go(x) else Ui.volAsk = v } }
            Places.extras.forEach { e -> Go(Icons.Outlined.FolderShared, e.name, t("더한 폴더", "Added folder")) { close(); pn.go(VPath(Places.saf(e.tree), "/")) } }
            Go(Icons.Outlined.CreateNewFolder, t("다른 앱 · 클라우드 폴더 더하기", "Add a folder from another app or cloud"), null) { close(); act.pickExtra() }
            SectionTitle(t("서버 · 클라우드", "Servers · Clouds"))
            com.namulabs.zipnow.net.NetUi.places().forEach { n -> Go(n.icon, n.title, n.sub) { close(); com.namulabs.zipnow.net.NetUi.open(n.key) } }
            Go(Icons.Outlined.AddLink, t("서버 · 클라우드 더하기", "Add a server or cloud"), null) { close(); com.namulabs.zipnow.net.NetUi.add() }
            if (Labs.on("shell") && Priv.shizuku(ctx) != Priv.St.NONE) Go(Icons.Outlined.Android, "Android/data", "Shizuku") { close(); Priv.withShizuku(ctx) { pn.go(VPath(Places.shizuku, "/storage/emulated/0/Android/data")) } }
            val prim = Storage.byKey("primary")?.let { Places.ofVol(it) }?.takeIf { it.fs === LocalFs }
            if (prim != null) FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { listOf("Download" to t("다운로드", "Download"), "DCIM" to t("카메라", "Camera"), "Pictures" to t("사진", "Pictures"), "Movies" to t("동영상", "Movies"), "Music" to t("음악", "Music"), "Documents" to t("문서", "Documents")).forEach { (d, l) -> Chip(l, false) { close(); pn.go(prim / d) } } }
            if (Places.marks.isNotEmpty()) { SectionTitle(t("즐겨찾기", "Bookmarks")); Places.marks.toList().forEach { m -> Go(Icons.Outlined.Bookmark, m.name, Places.show(m.key), { IconBtn(Icons.Filled.Close, t("빼기", "Remove"), tint = p.sub) { Places.find(m.key)?.let { Places.mark(it, false) } ?: Places.marks.remove(m) } }) { close(); Places.find(m.key)?.let { pn.go(it) } ?: Cmd.say(t("지금은 열 수 없습니다", "Can't open it now")) } } }
            if (Places.history.isNotEmpty()) {
                Row(verticalAlignment = Alignment.CenterVertically) { SectionTitle(t("최근 폴더", "Recent folders"), Modifier.weight(1f)); QuietButton(t("지우기", "Clear")) { Places.clearHistory() } }
                Places.history.take(15).forEach { k -> val x = Places.find(k); if (x != null) Go(Icons.Outlined.History, Places.title(x), Places.show(x)) { close(); pn.go(x) } }
            }
        }
        SheetButtons { QuietButton(t("닫기", "Close"), onClick = close) }
    }
}

/** 작업 목록: 진행 · 멈춤 · 순서 · 끝난 것의 문제 */
@Composable
internal fun QueueDialog(close: () -> Unit) {
    val p = LocalPal.current
    Sheet(close) {
        SheetTitle(t("작업 목록", "Jobs"), Icons.Outlined.Checklist)
        if (Queue.jobs.isEmpty()) Hint(t("하고 있는 작업이 없습니다.", "No jobs right now."))
        SheetBody {
            Queue.jobs.toList().asReversed().sortedBy { !it.live }.forEach { j ->
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Body(j.spec.title, bold = true)
                    val r = j.result
                    Hint(when (j.st) {
                        QJob.St.WAITING -> t("기다리는 중", "Waiting")
                        QJob.St.RUNNING, QJob.St.ASKING -> listOfNotNull(if (j.paused) t("잠시 멈춤", "Paused") else j.phase, if (j.total > 0) sizeText(j.done) + " / " + sizeText(j.total) else null, if (j.filesTotal > 0) t("${j.files} / ${j.filesTotal}개", "${j.files} / ${j.filesTotal}") else null, if (j.speed > 0) sizeText(j.speed) + "/s" else null, if (j.left in 1..86400) t("약 ", "about ") + durText(j.left) else null).joinToString(" · ")
                        QJob.St.DONE -> t("끝남", "Done") + (r?.let { t(" · ${it.files}개", " · ${it.files}") + if (it.skipped > 0) t(" · 건너뜀 ${it.skipped}", " · ${it.skipped} skipped") else "" } ?: "")
                        QJob.St.FAILED -> t("문제 ${r?.errors?.size ?: 0}건 · 된 것 ${r?.files ?: 0}개", "${r?.errors?.size ?: 0} problems · ${r?.files ?: 0} done")
                        QJob.St.CANCELLED -> t("취소함 · 그때까지 ${r?.files ?: 0}개", "Cancelled · ${r?.files ?: 0} done before that")
                        QJob.St.BROKEN -> t("앱이 꺼져 끊김", "Interrupted when the app closed")
                    }, if (j.st == QJob.St.FAILED) p.bad else p.sub)
                    if (j.live) { Bar(if (j.st == QJob.St.WAITING) 0f else j.fraction); if (j.cur.isNotEmpty()) Text(j.cur.substringAfterLast('/'), fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                    if (j.st == QJob.St.FAILED) r?.errors?.take(20)?.forEach { Hint("• $it") }
                    Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                        if (j.st == QJob.St.RUNNING) QuietButton(if (j.paused) t("이어 하기", "Resume") else t("잠시 멈춤", "Pause")) { Queue.pause(j, !j.paused) }
                        if (j.st == QJob.St.WAITING && Queue.jobs.count { it.st == QJob.St.WAITING } > 1) QuietButton(t("먼저 하기", "Do first")) { Queue.first(j) }
                        if (j.live) QuietButton(t("취소", "Cancel"), danger = true) { Queue.cancel(j) }
                        if (j.st == QJob.St.BROKEN) { QuietButton(t("이어 하기", "Continue")) { Queue.resume(j) }; QuietButton(t("그만두기", "Drop"), danger = true) { Queue.forget(j) } }
                        if (!j.live && j.st != QJob.St.BROKEN) QuietButton(t("목록에서 빼기", "Remove")) { Queue.jobs.remove(j) }
                    }
                    HorizontalDivider(color = p.border)
                }
            }
        }
        SheetButtons { if (Queue.jobs.any { !it.live && it.st != QJob.St.BROKEN }) QuietButton(t("끝난 것 치우기", "Clear finished")) { Queue.clearDone() }; MainButton(t("닫기", "Close"), onClick = close) }
    }
}
internal fun durText(s: Long) = if (s < 60) t("${s}초 남음", "${s}s left") else if (s < 3600) t("${s / 60}분 남음", "${s / 60} min left") else t("${s / 3600}시간 ${s % 3600 / 60}분 남음", "${s / 3600} h ${s % 3600 / 60} min left")
