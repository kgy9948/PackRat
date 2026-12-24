// 테마 역할 색과 모든 화면이 함께 쓰는 조각들. 화면은 색 · 모양을 직접 정하지 않고 여기 것만 쓴다 (테마를 바꾸면 배치까지 함께 바뀜)
package com.namulabs.zipnow

import com.namulabs.theme.Look
import android.provider.Settings
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsFocusedAsState
import androidx.compose.foundation.interaction.collectIsHoveredAsState
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties

/** 역할 색 + 모양. paper = 클로드 에디션 (공책 배치) */
class Pal(val dark: Boolean, val window: Color, val surface: Color, val surface2: Color, val border: Color, val ctl: Color, val text: Color, val sub: Color, val accent: Color, val onAccent: Color, val accent2: Color,
          val marker: Color, val good: Color, val warn: Color, val bad: Color, val paper: Boolean = false, val radius: Int = 16, val gradient: Boolean = false, val btn: Int = if (paper) 10 else minOf(radius, 11), val onBad: Color = window, val dens: Float = 1f)
private fun c(rgb: Long) = Color(0xFF000000 or rgb)
internal val SimpleLight = Pal(false, c(0xF5F6FA), c(0xFFFFFF), c(0xEBEDF3), c(0xE3E5EC), c(0x8A90A0), c(0x15171C), c(0x5F6472), c(0x1F5BD8), c(0xFFFFFF), c(0x0B7470), c(0xD9E4FA), c(0x2A8A3C), c(0x9A6500), c(0xC92A20))
internal val SimpleDark = Pal(true, c(0x111215), c(0x1B1C21), c(0x26282F), c(0x2E3038), c(0x767A88), c(0xECECF1), c(0xA2A4B1), c(0x6993EA), c(0x101114), c(0x5CC9C1), c(0x26365C), c(0x46D17E), c(0xFFC14D), c(0xFF7A74))
/** 공통 테마(Look) → 이 앱의 역할 색. 심플은 예전 색 그대로 */
internal fun palOf(l: Look): Pal = if (l.simple) (if (l.dark) SimpleDark else SimpleLight)
    else Pal(l.dark, l.window, l.surface, l.surface2, l.line, l.ctl, l.text, l.sub, l.accent, l.onAccent, l.accent2, l.marker, l.good, l.warn, l.danger, l.claude, l.cardRadius.value.toInt(), l.gradient, l.btnRadius.value.toInt(), l.onDanger, l.dens)
internal val LocalPal = staticCompositionLocalOf { SimpleDark }
/** 창 너비 등급: 창 크기로만 정한다 (기기 종류 · 방향이 아니라) */
internal enum class Wide { COMPACT, MEDIUM, EXPANDED }
@Composable internal fun wide(): Wide { val w = LocalConfiguration.current.screenWidthDp; return if (w < 600) Wide.COMPACT else if (w < 840) Wide.MEDIUM else Wide.EXPANDED }

internal val Shape: RoundedCornerShape @Composable get() = RoundedCornerShape(LocalPal.current.radius.dp)
internal val Btn: RoundedCornerShape @Composable get() = RoundedCornerShape(LocalPal.current.btn.dp)

@Composable
internal fun ZipTheme(p: Pal, content: @Composable () -> Unit) {
    // Material 부품의 색은 바깥의 NowLook 이 이미 맞춰 두었다
    CompositionLocalProvider(LocalPal provides p) { Surface(Modifier.fillMaxSize(), color = p.window, contentColor = p.text) { content() } }
}

@Composable internal fun motionOff(): Boolean { val ctx = LocalContext.current; return remember { runCatching { Settings.Global.getFloat(ctx.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) }.getOrDefault(1f) == 0f } }

/* ───────────── 글 ───────────── */

@Composable internal fun Hint(s: String, color: Color = LocalPal.current.sub, modifier: Modifier = Modifier) = Text(s, modifier, fontSize = 13.sp, lineHeight = 18.sp, color = color)
@Composable internal fun Body(s: String, modifier: Modifier = Modifier, bold: Boolean = false, color: Color = LocalPal.current.text) = Text(s, modifier, fontSize = 15.sp, lineHeight = 21.sp, color = color, fontWeight = if (bold) FontWeight.SemiBold else null)
@Composable internal fun SectionTitle(s: String, modifier: Modifier = Modifier) { val p = LocalPal.current; Text(s, modifier, fontWeight = FontWeight.Bold, fontSize = if (p.paper) 20.sp else 15.sp, lineHeight = if (p.paper) 28.sp else 20.sp, color = p.text, fontFamily = if (p.paper) FontFamily.Serif else null) }

/* ───────────── 화면 틀 ───────────── */

/**
 * 화면 하나. state = 지금 상태를 말해 주는 한 문장. dock = 아래에서 하는 일(버튼). full = 목록 · 표처럼 폭을 다 쓰는 화면 (content 가 알아서 스크롤)
 */
@Composable
internal fun Page(title: String, state: String? = null, onBack: (() -> Unit)?, actions: @Composable RowScope.() -> Unit = {}, full: Boolean = false, dock: (@Composable () -> Unit)? = null, content: @Composable ColumnScope.() -> Unit) {
    val p = LocalPal.current
    val max = 760.dp
    Box(Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize(), horizontalAlignment = Alignment.CenterHorizontally) {
            val head = @Composable {
                if (p.paper) Column((if (full) Modifier.fillMaxWidth() else Modifier.widthIn(max = max).fillMaxWidth()).padding(start = 16.dp, end = 8.dp, top = if (wide() == Wide.COMPACT) 14.dp else 28.dp, bottom = 10.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        if (onBack != null) IconBtn(Icons.AutoMirrored.Filled.ArrowBack, t("뒤로", "Back"), Modifier.offset(x = (-12).dp), onClick = onBack)
                        Text(title, Modifier.weight(1f), fontSize = if (wide() == Wide.COMPACT) 24.sp else 28.sp, lineHeight = 36.sp, fontFamily = FontFamily.Serif, fontWeight = FontWeight.Bold, color = p.text, maxLines = 2, overflow = TextOverflow.Ellipsis)
                        actions()
                    }
                    if (state != null) Text(state, fontSize = 15.sp, lineHeight = 22.sp, color = p.sub)
                }
                else Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    if (onBack != null) IconBtn(Icons.AutoMirrored.Filled.ArrowBack, t("뒤로", "Back"), onClick = onBack) else Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f)) {
                        Text(title, fontSize = if (onBack == null) 24.sp else 19.sp, fontWeight = FontWeight.Bold, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        if (state != null) Text(state, fontSize = 12.sp, color = p.sub, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    }
                    actions()
                }
            }
            head()
            if (full) Column(Modifier.weight(1f).fillMaxWidth(), content = content)
            else Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).widthIn(max = max).fillMaxWidth().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy((if (p.paper) 20 else 12).dp * p.dens)) { content(); Spacer(Modifier.height(if (dock != null && p.paper) 96.dp else 16.dp)) }
            if (dock != null && (!p.paper || full)) DockBox { dock() }
        }
        if (dock != null && p.paper && !full) Box(Modifier.align(Alignment.BottomCenter)) { DockBox { dock() } }
    }
}

/** 아래에서 하는 일을 담는 자리 */
@Composable
internal fun DockBox(content: @Composable () -> Unit) {
    val p = LocalPal.current
    if (p.paper) Surface(Modifier.padding(12.dp).widthIn(max = 720.dp).fillMaxWidth().shadow(10.dp, RoundedCornerShape(18.dp), ambientColor = Color.Black.copy(alpha = .12f), spotColor = Color.Black.copy(alpha = .12f)), shape = RoundedCornerShape(18.dp), color = p.surface, border = BorderStroke(1.dp, p.border)) { Box(Modifier.padding(12.dp)) { content() } }
    else Surface(Modifier.fillMaxWidth(), color = p.surface, border = if (p.dark) null else BorderStroke(1.dp, p.border), shape = RoundedCornerShape(topStart = 18.dp, topEnd = 18.dp)) { Box(Modifier.fillMaxWidth().padding(12.dp), contentAlignment = Alignment.Center) { Box(Modifier.widthIn(max = 760.dp).fillMaxWidth()) { content() } } }
}
/** 상태 한 줄(왼쪽) + 버튼들(오른쪽). 좁으면 두 줄로 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun Dock(status: String?, buttons: @Composable FlowRowScope.() -> Unit) {
    FlowRow(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        if (status != null) Text(status, Modifier.weight(1f).widthIn(min = 120.dp).align(Alignment.CenterVertically), fontSize = 14.sp, lineHeight = 19.sp, color = LocalPal.current.text, maxLines = 2, overflow = TextOverflow.Ellipsis)
        buttons()
    }
}

/** 관련된 것 묶음: 심플은 카드, 공책 테마는 위 가는 줄 + 제목 (넓으면 제목이 왼쪽 여백에 걸린다) */
@Composable
internal fun Section(title: String?, desc: String? = null, modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    val p = LocalPal.current
    if (!p.paper) { Box2(modifier) { if (title != null) SectionTitle(title); if (desc != null) Hint(desc); content() }; return }
    Column(modifier.fillMaxWidth()) {
        HorizontalDivider(color = p.border); Spacer(Modifier.height(14.dp))
        BoxWithConstraints { if (maxWidth >= 700.dp && title != null) Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) { SectionTitle(title); if (desc != null) Hint(desc) }
            Column(Modifier.weight(2f), verticalArrangement = Arrangement.spacedBy(10.dp), content = content)
        } else Column(verticalArrangement = Arrangement.spacedBy(10.dp)) { if (title != null) SectionTitle(title); if (desc != null) Hint(desc); content() } }
    }
}
/** 물건(저장소 · 파일 · 앱) 하나를 담는 상자 */
@Composable
internal fun Box2(modifier: Modifier = Modifier, onClick: (() -> Unit)? = null, pad: Dp = 16.dp, content: @Composable ColumnScope.() -> Unit) {
    val p = LocalPal.current
    Surface(modifier.fillMaxWidth().clip(Shape).then(if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier), shape = Shape, color = p.surface, border = if (p.dark && !p.paper) null else BorderStroke(1.dp, p.border)) {
        Column(Modifier.padding(pad), verticalArrangement = Arrangement.spacedBy(8.dp)) { content() }
    }
}

/* ───────────── 단추 · 스위치 · 입력 ───────────── */

@Composable
internal fun MainButton(text: String, modifier: Modifier = Modifier, icon: ImageVector? = null, enabled: Boolean = true, danger: Boolean = false, onClick: () -> Unit) {
    val p = LocalPal.current; val bg = if (danger) p.bad else p.accent
    val brush = if (p.gradient && enabled && !danger) Brush.horizontalGradient(listOf(p.accent, p.accent2)) else SolidColor(bg)
    Button(onClick, modifier.heightIn(min = 48.dp).then(if (enabled) Modifier.background(brush, Btn) else Modifier), enabled = enabled, shape = Btn, contentPadding = PaddingValues(horizontal = 16.dp, vertical = 8.dp),
        colors = ButtonDefaults.buttonColors(containerColor = Color.Transparent, contentColor = if (danger) p.onBad else p.onAccent, disabledContainerColor = p.surface2, disabledContentColor = p.sub)) { Label(text, icon) }
}
@Composable
internal fun SubButton(text: String, modifier: Modifier = Modifier, icon: ImageVector? = null, enabled: Boolean = true, onClick: () -> Unit) {
    val p = LocalPal.current
    OutlinedButton(onClick, modifier.heightIn(min = 48.dp), enabled = enabled, shape = Btn, border = BorderStroke(1.dp, if (enabled) p.ctl else p.border), contentPadding = PaddingValues(horizontal = 14.dp, vertical = 8.dp),
        colors = ButtonDefaults.outlinedButtonColors(containerColor = if (p.paper) p.surface else Color.Transparent, contentColor = p.text)) { Label(text, icon) }
}
@Composable
internal fun QuietButton(text: String, modifier: Modifier = Modifier, danger: Boolean = false, enabled: Boolean = true, onClick: () -> Unit) {
    val p = LocalPal.current
    TextButton(onClick, modifier.heightIn(min = 48.dp), enabled = enabled, shape = Btn, contentPadding = PaddingValues(horizontal = 12.dp), colors = ButtonDefaults.textButtonColors(contentColor = if (danger) p.bad else if (p.paper) p.accent2 else p.accent)) { Label(text, null) }
}
@Composable private fun Label(text: String, icon: ImageVector?) { if (icon != null) { Icon(icon, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)) }; Text(text, fontSize = 14.sp, lineHeight = 18.sp, maxLines = 2, overflow = TextOverflow.Ellipsis) }

@Composable
internal fun IconBtn(icon: ImageVector, desc: String, modifier: Modifier = Modifier, tint: Color = LocalPal.current.text, enabled: Boolean = true, onClick: () -> Unit) =
    IconButton(onClick, modifier.size(48.dp), enabled = enabled) { Icon(icon, desc, tint = if (enabled) tint else LocalPal.current.border) }

/** 켜고 끄기: 줄 전체를 눌러도 된다 */
@Composable
internal fun OnOff(title: String, desc: String? = null, on: Boolean, enabled: Boolean = true, onChange: (Boolean) -> Unit) {
    val p = LocalPal.current
    Row(Modifier.fillMaxWidth().clip(Btn).toggleable(on, enabled = enabled, role = Role.Switch, onValueChange = onChange).heightIn(min = 48.dp).padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f).padding(end = 12.dp)) { Body(title); if (desc != null) Hint(desc) }
        if (p.paper) Box(Modifier.size(40.dp, 22.dp).clip(CircleShape).background(if (on) p.accent else Color.Transparent).border(1.5.dp, if (on) p.accent else p.ctl, CircleShape), contentAlignment = if (on) Alignment.CenterEnd else Alignment.CenterStart) {
            Box(Modifier.padding(3.dp).size(16.dp).clip(CircleShape).background(if (on) p.onAccent else p.ctl), contentAlignment = Alignment.Center) { if (on) Icon(Icons.Filled.Check, null, Modifier.size(12.dp), tint = p.accent) }
        } else Switch(on, null, enabled = enabled, colors = SwitchDefaults.colors(checkedTrackColor = p.accent, checkedThumbColor = p.onAccent, uncheckedTrackColor = p.surface2, uncheckedThumbColor = p.ctl, uncheckedBorderColor = p.ctl))
    }
}
@Composable
internal fun Tick(on: Boolean, modifier: Modifier = Modifier) {
    val p = LocalPal.current
    Box(modifier.size(22.dp).clip(RoundedCornerShape(5.dp)).background(if (on) p.accent else Color.Transparent).border(1.5.dp, if (on) p.accent else p.ctl, RoundedCornerShape(5.dp)), contentAlignment = Alignment.Center) { if (on) Icon(Icons.Filled.Check, null, Modifier.size(17.dp), tint = p.onAccent) }
}
@Composable
internal fun CheckLine(text: String, on: Boolean, desc: String? = null, onChange: (Boolean) -> Unit) =
    Row(Modifier.fillMaxWidth().clip(Btn).toggleable(on, role = Role.Checkbox, onValueChange = onChange).heightIn(min = 48.dp).padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) { Tick(on); Spacer(Modifier.width(12.dp)); Column(Modifier.weight(1f)) { Body(text); if (desc != null) Hint(desc) } }

/** 여럿 중 하나. 자리가 모자라면 줄을 바꾼다 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun Chips(options: List<Pair<String, String>>, selected: String, wrap: Boolean = true, onSelect: (String) -> Unit) {
    @Composable fun One(k: String, l: String) = Chip(l, k == selected) { onSelect(k) }
    if (wrap) FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { options.forEach { (k, l) -> One(k, l) } }
    else Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) { options.forEach { (k, l) -> One(k, l) } }
}
@Composable
internal fun Chip(label: String, on: Boolean, icon: ImageVector? = null, onClick: () -> Unit) {
    val p = LocalPal.current; val sh = RoundedCornerShape(minOf(p.btn, 10).dp)
    Row(Modifier.clip(sh).background(if (on) p.marker else if (p.paper) p.surface else Color.Transparent).border(1.dp, if (on) p.accent else p.ctl.copy(alpha = .6f), sh).selectable(on, role = Role.RadioButton, onClick = onClick).heightIn(min = 40.dp).padding(horizontal = 14.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        if (icon != null) { Icon(icon, null, Modifier.size(17.dp), tint = if (on) p.accent else p.sub); Spacer(Modifier.width(6.dp)) }
        Text(label, fontSize = 14.sp, lineHeight = 18.sp, color = p.text, fontWeight = if (on) FontWeight.SemiBold else null)
    }
}

@Composable
internal fun Input(value: String, onChange: (String) -> Unit, modifier: Modifier = Modifier, label: String? = null, hint: String? = null, error: String? = null, suffix: String? = null, single: Boolean = true, visual: VisualTransformation = VisualTransformation.None, keys: KeyboardOptions = KeyboardOptions.Default, actions: KeyboardActions = KeyboardActions.Default, mono: Boolean = false, trailing: (@Composable () -> Unit)? = null) {
    val p = LocalPal.current; val src = remember { MutableInteractionSource() }; val focus by src.collectIsFocusedAsState()
    Column(modifier) {
        if (label != null) Hint(label, modifier = Modifier.padding(bottom = 4.dp))
        val line = if (error != null) p.bad else if (focus) p.accent else p.ctl
        Row(Modifier.fillMaxWidth().then(if (p.paper) Modifier.background(p.surface, RoundedCornerShape(topStart = 6.dp, topEnd = 6.dp)).drawBehind { val w = if (focus) 2.dp.toPx() else 1.dp.toPx(); drawLine(line, Offset(0f, size.height - w / 2), Offset(size.width, size.height - w / 2), w) }
            else Modifier.background(p.surface, Btn).border(if (focus) 2.dp else 1.dp, line, Btn)).heightIn(min = 48.dp).padding(start = 12.dp, end = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.weight(1f).padding(vertical = 10.dp)) {
                if (value.isEmpty() && hint != null) Text(hint, fontSize = 15.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
                BasicTextField(value, onChange, Modifier.fillMaxWidth(), singleLine = single, textStyle = TextStyle(color = p.text, fontSize = 15.sp, fontFamily = if (mono) FontFamily.Monospace else null), cursorBrush = SolidColor(p.accent), visualTransformation = visual, keyboardOptions = keys, keyboardActions = actions, interactionSource = src)
            }
            if (suffix != null) Text(suffix, Modifier.padding(horizontal = 8.dp), color = p.sub, fontSize = 15.sp)
            if (trailing != null) trailing() else if (single && focus && value.isNotEmpty()) IconBtn(Icons.Filled.Close, t("지우기", "Clear"), tint = p.sub) { onChange("") }
        }
        if (error != null) Hint(error, p.bad, Modifier.padding(top = 4.dp))
    }
}

/** 진행 줄. null = 얼마나 남았는지 모름 */
@Composable
internal fun Bar(f: Float?, modifier: Modifier = Modifier, color: Color = LocalPal.current.accent) {
    val p = LocalPal.current; val m = modifier.fillMaxWidth().height(6.dp).clip(RoundedCornerShape(3.dp))
    if (f != null) LinearProgressIndicator({ f }, m, color = color, trackColor = p.surface2, drawStopIndicator = {}) else LinearProgressIndicator(m, color = color, trackColor = p.surface2)
}
/** 기다리는 중: 공책 테마는 잉크 점 셋 */
@Composable
internal fun Waiting(modifier: Modifier = Modifier) {
    val p = LocalPal.current
    if (!p.paper) { CircularProgressIndicator(modifier, color = p.accent); return }
    if (motionOff()) { Text("…", modifier, fontSize = 28.sp, color = p.sub); return }
    val tr = rememberInfiniteTransition(label = "wait")
    Row(modifier, horizontalArrangement = Arrangement.spacedBy(8.dp)) { for (i in 0..2) { val a by tr.animateFloat(.25f, .25f, infiniteRepeatable(androidx.compose.animation.core.keyframes { durationMillis = 1200; .25f at 0; 1f at 200 + i * 200; .25f at 500 + i * 200; .25f at 1200 }, RepeatMode.Restart), label = "dot$i"); Box(Modifier.size(9.dp).clip(CircleShape).background(p.text.copy(alpha = a))) } }
}
@Composable
internal fun Nothing(text: String, action: String? = null, onAction: () -> Unit = {}) = Column(Modifier.fillMaxWidth().padding(24.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
    Text(text, color = LocalPal.current.sub, fontSize = 14.sp, lineHeight = 20.sp, textAlign = androidx.compose.ui.text.style.TextAlign.Center)
    if (action != null) SubButton(action, onClick = onAction)
}

/** 고른 줄 표시: 심플은 옅은 색, 공책 테마는 형광펜 + 왼쪽 막대 */
@Composable
internal fun Modifier.marked(on: Boolean, cursor: Boolean = false, src: MutableInteractionSource? = null): Modifier {
    val p = LocalPal.current; val hover = src?.collectIsHoveredAsState()?.value == true
    return this.background(if (on) p.marker else if (hover) p.surface2 else Color.Transparent)
        .drawBehind { if (on) drawRect(p.accent, size = androidx.compose.ui.geometry.Size(3.dp.toPx(), size.height)); if (cursor) drawRect(p.accent2, style = androidx.compose.ui.graphics.drawscope.Stroke(2.dp.toPx())) }
}

/* ───────────── 창 ───────────── */

/** 대화 상자. 큰 화면에서도 560 을 넘지 않는다 */
@Composable
internal fun Sheet(onDismiss: () -> Unit, dismissable: Boolean = true, content: @Composable ColumnScope.() -> Unit) {
    val p = LocalPal.current
    val out by rememberUpdatedState(onDismiss)
    // 창을 화면 가득 펴고 막대 · 자판 자리를 직접 비운다 (내용 크기 창은 긴 내용일 때 아래 단추가 막대나 자판에 가렸다)
    Dialog(onDismissRequest = onDismiss, properties = DialogProperties(dismissOnBackPress = dismissable, dismissOnClickOutside = false, usePlatformDefaultWidth = false, decorFitsSystemWindows = false)) {
        val win = (androidx.compose.ui.platform.LocalView.current.parent as? androidx.compose.ui.window.DialogWindowProvider)?.window; val low = wide() == Wide.COMPACT
        SideEffect { win?.run {
            // Compose 는 화면 크기로 재는데, Android 15 부터 그 크기에 막대 자리가 들어 있다. 창도 막대 아래까지 펴야 맞는다 (그 전에는 둘 다 막대를 뺀 크기)
            if (android.os.Build.VERSION.SDK_INT >= 35 && attributes.fitInsetsTypes != 0) attributes = attributes.apply { fitInsetsTypes = 0 }
            setLayout(android.view.WindowManager.LayoutParams.MATCH_PARENT, android.view.WindowManager.LayoutParams.MATCH_PARENT)
        } }
        Box(Modifier.fillMaxSize().pointerInput(dismissable) { if (dismissable) detectTapGestures { out() } }.windowInsetsPadding(WindowInsets.safeDrawing).padding(if (low) 10.dp else 16.dp), contentAlignment = if (low) Alignment.BottomCenter else Alignment.Center) {
            Surface(Modifier.widthIn(max = 560.dp).fillMaxWidth().pointerInput(Unit) { detectTapGestures { } }, shape = RoundedCornerShape(if (p.paper) 14.dp else minOf(22, p.radius + 6).dp), color = p.surface, contentColor = p.text, border = if (p.paper) BorderStroke(1.dp, p.border) else null) {
                Column(Modifier.padding(20.dp).fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(10.dp)) { content() }
            }
        }
    }
}
@Composable internal fun SheetTitle(s: String, icon: ImageVector? = null, tint: Color = LocalPal.current.accent) = Row(verticalAlignment = Alignment.CenterVertically) {
    val p = LocalPal.current
    if (icon != null) { Icon(icon, null, tint = tint); Spacer(Modifier.width(8.dp)) }
    Text(s, fontWeight = FontWeight.Bold, fontSize = 18.sp, lineHeight = 24.sp, color = p.text, fontFamily = if (p.paper) FontFamily.Serif else null, maxLines = 3, overflow = TextOverflow.Ellipsis)
}
@OptIn(ExperimentalLayoutApi::class)
@Composable internal fun SheetButtons(content: @Composable FlowRowScope.() -> Unit) = FlowRow(Modifier.fillMaxWidth().padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End), content = content)
@Composable internal fun ColumnScope.SheetBody(content: @Composable ColumnScope.() -> Unit) = Column(Modifier.weight(1f, fill = false).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(10.dp), content = content)

@Composable
internal fun SelectionContainerText(s: String) {
    val p = LocalPal.current
    androidx.compose.foundation.text.selection.SelectionContainer { Text(s, fontSize = 12.sp, lineHeight = 17.sp, color = p.text, fontFamily = FontFamily.Monospace, modifier = Modifier.fillMaxWidth().clip(RoundedCornerShape(8.dp)).background(p.surface2).padding(10.dp)) }
}
