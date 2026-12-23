// 테마 고르기 · 팔레트 고르기/만들기/공유 화면. 설정 화면의 카드(절) 안에 ThemeSettings() 하나만 넣으면 된다.
package com.namulabs.theme

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.graphics.BitmapFactory
import android.net.Uri
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.*
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.drag
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role as A11yRole
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import kotlin.math.*

private fun t(ko: String, en: String) = NowThemes.t(ko, en)
private val ROLES get() = listOf(t("창 바탕", "Window"), t("칸 바탕", "Surface"), t("칸 바탕 2", "Surface 2"), t("선", "Line"), t("글자", "Text"), t("보조 글자", "Secondary text"), t("포인트", "Accent"), t("포인트 위 글자", "Text on accent"), t("두 번째 포인트", "Second accent"), t("좋음", "Good"), t("주의", "Warning"), t("위험", "Danger"))

/** scan = 이 앱에 QR 읽기가 있으면 넘김 (읽은 글을 돌려주는 함수). 없으면 붙여 넣기 · 파일만 */
@Composable
fun ThemeSettings(modifier: Modifier = Modifier, scan: (((String) -> Unit) -> Unit)? = null) {
    val l = LocalLook.current; var maker by remember { mutableStateOf<Boolean?>(null) }
    Column(modifier.fillMaxWidth(), Arrangement.spacedBy(10.dp)) {
        Tiles(ThemeIds.ALL, NowThemes.id) { NowThemes.choose(it) }
        if (NowThemes.id == "auto") {
            Text(t("기기의 밝은/어두운 모드를 따라 아래 두 테마를 오갑니다.", "Follows the device's light/dark mode and switches between the two themes below."), color = l.sub, fontSize = 13.sp, lineHeight = 18.sp)
            for (d in listOf(false, true)) { val s = if (d) NowThemes.sideDark else NowThemes.sideLight
                Text(if (d) t("어두울 때", "When dark") else t("밝을 때", "When light"), color = l.text, fontSize = 14.sp, fontWeight = FontWeight.SemiBold)
                NowChips((if (d) ThemeIds.DARK_SIDE else ThemeIds.LIGHT_SIDE).map { it to ThemeIds.name(it, NowThemes.korean()) }, s) { NowThemes.chooseSide(d, it) }
                if (s.endsWith("plus")) PaletteRow(d) { maker = d }
            }
        } else if (NowThemes.id.endsWith("plus")) PaletteRow(NowThemes.id == "dark-plus") { maker = NowThemes.id == "dark-plus" }
        if (!l.simple) SafeButton(t("심플 테마로 돌아가기", "Back to the simple theme")) { NowThemes.backToSimple() }
    }
    maker?.let { d -> PaletteStudio(d, scan) { maker = null } }
}

/** 어떤 팔레트에서도 보이는 버튼 (늘 흰 바탕 · 검은 글자) */
@Composable
fun SafeButton(text: String, onClick: () -> Unit) = Box(Modifier.clip(RoundedCornerShape(8.dp)).background(Color.White).border(1.5.dp, Color(0xFF404040), RoundedCornerShape(8.dp)).clickable(role = A11yRole.Button, onClick = onClick).heightIn(min = 48.dp).padding(horizontal = 16.dp, vertical = 10.dp), Alignment.Center) { Text(text, color = Color.Black, fontSize = 14.sp) }

@Composable
private fun Tiles(ids: List<String>, sel: String, onPick: (String) -> Unit) = BoxWithConstraints(Modifier.fillMaxWidth()) {
    val l = LocalLook.current; val cols = (maxWidth / 104.dp).toInt().coerceIn(2, 7)
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) { ids.chunked(cols).forEach { row -> Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        row.forEach { id -> val on = id == sel
            Column(Modifier.weight(1f).clip(RoundedCornerShape(12.dp)).background(if (on) l.marker else Color.Transparent).border(if (on) 2.dp else 1.dp, if (on) l.accent else l.line, RoundedCornerShape(12.dp)).selectable(on, role = A11yRole.RadioButton) { onPick(id) }.padding(6.dp), Arrangement.spacedBy(5.dp), Alignment.CenterHorizontally) {
                if (id == "auto") Row(Modifier.fillMaxWidth().aspectRatio(1.6f).clip(RoundedCornerShape(8.dp))) { Art(NowThemes.look("light"), Modifier.weight(1f).fillMaxHeight()); Art(NowThemes.look("dark"), Modifier.weight(1f).fillMaxHeight()) } else Art(NowThemes.look(id), Modifier.fillMaxWidth().aspectRatio(1.6f).clip(RoundedCornerShape(8.dp)))
                Text(ThemeIds.name(id, NowThemes.korean()).replace("에디션 ", "에디션\n").replace("Edition ", "Edition\n"), color = l.text, fontSize = 12.sp, lineHeight = 15.sp, textAlign = TextAlign.Center, minLines = 2, maxLines = 2, overflow = TextOverflow.Ellipsis, fontWeight = if (on) FontWeight.SemiBold else null)
            }
        }
        repeat(cols - row.size) { Spacer(Modifier.weight(1f)) }
    } } }
}

/** 테마 하나의 작은 그림 (클로드 에디션은 여백 · 책갈피까지) */
@Composable
private fun Art(k: Look, modifier: Modifier) = Canvas(modifier.background(k.window)) {
    val u = size.height / 40f; val w = size.width
    if (k.claude) {
        val m = 13 * u; drawRect(k.line, Offset(m, 0f), Size(1.dp.toPx(), size.height)); drawRoundRect(k.accent, Offset(2 * u, 6 * u), Size(m, 8 * u), CornerRadius(2.5f * u)); for (i in 0..1) drawRoundRect(k.sub, Offset(4.5f * u, (19 + i * 8) * u), Size(4 * u, 2.4f * u), CornerRadius(u))
        val x = m + 6 * u; drawRect(k.text, Offset(x, 7 * u), Size((w - x) * .5f, 3.4f * u)); drawRect(k.sub, Offset(x, 13 * u), Size((w - x) * .35f, 2 * u)); drawRect(k.line, Offset(x, 19 * u), Size(w - x - 5 * u, 1.dp.toPx())); drawRoundRect(k.surface, Offset(x, 26 * u), Size(w - x - 5 * u, 9 * u), CornerRadius(4 * u)); drawRoundRect(k.accent, Offset(w - 16 * u, 28 * u), Size(9 * u, 5 * u), CornerRadius(1.6f * u)); return@Canvas
    }
    val r = CornerRadius(minOf(10f, k.btnRadius.value) * .7f * u); drawRoundRect(k.surface, Offset(5 * u, 5 * u), Size(w - 10 * u, 30 * u), r); drawRoundRect(k.line, Offset(5 * u, 5 * u), Size(w - 10 * u, 30 * u), r, Stroke(1.dp.toPx()))
    drawRect(k.text, Offset(10 * u, 11 * u), Size((w - 20 * u) * .42f, 3.2f * u)); drawRect(k.sub, Offset(10 * u, 17 * u), Size((w - 20 * u) * .3f, 2.4f * u)); val bw = minOf(18 * u, w * .3f)
    drawRoundRect(k.fill, Offset(w - 10 * u - bw, 24 * u), Size(bw, 8 * u), r); if (w > 40 * u) listOf(k.accent2, k.good, k.warn, k.danger).forEachIndexed { i, c -> drawCircle(c, 2.4f * u, Offset((12.5f + i * 7) * u, 28 * u)) }
}

@Composable
private fun PaletteRow(dark: Boolean, onOpen: () -> Unit) {
    val l = LocalLook.current; val p = NowThemes.plus(dark)
    Row(Modifier.fillMaxWidth().clip(l.card).background(l.surface).border(1.dp, l.line, l.card).clickable(onClick = onOpen).padding(10.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) { Art(Look.of(p), Modifier.size(76.dp, 46.dp).clip(RoundedCornerShape(8.dp))); Column(Modifier.weight(1f)) { Text(p.title(NowThemes.korean()), color = l.text, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis); Text(t("팔레트 고르기 · 만들기", "Choose or make a palette"), color = l.sub, fontSize = 13.sp) }; Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, null, tint = l.sub) }
}

/** 대화 상자 창을 상태 표시줄 · 내비게이션 바 밑까지 넓힘 (안 하면 위는 회색, 아래는 바에 가려 잘림) */
@Composable
private fun FullWindow(dark: Boolean) {
    val v = androidx.compose.ui.platform.LocalView.current
    androidx.compose.runtime.SideEffect {
        val w = (v.parent as? androidx.compose.ui.window.DialogWindowProvider)?.window ?: return@SideEffect
        w.setLayout(-1, -1); w.setDimAmount(0f)
        w.addFlags(android.view.WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN or android.view.WindowManager.LayoutParams.FLAG_LAYOUT_INSET_DECOR)
        val a = w.attributes
        if (android.os.Build.VERSION.SDK_INT >= 30) a.fitInsetsTypes = 0
        if (android.os.Build.VERSION.SDK_INT >= 28) a.layoutInDisplayCutoutMode = 1
        w.attributes = a
        androidx.core.view.WindowCompat.getInsetsController(w, v).run { isAppearanceLightStatusBars = !dark; isAppearanceLightNavigationBars = !dark }
    }
}

/** 팔레트 작업실 (전체 화면) */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun PaletteStudio(dark0: Boolean, scan: (((String) -> Unit) -> Unit)? = null, onClose: () -> Unit) = Dialog({}, DialogProperties(usePlatformDefaultWidth = false, decorFitsSystemWindows = false, dismissOnBackPress = false, dismissOnClickOutside = false)) {
    val l = LocalLook.current; val ctx = LocalContext.current; val ko = NowThemes.korean(); FullWindow(l.dark)
    var dark by remember { mutableStateOf(dark0) }; var saved by remember { mutableStateOf(NowThemes.plus(dark0)) }; var p by remember { mutableStateOf(saved) }; var role by remember { mutableStateOf(Role.ACCENT) }
    val undo = remember { mutableStateListOf<Palette>() }; var ask by remember { mutableStateOf<String?>(null) }; var msg by remember { mutableStateOf<String?>(null) }; var after by remember { mutableStateOf<(() -> Unit)?>(null) }
    val dirty = !p.sameLook(saved); fun load(q: Palette) { saved = q; p = q; undo.clear() }
    fun set(q: Palette, push: Boolean = true) { if (q.sameLook(p)) return; if (push) { if (undo.size > 100) undo.removeAt(0); undo += p }; p = q.copy(id = if (p.builtIn) "" else p.id, name = if (p.builtIn) "" else p.name, nameEn = null) }
    fun leave(go: () -> Unit) { if (dirty) { after = go; ask = "leave" } else go() }
    fun store(name: String?): Boolean { val q = NowThemes.save(p.copy(name = name ?: p.name, id = if (name != null) "" else p.id)); if (q == null) { msg = t("팔레트는 ${NowThemes.MAX}개까지 저장할 수 있습니다. 안 쓰는 것을 지워 주세요.", "You can keep up to ${NowThemes.MAX} palettes. Delete one you no longer use."); return false }; load(q); return true }
    fun use() { NowThemes.use(p); if (NowThemes.id == "auto") NowThemes.chooseSide(dark, if (dark) "dark-plus" else "light-plus") else NowThemes.choose(if (dark) "dark-plus" else "light-plus"); onClose() }
    fun import(text: String): Boolean { val q = Palette.fromCode(text) ?: run { msg = t("팔레트 코드가 아니거나 중간이 잘렸습니다. 코드를 처음부터 끝까지 다시 복사해 주세요.", "This is not a palette code, or part of it is missing. Copy the whole code again."); return false }; val s = NowThemes.save(q.copy(id = "", name = q.name.ifEmpty { t("받은 팔레트", "Shared palette") })) ?: run { msg = t("팔레트는 ${NowThemes.MAX}개까지 저장할 수 있습니다. 안 쓰는 것을 지워 주세요.", "You can keep up to ${NowThemes.MAX} palettes. Delete one you no longer use."); return false }; dark = s.dark; load(s); return true }
    BackHandler { leave(onClose) }
    var picked by remember { mutableStateOf<List<Int>?>(null) }
    val photo = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { u -> if (u != null) { val c = runCatching { pictureColors(ctx, u) }.getOrDefault(emptyList()); if (c.isEmpty()) msg = t("이 사진을 열지 못했습니다. 다른 사진으로 해 보세요.", "Could not open this picture. Try another one.") else picked = c } }
    val file = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { u -> if (u != null) import(runCatching { ctx.contentResolver.openInputStream(u)!!.use { s -> val b = ByteArray(20000); val n = s.read(b); String(b, 0, maxOf(0, n)) } }.getOrDefault("")) }

    Column(Modifier.fillMaxSize().background(l.window).safeDrawingPadding()) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton({ leave(onClose) }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, t("뒤로", "Back"), tint = l.text) }
            Text(t("팔레트", "Palette"), Modifier.weight(1f), color = l.text, fontSize = 21.sp, fontWeight = FontWeight.SemiBold, fontFamily = l.serif)
            IconButton({ ask = "share" }) { Icon(Icons.Filled.Share, t("공유", "Share"), tint = l.text) }; IconButton({ ask = "import" }) { Icon(Icons.Filled.Add, t("가져오기", "Import"), tint = l.text) }
        }
        val list = @Composable { m: Modifier -> Column(m, Arrangement.spacedBy(10.dp)) {
            NowSegments(listOf(t("밝은 쪽", "Light"), t("어두운 쪽", "Dark")), if (dark) 1 else 0) { i -> if ((i == 1) != dark) leave { dark = i == 1; load(NowThemes.plus(dark)) } }
            val mine = NowThemes.mine.filter { it.dark == dark }; Caption(t("내 팔레트", "My palettes") + " (${NowThemes.mine.size}/${NowThemes.MAX})"); if (mine.isEmpty()) Text(t("아래에서 색을 바꾸거나 복제하면 여기에 생깁니다.", "Change a colour or duplicate one to add yours here."), color = l.sub, fontSize = 13.sp, lineHeight = 18.sp) else Gallery(mine, p.id, ko) { q -> leave { load(q) } }
            Caption(t("기본 팔레트", "Ready palettes")); Gallery(Palette.presets(dark), p.id, ko) { q -> leave { load(q) } }
        } }
        val edit = @Composable { m: Modifier -> Column(m, Arrangement.spacedBy(12.dp)) {
            Preview(p)
            val bad = p.issues(); if (bad.isNotEmpty()) { val w = bad.minByOrNull { it.ratio / it.need }!!; Row(Modifier.fillMaxWidth().clip(l.card).background(l.surface2).padding(12.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) { Icon(Icons.Filled.Warning, null, tint = l.warn); Text(t("'${ROLES[w.fore.ordinal]}' 이(가) '${ROLES[w.back.ordinal]}' 위에서 잘 안 보입니다", "\"${ROLES[w.fore.ordinal]}\" is hard to see on \"${ROLES[w.back.ordinal]}\"") + if (bad.size > 1) t(" (외 ${bad.size - 1}곳)", " (and ${bad.size - 1} more)") else "", Modifier.weight(1f), color = l.text, fontSize = 13.sp, lineHeight = 18.sp); NowBtn(t("고치기", "Fix")) { set(p.fixed()) } } }
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                NowBtn(t("한 가지 색으로", "From one colour")) { ask = "one" }; NowBtn(t("사진에서", "From a picture")) { photo.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) }; NowBtn(t("무작위", "Random")) { set(Palette.random((Math.random() * Int.MAX_VALUE).toInt(), dark).let { it.copy(density = p.density, fontScale = p.fontScale) }) }; NowBtn(t("되돌리기", "Undo"), enabled = undo.isNotEmpty()) { if (undo.isNotEmpty()) p = undo.removeAt(undo.lastIndex) }
            }
            BoxWithConstraints { val two = maxWidth >= 560.dp; val roles = @Composable { mm: Modifier -> Roles(p, role, mm) { role = it } }; val wheel = @Composable { mm: Modifier -> ColorPick(p[role], mm) { c, start -> set(p.with(role, c), start) } }
                if (two) Row(horizontalArrangement = Arrangement.spacedBy(20.dp)) { roles(Modifier.weight(1f)); wheel(Modifier.width(236.dp)) } else Column(Modifier.fillMaxWidth(), Arrangement.spacedBy(12.dp), Alignment.CenterHorizontally) { roles(Modifier); wheel(Modifier.widthIn(max = 300.dp)) } }
            Caption(t("모양", "Shape")); Range(t("모서리", "Corners"), p.radius, 0..20, "") { v, s -> set(p.copy(radius = v), s) }; Range(t("글자 크기", "Text size"), p.fontScale, 80..150, "%") { v, s -> set(p.copy(fontScale = v), s) }
            NowSegments(listOf(t("촘촘", "Tight"), t("보통", "Normal"), t("넉넉", "Roomy")), p.density) { set(p.copy(density = it)) }; NowToggle(t("버튼에 두 색 섞기", "Blend two colours on buttons"), on = p.gradient) { set(p.copy(gradient = it)) }
            if (!p.builtIn && p.id.isNotEmpty()) FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { NowBtn(t("이름 바꾸기", "Rename")) { ask = "rename" }; NowBtn(t("앞으로", "Move up")) { NowThemes.move(p.id, -1) }; NowBtn(t("뒤로", "Move down")) { NowThemes.move(p.id, 1) }; NowBtn(t("지우기", "Delete"), kind = Kind.DANGER) { ask = "delete" } }
        } }
        BoxWithConstraints(Modifier.weight(1f)) {
            if (maxWidth >= 840.dp) Row(Modifier.fillMaxSize()) { list(Modifier.width(330.dp).fillMaxHeight().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp, vertical = 8.dp)); VerticalDivider(color = l.line); edit(Modifier.weight(1f).fillMaxHeight().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp, vertical = 8.dp).nowColumn(720.dp)) }
            else Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).nowColumn(620.dp).padding(horizontal = 16.dp, vertical = 8.dp), Arrangement.spacedBy(18.dp)) { edit(Modifier); HorizontalDivider(color = l.line); list(Modifier) }
        }
        NowDock(if (dirty) t("저장하지 않은 색이 있습니다", "Unsaved changes") else p.title(ko)) { NowBtn(if (dirty) t("저장", "Save") else t("복제", "Duplicate"), kind = if (l.claude) Kind.QUIET else Kind.LINE) { if (dirty && p.id.isNotEmpty() && !p.builtIn) store(null) else { after = null; ask = "save" } }; NowBtn(t("이 팔레트 쓰기", "Use this palette"), kind = Kind.FILL) { if (!dirty) use() else if (p.id.isNotEmpty() && !p.builtIn) { if (store(null)) use() } else { after = { use() }; ask = "save" } } }
    }

    when (ask) {
        "save", "rename" -> { var n by remember { mutableStateOf(if (ask == "rename") p.name else free(p.title(ko))) }; val ren = ask == "rename"
            Ask(if (ren) t("이름 바꾸기", "Rename") else t("팔레트 저장", "Save palette"), if (ren) t("바꾸기", "Rename") else t("저장", "Save"), { ask = null; after = null }, { ask = null; if (ren) { NowThemes.mine.find { it.id == p.id }?.let { NowThemes.save(it.copy(name = n)) }; p = p.copy(name = Palette.cleanName(n)); saved = saved.copy(name = p.name) } else if (store(n)) after?.invoke(); after = null }) { NowField(n, { if (it.length <= 40) n = it }, Modifier.fillMaxWidth(), singleLine = true, label = { Text(t("이름", "Name")) }, keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.Sentences)) } }
        "leave" -> Ask(t("저장하지 않은 팔레트가 있습니다", "This palette is not saved"), t("버리기", "Discard"), { ask = null; after = null }, { ask = null; val a = after; after = null; p = saved; a?.invoke() }) { Text(t("버리면 바꾼 색이 사라집니다.", "Discarding loses the colours you changed."), color = l.text) }
        "delete" -> Ask(t("'${p.name}' 팔레트를 지울까요?", "Delete the palette \"${p.name}\"?"), t("지우기", "Delete"), { ask = null }, { ask = null; NowThemes.delete(p.id); load(NowThemes.plus(dark)) }) { Text(t("되돌릴 수 없습니다. 공유 코드를 따로 복사해 두면 다시 가져올 수 있습니다.", "This cannot be undone. Copy the share code first if you may want it back."), color = l.text) }
        "one" -> { var c by remember { mutableIntStateOf(p[Role.ACCENT]) }; var tint by remember { mutableIntStateOf(35) }; Ask(t("한 가지 색으로", "From one colour"), t("만들기", "Create"), { ask = null }, { ask = null; set(Palette.fromColor(c, dark, tint / 100.0).copy(radius = p.radius, density = p.density, fontScale = p.fontScale, gradient = p.gradient).fixed()) }) { Column(Modifier.verticalScroll(rememberScrollState()), Arrangement.spacedBy(10.dp), Alignment.CenterHorizontally) { Art(Look.of(Palette.fromColor(c, dark, tint / 100.0)), Modifier.size(150.dp, 92.dp).clip(RoundedCornerShape(10.dp))); ColorPick(c, Modifier.widthIn(max = 240.dp)) { v, _ -> c = v }; Range(t("바탕에 색 입히기", "Tint the background"), tint, 0..100, "%") { v, _ -> tint = v } } } }
        "share" -> Share(p.copy(name = p.title(ko).ifEmpty { t("내 팔레트", "My palette") }, nameEn = null)) { ask = null }
        "import" -> { var s by remember { mutableStateOf("") }; Ask(t("팔레트 가져오기", "Import palette"), t("가져오기", "Import"), { ask = null }, { if (import(s)) ask = null }) { Column(verticalArrangement = Arrangement.spacedBy(10.dp)) { Text(t("다른 Now 앱이나 PC 에서 복사한, NOWP1. 로 시작하는 공유 코드를 붙여 넣으세요.", "Paste a share code that starts with NOWP1., copied from another Now app or a PC."), color = l.sub, fontSize = 13.sp, lineHeight = 18.sp); NowField(s, { s = it.take(20000) }, Modifier.fillMaxWidth(), minLines = 3, maxLines = 5, placeholder = { Text("NOWP1.…") })
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { if (scan != null) NowBtn(t("QR 읽기", "Scan QR")) { scan { if (import(it)) ask = null } }; NowBtn(t("파일 열기", "Open file")) { ask = null; file.launch(arrayOf("*/*")) } } } } }
    }
    picked?.let { cs -> var i by remember(cs) { mutableIntStateOf(0) }; Ask(t("사진에서", "From a picture"), t("만들기", "Create"), { picked = null }, { val q = Palette.fromColor(cs[i], dark, 0.5); val s = cs.filterIndexed { k, c -> k != i && Clr.lch(c)[1] > 0.04 }.firstOrNull(); picked = null; set((if (s == null) q else { val z = Clr.lch(s); q.with(Role.ACCENT2, Clr.fromLch(if (dark) .78 else .52, min(z[1], .14), z[2])).fixed() }).copy(radius = p.radius, density = p.density, fontScale = p.fontScale)) }) { Column(verticalArrangement = Arrangement.spacedBy(12.dp)) { Text(t("사진에서 찾은 색입니다. 포인트로 쓸 색을 고르세요.", "Colours found in the picture. Choose one as the accent."), color = l.text, fontSize = 14.sp, lineHeight = 20.sp); FlowRow(horizontalArrangement = Arrangement.spacedBy(10.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) { cs.forEachIndexed { k, c -> Box(Modifier.size(52.dp).clip(RoundedCornerShape(12.dp)).background(rgb(c)).border(if (k == i) 3.dp else 1.dp, if (k == i) l.text else l.line, RoundedCornerShape(12.dp)).selectable(k == i, role = A11yRole.RadioButton) { i = k }.semantics { contentDescription = Clr.hex(c) }) } } } } }
    msg?.let { m -> AlertDialog({ msg = null }, { NowBtn(t("확인", "OK"), kind = Kind.QUIET) { msg = null } }, text = { Text(m) }) }
}
private fun free(b: String): String { val base = b.ifEmpty { t("내 팔레트", "My palette") }; var n = base; var i = 2; while (NowThemes.mine.any { it.name == n }) n = "$base ${i++}"; return n }

@Composable
private fun Ask(title: String, yes: String, onNo: () -> Unit, onYes: () -> Unit, body: @Composable () -> Unit) = AlertDialog(onNo, { NowBtn(yes, kind = Kind.FILL, onClick = onYes) }, Modifier.widthIn(max = 560.dp), { NowBtn(t("취소", "Cancel"), kind = Kind.QUIET, onClick = onNo) }, title = { Text(title, fontSize = 19.sp, lineHeight = 26.sp) }, text = body)
@Composable private fun Caption(s: String) = Text(s, color = LocalLook.current.sub, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)

@Composable
private fun Gallery(ps: List<Palette>, sel: String, ko: Boolean, onPick: (Palette) -> Unit) = BoxWithConstraints(Modifier.fillMaxWidth()) {
    val l = LocalLook.current; val cols = (maxWidth / 96.dp).toInt().coerceIn(3, 6)
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) { ps.chunked(cols).forEach { row -> Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { row.forEach { p -> val on = p.id == sel; Column(Modifier.weight(1f).clip(RoundedCornerShape(12.dp)).background(if (on) l.marker else Color.Transparent).border(2.dp, if (on) l.accent else Color.Transparent, RoundedCornerShape(12.dp)).selectable(on, role = A11yRole.RadioButton) { onPick(p) }.padding(5.dp), Arrangement.spacedBy(4.dp), Alignment.CenterHorizontally) { Art(Look.of(p), Modifier.fillMaxWidth().aspectRatio(1.6f).clip(RoundedCornerShape(8.dp)).border(1.dp, l.line, RoundedCornerShape(8.dp))); Text(p.title(ko), color = l.text, fontSize = 12.sp, lineHeight = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis) } }; repeat(cols - row.size) { Spacer(Modifier.weight(1f)) } } } }
}

/** 미리 보기: 이 앱이 쓰는 것과 같은 조각을 그 팔레트로 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun Preview(p: Palette) = WithLook(remember(p) { Look.of(p) }) {
    val k = LocalLook.current
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(k.window).border(1.dp, k.line, RoundedCornerShape(16.dp)).padding(14.dp), Arrangement.spacedBy(10.dp)) {
        NowBox { Text(t("미리 보기", "Preview"), color = k.text, fontSize = 17.sp, fontWeight = FontWeight.Bold); Text(t("이 앱의 버튼과 글자가 이렇게 보입니다", "Buttons and text in this app will look like this"), color = k.sub, fontSize = 13.sp, lineHeight = 18.sp)
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { NowBtn(t("확인", "OK"), kind = Kind.FILL) {}; NowBtn(t("취소", "Cancel")) {}; NowBtn(t("지우기", "Delete"), kind = Kind.DANGER) {}; NowSwitch(true, {}); NowSwitch(false, {}) }
            NowProgress(.6f); Row(horizontalArrangement = Arrangement.spacedBy(14.dp)) { Text(t("좋음", "Good"), color = k.good, fontSize = 14.sp); Text(t("주의", "Warning"), color = k.warn, fontSize = 14.sp); Text(t("위험", "Danger"), color = k.danger, fontSize = 14.sp); Text(t("링크", "Link"), color = k.accent2, fontSize = 14.sp) } }
    }
}

@Composable
private fun Roles(p: Palette, sel: Role, modifier: Modifier, onPick: (Role) -> Unit) {
    val l = LocalLook.current; val bad = p.issues().map { it.fore }.toSet(); val names = ROLES
    Row(modifier.fillMaxWidth(), Arrangement.spacedBy(8.dp)) { for (c in 0..1) Column(Modifier.weight(1f)) { for (i in c * 6 until c * 6 + 6) { val r = Role.entries[i]; val on = r == sel
        Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(10.dp)).background(if (on) l.marker else Color.Transparent).selectable(on, role = A11yRole.RadioButton) { onPick(r) }.heightIn(min = 48.dp).padding(horizontal = 8.dp, vertical = 5.dp), Arrangement.spacedBy(9.dp), Alignment.CenterVertically) { Box(Modifier.size(26.dp).clip(CircleShape).background(rgb(p[r])).border(if (r in bad) 2.5.dp else 1.dp, if (r in bad) l.danger else l.ctl, CircleShape)); Text(names[i], color = l.text, fontSize = 13.5.sp, lineHeight = 17.sp, fontWeight = if (on) FontWeight.SemiBold else null) } } } }
}

@Composable
private fun Range(label: String, v: Int, r: IntRange, unit: String, onChange: (Int, Boolean) -> Unit) { val l = LocalLook.current; var held by remember { mutableStateOf(false) }
    Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) { Text(label, Modifier.widthIn(min = 84.dp), color = l.text, fontSize = 14.sp); Slider(v.toFloat(), { val n = it.roundToInt(); if (n != v) { onChange(n, !held); held = true } }, Modifier.weight(1f).semantics { contentDescription = label }, valueRange = r.first.toFloat()..r.last.toFloat(), onValueChangeFinished = { held = false }, colors = SliderDefaults.colors(thumbColor = l.accent, activeTrackColor = l.accent, inactiveTrackColor = l.surface2)); Text("$v$unit", Modifier.width(46.dp), color = l.text, fontSize = 14.sp, textAlign = TextAlign.End) } }

/** 색상환(각도 = 색상, 거리 = 채도) + 밝기 + 색 코드. onPick(색, 새로 시작한 손짓인지) */
@Composable
private fun ColorPick(color: Int, modifier: Modifier = Modifier, onPick: (Int, Boolean) -> Unit) {
    val l = LocalLook.current; var hsv by remember { mutableStateOf(Clr.toHsv(color)) }; if (Clr.hsv(hsv[0], hsv[1], hsv[2]) != color) { val n = Clr.toHsv(color); hsv = doubleArrayOf(if (n[1] < .001) hsv[0] else n[0], if (n[2] < .001) hsv[1] else n[1], n[2]) }
    val pick by rememberUpdatedState(onPick); var text by remember(color) { mutableStateOf(Clr.hex(color)) }
    fun go(h: Double, s: Double, v: Double, start: Boolean) { hsv = doubleArrayOf(h, s, v); pick(Clr.hsv(h, s, v), start) }
    Column(modifier, Arrangement.spacedBy(8.dp), Alignment.CenterHorizontally) {
        Canvas(Modifier.fillMaxWidth().aspectRatio(1f).padding(6.dp).semantics { contentDescription = t("색상환", "Colour wheel") }.pointerInput(Unit) {
            awaitEachGesture { val d = awaitFirstDown(); fun at(o: Offset, first: Boolean) { val r = size.width / 2.0; val x = o.x - r; val y = o.y - r; val s = min(1.0, hypot(x, y) / r); go(if (s < .01) hsv[0] else (atan2(y, x) * 180 / PI + 360) % 360, s, if (hsv[2] < .02) 1.0 else hsv[2], first) }; if (hypot(d.position.x - size.width / 2.0, d.position.y - size.height / 2.0) <= size.width / 2.0 + 20) { d.consume(); at(d.position, true); drag(d.id) { it.consume(); at(it.position, false) } } }
        }) {
            val r = size.width / 2; drawCircle(Brush.sweepGradient(listOf(Color.Red, Color.Yellow, Color.Green, Color.Cyan, Color.Blue, Color.Magenta, Color.Red))); drawCircle(Brush.radialGradient(listOf(Color.White, Color.Transparent))); drawCircle(Color.Black.copy(alpha = ((1 - hsv[2]) * .75).toFloat())); drawCircle(l.line, style = Stroke(1.dp.toPx()))
            val c = Offset((r + cos(hsv[0] * PI / 180) * hsv[1] * r).toFloat(), (r + sin(hsv[0] * PI / 180) * hsv[1] * r).toFloat()); drawCircle(rgb(color), 11.dp.toPx(), c); drawCircle(Color.Black, 11.dp.toPx(), c, style = Stroke(3.5.dp.toPx())); drawCircle(Color.White, 11.dp.toPx(), c, style = Stroke(1.8.dp.toPx()))
        }
        Range(t("밝기", "Brightness"), (hsv[2] * 100).roundToInt(), 0..100, "%") { v, s -> go(hsv[0], hsv[1], v / 100.0, s) }
        NowField(text, { s -> text = s.take(9); Clr.parse(s)?.let { if (it != color) pick(it, true) } }, Modifier.fillMaxWidth(), singleLine = true, label = { Text(t("색 코드", "Colour code")) }, isError = Clr.parse(text) == null, textStyle = LocalTextStyle.current.copy(fontFamily = FontFamily.Monospace), keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.Characters, autoCorrectEnabled = false))
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun Share(p: Palette, onClose: () -> Unit) {
    val l = LocalLook.current; val ctx = LocalContext.current; val code = remember(p) { p.toCode() }; val qr = remember(code) { NowQr.make(code) }; var copied by remember { mutableStateOf(false) }
    AlertDialog(onClose, { NowBtn(t("닫기", "Close"), kind = Kind.QUIET, onClick = onClose) }, Modifier.widthIn(max = 560.dp), title = { Text(t("팔레트 공유", "Share palette"), fontSize = 19.sp) }, text = { Column(Modifier.verticalScroll(rememberScrollState()), Arrangement.spacedBy(12.dp), Alignment.CenterHorizontally) {
        if (qr != null) Canvas(Modifier.widthIn(max = 280.dp).fillMaxWidth().aspectRatio(1f).clip(RoundedCornerShape(10.dp)).background(Color.White).semantics { contentDescription = t("팔레트 QR 코드", "Palette QR code") }) { val n = qr.size + 8; val u = size.width / n; for (y in qr.indices) for (x in qr.indices) if (qr[y][x]) drawRect(Color.Black, Offset((x + 4) * u, (y + 4) * u), Size(u + .5f, u + .5f)) }
        Text(t("다른 Now 앱(폰 · PC · Linux)의 '가져오기' 에서 QR 을 읽거나 코드를 붙여 넣으면 같은 팔레트가 됩니다.", "Scan the QR or paste the code in \"Import\" of another Now app (phone, PC, Linux) to get the same palette."), color = l.sub, fontSize = 13.sp, lineHeight = 18.sp)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { NowBtn(if (copied) t("복사했습니다", "Copied") else t("코드 복사", "Copy code")) { (ctx.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(ClipData.newPlainText("Now palette", code)); copied = true }; NowBtn(t("보내기", "Send")) { runCatching { ctx.startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, code), null)) } } }
    } })
}

private fun pictureColors(ctx: Context, u: Uri): List<Int> {
    val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }; ctx.contentResolver.openInputStream(u)!!.use { BitmapFactory.decodeStream(it, null, o) }; if (o.outWidth <= 0) return emptyList()
    val b = ctx.contentResolver.openInputStream(u)!!.use { BitmapFactory.decodeStream(it, null, BitmapFactory.Options().apply { inSampleSize = maxOf(1, max(o.outWidth, o.outHeight) / 128) }) } ?: return emptyList()
    val px = IntArray(b.width * b.height); b.getPixels(px, 0, b.width, 0, 0, b.width, b.height); b.recycle(); val seen = px.filter { it ushr 24 > 127 }.map { it and 0xFFFFFF }.toIntArray(); return if (seen.isEmpty()) emptyList() else Palette.dominant(seen)
}
