package com.namulabs.zipnow

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.focusable
import androidx.compose.foundation.gestures.detectDragGesturesAfterLongPress
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.hoverable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.*
import androidx.compose.material.icons.automirrored.outlined.*
import androidx.compose.material.icons.filled.*
import androidx.compose.material.icons.outlined.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.key.*
import androidx.compose.ui.input.pointer.PointerEventType
import androidx.compose.ui.input.pointer.isSecondaryPressed
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.namulabs.zipnow.core.*
import kotlin.math.roundToInt

/** 창 사이로 끌기: 끄는 것 · 손가락 자리 · 놓을 수 있는 자리들 */
private object Drag {
    var items by mutableStateOf<List<VPath>?>(null)
    var pos by mutableStateOf(Offset.Zero)
    var from = 0
    val panes = HashMap<Int, Rect>()
    var strip: Rect? = null
    /** 그 창 안에서 손가락 밑에 있는 폴더 줄 */
    val folderAt = HashMap<Int, (Offset) -> VPath?>()
    fun target(): VPath? {
        items ?: return null
        strip?.let { if (it.contains(pos)) return Cmd.other.at }
        for ((i, r) in panes) if (r.contains(pos)) { val f = folderAt[i]?.invoke(pos); if (f != null && items!!.none { f.isIn(it) }) return f; return if (i == from) null else Cmd.panes[i].at }
        return null
    }
    val over by derivedStateOf { target()?.key }
}

/** 커맨더에서 하는 일들 (단추 · 키보드 · 메뉴가 함께 씀) */
internal object Do {
    /** 고른 것. 없으면 키보드 자리에 있는 것 */
    fun rows(): List<FRow> { val p = Cmd.pane; return p.chosen().ifEmpty { if (Cmd.byKey) listOfNotNull(p.rows?.getOrNull(p.cursor)) else emptyList() } }
    fun paths() = rows().map { Cmd.pane.path(it) }
    private fun pairs() = rows().map { Cmd.pane.path(it) to it.ent }
    fun open(ctx: android.content.Context, pane: Pane, r: FRow) {
        val p = pane.path(r)
        when {
            r.ent.dir -> pane.go(p)
            r.ent.link -> runCatching { java.io.File(p.path).canonicalFile }.getOrNull()?.takeIf { p.fs === LocalFs }?.let { if (it.isDirectory) pane.go(VPath(LocalFs, it.path)) else View.open(ctx, VPath(LocalFs, it.path)) }
            r.isArchive -> Cmd.enterArchive(ctx, pane, p)
            Kind.of(r.ent.name).let { it == Kind.IMAGE || it == Kind.VIDEO || it == Kind.AUDIO } || Kind.isText(r.ent.name) -> View.open(ctx, p)
            else -> openWith(ctx, p)
        }
    }
    fun view(ctx: android.content.Context) { val r = rows().firstOrNull() ?: return; if (r.ent.dir) Cmd.dlg = Dlg.Props(pairs()) else View.open(ctx, Cmd.pane.path(r)) }
    fun edit(ctx: android.content.Context) { val r = rows().firstOrNull { !it.ent.dir } ?: return; View.open(ctx, Cmd.pane.path(r), edit = true) }
    fun copy(move: Boolean) { val l = paths(); val to = Cmd.other.at ?: return; if (l.isNotEmpty()) Cmd.dlg = Dlg.CopyTo(l, move, to) }
    fun mkdir() { Cmd.pane.at?.let { Cmd.dlg = Dlg.NewItem(it, true) } }
    fun delete() { val l = pairs(); if (l.isNotEmpty()) Cmd.dlg = Dlg.Delete(l) }
    fun rename() { val l = pairs(); if (l.size == 1) Cmd.dlg = Dlg.Rename(l[0].first, l[0].second) else if (l.size > 1) multi() }
    fun multi() { val l = rows(); val at = Cmd.pane.at ?: return; if (l.isEmpty()) return; if (Cmd.pane.tab?.results != null && l.map { it.at?.parent?.key }.distinct().size > 1) { Cmd.say(t("한 폴더 안의 것만 함께 바꿀 수 있습니다", "Items must be in the same folder")); return }; RenameState.start(l.first().at?.parent ?: at, l.map { it.ent }) }
    fun zip(act: MainActivity) {
        val pn = Cmd.pane; val at = pn.at ?: return; val l = pairs(); if (l.isEmpty()) return
        if (l.any { !Places.canAsk(it.first) }) { Cmd.say(t("압축 파일 안 · 앱 폴더의 것은 먼저 복사해 꺼낸 뒤 압축하세요", "Copy these out first, then compress them")); return }
        Ui.newCompress(l.map { pickOf(it.first, it.second) }, if (Places.canAsk(at)) at else null, Cmd.other.at)
    }
    fun props() { val l = pairs(); if (l.isNotEmpty()) Cmd.dlg = Dlg.Props(l) else Cmd.pane.at?.let { a -> Cmd.dlg = Dlg.Props(listOf(a to (a.stat() ?: Ent(a.name, true, -1, 0)))) } }
}

@Composable
internal fun CommanderScreen(act: MainActivity) {
    val p = LocalPal.current; val ctx = LocalContext.current
    LaunchedEffect(Storage.allAccess, Storage.vols.size) { Cmd.ensure() }
    // 다른 앱 · 끝난 작업이 바꾼 것을 다시 읽기
    LaunchedEffect(Cmd.tick) { Cmd.panes.forEach { if (it.rows != null) it.load() } }
    if (Cmd.pane.at == null) { NoAccess(act); return }
    BackHandler {
        val pn = Cmd.pane
        if (Drag.items != null) Drag.items = null else if (pn.sel.isNotEmpty()) pn.sel = emptySet() else if (pn.filter.isNotEmpty()) { pn.filter = ""; pn.rearrange() } else if (!pn.up()) Ui.back()
    }
    val focus = remember { FocusRequester() }
    LaunchedEffect(Cmd.dlg == null) { if (Cmd.dlg == null) runCatching { focus.requestFocus() } }
    BoxWithConstraints(Modifier.fillMaxSize().focusRequester(focus).focusable().onKeyEvent { keys(it, act) }) {
        val wideNow = maxWidth >= 600.dp; val phone = wide() == Wide.COMPACT
        val both = Cmd.layout == "both" || Cmd.layout == "auto" && wideNow
        val stacked = both && !wideNow
        Column(Modifier.fillMaxSize()) {
            if (!phone) TopRow(act, both) else if (!both) PaneSwitch(Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 6.dp))
            JobStrip()
            when {
                !both -> {
                    val pager = rememberPagerState(Cmd.active) { 2 }
                    LaunchedEffect(Cmd.active) { if (pager.currentPage != Cmd.active) pager.animateScrollToPage(Cmd.active) }
                    LaunchedEffect(pager.settledPage) { if (Cmd.active != pager.settledPage) { Cmd.active = pager.settledPage; Cmd.saveTabs() } }
                    HorizontalPager(pager, Modifier.weight(1f), beyondViewportPageCount = 1, userScrollEnabled = Drag.items == null) { i -> PaneView(act, Cmd.panes[i], true, false, phone, Modifier.fillMaxSize()) }
                }
                stacked -> Column(Modifier.weight(1f)) {
                    var h by remember { mutableIntStateOf(1) }
                    Column(Modifier.weight(1f).onGloballyPositioned { h = it.size.height }) {
                        PaneView(act, Cmd.panes[0], Cmd.active == 0, true, phone, Modifier.weight(Cmd.split))
                        Divider2(false) { Cmd.split = (Cmd.split + it / h).coerceIn(.2f, .8f) }
                        PaneView(act, Cmd.panes[1], Cmd.active == 1, true, phone, Modifier.weight(1 - Cmd.split))
                    }
                }
                else -> {
                    var w by remember { mutableIntStateOf(1) }
                    Row(Modifier.weight(1f).onGloballyPositioned { w = it.size.width }) {
                        PaneView(act, Cmd.panes[0], Cmd.active == 0, true, phone, Modifier.weight(Cmd.split))
                        Divider2(true) { Cmd.split = (Cmd.split + it / w).coerceIn(.2f, .8f) }
                        PaneView(act, Cmd.panes[1], Cmd.active == 1, true, phone, Modifier.weight(1 - Cmd.split))
                    }
                }
            }
            // 고른 것이 있을 때만 받는 창과 할 일을 보여 준다 (휴대폰). 없으면 폴더에서 하는 일
            val picked = Cmd.pane.sel.isNotEmpty() || Drag.items != null
            if (!both && picked) TargetStrip() else SideEffect { Drag.strip = null }
            if (phone) PhoneBar(act, picked) else KeyBar(act)
        }
        // 끄는 것 그림
        Drag.items?.let { l ->
            var base by remember { mutableStateOf(Offset.Zero) }
            Box(Modifier.fillMaxSize().onGloballyPositioned { base = it.positionInRoot() }) {
                Surface(Modifier.offset { IntOffset((Drag.pos.x - base.x).roundToInt() - 40, (Drag.pos.y - base.y).roundToInt() - 120) }, shape = RoundedCornerShape(12.dp), color = p.surface, border = androidx.compose.foundation.BorderStroke(1.5.dp, if (Drag.over != null) p.accent else p.ctl), shadowElevation = 6.dp) {
                    Text((if (l.size == 1) l[0].name.take(24) else t("${l.size}개", "${l.size} items")) + (Drag.target()?.let { " → " + Places.title(it) } ?: ""), Modifier.padding(horizontal = 14.dp, vertical = 9.dp), fontSize = 14.sp, color = p.text)
                }
            }
        }
        // 방금 휴지통으로 보낸 것 되돌리기
        Cmd.undo?.let { u ->
            LaunchedEffect(u) { kotlinx.coroutines.delay(7000); if (Cmd.undo === u) Cmd.undo = null }
            Surface(Modifier.align(Alignment.BottomCenter).padding(bottom = 68.dp, start = 12.dp, end = 12.dp).widthIn(max = 520.dp), shape = Shape, color = p.text, shadowElevation = 6.dp) {
                Row(Modifier.padding(start = 16.dp, end = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(t("${u.size}개를 휴지통으로 옮겼습니다", "${u.size} moved to the bin"), Modifier.weight(1f, fill = false), color = p.window, fontSize = 14.sp)
                    TextButton({ Cmd.undo = null; Cmd.restore(u) }, Modifier.heightIn(min = 48.dp)) { Text(t("되돌리기", "Undo"), color = p.window, fontWeight = FontWeight.Bold) }
                }
            }
        }
    }
    CmdDialogs(act)
    if (moreOpen) MoreSheet(act)
    if (viewOpen) ViewSheet()
}
private var moreOpen by mutableStateOf(false)
private var viewOpen by mutableStateOf(false)

@Composable
private fun NoAccess(act: MainActivity) = Page(t("파일", "Files"), t("아직 볼 수 있는 저장소가 없습니다.", "No storage is open to PackRat yet."), { Ui.back() }) {
    BackHandler { Ui.back() }
    Section(t("먼저 저장소를 열어 주세요", "Open a storage first"), t("두 창에서 파일을 보고 옮기려면 접근할 권한이 필요합니다. 파일은 폰 밖으로 나가지 않습니다.", "Browsing and moving files needs access. Your files never leave the phone.")) {
        Storage.vols.forEach { v -> VolCard(v) { if (!Cmd.openVol(v)) Ui.volAsk = v } }
        SubButton(t("다른 앱 · 클라우드 폴더 더하기", "Add a folder from another app or cloud")) { act.pickExtra() }
    }
}

@Composable
private fun Divider2(vertical: Boolean, onDrag: (Float) -> Unit) {
    val p = LocalPal.current
    Box((if (vertical) Modifier.width(16.dp).fillMaxHeight() else Modifier.height(16.dp).fillMaxWidth()).pointerInput(vertical) {
        if (vertical) detectHorizontalDragGestures(onDragEnd = { Cmd.save() }) { c, d -> c.consume(); onDrag(d) } else detectVerticalDragGestures(onDragEnd = { Cmd.save() }) { c, d -> c.consume(); onDrag(d) }
    }, contentAlignment = Alignment.Center) {
        if (vertical) VerticalDivider(color = p.border) else HorizontalDivider(color = p.border)
        Box((if (vertical) Modifier.size(4.dp, 36.dp) else Modifier.size(36.dp, 4.dp)).clip(CircleShape).background(p.ctl))
    }
}

@Composable
private fun TopRow(act: MainActivity, both: Boolean) {
    val p = LocalPal.current
    Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        if (wide() != Wide.EXPANDED) IconBtn(Icons.Outlined.Home, t("처음 화면", "Home"), tint = p.sub) { Ui.home() }
        if (both) Text(t("파일", "Files"), Modifier.weight(1f).padding(horizontal = 12.dp), fontSize = 19.sp, fontWeight = FontWeight.Bold, color = p.text, fontFamily = if (p.paper) FontFamily.Serif else null, maxLines = 1)
        else PaneSwitch(Modifier.weight(1f))
        IconBtn(Icons.Outlined.Bookmarks, t("저장소 · 즐겨찾기 · 최근 폴더", "Storages, bookmarks, recent folders"), tint = p.sub) { Cmd.dlg = Dlg.Places }
        IconBtn(Icons.Filled.Search, t("찾기", "Search"), tint = p.sub) { Cmd.pane.at?.let { Search.start(it) } }
        IconBtn(Icons.AutoMirrored.Outlined.Sort, t("정렬 · 보기", "Sort and view"), tint = p.sub) { viewOpen = true }
        IconBtn(Icons.Filled.MoreVert, t("더보기", "More"), tint = p.sub) { moreOpen = true }
    }
}

/** ① ② 두 창 바꾸기 */
@Composable
private fun PaneSwitch(modifier: Modifier) {
    val p = LocalPal.current
    Row(modifier.height(44.dp).clip(Btn).background(p.surface2), verticalAlignment = Alignment.CenterVertically) {
        Cmd.panes.forEach { pn ->
            val on = Cmd.active == pn.index
            Row(Modifier.weight(1f).fillMaxHeight().padding(3.dp).clip(Btn).background(if (on) p.surface else Color.Transparent).selectable(on, role = androidx.compose.ui.semantics.Role.Tab) { Cmd.active = pn.index; Cmd.saveTabs() }.padding(horizontal = 8.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.Center) {
                Text(if (pn.index == 0) "①" else "②", color = if (on) p.accent else p.sub, fontSize = 15.sp); Spacer(Modifier.width(5.dp))
                Text(pn.at?.let { Places.title(it) } ?: "—", Modifier.weight(1f, fill = false), color = if (on) p.text else p.sub, fontSize = 14.sp, fontWeight = if (on) FontWeight.SemiBold else null, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

/** 하고 있는 작업 한 줄. 누르면 작업 목록 */
@Composable
private fun JobStrip() {
    val p = LocalPal.current
    val live = Queue.jobs.filter { it.live }; val bad = Queue.jobs.lastOrNull { it.st == QJob.St.FAILED }
    val j = live.firstOrNull { it.st != QJob.St.WAITING } ?: live.firstOrNull() ?: bad ?: return
    Column(Modifier.fillMaxWidth().clickable { Cmd.dlg = Dlg.Queue }.background(p.surface2).padding(horizontal = 14.dp, vertical = 8.dp), verticalArrangement = Arrangement.spacedBy(5.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(if (j.live) j.spec.title else t("다 하지 못한 것이 있습니다: ", "Not everything went through: ") + j.spec.title, Modifier.weight(1f), fontSize = 13.sp, color = if (j.live) p.text else p.bad, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(if (!j.live) t("보기", "Show") else if (j.paused) t("멈춤", "Paused") else if (j.phase == com.namulabs.zipnow.core.Transfer.lostText()) t("다시 잇는 중", "Reconnecting") else (j.fraction?.let { "${(it * 100).toInt()}%" } ?: "") + (if (j.speed > 0) " · " + sizeText(j.speed) + "/s" else "") + if (live.size > 1) " · +${live.size - 1}" else "", fontSize = 12.sp, color = p.sub)
        }
        if (j.live) Bar(if (j.paused) j.fraction ?: 0f else j.fraction)
    }
}

/** 한 창씩 볼 때 아래에 늘 보이는 받는 창. 여기로 끌어다 놓아도 된다 */
@Composable
private fun TargetStrip() {
    val p = LocalPal.current; val to = Cmd.other.at
    val over = Drag.items != null && to != null && Drag.over == to.key
    Row(Modifier.fillMaxWidth().onGloballyPositioned { Drag.strip = it.boundsInRoot() }.background(if (over) p.marker else p.surface2).clickable { Cmd.active = 1 - Cmd.active; Cmd.saveTabs() }.heightIn(min = if (Drag.items != null) 72.dp else 40.dp).padding(horizontal = 14.dp), verticalAlignment = Alignment.CenterVertically) {
        Icon(Icons.AutoMirrored.Filled.ArrowForward, null, Modifier.size(16.dp), tint = p.accent); Spacer(Modifier.width(8.dp))
        Text(if (Drag.items != null) t("여기에 놓기: ", "Drop here: ") else t("받는 창 ", "Target ") + (if (Cmd.active == 0) "② " else "① "), fontSize = 12.sp, color = p.sub)
        Text(to?.let { Places.show(it) } ?: "—", Modifier.weight(1f), fontSize = 13.sp, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun KeyBar(act: MainActivity) {
    val p = LocalPal.current; val ctx = LocalContext.current; val pn = Cmd.pane
    val n = Do.rows().size; val ro = pn.at?.fs?.writable == false; val toRo = Cmd.other.at?.fs?.writable != true
    BarKeys(listOf(
        K(t("보기", "View"), "F3", Icons.Outlined.Visibility, n == 1) { Do.view(ctx) },
        K(t("편집", "Edit"), "F4", Icons.Outlined.EditNote, n == 1 && Do.rows().first().let { !it.ent.dir } && !ro && pn.at?.fs !is ArchiveFs) { Do.edit(ctx) },
        K(t("복사", "Copy"), "F5", Icons.Outlined.ContentCopy, n > 0 && !toRo) { act.askNotif(); Do.copy(false) },
        K(t("이동", "Move"), "F6", Icons.AutoMirrored.Outlined.DriveFileMove, n > 0 && !toRo && !ro) { act.askNotif(); Do.copy(true) },
        K(t("새 폴더", "Folder"), "F7", Icons.Outlined.CreateNewFolder, !ro && pn.tab?.results == null) { Do.mkdir() },
        K(t("삭제", "Delete"), "F8", Icons.Outlined.Delete, n > 0 && !ro, danger = true) { act.askNotif(); Do.delete() },
        K(t("압축", "Zip"), "F9", Icons.Outlined.FolderZip, n > 0) { Do.zip(act) },
    ))
}
private class K(val label: String, val key: String, val icon: ImageVector, val on: Boolean = true, val danger: Boolean = false, val f: () -> Unit)

/** 휴대폰의 아래 단추: 고른 것이 있으면 그것에 할 일, 없으면 폴더에서 하는 일 */
@Composable
private fun PhoneBar(act: MainActivity, picked: Boolean) {
    val pn = Cmd.pane; val ro = pn.at?.fs?.writable == false; val toRo = Cmd.other.at?.fs?.writable != true
    BarKeys(if (picked) listOf(
        K(t("복사", "Copy"), "", Icons.Outlined.ContentCopy, !toRo) { act.askNotif(); Do.copy(false) },
        K(t("이동", "Move"), "", Icons.AutoMirrored.Outlined.DriveFileMove, !toRo && !ro) { act.askNotif(); Do.copy(true) },
        K(t("이름", "Rename"), "", Icons.Outlined.DriveFileRenameOutline, !ro) { Do.rename() },
        K(t("압축", "Zip"), "", Icons.Outlined.FolderZip) { Do.zip(act) },
        K(t("삭제", "Delete"), "", Icons.Outlined.Delete, !ro, danger = true) { act.askNotif(); Do.delete() },
        K(t("더보기", "More"), "", Icons.Filled.MoreVert) { moreOpen = true },
    ) else listOf(
        K(t("저장소", "Places"), "", Icons.Outlined.Bookmarks) { Cmd.dlg = Dlg.Places },
        K(t("찾기", "Search"), "", Icons.Filled.Search) { pn.at?.let { Search.start(it) } },
        K(t("새 폴더", "Folder"), "", Icons.Outlined.CreateNewFolder, !ro && pn.tab?.results == null) { Do.mkdir() },
        K(t("정렬", "Sort"), "", Icons.AutoMirrored.Outlined.Sort) { viewOpen = true },
        K(t("더보기", "More"), "", Icons.Filled.MoreVert) { moreOpen = true },
    ))
}

@Composable
private fun BarKeys(keys: List<K>) {
    val p = LocalPal.current
    Surface(Modifier.fillMaxWidth().then(if (p.paper) Modifier.padding(horizontal = 10.dp, vertical = 8.dp) else Modifier), color = p.surface, shape = if (p.paper) RoundedCornerShape(18.dp) else RoundedCornerShape(0.dp), border = if (p.paper || !p.dark) androidx.compose.foundation.BorderStroke(1.dp, p.border) else null) {
        BoxWithConstraints { val w = minOf(maxWidth / keys.size, 132.dp); val showKey = maxWidth > 700.dp
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.Center) {
                keys.forEach { k ->
                    Column(Modifier.width(w).heightIn(min = 56.dp).clickable(enabled = k.on, role = androidx.compose.ui.semantics.Role.Button, onClick = k.f).alpha(if (k.on) 1f else .38f).padding(vertical = 6.dp, horizontal = 1.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
                        Icon(k.icon, null, Modifier.size(22.dp), tint = if (k.danger) p.bad else p.text)
                        Text(if (showKey && k.key.isNotEmpty()) "${k.key} ${k.label}" else k.label, fontSize = 11.sp, lineHeight = 14.sp, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center)
                    }
                }
            }
        }
    }
}

private fun keys(e: KeyEvent, act: MainActivity): Boolean {
    if (e.type != KeyEventType.KeyDown || Cmd.dlg != null) return false
    val pn = Cmd.pane; val rows = pn.rows.orEmpty(); val was = Cmd.byKey; Cmd.byKey = true
    fun cur(i: Int) { if (rows.isNotEmpty()) { pn.cursor = i.coerceIn(0, rows.size - 1); pn.reveal = rows[pn.cursor].key } }
    when (e.key) {
        Key.F3 -> Do.view(act); Key.F4 -> Do.edit(act); Key.F5 -> Do.copy(false); Key.F6 -> if (e.isShiftPressed) Do.rename() else Do.copy(true); Key.F7 -> Do.mkdir(); Key.F8, Key.Delete -> Do.delete(); Key.F9 -> Do.zip(act); Key.F2 -> Do.rename()
        Key.Tab -> { Cmd.active = 1 - Cmd.active; if (Cmd.pane.cursor < 0) Cmd.pane.cursor = 0; Cmd.saveTabs() }
        Key.DirectionDown -> cur(pn.cursor + 1); Key.DirectionUp -> cur(pn.cursor - 1); Key.PageDown -> cur(pn.cursor + 12); Key.PageUp -> cur(pn.cursor - 12); Key.MoveHome -> cur(0); Key.MoveEnd -> cur(rows.size - 1)
        Key.Spacebar, Key.Insert -> { rows.getOrNull(pn.cursor)?.let { pn.toggle(it) }; cur(pn.cursor + 1) }
        Key.Enter, Key.NumPadEnter -> if (e.isAltPressed) Do.props() else rows.getOrNull(pn.cursor)?.let { Do.open(act, pn, it) }
        Key.Backspace -> pn.up()
        Key.DirectionLeft -> if (e.isAltPressed) pn.backward() else return false
        Key.DirectionRight -> if (e.isAltPressed) pn.forward() else return false
        Key.A -> if (e.isCtrlPressed) pn.sel = if (pn.sel.size == rows.size) emptySet() else rows.mapTo(HashSet()) { it.key } else return false
        Key.F -> if (e.isCtrlPressed) pn.at?.let { Search.start(it) } else return false
        Key.L -> if (e.isCtrlPressed) Cmd.dlg = Dlg.GoTo else return false
        Key.T -> if (e.isCtrlPressed) pn.newTab() else return false
        Key.W -> if (e.isCtrlPressed) pn.closeTab(pn.cur) else return false
        Key.R -> if (e.isCtrlPressed) pn.load() else return false
        Key.M -> if (e.isCtrlPressed) Do.multi() else return false
        Key.H -> if (e.isCtrlPressed) Cmd.toggleHidden() else return false
        Key.NumPadAdd -> Cmd.dlg = Dlg.Select(true); Key.NumPadSubtract -> Cmd.dlg = Dlg.Select(false)
        else -> { Cmd.byKey = was; return false }
    }
    return true
}

/* ───────────── 창 하나 ───────────── */

@Composable
private fun PaneView(act: MainActivity, pn: Pane, active: Boolean, framed: Boolean, phone: Boolean, modifier: Modifier) {
    val p = LocalPal.current; val ctx = LocalContext.current
    val at = pn.at ?: return
    fun here() { if (Cmd.active != pn.index) { Cmd.active = pn.index; Cmd.saveTabs() } }
    val dropping = Drag.items != null && Drag.over == at.key
    Column(modifier.onGloballyPositioned { Drag.panes[pn.index] = it.boundsInRoot() }.then(if (framed && dropping) Modifier.background(p.marker.copy(alpha = .5f)) else Modifier)
        .pointerInput(pn.index) { awaitPointerEventScope { while (true) { val e = awaitPointerEvent(androidx.compose.ui.input.pointer.PointerEventPass.Initial); if (e.type == PointerEventType.Press) { Cmd.byKey = false; here() } } } }) {
        if (framed) Box(Modifier.fillMaxWidth().height(3.dp).background(if (active) p.accent else Color.Transparent))
        if (pn.tabs.size > 1) TabRow1(pn)
        // 경로
        Row(Modifier.fillMaxWidth().padding(start = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            IconBtn(Icons.Filled.ArrowUpward, t("위 폴더로", "Up"), tint = p.sub, enabled = pn.tab?.results != null || Places.parent(at) != null) { pn.up() }
            val sc = rememberScrollState(); LaunchedEffect(at, sc.maxValue) { sc.scrollTo(sc.maxValue) }
            if (pn.tab?.results != null) Text(pn.tab!!.resultsTitle, Modifier.weight(1f), fontSize = 14.sp, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis)
            else Row(Modifier.weight(1f).horizontalScroll(sc), verticalAlignment = Alignment.CenterVertically) {
                val cr = remember(at, Storage.vols.size) { Places.crumbs(at) }; val names = Storage.vols.map { it.name }
                cr.forEachIndexed { i, c ->
                    if (i > 0) Text("›", color = p.sub, fontSize = 14.sp)
                    Text(remember(c, names) { Places.title(c) }, Modifier.clip(RoundedCornerShape(6.dp)).clickable { pn.go(c) }.padding(horizontal = 6.dp, vertical = 12.dp), fontSize = 14.sp, color = if (i == cr.size - 1) p.text else p.sub, fontWeight = if (i == cr.size - 1) FontWeight.SemiBold else null, maxLines = 1)
                }
                Places.access(at)?.let { Text(it, Modifier.clip(RoundedCornerShape(6.dp)).background(p.marker).padding(horizontal = 6.dp, vertical = 2.dp), fontSize = 11.sp, color = p.text) }
            }
            if (!phone || pn.filter.isNotEmpty()) IconBtn(Icons.Outlined.FilterList, t("이 폴더에서 거르기", "Filter this folder"), tint = if (pn.filter.isNotEmpty()) p.accent else p.sub) { pn.filter = if (pn.filter.isEmpty()) " " else ""; pn.rearrange() }
        }
        if (pn.filter.isNotEmpty()) Input(pn.filter.trimStart(), { pn.filter = it.ifEmpty { " " }; pn.rearrange() }, Modifier.padding(horizontal = 8.dp, vertical = 2.dp), hint = t("이름 또는 *.jpg", "Name or *.jpg"), trailing = { IconBtn(Icons.Filled.Close, t("거르기 끄기", "Turn the filter off"), tint = p.sub) { pn.filter = ""; pn.rearrange() } })
        // 정렬 (휴대폰은 아래 '정렬' 단추로)
        if (!phone) Row(Modifier.fillMaxWidth().padding(horizontal = 10.dp), verticalAlignment = Alignment.CenterVertically) {
            @Composable fun H(s: Sort, l: String, m: Modifier, a: TextAlign = TextAlign.Start) = Text(l + if (Cmd.sort == s) (if (Cmd.desc) " ↑" else " ↓") else "", m.clip(RoundedCornerShape(6.dp)).clickable { Cmd.sortBy(s) }.padding(horizontal = 6.dp, vertical = 9.dp), fontSize = 12.sp, color = if (Cmd.sort == s) p.accent else p.sub, textAlign = a, maxLines = 1)
            H(Sort.NAME, t("이름", "Name"), Modifier); H(Sort.EXT, t("종류", "Type"), Modifier); Spacer(Modifier.weight(1f)); H(Sort.SIZE, t("크기", "Size"), Modifier, TextAlign.End); H(Sort.DATE, t("날짜", "Date"), Modifier, TextAlign.End)
        }
        HorizontalDivider(color = p.border)
        Listing(act, pn, at, Modifier.weight(1f))
        StatusLine(pn)
    }
}

@Composable
private fun TabRow1(pn: Pane) {
    val p = LocalPal.current
    Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        pn.tabs.forEachIndexed { i, x ->
            val on = i == pn.cur
            Row(Modifier.padding(top = 4.dp, end = 4.dp).clip(RoundedCornerShape(topStart = 8.dp, topEnd = 8.dp)).background(if (on) p.surface2 else Color.Transparent).clickable { pn.pick(i) }.heightIn(min = 40.dp).padding(start = 12.dp, end = 2.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(x.at?.let { Places.title(it) } ?: "—", Modifier.widthIn(max = 130.dp), fontSize = 13.sp, color = if (on) p.text else p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
                IconButton({ pn.closeTab(i) }, Modifier.size(36.dp)) { Icon(Icons.Filled.Close, t("탭 닫기", "Close tab"), Modifier.size(16.dp), tint = p.sub) }
            }
        }
        IconBtn(Icons.Filled.Add, t("새 탭", "New tab"), tint = p.sub) { pn.newTab() }
    }
}

@Composable
private fun StatusLine(pn: Pane) {
    val p = LocalPal.current; val rows = pn.rows.orEmpty()
    val text = if (pn.sel.isNotEmpty()) { val c = remember(pn.sel, pn.rows) { pn.chosen() }; val s = c.sumOf { if (it.ent.dir) (pn.sizes[it.key] ?: 0).coerceAtLeast(0) else it.ent.size.coerceAtLeast(0) }; t("${c.size}개 고름", "${c.size} selected") + if (s > 0) " · " + sizeText(s) else "" }
        else { val (d, f) = remember(pn.rows) { rows.count { it.ent.dir }.let { it to rows.size - it } }; t("폴더 $d · 파일 $f", "$d folders · $f files") + (pn.space?.let { t(" · ${sizeText(it.free)} 남음", " · ${sizeText(it.free)} free") } ?: "") + if (pn.loading) " …" else "" }
    Row(Modifier.fillMaxWidth().heightIn(min = 32.dp).padding(start = 14.dp, end = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(text, Modifier.weight(1f), fontSize = 12.sp, color = if (pn.sel.isNotEmpty()) p.text else p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
        if (pn.sel.isNotEmpty()) {
            Text(t("모두", "All"), Modifier.clip(RoundedCornerShape(6.dp)).clickable { pn.sel = rows.mapTo(HashSet()) { it.key } }.padding(10.dp), fontSize = 13.sp, color = if (p.paper) p.accent2 else p.accent)
            Text(t("해제", "None"), Modifier.clip(RoundedCornerShape(6.dp)).clickable { pn.sel = emptySet() }.padding(10.dp), fontSize = 13.sp, color = if (p.paper) p.accent2 else p.accent)
        }
    }
}

@Composable
private fun Listing(act: MainActivity, pn: Pane, at: VPath, modifier: Modifier) {
    val p = LocalPal.current; val ctx = LocalContext.current; val hap = LocalHapticFeedback.current
    val tab = pn.tab ?: return; val rows = pn.rows; val inRes = tab.results != null
    if (rows == null) { Box(modifier.fillMaxWidth(), contentAlignment = Alignment.Center) { Waiting() }; return }
    val st = remember(tab.id, at.key, inRes) { tab.scroll[at.key].let { androidx.compose.foundation.lazy.LazyListState(it?.first ?: 0, it?.second ?: 0) } }
    DisposableEffect(st) { onDispose { tab.scroll[at.key] = st.firstVisibleItemIndex to st.firstVisibleItemScrollOffset } }
    LaunchedEffect(pn.reveal, rows) { val r = pn.reveal ?: return@LaunchedEffect; withFrameNanos { }; withFrameNanos { }   /* 새 목록이 놓인 다음에 재야 한다 */; val i = rows.indexOfFirst { it.key == r }; if (i >= 0) { if (st.layoutInfo.visibleItemsInfo.none { it.index == i && it.offset >= 0 && it.offset + it.size <= st.layoutInfo.viewportEndOffset }) st.scrollToItem((i - 2).coerceAtLeast(0)); if (pn.cursor < 0) pn.cursor = i; pn.reveal = null } }
    var box by remember { mutableStateOf(Offset.Zero) }
    SideEffect { Drag.folderAt[pn.index] = { pos -> val y = pos.y - box.y; st.layoutInfo.visibleItemsInfo.firstOrNull { y >= it.offset && y < it.offset + it.size }?.let { rows.getOrNull(it.index) }?.takeIf { it.ent.dir }?.let { pn.path(it) } } }
    var menuAt by remember { mutableStateOf<String?>(null) }
    BoxWithConstraints(modifier.fillMaxWidth().onGloballyPositioned { box = it.positionInRoot() }) {
        val cols = maxWidth > 460.dp; val dense = Cmd.dense
        if (rows.isEmpty()) { if (!pn.loading) Column { Nothing(pn.error ?: if (pn.filter.isNotBlank()) t("이 이름에 맞는 것이 없습니다.", "Nothing matches.") else t("빈 폴더입니다.", "This folder is empty.")); if (at.fs === LocalFs && at.path.contains("/Android/", true)) DataHint(act, at) }; return@BoxWithConstraints }
        LazyColumn(Modifier.fillMaxSize(), state = st) {
            itemsIndexed(rows, key = { _, r -> r.key }, contentType = { _, _ -> 0 }) { i, r ->
                val on = r.key in pn.sel; val e = r.ent; val path = remember(r.key, at) { pn.path(r) }
                val src = remember { MutableInteractionSource() }
                val dropHere = Drag.items != null && e.dir && Drag.over == path.key
                Box {
                    Row(Modifier.fillMaxWidth().marked(on || dropHere, Cmd.byKey && i == pn.cursor && Cmd.active == pn.index, src).hoverable(src)
                        .clickable(src, androidx.compose.foundation.LocalIndication.current) { pn.cursor = i; if (pn.sel.isNotEmpty()) pn.toggle(r) else Do.open(ctx, pn, r) }
                        .pointerInput(r.key, at) {
                            var origin = Offset.Zero; var moved = Offset.Zero; var was = false
                            detectDragGesturesAfterLongPress(
                                onDragStart = { o -> hap.performHapticFeedback(HapticFeedbackType.LongPress); origin = o; moved = Offset.Zero; was = r.key in pn.sel; if (!was) pn.toggle(r); pn.cursor = i },
                                onDragCancel = { Drag.items = null },
                                onDragEnd = {
                                    val l = Drag.items; val to = Drag.target(); Drag.items = null
                                    if (l == null) { if (was) pn.toggle(r) } else if (to != null) Cmd.dlg = Dlg.Drop(l, to)
                                }) { c, d ->
                                c.consume(); moved += d
                                if (Drag.items == null && moved.getDistance() > 14.dp.toPx()) { Drag.from = pn.index; Drag.items = pn.chosen().map { pn.path(it) } }
                                if (Drag.items != null) { val top = st.layoutInfo.visibleItemsInfo.firstOrNull { it.key == r.key }?.offset ?: 0; Drag.pos = Offset(box.x + origin.x + moved.x, box.y + top + origin.y + moved.y) }
                            }
                        }
                        .pointerInput(r.key) { awaitPointerEventScope { while (true) { val ev = awaitPointerEvent(); if (ev.type == PointerEventType.Press && ev.buttons.isSecondaryPressed) { ev.changes.forEach { it.consume() }; pn.cursor = i; if (r.key !in pn.sel) pn.sel = setOf(r.key); menuAt = r.key } } } }
                        .heightIn(min = if (dense) 40.dp else 54.dp).padding(end = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                        // 그림을 누르면 고르기
                        Box(Modifier.width(56.dp).heightIn(min = if (dense) 40.dp else 54.dp).clickable(remember { MutableInteractionSource() }, null, onClickLabel = t("고르기", "Select")) { pn.cursor = i; pn.toggle(r) }, contentAlignment = Alignment.Center) { if (on) Tick(true) else Thumb(path, e, if (dense) 28 else 38) }
                        val size = if (!e.dir) (if (e.link) t("링크", "link") else sizeText(e.size)) else pn.sizes[r.key]?.let { if (it == -2L) "…" else if (it < 0) "—" else sizeText(it) } ?: ""
                        val sub = if (inRes) path.parent?.let { Places.show(it) } ?: "" else dateText(e.time)
                        if (cols) {
                            Column(Modifier.weight(1f)) { Text(e.name, fontSize = 15.sp, lineHeight = 20.sp, color = p.text.copy(alpha = if (e.hidden) .65f else 1f), maxLines = if (dense) 1 else 2, overflow = TextOverflow.Ellipsis); if (inRes) Text(sub, fontSize = 11.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                            Text(size, Modifier.width(84.dp), fontSize = 13.sp, color = p.sub, textAlign = TextAlign.End, maxLines = 1)
                            Text(dateText(e.time), Modifier.width(138.dp), fontSize = 12.sp, color = p.sub, textAlign = TextAlign.End, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        } else Column(Modifier.weight(1f)) {
                            Text(e.name, fontSize = 15.sp, lineHeight = 19.sp, color = p.text.copy(alpha = if (e.hidden) .65f else 1f), maxLines = if (dense) 1 else 2, overflow = TextOverflow.Ellipsis)
                            if (!dense) Text(listOf(size, sub).filter { it.isNotEmpty() }.joinToString(" · "), fontSize = 12.sp, lineHeight = 15.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        }
                    }
                    if (menuAt == r.key) DropdownMenu(true, { menuAt = null }, containerColor = p.surface) { ItemMenu(act) { menuAt = null } }
                }
            }
        }
        FastBar(st, rows.size)
    }
}

/** 큰 폴더에서 빨리 내리기 */
@Composable
private fun BoxWithConstraintsScope.FastBar(st: androidx.compose.foundation.lazy.LazyListState, n: Int) {
    if (n < 80) return
    val p = LocalPal.current; val h = with(LocalDensity.current) { maxHeight.toPx() }; val knob = with(LocalDensity.current) { 48.dp.toPx() }
    var to by remember { mutableStateOf<Int?>(null) }
    LaunchedEffect(to) { to?.let { st.scrollToItem(it) } }
    val f by remember(n) { derivedStateOf { st.firstVisibleItemIndex.toFloat() / (n - st.layoutInfo.visibleItemsInfo.size).coerceAtLeast(1) } }
    Box(Modifier.align(Alignment.TopEnd).offset { IntOffset(0, (f.coerceIn(0f, 1f) * (h - knob)).roundToInt()) }.size(22.dp, 48.dp).pointerInput(n) { var y = 0f; detectVerticalDragGestures(onDragStart = { y = f * (h - knob) }) { c, d -> c.consume(); y = (y + d).coerceIn(0f, h - knob); to = (y / (h - knob) * (n - 1)).roundToInt() } }, contentAlignment = Alignment.CenterEnd) {
        Box(Modifier.padding(end = 2.dp).size(5.dp, 40.dp).clip(CircleShape).background(p.ctl.copy(alpha = .7f)))
    }
}

@Composable
private fun DataHint(act: MainActivity, at: VPath) {
    val ctx = LocalContext.current; val rel = at.path.substringAfter("/emulated/0/", "")
    Column(Modifier.fillMaxWidth().padding(16.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Hint(t("Android 가 앱 전용 폴더를 가려서 비어 보일 수 있습니다.", "Android hides app folders, so this may look empty."))
        if (Labs.on("shell") && Priv.shizuku(ctx) != Priv.St.NONE) SubButton(t("Shizuku 로 보기", "Open with Shizuku")) { Priv.withShizuku(ctx) { Cmd.open(VPath(Places.shizuku, at.path)) } }
        if (android.os.Build.VERSION.SDK_INT in 30..32 && rel.isNotEmpty()) SubButton(t("이 폴더만 허용받기", "Ask for just this folder")) { act.pickExtra(rel) }
    }
}

/* ───────────── 메뉴 ───────────── */

private class M(val label: String, val icon: ImageVector, val on: Boolean = true, val first: Boolean = false, val f: () -> Unit)

/** 고른 것에 할 일. first = 자주 쓰는 것 */
private fun itemActions(act: MainActivity, first: Boolean): List<M> = itemAll(act).filter { it.on && it.first == first }
private fun itemAll(act: MainActivity): List<M> {
    val pn = Cmd.pane; val rs = Do.rows(); val n = rs.size; val one = rs.singleOrNull(); val at = pn.at; val ro = at?.fs?.writable != true; val f = one != null && !one.ent.dir
    val paths = { Do.paths() }
    return listOfNotNull(
        M(t("열어 보기", "View"), Icons.Outlined.Visibility, f, true) { Do.view(act) },
        M(t("글 편집", "Edit text"), Icons.Outlined.EditNote, f && !ro && at?.fs !is ArchiveFs && one!!.ent.size <= View.EDIT_MAX && Kind.isText(one.ent.name), true) { Do.edit(act) },
        M(t("이름 바꾸기", "Rename"), Icons.Outlined.DriveFileRenameOutline, n == 1 && !ro, true) { Do.rename() },
        M(t("여러 개 이름 바꾸기", "Multi-rename"), Icons.Outlined.TextFields, n > 0 && !ro && at?.fs !is ArchiveFs, n > 1) { Do.multi() },
        if (f && one!!.isArchive && at != null && Places.canAsk(at)) M(t("여기에 풀기", "Extract here"), Icons.Outlined.Unarchive, first = true) { startExtractHere(act, paths().map { Places.uriOf(it) }, at); pn.sel = emptySet() } else null,
        if (n > 0 && rs.all { it.isArchive || it.ent.dir || Checks.piece(it.ent.name) } && at != null && Places.canAsk(at)) M(if (rs.all { it.ent.dir }) t("안의 압축 파일 검사", "Test archives inside") else t("압축 파일 검사", "Test archives"), Icons.AutoMirrored.Outlined.FactCheck, first = rs.none { it.ent.dir }) { act.askNotif(); Checks.startPaths(act, paths()); pn.sel = emptySet() } else null,
        if (f && one!!.isArchive && at != null && Places.canAsk(at)) M(t("형식 바꾸기", "Convert"), Icons.Outlined.SwapHoriz) { Cmd.dlg = Dlg.Convert(paths()[0]) } else null,
        if (n > 1 && rs.all { it.isArchive } && at != null && Places.canAsk(at)) M(t("모두 여기에 풀기", "Extract all here"), Icons.Outlined.Unarchive, first = true) { startExtractHere(act, paths().map { Places.uriOf(it) }, at); pn.sel = emptySet() } else null,
        M(t("공유", "Share"), Icons.Outlined.Share, n > 0 && rs.none { it.ent.dir }, true) { share(act, paths()) },
        M(t("다른 앱으로 열기", "Open with"), Icons.AutoMirrored.Outlined.OpenInNew, f, true) { openWith(act, paths()[0]) },
        M(t("속성", "Properties"), Icons.Outlined.Info, first = true) { Do.props() },
        M(t("확인 값 (SHA-256 …)", "Checksums (SHA-256 …)"), Icons.Outlined.Fingerprint, f) { Cmd.dlg = Dlg.Sums(paths()[0]) },
        if (f && Split.isFirst(one!!.ent.name)) M(t("조각 합치기", "Join parts"), Icons.AutoMirrored.Outlined.CallMerge, !ro) { Cmd.dlg = Dlg.Join(paths()[0]) }
        else M(t("조각으로 나누기", "Split into parts"), Icons.AutoMirrored.Outlined.CallSplit, f && one!!.ent.size > 1 && Cmd.other.at?.fs?.writable == true) { Cmd.dlg = Dlg.Split(paths()[0], one!!.ent.size, Cmd.other.at!!) },
        M(t("폴더 크기 재기", "Measure folders"), Icons.Outlined.DataUsage, n == 0 || rs.any { it.ent.dir }) { pn.measure(rs.takeIf { it.isNotEmpty() }) },
        M(t("홈 화면 바로 가기", "Home screen shortcut"), Icons.AutoMirrored.Outlined.Shortcut, n <= 1 && at != null && Places.canAsk(at)) { if (one != null) pinShortcut(act, paths()[0], one.ent.dir) else pinShortcut(act, at!!, true) },
        if (one?.ent?.dir == true) M(t("새 탭에서 열기", "Open in a new tab"), Icons.Outlined.Tab) { pn.newTab(paths()[0]) } else null,
        if (one?.ent?.dir == true) M(t("반대 창에서 열기", "Open in the other pane"), Icons.Outlined.VerticalSplit) { Cmd.other.go(paths()[0]) } else null,
    )
}
@Composable private fun ItemMenu(act: MainActivity, close: () -> Unit) {
    val head = listOf(M(t("복사 → 반대 창", "Copy to the other pane"), Icons.Outlined.ContentCopy) { Do.copy(false) }, M(t("이동 → 반대 창", "Move to the other pane"), Icons.AutoMirrored.Outlined.DriveFileMove) { Do.copy(true) }, M(t("삭제", "Delete"), Icons.Outlined.Delete) { Do.delete() })
    (head.drop(if (Cmd.other.at?.fs?.writable == true) 0 else 2) + itemActions(act, true) + itemActions(act, false)).filter { it.on }.forEach { m -> DropdownMenuItem({ Text(m.label) }, { close(); m.f() }, leadingIcon = { Icon(m.icon, null) }) }
}

/** 더보기: 고른 것이 있으면 그것에 할 일, 없으면 이 폴더에서 할 일. 드물게 쓰는 것은 접어 둔다 */
@Composable
private fun MoreSheet(act: MainActivity) {
    val p = LocalPal.current; val close = { moreOpen = false }; var all by remember { mutableStateOf(false) }
    val pn = Cmd.pane; val at = pn.at; val rows = pn.rows.orEmpty(); val ro = at?.fs?.writable != true; val picked = Do.rows(); val n = picked.size
    fun ends(l: List<FRow>) = l.filter { !it.ent.dir }.map { Paths2.ext(it.ent.name) }.toSet()
    val byName = M(t("이름 · 종류로 고르기", "Select by name or type"), Icons.Outlined.AddBox) { Cmd.dlg = Dlg.Select(true) }
    val (first, rest) = if (n > 0) itemActions(act, true) + M(t("모두 고르기", "Select all"), Icons.Outlined.SelectAll, picked.size < rows.size) { pn.sel = rows.mapTo(HashSet()) { it.key } } to itemActions(act, false) + listOf(
        M(t("반대로 고르기", "Invert the selection"), Icons.Outlined.Flip) { val s = pn.sel; pn.sel = rows.filter { it.key !in s }.mapTo(HashSet()) { it.key } },
        M(t("같은 확장자 모두 고르기", "Select the same extension"), Icons.Outlined.Extension, picked.any { !it.ent.dir }) { val x = ends(picked); pn.sel = rows.filter { !it.ent.dir && Paths2.ext(it.ent.name) in x }.mapTo(HashSet()) { it.key } }, byName,
        M(t("이름으로 빼기", "Deselect by name"), Icons.Outlined.IndeterminateCheckBox, pn.sel.isNotEmpty()) { Cmd.dlg = Dlg.Select(false) })
    else listOf(
        M(t("모두 고르기", "Select all"), Icons.Outlined.SelectAll, rows.isNotEmpty()) { pn.sel = rows.mapTo(HashSet()) { it.key } },
        M(t("이 폴더에서 이름으로 거르기", "Filter this folder by name"), Icons.Outlined.FilterList, pn.filter.isEmpty()) { pn.filter = " "; pn.rearrange() },
        M(if (at != null && Places.marked(at)) t("즐겨찾기에서 빼기", "Remove bookmark") else t("즐겨찾기에 넣기", "Bookmark this folder"), Icons.Outlined.BookmarkAdd) { at?.let { Places.mark(it, !Places.marked(it)) } },
        M(t("새 글 파일", "New text file"), Icons.AutoMirrored.Outlined.NoteAdd, !ro && at?.fs !is ArchiveFs && pn.tab?.results == null) { at?.let { Cmd.dlg = Dlg.NewItem(it, false) } },
        M(t("두 폴더 비교 · 맞추기", "Compare and sync the two panes"), Icons.Outlined.Sync, at != null && Cmd.other.at != null && at.key != Cmd.other.at?.key) { SyncState.start(Cmd.panes[0].at!!, Cmd.panes[1].at!!) },
        M(t("작업 목록", "Jobs"), Icons.Outlined.Checklist, Queue.jobs.isNotEmpty()) { Cmd.dlg = Dlg.Queue },
    ) to listOf(byName,
        M(t("경로로 가기", "Go to a path"), Icons.Outlined.Terminal) { Cmd.dlg = Dlg.GoTo }, M(t("새 탭", "New tab"), Icons.Outlined.Tab) { pn.newTab() },
        M(t("앞서 본 폴더로", "Previous folder"), Icons.AutoMirrored.Outlined.Undo, pn.tab?.back?.isNotEmpty() == true) { pn.backward() }, M(t("앞으로", "Next folder"), Icons.AutoMirrored.Outlined.Redo, pn.tab?.fore?.isNotEmpty() == true) { pn.forward() },
        M(t("두 창 서로 바꾸기", "Swap the panes"), Icons.Outlined.SwapHoriz) { val a = Cmd.panes[0].at; val b = Cmd.panes[1].at; if (a != null && b != null) { Cmd.panes[0].go(b); Cmd.panes[1].go(a) } }, M(t("반대 창도 이 폴더로", "Open this folder in the other pane"), Icons.Outlined.VerticalSplit) { at?.let { Cmd.other.go(it) } },
        M(t("새로 고침", "Refresh"), Icons.Outlined.Refresh) { Storage.refresh(act); pn.load() }) + itemActions(act, false)
    Sheet(close) {
        SheetTitle(if (n == 1) picked[0].ent.name else if (n > 1) t("고른 것 ${n}개", "$n selected") else at?.let { Places.title(it) } ?: "")
        SheetBody {
            @Composable fun Rows(l: List<M>) = Column { l.filter { it.on }.forEach { m -> Row(Modifier.fillMaxWidth().clip(Btn).clickable(role = androidx.compose.ui.semantics.Role.Button) { close(); m.f() }.heightIn(min = 48.dp).padding(horizontal = 6.dp), verticalAlignment = Alignment.CenterVertically) { Icon(m.icon, null, tint = p.accent); Spacer(Modifier.width(14.dp)); Body(m.label) } } }
            Rows(first)
            if (all) { HorizontalDivider(color = p.border); Rows(rest) }
        }
        SheetButtons { if (!all && rest.any { it.on }) QuietButton(t("도구 더 보기", "More tools")) { all = true }; QuietButton(t("닫기", "Close"), onClick = close) }
    }
}

/** 정렬 · 보기 */
@Composable
private fun ViewSheet() = Sheet({ viewOpen = false }) {
    SheetTitle(t("정렬 · 보기", "Sort and view"))
    SheetBody {
        Chips(listOf(Sort.NAME.name to t("이름", "Name"), Sort.DATE.name to t("날짜", "Date"), Sort.SIZE.name to t("크기", "Size"), Sort.EXT.name to t("종류", "Type")), Cmd.sort.name) { if (it != Cmd.sort.name) Cmd.sortBy(Sort.valueOf(it)) }
        val (a, b) = when (Cmd.sort) { Sort.DATE -> t("새것부터", "Newest first") to t("오래된 것부터", "Oldest first"); Sort.SIZE -> t("큰 것부터", "Largest first") to t("작은 것부터", "Smallest first"); else -> t("ㄱ → ㅎ", "A → Z") to t("ㅎ → ㄱ", "Z → A") }
        Chips(listOf("0" to a, "1" to b), if (Cmd.desc) "1" else "0") { if ((it == "1") != Cmd.desc) Cmd.sortBy(Cmd.sort) }
        OnOff(t("숨김 파일 보기", "Show hidden files"), null, Cmd.hidden) { Cmd.toggleHidden(it) }
        OnOff(t("폴더 크기 보기", "Show folder sizes"), null, Cmd.folderSizes) { Cmd.folderSizes = it; Cmd.save(); if (it) Cmd.tick++ }
        OnOff(t("줄을 촘촘하게", "Compact rows"), null, Cmd.dense) { Cmd.dense = it; Cmd.save() }
        OnOff(t("두 창을 함께 보기", "Show both panes at once"), t("넓은 화면에서는 늘 함께 보입니다", "Always on when the screen is wide"), Cmd.layout == "both") { Cmd.layout = if (it) "both" else "auto"; Cmd.save() }
    }
    SheetButtons { QuietButton(t("닫기", "Close")) { viewOpen = false } }
}
