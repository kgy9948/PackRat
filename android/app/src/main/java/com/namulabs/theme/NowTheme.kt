// Now 테마 (Android · Compose): 자동 · 심플 · 라이트/다크 플러스(사용자 팔레트) · 클로드 에디션.  설명: NowKit/Themes/THEMES.md
// 원본은 NowKit/Themes/android — 앱 안의 사본을 고치지 말고 원본을 고친 뒤 `bash build.sh <앱>` 으로 다시 복사한다.
//   Application/Activity 에서 한 번  NowThemes.init(ctx, light = Look.simple(false, 0x2F7BD0), dark = Look.simple(true, 0x5FA3EA), old = 예전 설정값)
//   화면에서  NowLook { ... LocalLook.current ... }     설정 화면에서  ThemeSettings()
package com.namulabs.theme

import android.app.Activity
import android.content.Context
import android.content.SharedPreferences
import android.content.res.Configuration
import android.provider.Settings
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

internal fun rgb(c: Int) = Color(0xFF000000.toInt() or c)

/** 화면이 쓰는 역할 색과 모양. claude 면 배치도 다름 (여백 메뉴 · 본문 단 · 절 · 동작 막대) */
@Immutable
class Look(
    val id: String, val dark: Boolean, val window: Color, val surface: Color, val surface2: Color, val line: Color, val ctl: Color, val text: Color, val sub: Color,
    val accent: Color, val onAccent: Color, val accent2: Color, val marker: Color, val good: Color, val warn: Color, val danger: Color, val palette: Palette? = null,
) {
    val claude get() = id.startsWith("claude"); val plus get() = palette != null; val simple get() = !claude && !plus
    /** 카드(물건 상자) · 버튼의 모서리 */
    val cardRadius: Dp get() = if (claude) 14.dp else palette?.let { minOf(24, it.radius * 3 / 2).dp } ?: 16.dp
    val btnRadius: Dp get() = if (claude) 10.dp else palette?.radius?.dp ?: 11.dp
    val card get() = RoundedCornerShape(cardRadius); val btn get() = RoundedCornerShape(btnRadius)
    /** 여백 · 높이 배수 (팔레트의 촘촘함) */
    val dens get() = when (palette?.density) { 0 -> 0.86f; 2 -> 1.16f; else -> 1f }
    val fontScale get() = (palette?.fontScale ?: 100) / 100f
    val gradient get() = palette?.gradient == true
    /** 주 버튼 · 고른 메뉴의 채움 */
    val fill: Brush get() = if (gradient) Brush.horizontalGradient(listOf(accent, accent2)) else SolidColor(accent)
    /** 제목 글꼴 (클로드 에디션만 명조) */
    val serif: FontFamily? get() = if (claude) FontFamily.Serif else null
    val onDanger: Color get() = if (Clr.contrast(danger.toArgb() and 0xFFFFFF, onAccent.toArgb() and 0xFFFFFF) >= 4.5) onAccent else if (Clr.isLight(danger.toArgb() and 0xFFFFFF)) Color(0xFF18100E) else Color.White

    companion object {
        /** 심플 테마: 중립 색 + 앱 색 하나. 앱이 이미 쓰던 값이 따로 있으면 그대로 넘긴다 */
        fun simple(dark: Boolean, accent: Int, onAccent: Int = if (dark) 0x101114 else 0xFFFFFF, sub: Int = if (dark) 0x9A9CAA else 0x6A6F7E, marker: Int? = null, good: Int = if (dark) 0x46D17E else 0x23813A, warn: Int = if (dark) 0xFFC14D else 0x9A6400, danger: Int = if (dark) 0xFF6B6B else 0xCB3A3A) =
            if (dark) Look("dark", true, rgb(0x111215), rgb(0x1B1C21), rgb(0x24262D), rgb(0x2E3038), rgb(0x767A88), rgb(0xECECF1), rgb(sub), rgb(accent), rgb(onAccent), rgb(accent), rgb(marker ?: Clr.mix(0x1B1C21, accent, 0.26)), rgb(good), rgb(warn), rgb(danger))
            else Look("light", false, rgb(0xF5F6FA), rgb(0xFFFFFF), rgb(0xF0F1F6), rgb(0xE3E5EC), rgb(0x8A90A0), rgb(0x15171C), rgb(sub), rgb(accent), rgb(onAccent), rgb(accent), rgb(marker ?: Clr.mix(0xFFFFFF, accent, 0.16)), rgb(good), rgb(warn), rgb(danger))
        fun of(src: Palette): Look { val p = src.safe(); fun c(r: Role): Color { return rgb(p[r]) }; return Look(if (p.dark) "dark-plus" else "light-plus", p.dark, c(Role.WINDOW), c(Role.SURFACE), c(Role.SURFACE2), c(Role.LINE), rgb(Clr.mix(p[Role.LINE], p[Role.SUB], 0.55)), c(Role.TEXT), c(Role.SUB), c(Role.ACCENT), c(Role.ON_ACCENT), c(Role.ACCENT2), rgb(Clr.mix(p[Role.SURFACE], p[Role.ACCENT], if (p.dark) 0.30 else 0.16)), c(Role.GOOD), c(Role.WARN), c(Role.DANGER), p) }
        fun claude(dark: Boolean): Look { val k = if (dark) ClaudeLook.DARK else ClaudeLook.LIGHT; fun c(i: Int): Color { return rgb(k[i]) }; return Look(if (dark) "claude-dark" else "claude-light", dark, c(0), c(1), c(2), c(3), c(4), c(5), c(6), c(7), c(8), c(9), c(10), c(11), c(12), c(13)) }
    }
}

val LocalLook = staticCompositionLocalOf { Look.simple(true, 0x7C5CFF) }

/** 고른 테마 · 팔레트 보관 (이 앱 안에만, 밖으로 보내지 않음) */
object NowThemes {
    private var sp: SharedPreferences? = null
    private var light = Look.simple(false, 0x5B5BF0); private var dark = Look.simple(true, 0x7C5CFF)
    /** 한국어로 보일지 (앱의 언어 설정을 따름) */
    var korean: () -> Boolean = { java.util.Locale.getDefault().language == "ko" }
    var id by mutableStateOf("auto"); private set
    var sideLight by mutableStateOf("light"); private set
    var sideDark by mutableStateOf("dark"); private set
    var mine by mutableStateOf<List<Palette>>(emptyList()); private set
    private var plusLight by mutableStateOf("l3"); private var plusDark by mutableStateOf("d3")
    private var app: Context? = null
    internal fun t(ko: String, en: String) = if (korean()) ko else en

    /** 여러 번 불러도 됨. old = 이 앱이 예전에 저장해 둔 테마 값 (auto/system · light · dark), 처음 한 번만 옮겨 옴 */
    fun init(ctx: Context, light: Look, dark: Look, old: String? = null, korean: (() -> Boolean)? = null) {
        this.light = light; this.dark = dark; if (korean != null) this.korean = korean; if (sp != null) return
        app = ctx.applicationContext; val s = ctx.applicationContext.getSharedPreferences("now_theme", Context.MODE_PRIVATE); sp = s
        id = ThemeIds.canon(s.getString("theme", null) ?: old); sideLight = s.getString("auto.light", null)?.takeIf { it in ThemeIds.LIGHT_SIDE } ?: "light"; sideDark = s.getString("auto.dark", null)?.takeIf { it in ThemeIds.DARK_SIDE } ?: "dark"
        plusLight = s.getString("plus.light", null) ?: "l3"; plusDark = s.getString("plus.dark", null) ?: "d3"
        mine = runCatching { (MiniJ.parse(s.getString("palettes", "[]")!!) as List<*>).mapNotNull { Palette.fromObj(it) }.filter { it.id.isNotEmpty() }.take(MAX) }.getOrDefault(emptyList())
    }
    private fun put(k: String, v: String) { sp?.edit()?.putString(k, v)?.apply() }
    fun choose(v: String) { id = ThemeIds.canon(v); put("theme", id) }
    fun chooseSide(dark: Boolean, v: String) { if (dark) sideDark = v else sideLight = v; put(if (dark) "auto.dark" else "auto.light", v) }
    fun backToSimple() { choose("auto"); chooseSide(false, "light"); chooseSide(true, "dark") }
    /** 지금 실제로 쓰는 테마 이름 */
    fun now(systemDark: Boolean) = if (id != "auto") id else if (systemDark) sideDark else sideLight
    fun plus(dark: Boolean): Palette { val i = if (dark) plusDark else plusLight; return (mine.find { it.id == i } ?: Palette.preset(i))?.takeIf { it.dark == dark } ?: Palette.preset(if (dark) "d3" else "l3")!! }
    fun use(p: Palette) { if (p.dark) plusDark = p.id else plusLight = p.id; put(if (p.dark) "plus.dark" else "plus.light", p.id) }
    fun look(id: String): Look = when (id) { "light" -> light; "dark" -> dark; "light-plus" -> Look.of(plus(false)); "dark-plus" -> Look.of(plus(true)); "claude-light" -> Look.claude(false); "claude-dark" -> Look.claude(true); else -> light }
    /** Compose 밖(부팅 애니메이션 · 창 바탕 · 알림)에서 */
    fun lookNow(ctx: Context) = look(now((ctx.resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES))
    fun isDark(ctx: Context) = lookNow(ctx).dark

    const val MAX = 50
    private fun store(l: List<Palette>) { mine = l; put("palettes", "[" + l.joinToString(",") { it.toJson(true) } + "]") }
    /** 새로 저장하거나 고쳐 저장. 50개가 넘으면 null */
    fun save(p: Palette): Palette? {
        val own = mine.any { it.id == p.id }; if (!own && mine.size >= MAX) return null
        val id = if (own) p.id else java.util.UUID.randomUUID().toString().replace("-", "").take(8); val q = p.copy(name = Palette.cleanName(p.name).ifEmpty { t("내 팔레트", "My palette") }, nameEn = null, id = id)
        store(if (own) mine.map { if (it.id == id) q else it } else mine + q); return q
    }
    fun delete(id: String) = store(mine.filter { it.id != id })
    fun move(id: String, d: Int) { val l = mine.toMutableList(); val i = l.indexOfFirst { it.id == id }; if (i < 0) return; var j = i + d; while (j in l.indices && l[j].dark != l[i].dark) j += d; if (j !in l.indices) return; l.add(j, l.removeAt(i)); store(l) }
    /** 애니메이션 꺼짐 (기기 설정) */
    fun still(ctx: Context) = runCatching { Settings.Global.getFloat(ctx.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) }.getOrDefault(1f) == 0f
}

/** Material 색으로 옮기기 (Material 부품도 테마를 따르게) */
fun Look.scheme(): ColorScheme = (if (dark) darkColorScheme() else lightColorScheme()).copy(
    primary = accent, onPrimary = onAccent, primaryContainer = marker, onPrimaryContainer = text, inversePrimary = accent, secondary = accent2, onSecondary = window, secondaryContainer = marker, onSecondaryContainer = text, tertiary = accent2, onTertiary = window, tertiaryContainer = surface2, onTertiaryContainer = text,
    background = window, onBackground = text, surface = window, onSurface = text, surfaceVariant = surface2, onSurfaceVariant = sub, surfaceTint = Color.Transparent, inverseSurface = text, inverseOnSurface = window, error = danger, onError = onDanger, errorContainer = surface2, onErrorContainer = danger,
    outline = ctl, outlineVariant = line, surfaceBright = surface, surfaceDim = window, surfaceContainerLowest = window, surfaceContainerLow = surface, surfaceContainer = surface, surfaceContainerHigh = surface, surfaceContainerHighest = surface2)

/** look 하나로 칠하기 (미리 보기처럼 안쪽만 다른 테마로 할 때도 씀) */
@Composable
fun WithLook(look: Look, scheme: ColorScheme = look.scheme(), shapes: Shapes? = null, content: @Composable () -> Unit) {
    val d = LocalDensity.current; val base = Typography(); val s = look.serif
    val type = if (s == null) base else base.copy(displaySmall = base.displaySmall.copy(fontFamily = s), headlineLarge = base.headlineLarge.copy(fontFamily = s, fontWeight = FontWeight.SemiBold), headlineMedium = base.headlineMedium.copy(fontFamily = s, fontWeight = FontWeight.SemiBold), headlineSmall = base.headlineSmall.copy(fontFamily = s, fontWeight = FontWeight.SemiBold), titleLarge = base.titleLarge.copy(fontFamily = s, fontWeight = FontWeight.SemiBold))
    val sh = if (look.simple) shapes ?: Shapes() else Shapes(extraSmall = RoundedCornerShape(minOf(look.btnRadius, 8.dp)), small = look.btn, medium = look.card, large = look.card, extraLarge = RoundedCornerShape(if (look.claude) 14.dp else maxOf(look.cardRadius, 4.dp)))
    CompositionLocalProvider(LocalLook provides look, LocalDensity provides if (look.fontScale == 1f) d else Density(d.density, d.fontScale * look.fontScale)) { MaterialTheme(scheme, sh, type) { CompositionLocalProvider(LocalContentColor provides look.text, content = content) } }
}

/** 앱 맨 바깥. simpleScheme = 심플 테마일 때 앱이 예전부터 쓰던 Material 색 (모습이 바뀌지 않게) */
@Composable
fun NowLook(simpleScheme: ((Look) -> ColorScheme)? = null, simpleShapes: Shapes? = null, content: @Composable () -> Unit) {
    val look = NowThemes.look(NowThemes.now(isSystemInDarkTheme())); val act = LocalContext.current as? Activity
    DisposableEffect(look.dark, look.window) {
        if (act is ComponentActivity) { val s = SystemBarStyle.auto(android.graphics.Color.TRANSPARENT, android.graphics.Color.TRANSPARENT) { look.dark }; act.enableEdgeToEdge(s, s) }
        act?.window?.decorView?.setBackgroundColor(look.window.toArgb()); onDispose { }
    }
    WithLook(look, if (look.simple && simpleScheme != null) simpleScheme(look) else look.scheme(), simpleShapes, content)
}

/** 창 폭 등급: 기기 종류나 방향이 아니라 지금 창의 크기로 (화면 나누기 · 접는 폰 · 자유 창) */
enum class Wide { COMPACT, MEDIUM, EXPANDED }
@Composable @ReadOnlyComposable fun wide(): Wide = LocalConfiguration.current.screenWidthDp.let { if (it < 600) Wide.COMPACT else if (it < 840) Wide.MEDIUM else Wide.EXPANDED }
@Composable fun still(): Boolean { val c = LocalContext.current; return remember { NowThemes.still(c) } }
