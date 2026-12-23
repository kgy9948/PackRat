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
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.*
import androidx.compose.material.icons.filled.*
import androidx.compose.material.icons.outlined.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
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

/* ───────────── 찾기 ───────────── */

/** 찾기 화면의 상태: 화면을 나가도 결과가 남는다 */
internal object Search {
    var root by mutableStateOf<VPath?>(null)
    var name by mutableStateOf(""); var regex by mutableStateOf(false); var case by mutableStateOf(false); var text by mutableStateOf(""); var minMb by mutableStateOf(""); var maxMb by mutableStateOf(""); var days by mutableStateOf("0"); var hidden by mutableStateOf(false)
    val kinds = mutableStateListOf<Kind>()
    var found by mutableStateOf<List<FRow>>(emptyList()); var running by mutableStateOf(false); var looked by mutableIntStateOf(0); var ran by mutableStateOf(false)
    var more by mutableStateOf(false)
    private var ctl: Ctl? = null
    const val MAX = 20000
    fun start(at: VPath) { if (root?.key != at.key) { stop(); root = at; found = emptyList(); ran = false }; Ui.go(Scr.SEARCH) }
    fun stop() { ctl?.cancel(); running = false }
    fun go() {
        val r = root ?: return; stop()
        fun mb(s: String) = s.toDoubleOrNull()?.let { (it * 1048576).toLong() } ?: -1L
        val q = Query(name, regex, case, mb(minMb), mb(maxMb), if (days == "0") 0 else System.currentTimeMillis() - days.toLong() * 86400_000L, 0, kinds.toSet(), text, hidden)
        val c = Ctl(); ctl = c; found = emptyList(); running = true; ran = true; looked = 0
        Queue.scope.launch {
            val got = java.util.Collections.synchronizedList(ArrayList<FRow>())
            val tick = launch { while (true) { delay(300); looked = c.files.get(); if (got.size != found.size) found = synchronized(got) { ArrayList(got) } } }
            try { withContext(Dispatchers.IO) { Finder.run(r, q, c) { p, e -> got += FRow(e, p); if (got.size >= MAX) c.cancel() } } } catch (e: Cancelled) {} catch (e: Exception) { Cmd.say(Transfer.reason(e)) }
            finally { tick.cancel(); if (ctl === c) { looked = c.files.get(); found = synchronized(got) { ArrayList(got) }; running = false } }
        }
    }
}

@Composable
internal fun SearchScreen() {
    val p = LocalPal.current; val ctx = LocalContext.current; val s = Search
    BackHandler { Ui.back() }
    val err = NameMatch.error(s.name, s.regex)
    val form = @Composable { Column(Modifier.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Input(s.name, { s.name = it }, label = t("이름", "Name"), hint = if (s.regex) "^IMG_\\d+" else t("보고서 · *.jpg;*.png", "report · *.jpg;*.png"), error = err, keys = KeyboardOptions(imeAction = androidx.compose.ui.text.input.ImeAction.Search), actions = androidx.compose.foundation.text.KeyboardActions(onSearch = { if (err == null) s.go() }))
        Input(s.text, { s.text = it }, label = t("파일 안의 글", "Text inside files"), hint = t("비워 두면 이름만", "Leave empty to match names only"))
        if (s.more) {
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { Kind.entries.forEach { k -> Chip(k.label(), k in s.kinds) { if (k in s.kinds) s.kinds.remove(k) else s.kinds.add(k) } } }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { Input(s.minMb, { s.minMb = it }, Modifier.weight(1f), label = t("이 크기 이상", "At least"), suffix = "MB", keys = KeyboardOptions(keyboardType = KeyboardType.Decimal)); Input(s.maxMb, { s.maxMb = it }, Modifier.weight(1f), label = t("이 크기 이하", "At most"), suffix = "MB", keys = KeyboardOptions(keyboardType = KeyboardType.Decimal)) }
            Hint(t("바뀐 때", "Changed")); Chips(listOf("0" to t("언제든", "Any time"), "1" to t("하루 안", "Last day"), "7" to t("7일 안", "Last 7 days"), "30" to t("30일 안", "Last 30 days"), "365" to t("1년 안", "Last year")), s.days) { s.days = it }
            CheckLine(t("이름을 정규식으로", "Name is a regular expression"), s.regex) { s.regex = it }
            CheckLine(t("대소문자 구분", "Match case"), s.case) { s.case = it }
            CheckLine(t("숨김 파일도", "Hidden files too"), s.hidden) { s.hidden = it }
        }
        Row(verticalAlignment = Alignment.CenterVertically) { QuietButton(if (s.more) t("조건 접기", "Fewer options") else t("종류 · 크기 · 날짜", "Type · size · date")) { s.more = !s.more }; Spacer(Modifier.weight(1f)); if (s.running) SubButton(t("멈추기", "Stop")) { s.stop() } else MainButton(t("찾기", "Search"), icon = Icons.Filled.Search, enabled = err == null) { s.go() } }
    } }
    val list = @Composable { m: Modifier -> LazyColumn(m.fillMaxWidth()) {
        if (s.ran && !s.running && s.found.isEmpty()) item { Nothing(t("찾은 것이 없습니다. 조건을 줄여 보세요.", "Nothing found. Try fewer conditions.")) }
        items(s.found, key = { it.key }) { r -> Row(Modifier.fillMaxWidth().clickable { val x = r.at!!; Ui.back(); Cmd.pane.go(if (r.ent.dir) x else x.parent!!, focus = if (r.ent.dir) null else x.name) }.padding(horizontal = 12.dp, vertical = 7.dp), verticalAlignment = Alignment.CenterVertically) {
            Thumb(r.at!!, r.ent, 38); Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) { Text(r.ent.name, fontSize = 15.sp, color = p.text, maxLines = 2, overflow = TextOverflow.Ellipsis); Text((if (r.ent.dir) "" else sizeText(r.ent.size) + " · ") + (r.at.parent?.let { Places.show(it) } ?: ""), fontSize = 12.sp, color = p.sub, maxLines = 2, overflow = TextOverflow.Ellipsis) }
        } }
    } }
    val state = if (s.running) t("${s.looked}개를 보았고 ${s.found.size}개를 찾았습니다…", "Looked at ${s.looked}, found ${s.found.size}…") else if (s.ran) t("${s.found.size}개를 찾았습니다.", "Found ${s.found.size}.") + if (s.found.size >= Search.MAX) t(" (여기까지만 보여 줍니다)", " (showing up to here)") else "" else s.root?.let { t("찾을 곳: ", "In: ") + Places.show(it) }
    Page(t("찾기", "Search"), state, { Ui.back() }, full = true, dock = if (s.found.isEmpty()) null else ({ Dock(null) { MainButton(t("창에 모아 보기 (고르고 옮기기)", "Show in the pane (select, move…)")) { val l = s.found; val nm = t("찾은 것: ", "Found: ") + s.name.ifEmpty { s.text }; Ui.back(); Cmd.pane.show(nm, l) } } })) {
        if (wide() == Wide.EXPANDED) Row(Modifier.weight(1f)) { Column(Modifier.width(380.dp).fillMaxHeight().verticalScroll2()) { form() }; VerticalDivider(color = p.border); list(Modifier.weight(1f)) }
        else { Column(Modifier.weight(1f, fill = false).verticalScroll2()) { form() }; HorizontalDivider(color = p.border); list(Modifier.weight(if (s.more) .8f else 1.6f)) }
    }
}
@Composable private fun Modifier.verticalScroll2() = this.then(Modifier.verticalScroll(rememberScrollState()))

/* ───────────── 두 폴더 비교 · 맞추기 ───────────── */

internal object SyncState {
    var left by mutableStateOf<VPath?>(null); var right by mutableStateOf<VPath?>(null)
    var rows by mutableStateOf<List<DiffRow>?>(null); var running by mutableStateOf(false); var looked by mutableIntStateOf(0); var err by mutableStateOf<String?>(null)
    var mode by mutableStateOf(SyncMode.TO_RIGHT); var mirror by mutableStateOf(false); var content by mutableStateOf(false); var hidden by mutableStateOf(false); var same by mutableStateOf(false)
    /** 줄마다 손으로 바꾼 것 */
    val over = mutableStateMapOf<String, SyncAct>()
    private var ctl: Ctl? = null
    fun start(l: VPath, r: VPath) { left = l; right = r; rows = null; over.clear(); err = null; if (mode == SyncMode.BOTH && !Labs.on("syncBoth")) mode = SyncMode.TO_RIGHT; Ui.go(Scr.SYNC); compare() }
    fun stop() { ctl?.cancel(); running = false }
    fun compare() {
        val l = left ?: return; val r = right ?: return; stop(); val c = Ctl(); ctl = c; running = true; rows = null; over.clear(); err = null; looked = 0
        if (l.isIn(r) || r.isIn(l)) { err = t("한 폴더가 다른 폴더 안에 있어 비교할 수 없습니다", "One folder is inside the other"); running = false; return }
        Queue.scope.launch {
            val tick = launch { while (true) { delay(250); looked = c.files.get() } }
            try { val x = withContext(Dispatchers.IO) { Compare.run(l, r, c, content, hidden) }; if (ctl === c) rows = x } catch (e: Cancelled) {} catch (e: Exception) { if (ctl === c) err = Transfer.reason(e) } finally { tick.cancel(); if (ctl === c) running = false }
        }
    }
    fun act(r: DiffRow) = over[r.rel] ?: Compare.plan(r, mode, mirror)
    fun run() {
        val l = left ?: return; val r = right ?: return; val x = rows.orEmpty().map { it to act(it) }
        val (copy, del) = Compare.jobs(l, r, x)
        if (copy.isNotEmpty()) Queue.add(JobKind.COPY, copy, t("맞추기: ${copy.size}개 복사", "Sync: copy ${copy.size}"), Policy.OVERWRITE, Cmd.verify)
        if (del.isNotEmpty()) Cmd.remove(del.map { it.src }, bin = Cmd.canBin(del.map { it.src }))
        Ui.back()
    }
}

@Composable
internal fun SyncScreen() {
    val p = LocalPal.current; val s = SyncState; BackHandler { s.stop(); Ui.back() }
    val rows = s.rows; val show = remember(rows, s.same) { rows.orEmpty().filter { s.same || it.state != DiffRow.State.SAME } }
    val acts = rows.orEmpty().map { s.act(it) }; val r = acts.count { it == SyncAct.TO_RIGHT }; val l = acts.count { it == SyncAct.TO_LEFT }; val d = acts.count { it == SyncAct.DEL_LEFT || it == SyncAct.DEL_RIGHT }
    var ask by remember { mutableStateOf(false) }
    val todo = listOfNotNull(if (r > 0) t("→ ${r}개", "→ $r") else null, if (l > 0) t("← ${l}개", "← $l") else null, if (d > 0) t("휴지통 ${d}개", "bin $d") else null).joinToString(" · ")
    Page(t("두 폴더 맞추기", "Compare & sync"), if (s.running) t("비교하는 중… ${s.looked}개", "Comparing… ${s.looked}") else s.err ?: rows?.let { x -> val n = x.count { it.state != DiffRow.State.SAME }; if (n == 0) t("두 폴더가 같습니다.", "Both folders are the same.") else t("다른 것이 ${n}개 있습니다.", "$n differences.") }, { s.stop(); Ui.back() }, full = true,
        actions = { IconBtn(Icons.Outlined.Refresh, t("다시 비교", "Compare again"), tint = p.sub) { s.compare() } },
        dock = if (r + l + d == 0) null else ({ Dock(todo) { MainButton(t("이대로 맞추기", "Sync now"), icon = Icons.Outlined.Sync) { ask = true } } })) {
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) { listOf("①" to s.left, "②" to s.right).forEach { (n, x) -> Column(Modifier.weight(1f)) { Text("$n ${x?.let { Places.title(it) } ?: ""}", fontWeight = FontWeight.SemiBold, fontSize = 15.sp, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis); Text(x?.let { Places.show(it) } ?: "", fontSize = 11.sp, color = p.sub, maxLines = 2, overflow = TextOverflow.Ellipsis) } } }
            Chips(listOf(SyncMode.TO_RIGHT.name to t("① → ② 보내기", "① → ② send"), SyncMode.TO_LEFT.name to t("① ← ② 가져오기", "① ← ② fetch"), SyncMode.BOTH.name to t("양쪽을 서로", "Both ways")).filter { it.first != SyncMode.BOTH.name || Labs.on("syncBoth") }, s.mode.name, wrap = false) { s.mode = SyncMode.valueOf(it); s.over.clear() }
            Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                if (s.mode != SyncMode.BOTH) Chip(t("없는 것은 지워 똑같게", "Mirror (remove extras)"), s.mirror) { s.mirror = !s.mirror; s.over.clear() }
                Chip(t("내용까지 비교", "Compare contents"), s.content) { s.content = !s.content; s.compare() }; Chip(t("숨김 파일도", "Hidden too"), s.hidden) { s.hidden = !s.hidden; s.compare() }; Chip(t("같은 것도 보기", "Show equal"), s.same) { s.same = !s.same }
            }
            Hint(if (s.mode == SyncMode.BOTH) t("한쪽에만 있는 것은 서로 채우고, 다르면 새것을 보냅니다. 지우지는 않습니다.", "Fills in what's missing on each side and sends the newer version. Nothing is deleted.") else if (s.mirror) t("받는 쪽에만 있는 것은 휴지통으로 보내 똑같이 만듭니다.", "Extras on the receiving side go to the bin, making both identical.") else t("받는 쪽이 더 새것이면 건드리지 않습니다. 줄을 누르면 하나씩 바꿀 수 있습니다.", "Newer files on the receiving side are left alone. Tap a line to change it."))
        }
        HorizontalDivider(Modifier.padding(top = 8.dp), color = p.border)
        if (s.running) Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) { Waiting() }
        else LazyColumn(Modifier.weight(1f)) {
            items(show, key = { it.rel }) { x ->
                val a = s.act(x)
                Row(Modifier.fillMaxWidth().clickable { val c = Compare.choices(x); s.over[x.rel] = c[(c.indexOf(a) + 1) % c.size] }.heightIn(min = 52.dp).padding(horizontal = 14.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(if (x.dir) Icons.Filled.Folder else fileIcon(x.rel), null, Modifier.size(22.dp), tint = if (x.dir) p.accent else p.sub); Spacer(Modifier.width(10.dp))
                    Column(Modifier.weight(1f)) { Text(x.rel, fontSize = 14.sp, color = p.text, maxLines = 2, overflow = TextOverflow.Ellipsis)
                        Text(when (x.state) { DiffRow.State.LEFT_ONLY -> t("①에만 있음", "Only in ①"); DiffRow.State.RIGHT_ONLY -> t("②에만 있음", "Only in ②"); DiffRow.State.LEFT_NEWER -> t("①이 새것", "① is newer"); DiffRow.State.RIGHT_NEWER -> t("②가 새것", "② is newer"); DiffRow.State.DIFFERENT -> t("다름 (어느 쪽이 새것인지 모름)", "Different (can't tell which is newer)"); DiffRow.State.SAME -> t("같음", "Same") }
                            + (if (!x.dir) listOfNotNull(x.left, x.right).joinToString(" / ", " · ") { sizeText(it.size) } else ""), fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                    val (txt, col) = when (a) { SyncAct.TO_RIGHT -> "① → ②" to p.accent; SyncAct.TO_LEFT -> "① ← ②" to p.accent2; SyncAct.DEL_LEFT -> t("① 지움", "del ①") to p.bad; SyncAct.DEL_RIGHT -> t("② 지움", "del ②") to p.bad; SyncAct.NONE -> t("그대로", "leave") to p.sub }
                    Text(txt, Modifier.widthIn(min = 64.dp), fontSize = 13.sp, color = col, textAlign = TextAlign.End, fontWeight = FontWeight.SemiBold)
                }
            }
        }
    }
    if (ask) Sheet({ ask = false }) {
        SheetTitle(t("이대로 맞출까요?", "Sync like this?"), Icons.Outlined.Sync)
        if (r > 0) Body(t("① → ② 복사 ${r}개 (다른 파일은 덮어씀)", "Copy $r from ① to ② (replaces different files)")); if (l > 0) Body(t("② → ① 복사 ${l}개 (다른 파일은 덮어씀)", "Copy $l from ② to ① (replaces different files)"))
        if (d > 0) Body(t("휴지통으로 ${d}개", "Move $d to the bin"), color = p.bad)
        SheetButtons { QuietButton(t("취소", "Cancel")) { ask = false }; MainButton(t("맞추기", "Sync")) { ask = false; s.run() } }
    }
}

/* ───────────── 여러 개 이름 바꾸기 ───────────── */

internal object RenameState {
    var dir by mutableStateOf<VPath?>(null); var items by mutableStateOf<List<Ent>>(emptyList()); var taken by mutableStateOf<Set<String>>(emptySet())
    var name by mutableStateOf("[N]"); var ext by mutableStateOf("[E]"); var find by mutableStateOf(""); var repl by mutableStateOf(""); var regex by mutableStateOf(false); var case by mutableStateOf(false); var letters by mutableStateOf(RenameRule.Case.KEEP)
    var start by mutableStateOf("1"); var step by mutableStateOf("1"); var digits by mutableStateOf("1"); var err by mutableStateOf<String?>(null)
    fun start(d: VPath, l: List<Ent>) { dir = d; items = l; name = "[N]"; ext = "[E]"; find = ""; repl = ""; err = null; taken = emptySet(); Ui.go(Scr.RENAME)
        Queue.scope.launch { val own = l.mapTo(HashSet()) { it.name.lowercase() }; taken = withContext(Dispatchers.IO) { runCatching { d.fs.list(d.path) }.getOrDefault(emptyList()).map { it.name.lowercase() }.filterTo(HashSet()) { it !in own } } } }
    fun rule() = RenameRule(name, ext, find, repl, regex, case, letters, start.toIntOrNull() ?: 1, step.toIntOrNull() ?: 1, (digits.toIntOrNull() ?: 1).coerceIn(1, 9))
}

@Composable
internal fun RenameScreen() {
    val p = LocalPal.current; val s = RenameState; val d = s.dir ?: return; val scope = rememberCoroutineScope(); BackHandler { Ui.back() }
    val rule = s.rule(); val rows = remember(s.items, s.taken, s.name, s.ext, s.find, s.repl, s.regex, s.case, s.letters, s.start, s.step, s.digits) { MultiRename.preview(s.items, rule, Places.title(d), s.taken) }
    val n = rows.count { it.changed }; val bad = rows.count { it.error != null }; var busy by remember { mutableStateOf(false) }; var undo by remember { mutableStateOf(false) }
    fun run(dir: VPath, pairs: List<Pair<String, String>>, keep: Boolean) { busy = true; scope.launch {
        val r = withContext(Dispatchers.IO) { runCatching { MultiRename.apply(dir, pairs) } }; busy = false; Cmd.tick++
        r.onSuccess { u -> if (keep) Cmd.saveUndos(listOf(Cmd.RenameUndo(dir.key, u, System.currentTimeMillis())) + Cmd.undos()); Cmd.panes.forEach { it.sel = emptySet() }; Cmd.say(t("${pairs.count { it.first != it.second }}개의 이름을 바꿨습니다", "${pairs.count { it.first != it.second }} renamed")); Ui.back() }.onFailure { s.err = Transfer.reason(it) + t(" (모두 원래 이름으로 돌려놓았습니다)", " (everything was put back)") } } }
    val form = @Composable { Column(Modifier.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { Input(s.name, { s.name = it }, Modifier.weight(2.4f), label = t("새 이름", "Name pattern")); Input(s.ext, { s.ext = it }, Modifier.weight(1f), label = t("확장자", "Extension")) }
        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) { listOf("[N]" to t("이름", "name"), "[C]" to t("번호", "number"), "[YMD]" to t("날짜", "date"), "[hms]" to t("시각", "time"), "[P]" to t("폴더", "folder"), "[N1-4]" to t("앞 4글자", "first 4")).forEach { (k, l) -> Chip("$k $l", false) { s.name += k } } }
        if ("[C]" in s.name || "[C]" in s.ext) Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { val k = KeyboardOptions(keyboardType = KeyboardType.Number); Input(s.start, { s.start = it }, Modifier.weight(1f), label = t("시작", "Start"), keys = k); Input(s.step, { s.step = it }, Modifier.weight(1f), label = t("간격", "Step"), keys = k); Input(s.digits, { s.digits = it }, Modifier.weight(1f), label = t("자릿수", "Digits"), keys = k) }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { Input(s.find, { s.find = it }, Modifier.weight(1f), label = t("찾을 글자", "Find"), error = MultiRename.badRegex(rule)); Input(s.repl, { s.repl = it }, Modifier.weight(1f), label = t("바꿀 글자", "Replace with")) }
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Chip(t("정규식", "Regex"), s.regex) { s.regex = !s.regex }; Chip(t("대소문자 구분", "Match case"), s.case) { s.case = !s.case }
            listOf(RenameRule.Case.LOWER to "abc", RenameRule.Case.UPPER to "ABC", RenameRule.Case.TITLE to "Abc").forEach { (c, l) -> Chip(l, s.letters == c) { s.letters = if (s.letters == c) RenameRule.Case.KEEP else c } }
        }
        s.err?.let { Hint(it, p.bad) }
    } }
    val list = @Composable { m: Modifier -> LazyColumn(m.fillMaxWidth(), contentPadding = PaddingValues(vertical = 6.dp)) { items(rows, key = { it.old }) { r -> Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 6.dp)) {
        Text(r.old, fontSize = 13.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis); Text("→ " + r.new, fontSize = 15.sp, color = if (r.error != null) p.bad else if (r.changed) p.text else p.sub, fontWeight = if (r.changed) FontWeight.SemiBold else null); r.error?.let { Hint(it, p.bad) } } } } }
    Page(t("여러 개 이름 바꾸기", "Multi-rename"), if (bad > 0) t("${bad}개에 문제가 있습니다.", "$bad have a problem.") else t("${s.items.size}개 가운데 ${n}개가 바뀝니다.", "$n of ${s.items.size} will change."), { Ui.back() }, full = true,
        actions = { if (Cmd.undos().isNotEmpty()) IconBtn(Icons.AutoMirrored.Outlined.Undo, t("지난 이름 바꾸기 되돌리기", "Undo an earlier rename"), tint = p.sub) { undo = true } },
        dock = { Dock(null) { MainButton(t("${n}개 바꾸기", "Rename $n"), enabled = n > 0 && bad == 0 && !busy) { run(d, rows.map { it.old to it.new }, true) } } }) {
        if (wide() == Wide.EXPANDED) Row(Modifier.weight(1f)) { Column(Modifier.width(400.dp).fillMaxHeight().verticalScroll2()) { form() }; VerticalDivider(color = p.border); list(Modifier.weight(1f)) }
        else { Column(Modifier.weight(1f, fill = false).verticalScroll2()) { form() }; HorizontalDivider(Modifier.padding(top = 8.dp), color = p.border); list(Modifier.weight(.9f)) }
    }
    if (undo) Sheet({ undo = false }) {
        SheetTitle(t("이름 되돌리기", "Undo renames"))
        SheetBody { Cmd.undos().forEach { u -> val x = Places.find(u.dir); Box2(onClick = if (x == null) null else ({ undo = false; Cmd.saveUndos(Cmd.undos().filter { it.time != u.time }); run(x, u.pairs, false) }), pad = 12.dp) { Body(dateText(u.time) + " · " + t("${u.pairs.size}개", "${u.pairs.size}"), bold = true); Hint(x?.let { Places.show(it) } ?: t("지금은 없는 폴더", "Folder not available")); Hint(u.pairs.take(2).joinToString("\n") { it.first + " → " + it.second }) } } }
        SheetButtons { QuietButton(t("닫기", "Close")) { undo = false } }
    }
}
