package com.namulabs.zipnow

import android.widget.Toast
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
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
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.graphics.drawable.toBitmap
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/* ───────────── 공간 정리 ───────────── */

private fun catIcon(c: Cat) = when (c) { Cat.MAP -> Icons.Outlined.DataUsage; Cat.JUNK -> Icons.Outlined.CleaningServices; Cat.DUPES -> Icons.Outlined.FileCopy; Cat.LARGE -> Icons.Outlined.Inventory2; Cat.UNUSED -> Icons.Outlined.HourglassEmpty; Cat.EMPTY -> Icons.Outlined.FolderOff; Cat.SIMILAR -> Icons.Outlined.PhotoLibrary; Cat.APPS -> Icons.Outlined.Apps; Cat.HISTORY -> Icons.Outlined.History }
private fun catTitle(c: Cat) = when (c) { Cat.APPS -> t("앱 크기", "App sizes"); Cat.HISTORY -> t("정리 기록 · 뺄 폴더", "History · excluded folders"); else -> Clean.catName(c.name.lowercase()) }
private fun ago(d: Int) = if (d % 365 == 0) t("${d / 365}년", "${d / 365} year" + if (d > 365) "s" else "") else t("${d}일", "$d days")
private fun catState(c: Cat): String = when (c) {
    Cat.MAP -> t("어느 폴더가 얼마나 차지하는지", "Which folders take the most")
    Cat.JUNK -> Clean.junk?.let { l -> val a = l.filter { it.auto }.sumOf { it.size }; if (l.isEmpty()) t("없음", "None") else t("지워도 되는 것 ${sizeText(a)}", "${sizeText(a)} safe to remove") } ?: ""
    Cat.LARGE -> Clean.large?.let { t("${it.size}개 · ${sizeText(it.sumOf { x -> x.size })}", "${it.size} · ${sizeText(it.sumOf { x -> x.size })}") } ?: ""
    Cat.UNUSED -> Clean.unused?.let { t("${ago(Clean.days)} 넘게 그대로: ${it.size}개 · ${sizeText(it.sumOf { x -> x.size })}", "Untouched for ${ago(Clean.days)}: ${it.size} · ${sizeText(it.sumOf { x -> x.size })}") } ?: ""
    Cat.EMPTY -> Clean.empty?.let { if (it.isEmpty()) t("없음", "None") else t("${it.size}개", "${it.size}") } ?: ""
    Cat.DUPES -> Clean.dupes?.let { if (it.isEmpty()) t("없음", "None") else t("${it.size}묶음 · 줄일 수 있는 크기 ${sizeText(it.sumOf { g -> g.waste })}", "${it.size} sets · ${sizeText(it.sumOf { g -> g.waste })} to save") } ?: t("내용이 똑같은 파일. 눌러서 찾기", "Files with the same content. Tap to look")
    Cat.SIMILAR -> Clean.similar?.let { t("${it.size}묶음", "${it.size} sets") } ?: t("눌러서 찾기", "Tap to look")
    Cat.APPS -> t("앱마다 앱 · 데이터 · 캐시 크기와 마지막 사용", "App, data and cache size, and last use")
    Cat.HISTORY -> Clean.history.filter { it.freed }.sumOf { it.bytes }.let { if (it > 0) t("지금까지 비운 공간 ${sizeText(it)}", "${sizeText(it)} freed so far") else t("비운 공간이 여기에 쌓입니다", "What you free adds up here") }
}

@Composable
internal fun CleanScreen(act: MainActivity) {
    val p = LocalPal.current; val c = Clean.cat; val side = wide() == Wide.EXPANDED
    BackHandler { if (c == Cat.MAP && Clean.tree != null && Clean.mapAt != Clean.tree!!.path) Clean.mapAt = Clean.mapAt.substringBeforeLast('/').ifEmpty { "/" } else if (c != null && !side) { Clean.cat = null; Clean.stopBusy() } else Ui.back() }
    @Suppress("UNUSED_VARIABLE") val rev = Clean.rev
    if (!side) { if (c == null) CleanHome(act, false) else CatScreen(act, c); return }
    Row(Modifier.fillMaxSize()) { Box(Modifier.width(360.dp)) { CleanHome(act, true) }; VerticalDivider(color = p.border); Box(Modifier.weight(1f)) { if (c == null || (Clean.tree == null && c != Cat.APPS && c != Cat.HISTORY)) Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { Nothing(if (Clean.tree == null) t("검사를 하면 여기에 결과가 나옵니다.", "Results show up here after a scan.") else t("왼쪽에서 볼 것을 고르세요.", "Pick something on the left.")) } else key(c) { CatScreen(act, c) } } }
}

@Composable
private fun CleanHome(act: MainActivity, side: Boolean) {
    val p = LocalPal.current; val tree = Clean.tree
    val roots = Storage.vols.mapNotNull { v -> Places.ofVol(v)?.let { v to it } }
    val cur = roots.firstOrNull { it.second.key == Clean.root?.key } ?: roots.firstOrNull()
    val state = if (Clean.scanning) t("검사하는 중… 파일 ${"%,d".format(Clean.liveFiles)}개 · ${sizeText(Clean.liveBytes)}", "Scanning… ${"%,d".format(Clean.liveFiles)} files · ${sizeText(Clean.liveBytes)}") else tree?.let { t("파일 ${"%,d".format(it.count)}개 · ${sizeText(it.size)} 를 보았습니다.", "Looked at ${"%,d".format(it.count)} files · ${sizeText(it.size)}.") } ?: t("무엇이 공간을 차지하는지 찾아 줍니다.", "Finds what's filling your storage.")
    Page(t("공간 정리", "Clean up"), state, { Ui.back() }.takeIf { !side && Ui.stack.size > 2 }, dock = {
        Dock(null) { if (Clean.scanning) SubButton(t("멈추기", "Stop")) { Clean.stop() } else if (cur != null) MainButton(if (tree == null) t("검사하기", "Scan") else t("다시 검사", "Scan again"), icon = Icons.Filled.Search) { Clean.scan(cur.second) } }
    }) {
        if (roots.size > 1) Chips(roots.map { it.second.key to it.first.name }, cur?.second?.key ?: "") { k -> if (!Clean.scanning) { Clean.root = roots.first { it.second.key == k }.second; Clean.tree = null } }
        cur?.first?.takeIf { it.total > 0 }?.let { v -> Box2 { Body(v.name, bold = true); Bar((1f - v.free.toFloat() / v.total).coerceIn(0f, 1f), color = if (v.free < v.total / 10) p.warn else p.accent); Hint(Storage.label(v)) } }
        if (cur == null) Section(t("먼저 저장소를 열어 주세요", "Open a storage first"), t("파일 크기와 이름만 보고, 어디로도 보내지 않습니다.", "Only sizes and names are read. Nothing leaves the phone.")) { Storage.vols.forEach { v -> VolCard(v) { Ui.volAsk = v } } }
        Clean.error?.let { Body(it, color = p.bad) }
        if (Clean.scanning) { Bar(null); Text(Clean.liveCur, fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
            val m = (Clean.liveTop.firstOrNull()?.second ?: 1L).coerceAtLeast(1); Clean.liveTop.forEach { (n, s) -> Column { Row { Text(n, Modifier.weight(1f), fontSize = 14.sp, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis); Hint(sizeText(s)) }; Bar(s.toFloat() / m) } } }
        val cats = listOfNotNull(Cat.MAP, Cat.JUNK, Cat.DUPES, Cat.LARGE, Cat.UNUSED, Cat.EMPTY, if (Labs.on("similar")) Cat.SIMILAR else null).filter { tree != null } + listOf(Cat.APPS, Cat.HISTORY)
        if (!Clean.scanning) cats.forEach { x -> Row(Modifier.fillMaxWidth().clip(Shape).marked(side && Clean.cat == x).clickable { Clean.stopBusy(); Clean.cat = x }.heightIn(min = 60.dp).padding(horizontal = 10.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(catIcon(x), null, Modifier.size(26.dp), tint = p.accent); Spacer(Modifier.width(14.dp)); Column(Modifier.weight(1f)) { Body(catTitle(x), bold = true); catState(x).let { if (it.isNotEmpty()) Hint(it) } }; if (!side) Icon(Icons.Filled.ChevronRight, null, tint = p.sub) } }
        if (tree != null || Clean.scanning) Hint(t("지우는 것은 모두 먼저 휴지통으로 갑니다. 앱 전용 폴더(Android/data · obb)와 카메라 같은 기본 폴더 자체는 건드리지 않습니다.", "Everything goes to the bin first. App folders (Android/data, obb) and the standard folders themselves are never touched."))
    }
}

@Composable
private fun CatScreen(act: MainActivity, c: Cat) = when (c) {
    Cat.MAP -> MapView(act); Cat.JUNK -> JunkView(); Cat.LARGE, Cat.UNUSED, Cat.EMPTY -> HitsView(act, c); Cat.DUPES -> GroupsView(act, false); Cat.SIMILAR -> GroupsView(act, true); Cat.APPS -> AppsView(act); Cat.HISTORY -> HistoryView()
}
private val back: (() -> Unit)? @Composable get() = if (wide() == Wide.EXPANDED) null else ({ Clean.stopBusy(); Clean.cat = null })

/** 지우기 전에 보여 주는 확인: 몇 개 · 얼마나 · 무엇 */
@Composable
private fun Confirm(kind: String, hits: List<Hit>, groups: List<DupGroup>?, close: () -> Unit, done: () -> Unit) {
    val p = LocalPal.current
    Sheet(close) {
        SheetTitle(t("${hits.size}개를 휴지통으로", "Move ${hits.size} to the bin"), Icons.Outlined.DeleteOutline)
        Body(t("모두 ${sizeText(hits.sumOf { it.size })}. ", "${sizeText(hits.sumOf { it.size })} in total. ") + if (groups != null) t("묶음마다 하나는 남고, 옮기기 직전에 남는 파일이 그대로인지 다시 봅니다.", "One of each set stays, and that it's intact is checked again right before moving.") else "")
        SheetBody { hits.sortedByDescending { it.size }.take(30).forEach { h -> Row { Text(h.path.substringAfter("/emulated/0/").trimStart('/'), Modifier.weight(1f), fontSize = 13.sp, color = p.text, maxLines = 2, overflow = TextOverflow.Ellipsis); Spacer(Modifier.width(8.dp)); Hint(if (h.size > 0) sizeText(h.size) else "") } }; if (hits.size > 30) Hint(t("… 외 ${hits.size - 30}개", "… and ${hits.size - 30} more")) }
        Hint(t("공간은 휴지통을 비울 때 생깁니다.", "The space comes back when the bin is emptied."))
        SheetButtons { QuietButton(t("취소", "Cancel"), onClick = close); MainButton(t("휴지통으로", "Move to bin")) { close(); Clean.remove(kind, hits, groups); done() } }
    }
}

private val kindSizes = listOf(0L, 100L shl 10, 1L shl 20, 10L shl 20, 100L shl 20, 1L shl 30)
private fun szLabel(b: Long) = if (b == 0L) t("모두", "All") else Transfer.size(b).replace(".0", "") + "+"

@Composable
private fun HitRow(act: MainActivity, h: Hit, on: Boolean?, onToggle: () -> Unit, note: String = "") {
    val p = LocalPal.current; val fs = Clean.root?.fs ?: return; val at = remember(h.path) { VPath(fs, h.path) }; val e = remember(h.path) { Ent(h.name, h.dir, h.size, h.time) }; var menu by remember { mutableStateOf(false) }
    Row(Modifier.fillMaxWidth().marked(on == true).clickable(onClick = onToggle).heightIn(min = 56.dp).padding(start = 12.dp), verticalAlignment = Alignment.CenterVertically) {
        if (on != null) { Tick(on); Spacer(Modifier.width(12.dp)) }
        Box(Modifier.clickable { if (h.dir) Cmd.open(at) else View.open(act, at) }) { Thumb(at, e, 40) }; Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f).padding(vertical = 6.dp)) { Text(h.name, fontSize = 15.sp, lineHeight = 19.sp, color = p.text, maxLines = 2, overflow = TextOverflow.Ellipsis); Text(listOf(if (h.dir && h.size == 0L) "" else sizeText(h.size), dateText(h.time), note).filter { it.isNotEmpty() }.joinToString(" · "), fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis); Text(remember(h.path) { at.parent?.let { Places.show(it) } ?: "" }, fontSize = 11.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis) }
        Box { IconBtn(Icons.Filled.MoreVert, t("더보기", "More"), tint = p.sub) { menu = true }; DropdownMenu(menu, { menu = false }, containerColor = p.surface) {
            DropdownMenuItem({ Text(t("파일 화면에서 보기", "Show in Files")) }, { menu = false; Cmd.open(at.parent!!, focus = h.name) })
            if (!h.dir) DropdownMenuItem({ Text(t("열어 보기", "Open")) }, { menu = false; View.open(act, at) })
            DropdownMenuItem({ Text(t("이 폴더는 앞으로 빼기", "Exclude this folder")) }, { menu = false; val d = if (h.dir) h.path else h.path.substringBeforeLast('/'); if (d !in Clean.exclude) { Clean.exclude += d; Clean.resift() } })
        } }
    }
}

@Composable
private fun JunkView() {
    val p = LocalPal.current; val l = Clean.junk; if (l == null) { Waiting(); return }
    var sel by remember(l) { mutableStateOf<Set<String>>(l.filter { it.auto }.flatMap { c -> c.items.map { it.path } }.toHashSet()) }; var open by remember { mutableStateOf<Set<String>>(emptySet()) }; var ask by remember { mutableStateOf(false) }
    val hits = l.flatMap { it.items }.filter { it.path in sel }; val act = LocalContext.current as MainActivity
    Page(catTitle(Cat.JUNK), if (l.isEmpty()) t("치울 것이 없습니다.", "Nothing to clear.") else t("고른 것 ${sizeText(hits.sumOf { it.size })}. 확실한 것만 미리 골라 두었습니다.", "${sizeText(hits.sumOf { it.size })} selected. Only the sure ones are ticked."), back, full = true,
        dock = if (l.isEmpty()) null else ({ Dock(t("${hits.size}개", "${hits.size} items") + " · " + sizeText(hits.sumOf { it.size })) { MainButton(t("휴지통으로", "Move to bin"), enabled = hits.isNotEmpty()) { ask = true } } })) {
        LazyColumn(Modifier.weight(1f)) { l.forEach { c ->
            val all = c.items.all { it.path in sel }
            item(key = "c" + c.id) { Row(Modifier.fillMaxWidth().clickable { open = if (c.id in open) open - c.id else open + c.id }.heightIn(min = 64.dp).padding(horizontal = 12.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(48.dp).clickable { val s = c.items.map { it.path }.toSet(); sel = if (all) sel - s else sel + s }, contentAlignment = Alignment.Center) { Tick(all) }
                Column(Modifier.weight(1f)) { Body(c.name, bold = true); Hint(c.desc) }; Column(horizontalAlignment = Alignment.End) { Body(sizeText(c.size)); Hint(t("${c.items.size}개", "${c.items.size}")) }; Icon(if (c.id in open) Icons.Filled.ExpandLess else Icons.Filled.ExpandMore, null, tint = p.sub) }; HorizontalDivider(color = p.border) }
            if (c.id in open) items(c.items.take(500), key = { it.path }) { h -> HitRow(act, h, h.path in sel, { sel = if (h.path in sel) sel - h.path else sel + h.path }, if (h.dir) t("파일 ${h.files}개", "${h.files} files") else "") }
        } }
    }
    if (ask) Confirm("junk", hits, null, { ask = false }) {}
}

@Composable
private fun HitsView(act: MainActivity, c: Cat) {
    val l = when (c) { Cat.LARGE -> Clean.large; Cat.UNUSED -> Clean.unused; else -> Clean.empty }; if (l == null) { Waiting(); return }
    var cond by remember(c) { mutableStateOf(false) }; var kind by remember(c) { mutableStateOf("") }; var byDate by remember(c) { mutableStateOf(false) }; var sel by remember(c) { mutableStateOf<Set<String>>(emptySet()) }; var ask by remember { mutableStateOf(false) }
    val show = remember(l, kind, byDate) { l.filter { kind.isEmpty() || Kind.of(it.name).name == kind }.let { x -> if (byDate) x.sortedBy { it.time } else x } }; val hits = l.filter { it.path in sel }
    Page(catTitle(c), if (l.isEmpty()) t("해당하는 것이 없습니다.", "Nothing here.") else t("${show.size}개 · ${sizeText(show.sumOf { it.size })}", "${show.size} · ${sizeText(show.sumOf { it.size })}"), back, full = true, actions = { if (show.isNotEmpty()) QuietButton(if (sel.isEmpty()) t("모두 고르기", "Select all") else t("해제", "Clear")) { sel = if (sel.isEmpty()) show.mapTo(HashSet()) { it.path } else emptySet() } },
        dock = if (hits.isEmpty()) null else ({ Dock(t("${hits.size}개 고름", "${hits.size} selected") + if (c == Cat.EMPTY) "" else " · " + sizeText(hits.sumOf { it.size })) { MainButton(t("휴지통으로", "Move to bin")) { ask = true } } })) {
        if (c != Cat.EMPTY) Row(Modifier.padding(start = 16.dp, end = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Hint((if (c == Cat.UNUSED) t("${ago(Clean.days)} 넘게 그대로 · ", "Unchanged for ${ago(Clean.days)} · ") else "") + szLabel(if (c == Cat.LARGE) Clean.largeMin else Clean.unusedMin) + (if (kind.isEmpty()) "" else " · " + Kind.valueOf(kind).label()) + " · " + if (byDate) t("오래된 것부터", "oldest first") else t("큰 것부터", "largest first"), modifier = Modifier.weight(1f))
            QuietButton(if (cond) t("접기", "Hide") else t("조건 바꾸기", "Filter")) { cond = !cond }
        }
        if (c != Cat.EMPTY && cond) Column(Modifier.padding(horizontal = 14.dp, vertical = 4.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            if (c == Cat.UNUSED) { Hint(t("마지막으로 바뀐 지", "Unchanged for")); Chips(listOf(90, 180, 365, 730).map { it.toString() to ago(it) }, Clean.days.toString(), wrap = false) { Clean.days = it.toInt(); Clean.resift() } }
            Chips((if (c == Cat.LARGE) kindSizes.drop(3) else kindSizes.drop(2)).map { it.toString() to szLabel(it) }, (if (c == Cat.LARGE) Clean.largeMin else Clean.unusedMin).toString(), wrap = false) { if (c == Cat.LARGE) Clean.largeMin = it.toLong() else Clean.unusedMin = it.toLong(); Clean.resift() }
            Chips(listOf("" to t("모든 종류", "All types")) + Kind.entries.filter { k -> l.any { Kind.of(it.name) == k } }.map { it.name to it.label() }, kind, wrap = false) { kind = it }
            Chips(listOf("0" to t("큰 것부터", "Largest first"), "1" to t("오래된 것부터", "Oldest first")), if (byDate) "1" else "0", wrap = false) { byDate = it == "1" }
        }
        if (c == Cat.EMPTY) Hint(t("파일이 하나도 없는 폴더입니다. 숨김 폴더와 폰의 기본 폴더는 빼고 찾습니다.", "Folders with no files at all. Hidden and standard folders are left out."), modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp))
        LazyColumn(Modifier.weight(1f)) { if (show.isEmpty()) item { Nothing(t("이 조건에 맞는 것이 없습니다.", "Nothing matches.")) }; items(show, key = { it.path }) { h -> HitRow(act, h, h.path in sel, { sel = if (h.path in sel) sel - h.path else sel + h.path }) } }
    }
    if (ask) Confirm(c.name.lowercase(), hits, null, { ask = false }) { sel = emptySet() }
}

@Composable
private fun GroupsView(act: MainActivity, similar: Boolean) {
    val p = LocalPal.current; val l = if (similar) Clean.similar else Clean.dupes; var sel by remember(similar) { mutableStateOf<Set<String>>(emptySet()) }; var ask by remember { mutableStateOf(false) }; var pick by remember { mutableStateOf(false) }
    LaunchedEffect(l, Clean.keep, Clean.keepDir) { if (l != null && !similar) sel = Dupes.autoSelect(l, Clean.keep, Clean.keepDir) }
    val hits = remember(l, sel) { l.orEmpty().flatMap { it.files }.filter { it.path in sel } }
    Page(catTitle(if (similar) Cat.SIMILAR else Cat.DUPES), Clean.busy ?: l?.let { if (it.isEmpty()) t("찾은 것이 없습니다.", "Nothing found.") else t("${it.size}묶음, 하나씩만 남기면 ${sizeText(it.sumOf { g -> g.waste })} 가 줄어듭니다.", "${it.size} sets. Keeping one of each saves ${sizeText(it.sumOf { g -> g.waste })}.") } ?: if (similar) t("크기 · 압축만 다른 사진도 묶어서 보여 줍니다.", "Groups photos that differ only in size or compression.") else t("크기가 같은 파일끼리 앞뒤 64KB, 그다음 전체 내용을 비교합니다.", "Compares same-size files: first 64 KB at both ends, then everything."), back, full = true,
        dock = { if (hits.isNotEmpty() && Clean.busy == null) Dock(t("${hits.size}개 고름 · ", "${hits.size} selected · ") + sizeText(hits.sumOf { it.size })) { MainButton(t("휴지통으로", "Move to bin")) { ask = true } } else Dock(null) { if (Clean.busy != null) SubButton(t("멈추기", "Stop")) { Clean.stopBusy() } else MainButton(if (l == null) t("찾기 시작", "Start looking") else t("다시 찾기", "Look again"), icon = Icons.Filled.Search) { if (similar) Clean.findSimilar() else Clean.findDupes() } } }) {
        if (Clean.busy != null) Bar(Clean.busyPart, Modifier.padding(horizontal = 16.dp))
        if (!similar) Column(Modifier.padding(horizontal = 14.dp, vertical = 6.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            if (l == null) { Hint(t("이 크기부터", "From this size")); Chips(kindSizes.take(5).map { it.toString() to szLabel(it) }, Clean.dupMin.toString(), wrap = false) { Clean.dupMin = it.toLong(); Clean.save() } }
            Hint(t("묶음마다 남길 파일", "Keep in each set")); Chips(listOf(Keep.OLDEST.name to t("가장 오래된 것", "Oldest"), Keep.NEWEST.name to t("가장 새것", "Newest"), Keep.SHORTEST.name to t("경로가 짧은 것", "Shortest path"), Keep.FOLDER.name to (if (Clean.keepDir.isEmpty()) t("정한 폴더에 있는 것…", "In a folder…") else t("이 폴더 먼저: ", "In: ") + Clean.keepDir.substringAfterLast('/'))), Clean.keep.name, wrap = false) { if (it == Keep.FOLDER.name) pick = true else { Clean.keep = Keep.valueOf(it); Clean.save() } }
        }
        LazyColumn(Modifier.weight(1f)) { l.orEmpty().take(2000).forEach { g ->
            item(key = "g" + g.files[0].path) { Row(Modifier.fillMaxWidth().background(p.surface2).padding(horizontal = 14.dp, vertical = 8.dp)) { Text(t("${g.files.size}개", "${g.files.size} files") + " · " + sizeText(g.size) + if (similar) "" else t(" 씩", " each"), Modifier.weight(1f), fontSize = 13.sp, fontWeight = FontWeight.SemiBold, color = p.text); Hint(t("줄어듦 ", "saves ") + sizeText(g.waste)) } }
            items(g.files, key = { it.path }) { h -> HitRow(act, h, h.path in sel, { if (h.path in sel) sel = sel - h.path else if (g.files.count { it.path in sel } >= g.files.size - 1) Cmd.say(t("묶음마다 하나는 남겨야 합니다", "Keep at least one of each set")) else sel = sel + h.path }, if (h.path in sel) "" else t("남김", "keep")) }
        } }
    }
    if (ask) Confirm(if (similar) "similar" else "dupes", hits, l, { ask = false }) { if (similar) sel = emptySet() }
    if (pick) FolderPick(Clean.root!!, { pick = false }) { Clean.keepDir = it.path; Clean.keep = Keep.FOLDER; Clean.save(); pick = false }
}

/** 폴더 하나 고르기 */
@Composable
internal fun FolderPick(root: VPath, close: () -> Unit, start: VPath = root, top: Boolean = false, done: (VPath) -> Unit) {
    val p = LocalPal.current; var at by remember { mutableStateOf(start) }; val l by produceState<List<Ent>?>(null, at) { value = null; value = withContext(Dispatchers.IO) { runCatching { at.fs.list(at.path).filter { it.dir && !it.link && !it.hidden }.sortedWith { a, b -> Natural.compare(a.name.lowercase(), b.name.lowercase()) } }.getOrDefault(emptyList()) } }
    Sheet(close) {
        SheetTitle(t("폴더 고르기", "Pick a folder")); Hint(Places.show(at))
        LazyColumn(Modifier.heightIn(max = 380.dp).fillMaxWidth()) { if (at.key != root.key) item { Row(Modifier.fillMaxWidth().clickable { at = at.parent!! }.padding(12.dp)) { Icon(Icons.Filled.ArrowUpward, null, tint = p.sub); Spacer(Modifier.width(12.dp)); Body(t("위로", "Up")) } }
            items(l.orEmpty(), key = { it.name }) { e -> Row(Modifier.fillMaxWidth().clickable { at = at / e.name }.padding(12.dp)) { Icon(Icons.Filled.Folder, null, tint = p.accent); Spacer(Modifier.width(12.dp)); Body(e.name) } } }
        SheetButtons { QuietButton(t("취소", "Cancel"), onClick = close); MainButton(t("이 폴더로", "Use this folder"), enabled = top || at.key != root.key) { done(at) } }
    }
}

/** 저장 공간 지도: 네모가 클수록 큰 폴더. 누르면 안으로 */
@Composable
private fun MapView(act: MainActivity) {
    val p = LocalPal.current; val tree = Clean.tree ?: return; val rev = Clean.rev; val d = remember(Clean.mapAt, rev, tree) { find(tree, Clean.mapAt) ?: tree }
    class It1(val name: String, val size: Long, val dir: DirNode?, val time: Long)
    val l = remember(d, rev) { (d.dirs.map { It1(it.name, it.size, it, it.time) } + d.files.map { It1(it.name, it.size, null, it.time) }).filter { it.size > 0 }.sortedByDescending { it.size } }
    val fs = Clean.root!!.fs; var ask by remember { mutableStateOf<Hit?>(null) }
    val hues = if (p.dark) listOf(0xFF7E57A0, 0xFF3F7DB5, 0xFF2E8B78, 0xFF6E8B3D, 0xFFB07A2E, 0xFFB5543F, 0xFFA84B7A, 0xFF5866B8) else listOf(0xFFCDB8E3, 0xFFB4D2EE, 0xFFA9DCCF, 0xFFCBDDA4, 0xFFF0D3A0, 0xFFF1BDB0, 0xFFEDB9D2, 0xFFBFC6F0)
    val measure = androidx.compose.ui.text.rememberTextMeasurer(); val shown = l.take(60)
    Page(catTitle(Cat.MAP), Places.show(VPath(fs, d.path)) + " · " + sizeText(d.size), back, full = true) {
        val sum = d.size.coerceAtLeast(1)
        val map = @Composable { m: Modifier -> BoxWithConstraints(m.padding(horizontal = 12.dp)) {
            val den = androidx.compose.ui.platform.LocalDensity.current; val w = with(den) { maxWidth.toPx() }; val h = with(den) { maxHeight.toPx() }
            val boxes = remember(shown, w, h) { Treemap.layout(shown.map { it.size }, w, h) }
            androidx.compose.foundation.Canvas(Modifier.fillMaxSize().semantics { contentDescription = shown.take(8).joinToString { "${it.name} ${sizeText(it.size)}" } }.pointerInput(boxes) { detectTapGestures { o -> boxes.firstOrNull { o.x >= it.x && o.x < it.x + it.w && o.y >= it.y && o.y < it.y + it.h }?.let { b -> val x = shown[b.index]; if (x.dir != null) Clean.mapAt = Paths2.join(d.path, x.name) else View.open(act, VPath(fs, Paths2.join(d.path, x.name))) } } }) {
                val gap = 1.dp.toPx()
                boxes.forEach { b -> val x = shown[b.index]; if (b.w < 2 || b.h < 2) return@forEach
                    drawRoundRect(if (x.dir == null) p.surface2 else Color(hues[b.index % hues.size]), androidx.compose.ui.geometry.Offset(b.x + gap, b.y + gap), androidx.compose.ui.geometry.Size((b.w - 2 * gap).coerceAtLeast(1f), (b.h - 2 * gap).coerceAtLeast(1f)), androidx.compose.ui.geometry.CornerRadius(4.dp.toPx()))
                    if (b.w > 56.dp.toPx() && b.h > 34.dp.toPx()) { val tx = measure.measure(x.name + "\n" + sizeText(x.size), androidx.compose.ui.text.TextStyle(fontSize = 12.sp, lineHeight = 15.sp, color = p.text), overflow = TextOverflow.Ellipsis, maxLines = 2, constraints = androidx.compose.ui.unit.Constraints(maxWidth = (b.w - 12.dp.toPx()).toInt().coerceAtLeast(1), maxHeight = b.h.toInt().coerceAtLeast(1))); drawText(tx, topLeft = androidx.compose.ui.geometry.Offset(b.x + 6.dp.toPx(), b.y + 5.dp.toPx())) } }
            }
        } }
        val list = @Composable { m: Modifier -> LazyColumn(m) {
            if (d.path != tree.path) item(key = "..") { Row(Modifier.fillMaxWidth().clickable { Clean.mapAt = d.parent?.path ?: tree.path }.heightIn(min = 48.dp).padding(horizontal = 14.dp), verticalAlignment = Alignment.CenterVertically) { Icon(Icons.Filled.ArrowUpward, null, tint = p.sub); Spacer(Modifier.width(14.dp)); Body(t("위로", "Up")) } }
            if (l.isEmpty()) item { Nothing(t("이 폴더에는 크기가 있는 것이 없습니다.", "Nothing with a size in here.")) }
            items(l, key = { (if (it.dir != null) "d" else "f") + it.name }) { x ->
                val path = Paths2.join(d.path, x.name); var menu by remember { mutableStateOf(false) }
                Row(Modifier.fillMaxWidth().clickable { if (x.dir != null) Clean.mapAt = path else View.open(act, VPath(fs, path)) }.heightIn(min = 52.dp).padding(start = 14.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(if (x.dir != null) Icons.Filled.Folder else fileIcon(x.name), null, tint = if (x.dir != null) p.accent else p.sub); Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) { Row { Text(x.name, Modifier.weight(1f), fontSize = 14.sp, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis); Hint((if (x.dir != null) t("${"%,d".format(x.dir.count)}개 · ", "${"%,d".format(x.dir.count)} · ") else "") + sizeText(x.size) + " · ${(x.size * 100 / sum)}%") }; Bar(x.size.toFloat() / sum) }
                    Box { IconBtn(Icons.Filled.MoreVert, t("더보기", "More"), tint = p.sub) { menu = true }; DropdownMenu(menu, { menu = false }, containerColor = p.surface) {
                        DropdownMenuItem({ Text(t("파일 화면에서 보기", "Show in Files")) }, { menu = false; if (x.dir != null) Cmd.open(VPath(fs, path)) else Cmd.open(VPath(fs, d.path), focus = x.name) })
                        if (Guard.cleanable(VPath(fs, path), Clean.exclude)) DropdownMenuItem({ Text(t("휴지통으로", "Move to bin")) }, { menu = false; ask = Hit(path, x.size, x.time, x.dir != null, x.dir?.count ?: 1) })
                        if (x.dir != null) DropdownMenuItem({ Text(t("이 폴더는 앞으로 빼기", "Exclude this folder")) }, { menu = false; if (path !in Clean.exclude) { Clean.exclude += path; Clean.resift() } })
                    } }
                }
            }
        } }
        BoxWithConstraints(Modifier.weight(1f)) { if (maxWidth > 700.dp) Row { map(Modifier.weight(1.3f).fillMaxHeight().padding(bottom = 12.dp)); list(Modifier.weight(1f)) } else Column { map(Modifier.fillMaxWidth().weight(.8f)); Spacer(Modifier.height(8.dp)); list(Modifier.weight(1f)) } }
    }
    ask?.let { h -> Confirm("map", listOf(h), null, { ask = null }) {} }
}

@Composable
private fun AppsView(act: MainActivity) {
    val p = LocalPal.current; val scope = rememberCoroutineScope(); var ok by remember { mutableStateOf(Clean.hasUsage()) }; var by by remember { mutableStateOf("size") }
    LaunchedEffect(Cmd.tick) { ok = Clean.hasUsage(); if (ok) Clean.loadApps() }
    val l = Clean.apps
    Page(catTitle(Cat.APPS), if (!ok) t("앱마다 차지하는 크기를 보려면 권한이 하나 필요합니다.", "Seeing app sizes needs one permission.") else l?.let { t("앱 ${it.size}개 · ${sizeText(it.sumOf { a -> a.total })}, 그 가운데 캐시 ${sizeText(it.sumOf { a -> a.cache })}", "${it.size} apps · ${sizeText(it.sumOf { a -> a.total })}, of which cache ${sizeText(it.sumOf { a -> a.cache })}") } ?: t("크기를 재는 중…", "Measuring…"), back, full = true,
        dock = if (ok && android.os.Build.VERSION.SDK_INT >= 30 && Storage.allAccess) ({ Dock(t("Android 가 한 번 더 묻습니다", "Android asks once more")) { SubButton(t("모든 앱 캐시 비우기", "Clear all app caches")) { runCatching { act.startActivityForResult(android.content.Intent(android.os.storage.StorageManager.ACTION_CLEAR_APP_CACHE), 77) }.onFailure { Cmd.say(t("이 기기는 지원하지 않습니다", "Not supported on this device")) } } } }) else null) {
        if (!ok) { Section(t("사용 정보 접근", "Usage access"), t("설정 화면에서 ZipNow 를 켜고 돌아오세요. 앱의 크기와 마지막으로 쓴 때만 읽고, 어디로도 보내지 않습니다.", "Turn ZipNow on in the screen that opens, then come back. Only app sizes and last-used times are read; nothing is sent."), Modifier.padding(16.dp)) { MainButton(t("허용하러 가기", "Open the setting")) { runCatching { act.startActivity(android.content.Intent(android.provider.Settings.ACTION_USAGE_ACCESS_SETTINGS, android.net.Uri.parse("package:" + act.packageName))) }.onFailure { runCatching { act.startActivity(android.content.Intent(android.provider.Settings.ACTION_USAGE_ACCESS_SETTINGS)) } } } }; return@Page }
        Box(Modifier.padding(horizontal = 14.dp, vertical = 4.dp)) { Chips(listOf("size" to t("큰 것부터", "Largest"), "cache" to t("캐시 많은 것부터", "Most cache"), "old" to t("안 쓴 지 오래된 것부터", "Least recently used")), by, wrap = false) { by = it } }
        if (l == null) Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) { Waiting() }
        else { val s = remember(l, by) { when (by) { "cache" -> l.sortedByDescending { it.cache }; "old" -> l.sortedBy { it.last }; else -> l } }; val pm = act.packageManager
            LazyColumn(Modifier.weight(1f)) { items(s, key = { it.pkg }) { a ->
                val ic by produceState<androidx.compose.ui.graphics.ImageBitmap?>(null, a.pkg) { value = withContext(Dispatchers.IO) { runCatching { pm.getApplicationIcon(a.pkg).toBitmap(96, 96).asImageBitmap() }.getOrNull() } }
                Row(Modifier.fillMaxWidth().clickable { runCatching { act.startActivity(android.content.Intent(android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS, android.net.Uri.parse("package:" + a.pkg))) } }.heightIn(min = 60.dp).padding(start = 14.dp), verticalAlignment = Alignment.CenterVertically) {
                    Box(Modifier.size(40.dp)) { ic?.let { androidx.compose.foundation.Image(it, null, Modifier.fillMaxSize()) } }; Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f).padding(vertical = 6.dp)) { Text(a.label, fontSize = 15.sp, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis); Text(t("앱 ${sizeText(a.app)} · 데이터 ${sizeText(a.data - a.cache)} · 캐시 ${sizeText(a.cache)}", "app ${sizeText(a.app)} · data ${sizeText(a.data - a.cache)} · cache ${sizeText(a.cache)}"), fontSize = 12.sp, color = p.sub, maxLines = 2); Text(if (a.last > 1e11.toLong()) t("마지막 사용 ", "Last used ") + dateText(a.last) else t("쓴 기록 없음", "No record of use"), fontSize = 12.sp, color = p.sub) }
                    Text(sizeText(a.total), fontSize = 14.sp, color = p.text); if (!a.system && a.pkg != act.packageName) IconBtn(Icons.Outlined.Delete, t("앱 지우기", "Uninstall"), tint = p.sub) { runCatching { act.startActivity(android.content.Intent(android.content.Intent.ACTION_DELETE, android.net.Uri.parse("package:" + a.pkg))) } } else Spacer(Modifier.width(14.dp))
                }
            } } }
    }
}

@Composable
private fun HistoryView() {
    val p = LocalPal.current; var pick by remember { mutableStateOf(false) }; val freed = Clean.history.filter { it.freed }.sumOf { it.bytes }
    Page(catTitle(Cat.HISTORY), if (freed > 0) t("휴지통까지 비워 생긴 공간은 모두 ${sizeText(freed)} 입니다.", "Emptying the bin has freed ${sizeText(freed)} in all.") else t("아직 비운 공간이 없습니다.", "Nothing freed yet."), back) {
        Section(t("검사에서 뺄 폴더", "Excluded folders"), t("찾기와 정리에서 이 폴더 안은 보지 않습니다.", "Scans and clean-ups skip these.")) {
            Clean.exclude.toList().forEach { e -> Row(verticalAlignment = Alignment.CenterVertically) { Icon(Icons.Outlined.FolderOff, null, tint = p.sub); Spacer(Modifier.width(10.dp)); Text(e.substringAfter("/emulated/0/"), Modifier.weight(1f), color = p.text, fontSize = 14.sp); IconBtn(Icons.Filled.Close, t("빼기", "Remove"), tint = p.sub) { Clean.exclude -= e; Clean.resift() } } }
            val r = Clean.root ?: Storage.vols.firstNotNullOfOrNull { Places.ofVol(it) }
            if (r != null) SubButton(t("폴더 더하기", "Add a folder"), icon = Icons.Outlined.CreateNewFolder) { Clean.root = r; pick = true }
        }
        Section(t("기록", "History")) {
            if (Clean.history.isEmpty()) Hint(t("정리하면 여기에 남습니다.", "Clean-ups are listed here."))
            Clean.history.take(100).forEach { h -> Row { Column(Modifier.weight(1f)) { Body(Clean.catName(h.what)); Hint(dateText(h.time) + t(" · ${h.files}개", " · ${h.files}")) }; Column(horizontalAlignment = Alignment.End) { Body(sizeText(h.bytes), color = if (h.freed) p.good else p.text); Hint(if (h.freed) t("비움", "freed") else t("휴지통으로", "to the bin")) } } }
            if (Clean.history.isNotEmpty()) QuietButton(t("기록 지우기", "Clear history")) { Clean.clearHistory() }
        }
    }
    if (pick) FolderPick(Clean.root!!, { pick = false }) { if (it.path !in Clean.exclude) Clean.exclude += it.path; Clean.resift(); pick = false }
}

/* ───────────── 휴지통 ───────────── */

@Composable
internal fun TrashScreen() {
    val p = LocalPal.current; BackHandler { Ui.back() }
    var sel by remember { mutableStateOf<Set<String>>(emptySet()) }; var ask by remember { mutableStateOf<List<Trash.Item>?>(null) }
    LaunchedEffect(Cmd.tick, Storage.allAccess, Storage.vols.size) { Clean.loadBin() }
    val l = Clean.bin
    fun k(i: Trash.Item) = i.data.key
    val hit = l.orEmpty().filter { k(it) in sel }
    Page(t("휴지통", "Bin"), Clean.busy ?: l?.let { if (it.isEmpty()) t("비어 있습니다.", "It's empty.") else t("${it.size}개 · ${sizeText(it.sumOf { i -> i.size })}. ", "${it.size} · ${sizeText(it.sumOf { i -> i.size })}. ") + if (Cmd.binDays > 0) t("${Cmd.binDays}일이 지나면 저절로 비웁니다.", "Emptied after ${Cmd.binDays} days.") else t("저절로 비우지 않습니다.", "Never emptied by itself.") }, { Ui.back() }.takeIf { Ui.stack.size > 2 }, full = true,
        actions = { if (!l.isNullOrEmpty()) QuietButton(if (sel.isEmpty()) t("모두 고르기", "Select all") else t("해제", "Clear")) { sel = if (sel.isEmpty()) l.mapTo(HashSet()) { k(it) } else emptySet() } },
        dock = if (l.isNullOrEmpty()) null else ({ if (hit.isEmpty()) Dock(null) { SubButton(t("모두 비우기", "Empty the bin")) { ask = l } } else Dock(t("${hit.size}개 고름", "${hit.size} selected")) { SubButton(t("완전히 지우기", "Delete for good")) { ask = hit }; MainButton(t("되돌리기", "Restore"), icon = Icons.Filled.Restore) { Cmd.restore(hit.map { it.data.parent!!.parent!!.key to it.id }); sel = emptySet() } } })) {
        if (Clean.busy != null) Bar(Clean.busyPart, Modifier.padding(horizontal = 16.dp))
        if (l == null) Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) { Waiting() }
        else LazyColumn(Modifier.weight(1f)) {
            if (l.isEmpty()) item { Nothing(t("지운 파일은 여기에 잠시 머뭅니다. 되돌리거나 완전히 지울 수 있습니다.", "Deleted files wait here. Restore them or delete them for good.")) }
            items(l, key = { k(it) }) { i -> val on = k(i) in sel
                Row(Modifier.fillMaxWidth().marked(on).clickable { sel = if (on) sel - k(i) else sel + k(i) }.heightIn(min = 60.dp).padding(horizontal = 14.dp, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    Tick(on); Spacer(Modifier.width(12.dp)); Thumb(i.data, remember(i.id) { Ent(i.name, i.dir, i.size, i.time) }, 40); Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f)) { Text(i.name, fontSize = 15.sp, color = p.text, maxLines = 2, overflow = TextOverflow.Ellipsis); Text(sizeText(i.size) + (if (i.dir) t(" · 파일 ${i.files}개", " · ${i.files} files") else "") + " · " + dateText(i.time) + if (i.why.isNotEmpty()) " · " + Clean.catName(i.why) else "", fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Text(if (i.known) t("있던 곳: ", "From: ") + i.from.substringBeforeLast('/').substringAfter("/emulated/0").ifEmpty { "/" } else t("있던 곳을 모름 (되돌리면 Download 로)", "Origin unknown (restores to Download)"), fontSize = 11.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                }
            }
        }
    }
    ask?.let { x -> Sheet({ ask = null }) { SheetTitle(t("${x.size}개를 완전히 지울까요?", "Delete ${x.size} for good?"), Icons.Outlined.Delete, p.bad); Body(t("${sizeText(x.sumOf { it.size })} 가 비워집니다. 되돌릴 수 없습니다.", "Frees ${sizeText(x.sumOf { it.size })}. This can't be undone.")); SheetButtons { QuietButton(t("취소", "Cancel")) { ask = null }; MainButton(t("완전히 지우기", "Delete for good"), danger = true) { ask = null; sel = emptySet(); Clean.purge(x) } } } }
}
