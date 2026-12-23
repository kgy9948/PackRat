// Now 화면 틀과 조각 (Compose): 폭에 따라 바뀌는 메뉴 · 본문 단 · 절 · 동작 막대 · 두 칸 배치 · 클로드 에디션 조작 요소.
// 이름이 Now… 인 것은 어느 테마에서나 쓰고, 심플 테마에서는 Material 기본 모습 그대로다. 클로드 에디션에서는 배치와 그리는 방식이 바뀐다.
package com.namulabs.theme

import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.*
import androidx.compose.foundation.*
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsFocusedAsState
import androidx.compose.foundation.interaction.collectIsHoveredAsState
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.onPlaced
import androidx.compose.ui.layout.positionInParent
import androidx.compose.ui.semantics.Role as A11yRole
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.zIndex

/* ───────────── 메뉴 틀 ───────────── */

class NavItem(val key: String, val icon: ImageVector, val label: String, val badge: String? = null)

/**
 * 앱의 바깥 틀. 좁으면(< 600) 아래 막대, 넓으면 왼쪽 줄 (클로드 에디션은 공책 여백 + 책갈피). 화면 돌리기 · 나누기 · 접기에 따라 바로 바뀐다.
 * hide = 메뉴를 숨길 때 (키보드가 올라왔을 때 · 전체 화면). content 는 상태 표시줄 여백을 스스로 두지 않아도 된다 (statusBars 는 여기서 처리, 아래 여백은 막대가 처리)
 */
@Composable
fun NowScaffold(items: List<NavItem>, selected: String, onSelect: (String) -> Unit, modifier: Modifier = Modifier, hide: Boolean = false, footer: String? = null, content: @Composable () -> Unit) {
    val l = LocalLook.current; val w = wide()
    if (w == Wide.COMPACT) Column(modifier.fillMaxSize().background(l.window)) {
        Box(Modifier.weight(1f).fillMaxWidth().statusBarsPadding().then(if (hide) Modifier.navigationBarsPadding() else Modifier)) { Settle(selected, content) }
        if (!hide) if (l.claude) ClaudeBar(items, selected, onSelect) else NavigationBar(containerColor = l.surface, tonalElevation = 0.dp) {
            items.forEach { NavigationBarItem(it.key == selected, { onSelect(it.key) }, { NavIcon(it) }, label = { Text(it.label, maxLines = 1, overflow = TextOverflow.Ellipsis) }) }
        }
    }
    else Box(modifier.fillMaxSize().background(l.window).windowInsetsPadding(WindowInsets.displayCutout.only(WindowInsetsSides.Horizontal))) {
        val nav = if (hide) 0.dp else if (l.claude) MARGIN + 1.dp else 88.dp
        Box(Modifier.fillMaxSize().padding(start = nav).statusBarsPadding().navigationBarsPadding()) { Settle(selected, content) }
        if (!hide) if (l.claude) ClaudeMargin(items, selected, onSelect, footer) else Row(Modifier.fillMaxHeight()) {
            NavigationRail(Modifier.width(87.dp), containerColor = l.surface) {
                Column(Modifier.fillMaxHeight().verticalScroll(rememberScrollState()).selectableGroup(), Arrangement.spacedBy(6.dp), Alignment.CenterHorizontally) {
                    Spacer(Modifier.height(4.dp)); items.forEach { NavigationRailItem(it.key == selected, { onSelect(it.key) }, { NavIcon(it) }, label = { Text(it.label, maxLines = 2, textAlign = TextAlign.Center, overflow = TextOverflow.Ellipsis, lineHeight = 14.sp) }) }
                }
            }
            VerticalDivider(color = l.line)
        }
    }
}
@Composable private fun NavIcon(i: NavItem) = if (i.badge != null) BadgedBox({ Badge { Text(i.badge) } }) { Icon(i.icon, null) } else Icon(i.icon, null)

/** 클로드 에디션의 움직임 하나: 새 화면이 6dp 아래에서 내려앉음 (160ms). 다른 테마는 그대로 바뀜 */
@Composable
private fun Settle(key: String, content: @Composable () -> Unit) {
    val l = LocalLook.current; if (!l.claude || still()) { content(); return }
    val y = remember { Animatable(1f) }; var last by remember { mutableStateOf(key) }
    LaunchedEffect(key) { if (last != key) { last = key; y.snapTo(0f); y.animateTo(1f, tween(160, easing = LinearOutSlowInEasing)) } }
    Box(Modifier.fillMaxSize().graphicsLayer { translationY = (1 - y.value) * 6.dp.toPx(); alpha = y.value.coerceAtLeast(.35f) }) { content() }
}

private val MARGIN = 80.dp
/** 공책의 여백: 아이콘 위 · 작은 글자 아래, 세로줄 하나, 고른 쪽은 줄을 넘어 본문에 닿는 점토색 책갈피 */
@Composable
private fun ClaudeMargin(items: List<NavItem>, selected: String, onSelect: (String) -> Unit, footer: String?) {
    val l = LocalLook.current; val pos = remember { mutableStateMapOf<String, Pair<Float, Float>>() }; val at = pos[selected]
    val y by animateFloatAsState(at?.first ?: 0f, if (still()) snap() else tween(180), label = "tab"); val h by animateFloatAsState(at?.second ?: 0f, if (still()) snap() else tween(180), label = "tabH")
    Column(Modifier.width(MARGIN + 10.dp).fillMaxHeight().zIndex(2f).drawBehind { drawRect(l.line, Offset(MARGIN.toPx(), 0f), Size(1.dp.toPx(), size.height)) }.systemBarsPadding()) {
        Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).selectableGroup().padding(vertical = 8.dp).drawBehind { if (at != null) drawRoundRect(l.accent, Offset(5.dp.toPx(), y), Size(size.width - 5.dp.toPx(), h), androidx.compose.ui.geometry.CornerRadius(10.dp.toPx())) }, Arrangement.spacedBy(4.dp)) {
            items.forEach { i ->
                val on = i.key == selected; val src = remember { MutableInteractionSource() }; val hov by src.collectIsHoveredAsState(); val c = if (on) l.onAccent else if (hov) l.text else l.sub
                Column(Modifier.onPlaced { p -> pos[i.key] = p.positionInParent().y to p.size.height.toFloat() }.padding(start = 5.dp, end = if (on) 0.dp else 15.dp).fillMaxWidth().clip(RoundedCornerShape(10.dp)).background(if (hov && !on) l.surface2 else Color.Transparent)
                    .selectable(on, src, LocalIndication.current, role = A11yRole.Tab) { onSelect(i.key) }.heightIn(min = 60.dp).padding(horizontal = 3.dp, vertical = 8.dp), Arrangement.Center, Alignment.CenterHorizontally) {
                    CompositionLocalProvider(LocalContentColor provides c) { NavIcon(i) }; Spacer(Modifier.height(3.dp))
                    Text(i.label, color = c, fontSize = 12.sp, lineHeight = 15.sp, textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis)
                }
            }
        }
        if (footer != null) Text(footer, Modifier.width(MARGIN).padding(horizontal = 4.dp, vertical = 8.dp), color = l.sub, fontSize = 11.sp, lineHeight = 14.sp, textAlign = TextAlign.Center)
    }
}
/** 폰에서는 여백이 아래 막대가 되고, 책갈피가 막대 윗줄을 넘어 섬 */
@Composable
private fun ClaudeBar(items: List<NavItem>, selected: String, onSelect: (String) -> Unit) {
    val l = LocalLook.current; val at = items.indexOfFirst { it.key == selected }; val x by animateFloatAsState(at.coerceAtLeast(0).toFloat(), if (still()) snap() else tween(180), label = "tab")
    Row(Modifier.fillMaxWidth().zIndex(2f).background(l.window).drawBehind {
        drawRect(l.line, size = Size(size.width, 1.dp.toPx())); if (at >= 0) { val w = size.width / items.size; val pad = 5.dp.toPx(); drawRoundRect(l.accent, Offset(x * w + pad, -7.dp.toPx()), Size(w - pad * 2, 64.dp.toPx()), androidx.compose.ui.geometry.CornerRadius(10.dp.toPx())) }
    }.navigationBarsPadding().height(66.dp).selectableGroup()) {
        items.forEach { i ->
            val on = i.key == selected; val c = if (on) l.onAccent else l.sub
            Column(Modifier.weight(1f).fillMaxHeight().selectable(on, remember { MutableInteractionSource() }, null, role = A11yRole.Tab) { onSelect(i.key) }.padding(horizontal = 6.dp).padding(bottom = 8.dp), Arrangement.Center, Alignment.CenterHorizontally) {
                CompositionLocalProvider(LocalContentColor provides c) { NavIcon(i) }; Spacer(Modifier.height(2.dp)); Text(i.label, color = c, fontSize = 12.sp, lineHeight = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center)
            }
        }
    }
}

/* ───────────── 화면 · 절 · 막대 ───────────── */

/** 본문 단: 가운데 놓고 max 보다 넓어지지 않음 */
fun Modifier.nowColumn(max: Dp = 760.dp) = this.fillMaxWidth().wrapContentWidth(Alignment.CenterHorizontally).widthIn(max = max).fillMaxWidth()
/** 스크롤 목록(LazyColumn)의 contentPadding 용: 본문 단을 가운데에 */
fun nowSide(width: Dp, max: Dp = 760.dp, min: Dp = 16.dp): Dp = maxOf(min, (width - max) / 2)

/** 클로드 에디션의 화면 머리: 종이 위의 명조 제목 + 지금 상태를 말하는 한 문장 */
@Composable
fun ClaudeHead(title: String, state: String? = null, onBack: (() -> Unit)? = null, modifier: Modifier = Modifier, actions: @Composable RowScope.() -> Unit = {}) {
    val l = LocalLook.current; val small = wide() == Wide.COMPACT
    Column(modifier.fillMaxWidth().padding(top = if (small) 16.dp else 32.dp, bottom = if (small) 14.dp else 22.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (onBack != null) IconButton(onBack, Modifier.offset(x = (-12).dp)) { Icon(Icons.AutoMirrored.Filled.ArrowBack, NowThemes.t("뒤로", "Back"), tint = l.text) }
            Text(title, Modifier.weight(1f).semantics { heading() }, color = l.text, fontSize = if (small) 26.sp else 28.sp, lineHeight = 36.sp, fontFamily = FontFamily.Serif, fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis); actions()
        }
        if (!state.isNullOrEmpty()) Text(state, Modifier.padding(top = 2.dp), color = l.sub, fontSize = 15.sp, lineHeight = 22.sp)
    }
}

/**
 * 화면 하나. state = 지금 상태 한 문장, dock = 주 동작 (NowDock), full = 목록 · 지도처럼 폭을 다 쓰고 스스로 스크롤하는 화면.
 * simpleHead = 심플 · 플러스 테마에서 앱이 예전부터 쓰던 머리 (없으면 기본 머리)
 */
@Composable
fun NowPage(title: String, state: String? = null, onBack: (() -> Unit)? = null, actions: @Composable RowScope.() -> Unit = {}, full: Boolean = false, dock: (@Composable () -> Unit)? = null, simpleHead: (@Composable () -> Unit)? = null, gap: Dp = 12.dp, content: @Composable ColumnScope.() -> Unit) {
    val l = LocalLook.current; val max = if (l.claude && LocalScreenW() >= 900.dp && !full) 984.dp else 760.dp
    Column(Modifier.fillMaxSize()) {
        val head = @Composable { if (l.claude) ClaudeHead(title, state, onBack, Modifier.padding(horizontal = 20.dp), actions) else if (simpleHead != null) simpleHead() else Row(Modifier.fillMaxWidth().padding(start = if (onBack == null) 20.dp else 4.dp, end = 12.dp, top = 12.dp, bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            if (onBack != null) IconButton(onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, NowThemes.t("뒤로", "Back"), tint = l.text) }
            Column(Modifier.weight(1f)) { Text(title, Modifier.semantics { heading() }, fontSize = 24.sp, fontWeight = FontWeight.Bold, color = l.text, maxLines = 1, overflow = TextOverflow.Ellipsis); if (state != null) Text(state, fontSize = 13.sp, color = l.sub) }; actions() } }
        if (full) { head(); Column(Modifier.weight(1f).fillMaxWidth(), content = content); dock?.invoke() }
        else Box(Modifier.weight(1f)) {
            Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) { Column(Modifier.nowColumn(max)) { head(); Column(Modifier.padding(horizontal = if (l.claude) 20.dp else 16.dp), Arrangement.spacedBy(if (l.claude) 0.dp else gap * l.dens), content = content); Spacer(Modifier.height(if (dock != null) 104.dp else 28.dp)) } }
            if (dock != null) Box(Modifier.align(Alignment.BottomCenter)) { dock() }
        }
    }
}
@Composable @ReadOnlyComposable private fun LocalScreenW() = androidx.compose.ui.platform.LocalConfiguration.current.screenWidthDp.dp
private operator fun Dp.times(f: Float) = Dp(value * f)

/** 묶음: 클로드 에디션은 상자 없이 가는 줄 + 명조 제목 (넓으면 제목이 왼쪽 1/3 에 걸림), 다른 테마는 카드 (simple 로 앱의 카드를 넘길 수 있음) */
@Composable
fun NowSection(title: String? = null, desc: String? = null, modifier: Modifier = Modifier, simple: (@Composable (@Composable ColumnScope.() -> Unit) -> Unit)? = null, content: @Composable ColumnScope.() -> Unit) {
    val l = LocalLook.current
    if (!l.claude) { if (simple != null) simple(content) else NowBox(modifier) { if (title != null) Text(title, Modifier.semantics { heading() }, fontWeight = FontWeight.Bold, fontSize = 17.sp, color = l.text); if (desc != null) Text(desc, fontSize = 13.sp, lineHeight = 18.sp, color = l.sub); content() }; return }
    Column(modifier.fillMaxWidth()) {
        HorizontalDivider(color = l.line)
        BoxWithConstraints(Modifier.padding(top = 18.dp, bottom = 26.dp)) {
            val head = @Composable { Column(verticalArrangement = Arrangement.spacedBy(4.dp)) { if (title != null) Text(title, Modifier.semantics { heading() }, fontFamily = FontFamily.Serif, fontWeight = FontWeight.SemiBold, fontSize = 20.sp, lineHeight = 28.sp, color = l.text); if (desc != null) Text(desc, fontSize = 13.sp, lineHeight = 19.sp, color = l.sub) } }
            if (maxWidth >= 720.dp && title != null) Row(horizontalArrangement = Arrangement.spacedBy(32.dp)) { Box(Modifier.width(240.dp)) { head() }; Column(Modifier.weight(1f), Arrangement.spacedBy(8.dp), content = content) }
            else Column(verticalArrangement = Arrangement.spacedBy(8.dp)) { if (title != null || desc != null) { head(); Spacer(Modifier.height(4.dp)) }; content() }
        }
    }
}
/** 물건(앱 · 기기 · 파일) 하나를 담는 상자. 어느 테마에서나 상자 */
@Composable
fun NowBox(modifier: Modifier = Modifier, onClick: (() -> Unit)? = null, pad: Dp = 16.dp, content: @Composable ColumnScope.() -> Unit) {
    val l = LocalLook.current
    Surface(modifier.fillMaxWidth().clip(l.card).then(if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier), shape = l.card, color = l.surface, contentColor = l.text, border = if (l.dark && l.simple) null else BorderStroke(1.dp, l.line)) { Column(Modifier.padding(horizontal = pad, vertical = pad * l.dens), Arrangement.spacedBy(8.dp), content = content) }
}

/** 주 동작을 모으는 자리: 클로드 에디션은 떠 있는 둥근 막대, 다른 테마는 아래 한 줄. 버튼은 보조 → 주 차례로 (주 버튼이 맨 오른쪽 하나) */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun NowDock(status: String? = null, progress: Float? = null, buttons: @Composable FlowRowScope.() -> Unit) {
    val l = LocalLook.current
    val inner = @Composable { Column { if (progress != null) NowProgress(progress, Modifier.padding(bottom = 8.dp)); FlowRow(Modifier.fillMaxWidth(), Arrangement.spacedBy(6.dp, Alignment.End), Arrangement.spacedBy(4.dp)) { if (status != null) Text(status, Modifier.align(Alignment.CenterVertically).weight(1f).widthIn(min = 120.dp), color = l.text, fontSize = 14.sp, lineHeight = 19.sp, maxLines = 2, overflow = TextOverflow.Ellipsis); buttons() } } }
    if (l.claude) Surface(Modifier.padding(horizontal = 12.dp, vertical = 14.dp).widthIn(max = 720.dp).fillMaxWidth().shadow(10.dp, RoundedCornerShape(18.dp), ambientColor = Color.Black.copy(alpha = .12f), spotColor = Color.Black.copy(alpha = .12f)), RoundedCornerShape(18.dp), l.surface, l.text, border = BorderStroke(1.dp, l.line)) { Box(Modifier.padding(start = 18.dp, end = 10.dp, top = 10.dp, bottom = 10.dp)) { inner() } }
    else Surface(Modifier.fillMaxWidth(), color = l.surface, contentColor = l.text, border = if (l.dark) null else BorderStroke(1.dp, l.line)) { Box(Modifier.nowColumn().padding(horizontal = 16.dp, vertical = 10.dp)) { inner() } }
}

/** 목록 + 자세히: 넓으면 나란히, 좁으면 한 번에 하나 (뒤로 = 목록) */
@Composable
fun NowListDetail(open: Boolean, onBack: () -> Unit, listWidth: Dp = 360.dp, nothing: String? = null, list: @Composable () -> Unit, detail: @Composable () -> Unit) {
    val l = LocalLook.current
    if (wide() == Wide.EXPANDED) Row(Modifier.fillMaxSize()) { Box(Modifier.width(listWidth).fillMaxHeight()) { list() }; VerticalDivider(color = l.line); Box(Modifier.weight(1f).fillMaxHeight(), Alignment.Center) { if (open) Box(Modifier.fillMaxSize()) { detail() } else if (nothing != null) Text(nothing, Modifier.padding(32.dp), color = l.sub, textAlign = TextAlign.Center) } }
    else { BackHandler(open, onBack); if (open) detail() else list() }
}

class Pane(val title: String, val desc: String? = null, val content: @Composable ColumnScope.() -> Unit)
/** 설정: 넓으면 왼쪽에 항목 이름 · 오른쪽에 내용, 좁으면 차례로 쌓음. card = 심플 테마에서 앱이 쓰던 카드 */
@Composable
fun NowPanes(panes: List<Pane>, modifier: Modifier = Modifier, card: (@Composable (Pane) -> Unit)? = null) {
    val l = LocalLook.current; val one = @Composable { p: Pane -> if (l.claude || card == null) NowSection(p.title, p.desc, content = p.content) else card(p) }
    if (wide() != Wide.EXPANDED) { Column(modifier.nowColumn(), Arrangement.spacedBy(if (l.claude) 0.dp else 12.dp)) { panes.forEach { one(it) } }; return }
    var at by rememberSaveable { mutableStateOf(panes.firstOrNull()?.title ?: "") }; val cur = panes.find { it.title == at } ?: panes.firstOrNull() ?: return
    Row(modifier.fillMaxWidth()) {
        Column(Modifier.width(252.dp).selectableGroup(), Arrangement.spacedBy(2.dp)) { panes.forEach { p -> val on = p === cur; Row(Modifier.fillMaxWidth().clip(l.btn).marked(on).selectable(on, role = A11yRole.Tab) { at = p.title }.heightIn(min = 48.dp).padding(horizontal = 14.dp, vertical = 8.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) { Text(p.title, Modifier.weight(1f), color = l.text, fontSize = 15.sp, fontWeight = if (on) FontWeight.SemiBold else null); if (on) Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, null, tint = l.sub) } } }
        Spacer(Modifier.width(24.dp)); Column(Modifier.weight(1f).widthIn(max = 760.dp)) { key(cur.title) { one(cur) } }
    }
}

/** 빈 화면: 한 문장 + 할 일 하나 */
@Composable
fun NowEmpty(sentence: String, action: String? = null, onAction: () -> Unit = {}) = Column(Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 40.dp), Arrangement.spacedBy(14.dp), if (LocalLook.current.claude) Alignment.Start else Alignment.CenterHorizontally) { Text(sentence, color = LocalLook.current.sub, fontSize = 15.sp, lineHeight = 22.sp); if (action != null) NowBtn(action, onClick = onAction) }

/* ───────────── 조작 요소 ───────────── */

enum class Kind { FILL, LINE, QUIET, DANGER }
/** 버튼. FILL = 화면에 하나뿐인 주 동작 · LINE = 보통 · QUIET = 글자만 · DANGER = 위험한 일 (클로드 에디션은 붉은 글자) */
@Composable
fun NowBtn(text: String, modifier: Modifier = Modifier, kind: Kind = Kind.LINE, icon: ImageVector? = null, enabled: Boolean = true, onClick: () -> Unit) {
    val l = LocalLook.current; val src = remember { MutableInteractionSource() }; val hov by src.collectIsHoveredAsState(); val foc by src.collectIsFocusedAsState(); val paintDanger = kind == Kind.DANGER && !l.claude
    val fg = if (!enabled) l.sub.copy(alpha = .7f) else when { kind == Kind.FILL -> l.onAccent; paintDanger -> l.onDanger; kind == Kind.DANGER -> l.danger; else -> l.text }
    val bg = if (kind == Kind.FILL && enabled) Modifier.background(l.fill, l.btn) else if (paintDanger && enabled) Modifier.background(l.danger, l.btn) else if ((kind == Kind.FILL || paintDanger)) Modifier.background(l.surface2, l.btn) else if (kind == Kind.LINE) Modifier.background(if (hov) l.surface2 else l.surface, l.btn).border(1.dp, if (enabled) (if (l.claude) l.ctl.copy(alpha = .55f) else l.line) else l.line, l.btn) else Modifier
    Row(modifier.clip(l.btn).then(bg).then(if (foc) Modifier.border(2.dp, l.accent2, l.btn) else Modifier).clickable(src, LocalIndication.current, enabled, role = A11yRole.Button, onClick = onClick).heightIn(min = maxOf(44f, 48 * l.dens).dp).padding(horizontal = if (kind == Kind.QUIET) 12.dp else 18.dp, vertical = 8.dp), Arrangement.Center, Alignment.CenterVertically) {
        if (icon != null) { Icon(icon, null, Modifier.size(18.dp), tint = fg); Spacer(Modifier.width(7.dp)) }
        Text(text, color = fg, fontSize = 14.5.sp, lineHeight = 18.sp, fontWeight = if (kind == Kind.FILL) FontWeight.Bold else FontWeight.Medium, textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis, textDecoration = if (l.claude && kind == Kind.QUIET && hov) androidx.compose.ui.text.style.TextDecoration.Underline else null)
    }
}

/** 스위치: 클로드 에디션은 잉크 테두리 알약, 켜지면 손잡이 속에 체크 (색만으로 알리지 않음) */
@Composable
fun NowSwitch(on: Boolean, onChange: ((Boolean) -> Unit)?, modifier: Modifier = Modifier, enabled: Boolean = true) {
    val l = LocalLook.current; if (l.simple) { Switch(on, onChange, modifier, enabled = enabled); return }
    if (!l.claude) { Switch(on, onChange, modifier, enabled = enabled, colors = SwitchDefaults.colors(checkedTrackColor = l.accent, checkedThumbColor = l.onAccent, uncheckedTrackColor = l.surface2, uncheckedThumbColor = l.ctl, uncheckedBorderColor = l.ctl)); return }
    val x by animateFloatAsState(if (on) 1f else 0f, if (still()) snap() else tween(140), label = "sw"); val a = if (enabled) 1f else .45f
    Box(modifier.then(if (onChange != null) Modifier.toggleable(on, remember { MutableInteractionSource() }, null, enabled, A11yRole.Switch, onChange) else Modifier).then(if (onChange != null) Modifier.minimumInteractiveComponentSize() else Modifier), Alignment.Center) {
        Canvas(Modifier.size(44.dp, 25.dp)) {
            val w = 1.5.dp.toPx(); val r = size.height / 2; val k = r - (if (on) 3.dp else 6.dp).toPx(); val cx = r + (size.width - 2 * r) * x
            drawRoundRect(if (on) l.accent.copy(alpha = a) else l.surface, cornerRadius = androidx.compose.ui.geometry.CornerRadius(r)); if (!on) drawRoundRect(l.ctl.copy(alpha = a), Offset(w / 2, w / 2), Size(size.width - w, size.height - w), androidx.compose.ui.geometry.CornerRadius(r), Stroke(w))
            drawCircle(if (on) l.onAccent else l.ctl.copy(alpha = a), k, Offset(cx, r)); if (on) tick(l.accent, cx - k * .55f, r - k * .55f, k * 1.1f, 1.8.dp.toPx())
        }
    }
}
private fun DrawScope.tick(c: Color, x: Float, y: Float, s: Float, w: Float) { val p = Path().apply { moveTo(x + s * .1f, y + s * .52f); lineTo(x + s * .4f, y + s * .82f); lineTo(x + s * .92f, y + s * .2f) }; drawPath(p, c, style = Stroke(w, cap = StrokeCap.Round, join = StrokeJoin.Round)) }

/** 네모 체크: 클로드 에디션은 손으로 그은 듯한 체크가 상자 밖으로 살짝 나감 */
@Composable
fun NowCheck(on: Boolean, onChange: ((Boolean) -> Unit)?, modifier: Modifier = Modifier, enabled: Boolean = true) {
    val l = LocalLook.current; if (!l.claude) { Checkbox(on, onChange, modifier, enabled); return }
    Box(modifier.then(if (onChange != null) Modifier.toggleable(on, remember { MutableInteractionSource() }, null, enabled, A11yRole.Checkbox, onChange).minimumInteractiveComponentSize() else Modifier), Alignment.Center) {
        Canvas(Modifier.size(20.dp)) { val w = 1.6.dp.toPx(); drawRoundRect(l.surface, cornerRadius = androidx.compose.ui.geometry.CornerRadius(3.dp.toPx())); drawRoundRect(if (on) l.text else l.ctl, Offset(w / 2, w / 2), Size(size.width - w, size.height - w), androidx.compose.ui.geometry.CornerRadius(3.dp.toPx()), Stroke(w))
            if (on) { val s = size.width; val p = Path().apply { moveTo(s * .22f, s * .48f); cubicTo(s * .30f, s * .56f, s * .36f, s * .66f, s * .42f, s * .76f); cubicTo(s * .52f, s * .48f, s * .70f, s * .22f, s * 1.0f, s * -.02f) }; drawPath(p, l.accent, style = Stroke(2.8.dp.toPx(), cap = StrokeCap.Round, join = StrokeJoin.Round)) } }
    }
}

/** 켜고 끄기 한 줄 (줄 전체가 눌림) */
@Composable
fun NowToggle(title: String, sub: String? = null, on: Boolean, enabled: Boolean = true, onChange: (Boolean) -> Unit) {
    val l = LocalLook.current
    Row(Modifier.fillMaxWidth().clip(l.btn).toggleable(on, enabled = enabled, role = A11yRole.Switch, onValueChange = onChange).heightIn(min = (48 * l.dens).coerceAtLeast(48f).dp).padding(vertical = 5.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) { Column(Modifier.weight(1f)) { Text(title, color = l.text, fontSize = 15.sp, lineHeight = 21.sp); if (sub != null) Text(sub, color = l.sub, fontSize = 13.sp, lineHeight = 18.sp) }; NowSwitch(on, null, enabled = enabled) }
}

/** 입력 칸: OutlinedTextField 와 같은 쓰임. 클로드 에디션은 종이 위에 아랫줄 하나 */
@Composable
fun NowField(value: String, onValueChange: (String) -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true, readOnly: Boolean = false, textStyle: TextStyle = LocalTextStyle.current, label: (@Composable () -> Unit)? = null, placeholder: (@Composable () -> Unit)? = null, leadingIcon: (@Composable () -> Unit)? = null, trailingIcon: (@Composable () -> Unit)? = null, prefix: (@Composable () -> Unit)? = null, suffix: (@Composable () -> Unit)? = null,
             supportingText: (@Composable () -> Unit)? = null, isError: Boolean = false, visualTransformation: VisualTransformation = VisualTransformation.None, keyboardOptions: KeyboardOptions = KeyboardOptions.Default, keyboardActions: KeyboardActions = KeyboardActions.Default, singleLine: Boolean = false, maxLines: Int = if (singleLine) 1 else Int.MAX_VALUE, minLines: Int = 1, interactionSource: MutableInteractionSource? = null, shape: Shape? = null, colors: TextFieldColors? = null) {
    val l = LocalLook.current
    if (!l.claude) OutlinedTextField(value, onValueChange, modifier, enabled, readOnly, textStyle, label, placeholder, leadingIcon, trailingIcon, prefix, suffix, supportingText, isError, visualTransformation, keyboardOptions, keyboardActions, singleLine, maxLines, minLines, interactionSource, if (l.plus) l.btn else shape ?: OutlinedTextFieldDefaults.shape, colors ?: OutlinedTextFieldDefaults.colors())
    else TextField(value, onValueChange, modifier, enabled, readOnly, textStyle, label, placeholder, leadingIcon, trailingIcon, prefix, suffix, supportingText, isError, visualTransformation, keyboardOptions, keyboardActions, singleLine, maxLines, minLines, interactionSource, RoundedCornerShape(topStart = 5.dp, topEnd = 5.dp),
        TextFieldDefaults.colors(focusedContainerColor = l.surface, unfocusedContainerColor = l.surface, disabledContainerColor = l.window, errorContainerColor = l.surface, focusedIndicatorColor = l.accent, unfocusedIndicatorColor = l.ctl, disabledIndicatorColor = l.line, cursorColor = l.accent, focusedLabelColor = l.sub, unfocusedLabelColor = l.sub, focusedTextColor = l.text, unfocusedTextColor = l.text))
}

/** 여러 칸 중 하나: 클로드 에디션은 윤곽선 안의 글자, 고른 칸은 형광펜 + 아래 점토색 줄 */
@Composable
fun NowSegments(labels: List<String>, sel: Int, modifier: Modifier = Modifier, fill: Boolean = true, onPick: (Int) -> Unit) {
    val l = LocalLook.current; val sh = l.btn; val edge = if (l.claude) l.ctl.copy(alpha = .55f) else l.line
    Row(modifier.clip(sh).background(if (l.claude) l.surface else l.surface2).border(1.dp, edge, sh).height(IntrinsicSize.Min).selectableGroup()) {
        labels.forEachIndexed { i, t -> val on = i == sel
            if (i > 0 && l.claude) VerticalDivider(color = l.line)
            Box((if (fill) Modifier.weight(1f) else Modifier).fillMaxHeight().then(if (!on) Modifier else if (l.claude) Modifier.background(l.marker).drawBehind { drawRect(l.accent, Offset(0f, size.height - 3.dp.toPx()), Size(size.width, 3.dp.toPx())) } else Modifier.padding(3.dp).background(l.fill, sh)).selectable(on, role = A11yRole.RadioButton) { onPick(i) }.heightIn(min = 46.dp).padding(horizontal = 12.dp, vertical = 6.dp), Alignment.Center) {
                Text(t, color = if (on && !l.claude) l.onAccent else l.text, fontSize = 14.sp, lineHeight = 17.sp, fontWeight = if (on) FontWeight.SemiBold else null, textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

/** 알약 단추 묶음 중 하나 고르기 (좁으면 다음 줄로) */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun NowChips(options: List<Pair<String, String>>, sel: String, onPick: (String) -> Unit) = FlowRow(Modifier.selectableGroup(), Arrangement.spacedBy(8.dp), Arrangement.spacedBy(8.dp)) {
    val l = LocalLook.current; val sh = RoundedCornerShape(if (l.simple) 9.dp else minOf(l.btnRadius, 14.dp))
    options.forEach { (k, t) -> val on = k == sel
        Box(Modifier.clip(sh).background(if (on) l.marker else if (l.claude) l.surface else Color.Transparent).border(if (on && !l.claude) 1.5.dp else 1.dp, if (on) l.accent else l.ctl.copy(alpha = .55f), sh).selectable(on, role = A11yRole.RadioButton) { onPick(k) }.heightIn(min = 44.dp).padding(horizontal = 14.dp, vertical = 8.dp), Alignment.Center) { Text(t, color = l.text, fontSize = 14.sp, lineHeight = 18.sp, fontWeight = if (on) FontWeight.SemiBold else null) } }
}

/** 진행 막대. null = 얼마나 남았는지 모름 */
@Composable
fun NowProgress(f: Float?, modifier: Modifier = Modifier) {
    val l = LocalLook.current
    if (f == null) { if (l.claude) NowDots(modifier) else LinearProgressIndicator(modifier.fillMaxWidth(), color = l.accent, trackColor = l.surface2); return }
    Canvas(modifier.fillMaxWidth().height(if (l.claude) 5.dp else 7.dp)) { val r = androidx.compose.ui.geometry.CornerRadius(size.height / 2); if (l.claude) drawRect(l.line, Offset(0f, size.height / 2 - .5.dp.toPx()), Size(size.width, 1.dp.toPx())) else drawRoundRect(l.surface2, cornerRadius = r); val w = size.width * f.coerceIn(0f, 1f); if (w > 0) drawRoundRect(l.fill, size = Size(maxOf(size.height, w), size.height), cornerRadius = r) }
}
/** 기다리는 중: 점 세 개가 차례로 숨을 쉼 */
@Composable
fun NowDots(modifier: Modifier = Modifier, color: Color = LocalLook.current.let { if (it.claude) it.text else it.accent }) {
    val off = still(); val tr = rememberInfiniteTransition(label = "dots"); val p by tr.animateFloat(0f, 1f, infiniteRepeatable(tween(1400, easing = LinearEasing)), label = "d")
    Canvas(modifier.size(38.dp, 14.dp)) { for (i in 0..2) { val k = if (off) .6f else .5f + .5f * kotlin.math.sin((p * 2 * Math.PI - i * .9)).toFloat(); drawCircle(color.copy(alpha = .3f + .7f * k), 3.2.dp.toPx() * (.7f + .3f * k), Offset(7.dp.toPx() + i * 12.dp.toPx(), size.height / 2)) } }
}

/** 고른 줄: 클로드 에디션은 형광펜 바탕 + 왼쪽 점토색 막대 */
@Composable
fun Modifier.marked(on: Boolean): Modifier { val l = LocalLook.current; return if (!on) this else this.background(l.marker).then(if (l.claude) Modifier.drawBehind { drawRect(l.accent, size = Size(3.dp.toPx(), size.height)) } else Modifier) }
