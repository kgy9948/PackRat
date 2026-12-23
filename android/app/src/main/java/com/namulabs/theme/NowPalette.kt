// Now 테마 공용 자료 (Android). 색 계산 · 플러스 팔레트 · 공유 코드 · 클로드 에디션 색. 화면 코드 없음.
// NowKit/Themes/cs/NowPalette.cs 와 같은 계산이다 (Themes/test/vectors.json 으로 확인). 기본 팔레트는 build.sh 가 C# 에서 옮긴다.
package com.namulabs.theme

import java.util.Base64
import kotlin.math.*

/** 색 계산 (색은 0xRRGGBB 정수) */
object Clr {
    fun hex(c: Int) = "#%06X".format(java.util.Locale.ROOT, c and 0xFFFFFF)
    fun parse(s: String): Int? = s.trim().removePrefix("#").takeIf { it.length == 6 && it.all { x -> x in '0'..'9' || x in 'a'..'f' || x in 'A'..'F' } }?.toInt(16)
    private fun lin(v: Int): Double { val c = v / 255.0; return if (c <= 0.04045) c / 12.92 else ((c + 0.055) / 1.055).pow(2.4) }
    private fun gam(c: Double) = if (c <= 0.0031308) 12.92 * c else 1.055 * c.pow(1 / 2.4) - 0.055
    private fun cb(x: Double) = if (x < 0) -(-x).pow(1.0 / 3) else x.pow(1.0 / 3)
    fun lab(rgb: Int): DoubleArray {
        val r = lin(rgb shr 16 and 255); val g = lin(rgb shr 8 and 255); val b = lin(rgb and 255)
        val l = cb(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b); val m = cb(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b); val s = cb(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
        return doubleArrayOf(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s)
    }
    /** OKLCH: 밝기(0~1) · 채도 · 색상(0~360) */
    fun lch(rgb: Int): DoubleArray { val q = lab(rgb); val c = sqrt(q[1] * q[1] + q[2] * q[2]); var h = if (c < 0.0005) 0.0 else atan2(q[2], q[1]) * 180 / PI; if (h < 0) h += 360; return doubleArrayOf(q[0], c, h) }
    private fun byte(v: Double) = floor(gam(v.coerceIn(0.0, 1.0)) * 255 + 0.5).toInt()
    private fun labRgb(L: Double, a: Double, b: Double): Pair<Boolean, Int> {
        var l = L + 0.3963377774 * a + 0.2158037573 * b; var m = L - 0.1055613458 * a - 0.0638541728 * b; var s = L - 0.0894841775 * a - 1.2914855480 * b; l = l * l * l; m = m * m * m; s = s * s * s
        val r = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s; val g = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s; val bl = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s; val e = 0.0005
        return (r >= -e && g >= -e && bl >= -e && r <= 1 + e && g <= 1 + e && bl <= 1 + e) to (byte(r) shl 16 or (byte(g) shl 8) or byte(bl))
    }
    /** 화면에 없는 색이면 채도만 줄임 */
    fun fromLch(l0: Double, c: Double, h: Double): Int {
        val l = l0.coerceIn(0.0, 1.0); val x = cos(h * PI / 180); val y = sin(h * PI / 180); labRgb(l, c * x, c * y).let { if (it.first) return it.second }
        var lo = 0.0; var hi = c; repeat(16) { val mid = (lo + hi) / 2; if (labRgb(l, mid * x, mid * y).first) lo = mid else hi = mid }; return labRgb(l, lo * x, lo * y).second
    }
    fun mix(a: Int, b: Int, t: Double): Int { fun m(sh: Int): Int { val p = a shr sh and 255; val q = b shr sh and 255; return floor(p + (q - p) * t + 0.5).toInt() }; return m(16) shl 16 or (m(8) shl 8) or m(0) }
    private fun lum(c: Int) = 0.2126 * lin(c shr 16 and 255) + 0.7152 * lin(c shr 8 and 255) + 0.0722 * lin(c and 255)
    fun contrast(a: Int, b: Int): Double { val x = lum(a); val y = lum(b); return (max(x, y) + 0.05) / (min(x, y) + 0.05) }
    fun minContrast(fg: Int, vararg bgs: Int) = bgs.minOf { contrast(fg, it) }
    fun push(fg: Int, need: Double, dir: Int, vararg bgs: Int): Int {
        if (minContrast(fg, *bgs) >= need) return fg; val q = lch(fg)
        for (i in 1..100) { val l = q[0] + dir * 0.01 * i; if (l <= 0 || l >= 1) break; val v = fromLch(l, q[1], q[2]); if (minContrast(v, *bgs) >= need) return v }
        return if (dir > 0) 0xFFFFFF else 0
    }
    fun isLight(bg: Int) = contrast(0, bg) >= contrast(0xFFFFFF, bg)
    /** 색상(0~360) · 채도 · 밝기 (0~1) → 색 */
    fun hsv(h: Double, s: Double, v: Double): Int { fun f(n: Int): Int { val k = (n + h / 60) % 6; return floor((v - v * s * min(k, 4 - k).coerceIn(0.0, 1.0)) * 255 + 0.5).toInt() }; return f(5) shl 16 or (f(3) shl 8) or f(1) }
    fun toHsv(c: Int): DoubleArray { val r = (c shr 16 and 255) / 255.0; val g = (c shr 8 and 255) / 255.0; val b = (c and 255) / 255.0; val mx = maxOf(r, g, b); val d = mx - minOf(r, g, b); val h = if (d == 0.0) 0.0 else if (mx == r) (g - b) / d + 6 else if (mx == g) (b - r) / d + 2 else (r - g) / d + 4; return doubleArrayOf(h * 60 % 360, if (mx == 0.0) 0.0 else d / mx, mx) }
}

/** 팔레트의 색 자리 (공유 코드의 차례) */
enum class Role { WINDOW, SURFACE, SURFACE2, LINE, TEXT, SUB, ACCENT, ON_ACCENT, ACCENT2, GOOD, WARN, DANGER }
class Issue(val fore: Role, val back: Role, val ratio: Double, val need: Double)

/** 플러스 테마의 팔레트 하나. 바꿀 때는 edit { } 로 새로 만든다 */
class Palette(val dark: Boolean, val c: IntArray, val name: String = "", val nameEn: String? = null, val id: String = "", val radius: Int = 8, val density: Int = 1, val gradient: Boolean = false, val fontScale: Int = 100) {
    operator fun get(r: Role) = c[r.ordinal]
    val builtIn get() = nameEn != null
    fun title(ko: Boolean) = if (!ko && nameEn != null) nameEn else name
    fun copy(c: IntArray = this.c.copyOf(), name: String = this.name, nameEn: String? = this.nameEn, id: String = this.id, radius: Int = this.radius, density: Int = this.density, gradient: Boolean = this.gradient, fontScale: Int = this.fontScale) = Palette(dark, c, name, nameEn, id, radius, density, gradient, fontScale)
    fun with(r: Role, rgb: Int) = copy(c.copyOf().also { it[r.ordinal] = rgb and 0xFFFFFF })
    fun sameLook(o: Palette?) = o != null && dark == o.dark && radius == o.radius && density == o.density && gradient == o.gradient && fontScale == o.fontScale && c.contentEquals(o.c)

    fun issues(): List<Issue> { val r = RULES.map { (f, b, n) -> Issue(f, b, Clr.contrast(this[f], this[b]), n) } + if (gradient) listOf(Issue(Role.ON_ACCENT, Role.ACCENT2, Clr.contrast(this[Role.ON_ACCENT], this[Role.ACCENT2]), 4.5)) else emptyList(); return r.filter { it.ratio < it.need } }
    /** 모자란 색만 밝기를 옮겨 모두 읽히게 */
    fun fixed(): Palette {
        if (issues().isEmpty()) return this; val o = c.copyOf(); fun g(r: Role): Int { return o[r.ordinal] }; fun s(r: Role, v: Int) { o[r.ordinal] = v }
        val light = Clr.isLight(g(Role.WINDOW)); val dir = if (light) -1 else 1; val ink = if (light) 0 else 0xFFFFFF
        for (r in listOf(Role.WINDOW, Role.SURFACE, Role.SURFACE2)) if (Clr.contrast(ink, g(r)) < 6) s(r, Clr.push(g(r), 6.0, -dir, ink))
        val w = g(Role.WINDOW); val f = g(Role.SURFACE); val f2 = g(Role.SURFACE2)
        s(Role.TEXT, Clr.push(g(Role.TEXT), 4.5, dir, w, f, f2)); s(Role.SUB, Clr.push(g(Role.SUB), 4.5, dir, w, f, f2)); s(Role.ACCENT, Clr.push(g(Role.ACCENT), 3.0, dir, w, f)); s(Role.ACCENT2, Clr.push(g(Role.ACCENT2), 3.0, dir, w, f))
        for (r in listOf(Role.GOOD, Role.WARN, Role.DANGER)) s(r, Clr.push(g(r), 4.5, dir, w, f))
        val fills = if (gradient) intArrayOf(g(Role.ACCENT), g(Role.ACCENT2)) else intArrayOf(g(Role.ACCENT))
        if (Clr.minContrast(g(Role.ON_ACCENT), *fills) < 4.5) {
            s(Role.ON_ACCENT, Clr.push(g(Role.ON_ACCENT), 4.5, if (Clr.minContrast(0, *fills) >= Clr.minContrast(0xFFFFFF, *fills)) -1 else 1, *fills))
            if (gradient && Clr.minContrast(g(Role.ON_ACCENT), *fills) < 4.5) {
                s(Role.ON_ACCENT, if (Clr.contrast(0, g(Role.ACCENT)) >= Clr.contrast(0xFFFFFF, g(Role.ACCENT))) 0 else 0xFFFFFF)
                var i = 1; while (i <= 20 && Clr.contrast(g(Role.ON_ACCENT), g(Role.ACCENT2)) < 4.5) { s(Role.ACCENT2, Clr.mix(g(Role.ACCENT2), g(Role.ACCENT), i / 20.0)); i++ }
            }
        }
        return copy(o)
    }
    /** 화면에 쓸 때는 언제나 이것: 글자가 안 보이는 팔레트면 고친 것 */
    fun safe() = if (Clr.minContrast(this[Role.TEXT], this[Role.WINDOW], this[Role.SURFACE], this[Role.SURFACE2]) < 3 || Clr.contrast(this[Role.ON_ACCENT], this[Role.ACCENT]) < 2) fixed() else this

    fun toJson(withId: Boolean = false) = "{" + (if (withId) "\"id\":${MiniJ.str(id)}," else "") + "\"v\":1,\"n\":${MiniJ.str(cleanName(name))},\"d\":$dark,\"c\":[${c.joinToString(",") { "\"" + Clr.hex(it) + "\"" }}],\"r\":$radius,\"g\":${if (gradient) 1 else 0},\"m\":$density" + (if (fontScale != 100) ",\"f\":$fontScale" else "") + "}"
    fun toCode() = PREFIX + Base64.getUrlEncoder().withoutPadding().encodeToString(toJson().toByteArray())

    companion object {
        const val PREFIX = "NOWP1."
        private val RULES = listOf(Triple(Role.TEXT, Role.WINDOW, 4.5), Triple(Role.TEXT, Role.SURFACE, 4.5), Triple(Role.TEXT, Role.SURFACE2, 4.5), Triple(Role.SUB, Role.WINDOW, 4.5), Triple(Role.SUB, Role.SURFACE, 4.5), Triple(Role.SUB, Role.SURFACE2, 4.5), Triple(Role.ON_ACCENT, Role.ACCENT, 4.5),
            Triple(Role.ACCENT, Role.WINDOW, 3.0), Triple(Role.ACCENT, Role.SURFACE, 3.0), Triple(Role.ACCENT2, Role.WINDOW, 3.0), Triple(Role.ACCENT2, Role.SURFACE, 3.0), Triple(Role.GOOD, Role.WINDOW, 4.5), Triple(Role.GOOD, Role.SURFACE, 4.5), Triple(Role.WARN, Role.WINDOW, 4.5), Triple(Role.WARN, Role.SURFACE, 4.5), Triple(Role.DANGER, Role.WINDOW, 4.5), Triple(Role.DANGER, Role.SURFACE, 4.5))

        /** 한 가지 색에서 팔레트 전체. tint 0~1 = 바탕에 색이 배는 정도 */
        fun fromColor(rgb: Int, dark: Boolean, tint: Double = 0.35, shift: Double = 60.0): Palette {
            val (l, c, h) = Clr.lch(rgb); val k = if (c < 0.02) 0.0 else tint.coerceIn(0.0, 1.0); fun f(a: Double, b: Double, x: Double = h) = Clr.fromLch(a, b, x)
            val a = if (dark) f(l.coerceIn(0.66, 0.86), c) else f(l.coerceIn(0.38, 0.62), c); val on = if (Clr.contrast(0xFFFFFF, a) >= 4.5) 0xFFFFFF else f(0.2, min(c, 0.04))
            return Palette(dark, if (dark) intArrayOf(f(0.165, 0.045 * k), f(0.215, 0.05 * k), f(0.265, 0.055 * k), f(0.345, 0.055 * k), f(0.945, 0.02 * k), f(0.735, 0.045 * k), a, on, f(0.78, min(c, 0.14), h + shift), f(0.77, 0.14, 150.0), f(0.82, 0.13, 80.0), f(0.72, 0.16, 20.0))
            else intArrayOf(f(0.968, 0.03 * k), f(0.993, 0.01 * k), f(0.935, 0.045 * k), f(0.875, 0.055 * k), f(0.225, 0.035 * k), f(0.475, 0.05 * k), a, on, f(0.52, min(c, 0.13), h + shift), f(0.50, 0.13, 150.0), f(0.52, 0.11, 75.0), f(0.51, 0.18, 24.0))).fixed()
        }
        fun random(seed: Int, dark: Boolean): Palette {
            var x = seed.toUInt() * 2654435761u + 0x9E3779B9u; fun n(): Double { x = x xor (x shl 13); x = x xor (x shr 17); x = x xor (x shl 5); return x.toDouble() / 4294967296.0 }
            val h = n() * 360; val c = 0.05 + n() * 0.17; val l = 0.45 + n() * 0.35; val a = n(); val t = a * n() * 1.1; val sh = doubleArrayOf(30.0, 60.0, 120.0, 150.0, 180.0, 210.0, 300.0, 330.0)[(n() * 8).toInt() and 7]; val p = fromColor(Clr.fromLch(l, c, h), dark, t, sh)
            return p.copy(radius = intArrayOf(0, 4, 6, 8, 8, 10, 12, 16)[(n() * 8).toInt() and 7], gradient = n() < 0.3).fixed()
        }
        /** 사진의 대표 색 (눈에 띄는 순) */
        fun dominant(px: IntArray, n: Int = 6): List<Int> {
            val b = HashMap<Int, LongArray>(); for (p in px) { val r = p shr 16 and 255; val g = p shr 8 and 255; val bl = p and 255; val e = b.getOrPut(r shr 4 shl 8 or (g shr 4 shl 4) or (bl shr 4)) { LongArray(4) }; e[0]++; e[1] += r.toLong(); e[2] += g.toLong(); e[3] += bl.toLong() }
            val cand = b.values.map { e -> val q = e[0]; fun a(i: Int): Int { return ((e[i] + q / 2) / q).toInt() }; val rgb = a(1) shl 16 or (a(2) shl 8) or a(3); val z = Clr.lch(rgb); sqrt(q / px.size.toDouble()) * (0.03 + z[1]) * (if (z[0] < 0.2 || z[0] > 0.95) 0.3 else 1.0) to rgb }.sortedWith(compareByDescending<Pair<Double, Int>> { it.first }.thenBy { it.second })
            val res = ArrayList<Int>(); for ((_, rgb) in cand) { val q = Clr.lab(rgb); if (res.any { val z = Clr.lab(it); sqrt((q[0] - z[0]).pow(2) + 4 * ((q[1] - z[1]).pow(2) + (q[2] - z[2]).pow(2))) < 0.16 }) continue; res += rgb; if (res.size >= n) break }; return res
        }

        fun cleanName(s: String): String { val t = s.filter { !it.isISOControl() && it != '\u2028' && it != '\u2029' && it !in '\u202A'..'\u202E' && it !in '\u2066'..'\u2069' }.trim(); return if (t.length <= 40) t else t.substring(0, if (t[39].isHighSurrogate()) 39 else 40).trim() }
        /** 글 속에 섞인 코드도 찾아 읽음. 잘못되면 null */
        fun fromCode(s: String?): Palette? {
            if (s == null || s.length > 20000) return null; val i = s.indexOf(PREFIX); if (i < 0) return null
            val b = s.substring(i + PREFIX.length).takeWhile { it in 'A'..'Z' || it in 'a'..'z' || it in '0'..'9' || it == '-' || it == '_' || it == '\r' || it == '\n' }.filter { it != '\r' && it != '\n' }; if (b.length !in 40..1200) return null
            return runCatching { val d = Charsets.UTF_8.newDecoder().onMalformedInput(java.nio.charset.CodingErrorAction.REPORT).decode(java.nio.ByteBuffer.wrap(Base64.getUrlDecoder().decode(b))).toString(); fromObj(MiniJ.parse(d)) }.getOrNull()
        }
        fun fromObj(x: Any?): Palette? {
            val o = x as? Map<*, *> ?: return null; if (o["v"] != 1.0) return null; val d = o["d"] as? Boolean ?: return null; val l = o["c"] as? List<*> ?: return null; if (l.size != 12) return null
            val c = IntArray(12) { val h = l[it] as? String ?: return null; if (h.length != 7 || h[0] != '#') return null; Clr.parse(h) ?: return null }
            fun int(k: String, lo: Int, hi: Int, def: Int): Int? { if (!o.containsKey(k)) return def; val z = o[k] as? Double ?: return null; return if (z == floor(z) && z >= lo && z <= hi) z.toInt() else null }
            return Palette(d, c, cleanName(o["n"] as? String ?: ""), null, (o["id"] as? String)?.takeIf { it.length in 4..16 && it.all { q -> q in 'a'..'z' || q in '0'..'9' } } ?: "", int("r", 0, 20, 8) ?: return null, int("m", 0, 2, 1) ?: return null, (int("g", 0, 1, 0) ?: return null) == 1, int("f", 80, 150, 100) ?: return null)
        }
        private fun p(id: String, ko: String, en: String, dark: Boolean, r: Int, g: Boolean, vararg c: Int) = Palette(dark, c, ko, en, id, r, 1, g)
        /** 차례: 창 · 칸 · 칸2 · 선 · 글자 · 보조 글자 · 포인트 · 포인트 위 글자 · 포인트2 · 좋음 · 주의 · 위험 */
        val PRESETS: List<Palette> = listOf(
            p("l1", "먹", "Ink", false, 6, false, 0xF7F7F5, 0xFFFFFF, 0xEDEDEA, 0xD8D8D3, 0x1A1A18, 0x5E5E59, 0x2B2B28, 0xFFFFFF, 0x6B6B64, 0x2F6B3A, 0x7A5A00, 0xA62B2B),
            p("l2", "살구", "Apricot", false, 12, false, 0xFFF6EE, 0xFFFDFA, 0xFBE8D8, 0xEFD2BA, 0x3A2417, 0x7A5641, 0xC2521B, 0xFFFFFF, 0x9A6A00, 0x3E7032, 0x8A5A00, 0xB3261E),
            p("l3", "새벽", "Daybreak", false, 8, false, 0xF1F6FB, 0xFFFFFF, 0xE1ECF6, 0xC7D8E8, 0x13253A, 0x4B6179, 0x1F6FB8, 0xFFFFFF, 0x5A6BC0, 0x1E7150, 0x865800, 0xB42C3F),
            p("l4", "또렷", "Sharp", false, 4, false, 0xFFFFFF, 0xFFFFFF, 0xEFEFEF, 0x5A5A5A, 0x000000, 0x2E2E2E, 0x0033CC, 0xFFFFFF, 0x7A00B8, 0x005C1F, 0x6B4300, 0xB00000),
            p("l5", "누구나", "For every eye", false, 8, false, 0xF7F8FA, 0xFFFFFF, 0xE9ECF1, 0xCFD5DE, 0x16202C, 0x4F5B69, 0x005F99, 0xFFFFFF, 0xB34E00, 0x00705A, 0x805900, 0xA83E00),
            p("l6", "솜사탕", "Cotton candy", false, 16, true, 0xFFF5FB, 0xFFFFFF, 0xF3E9FF, 0xE4D3F2, 0x38264A, 0x715B87, 0xB43C8C, 0xFFFFFF, 0x5E5FC9, 0x2D7560, 0x8D5A14, 0xBD2A4E),
            p("l7", "형광펜", "Highlighter", false, 6, false, 0xFAFBF2, 0xFFFFFF, 0xEFF5CF, 0xD7E29A, 0x1C2107, 0x565F33, 0x5E7D00, 0xFFFFFF, 0xC21F73, 0x2C7223, 0x8A5A00, 0xBA2323),
            p("l8", "신문", "Newsprint", false, 0, false, 0xEFEDE8, 0xF8F7F3, 0xE2DFD8, 0xBDB9AF, 0x171614, 0x54514A, 0x7A1F1F, 0xFFFFFF, 0x3F4C5C, 0x35603A, 0x735300, 0x96231F),
            p("l9", "숲", "Forest", false, 10, false, 0xF1F6EF, 0xFCFEFB, 0xDFEBDA, 0xC2D6BB, 0x18291A, 0x4B634C, 0x2F6B3C, 0xFFFFFF, 0x7C5B1E, 0x21704A, 0x7D5C00, 0xA83A2A),
            p("l10", "바다", "Ocean", false, 10, true, 0xEDF7F8, 0xFBFFFF, 0xD6ECEF, 0xB4D6DB, 0x0C2A31, 0x3F626A, 0x006D7F, 0xFFFFFF, 0x2A62B8, 0x1B7150, 0x835A00, 0xB0353B),
            p("l11", "노을", "Sunset", false, 14, true, 0xFFF4F0, 0xFFFCFA, 0xFFE3D8, 0xF5C9B8, 0x3C1B22, 0x80505A, 0xC43E32, 0xFFFFFF, 0x9B3FA0, 0x4A6D1F, 0x915600, 0xB41F3C),
            p("l12", "벚꽃", "Sakura", false, 16, false, 0xFFF6F7, 0xFFFFFF, 0xFDE6EA, 0xF2CBD3, 0x3B2129, 0x7C5862, 0xBE3F66, 0xFFFFFF, 0x557A3C, 0x3F7336, 0x8C5A12, 0xB3261E),
            p("d1", "먹물", "Ink wash", true, 6, false, 0x121212, 0x1C1C1B, 0x282826, 0x3B3B38, 0xEFEEEA, 0xA8A69F, 0xE4E1D8, 0x1A1A18, 0x9FB0B8, 0x8CC495, 0xE0BC6A, 0xF08C84),
            p("d2", "모닥불", "Campfire", true, 12, false, 0x1A120D, 0x261A13, 0x34241A, 0x4B3526, 0xF7E9DC, 0xC4A48C, 0xF08A3C, 0x2A1200, 0xE8C25A, 0x9CC47A, 0xF0B84C, 0xFF8672),
            p("d3", "한밤", "Midnight", true, 8, false, 0x0D1420, 0x141E2E, 0x1D2A3E, 0x2C3D57, 0xE6EEF9, 0x97A9C2, 0x6FA8FF, 0x06172E, 0x9C93FF, 0x64CBA0, 0xE8BE62, 0xFF8792),
            p("d4", "또렷", "Sharp", true, 4, false, 0x000000, 0x000000, 0x1C1C1C, 0x9A9A9A, 0xFFFFFF, 0xDADADA, 0xFFE100, 0x000000, 0x5CE1FF, 0x5CFF8A, 0xFFC04A, 0xFF8A8A),
            p("d5", "누구나", "For every eye", true, 8, false, 0x11161D, 0x1A212A, 0x25303C, 0x384655, 0xEDF2F7, 0xA6B3C1, 0x56B4E9, 0x04202F, 0xF0A33C, 0x3FC7A2, 0xF0E442, 0xFF9150),
            p("d6", "달빛", "Moonlight", true, 16, true, 0x1B1826, 0x262235, 0x332D46, 0x494163, 0xF0EAFB, 0xB6AACB, 0xD3B4FF, 0x25123F, 0xA9D0FF, 0x9BD8B8, 0xF2CD94, 0xFFA3B1),
            p("d7", "네온", "Neon", true, 6, true, 0x08080F, 0x11111C, 0x1B1B2B, 0x31314C, 0xF0F0FF, 0xA2A2C6, 0x00F0C8, 0x00231C, 0xFF5CD6, 0x5CFF7A, 0xFFE14A, 0xFF6B8A),
            p("d8", "흑백 영화", "Silver screen", true, 0, false, 0x151515, 0x1F1F1F, 0x2C2C2C, 0x454545, 0xE8E8E8, 0xA3A3A3, 0xC9C9C9, 0x151515, 0x8F8F8F, 0xA9C9A9, 0xD8C89A, 0xE39A9A),
            p("d9", "밤숲", "Night forest", true, 10, false, 0x0E1610, 0x16211A, 0x213026, 0x334639, 0xE6F1E6, 0x9DB5A0, 0x7CCB84, 0x0A2410, 0xD6B46A, 0x6FD3A0, 0xE6BF5E, 0xF58F7C),
            p("d10", "심해", "Deep sea", true, 10, true, 0x07161B, 0x0E2229, 0x16313A, 0x264954, 0xE0F4F6, 0x8FB4BC, 0x35C9D8, 0x00252B, 0x6EA3FF, 0x58D0A0, 0xE9C265, 0xFF8C86),
            p("d11", "불꽃놀이", "Fireworks", true, 14, true, 0x1A0F1C, 0x26172A, 0x35213A, 0x4F3355, 0xFBEAF6, 0xC5A3BF, 0xFF8A5C, 0x2E0E00, 0xFF7EB6, 0x9FD07C, 0xFFC857, 0xFF8080),
            p("d12", "밤벚꽃", "Night sakura", true, 16, false, 0x1C1418, 0x281D22, 0x372830, 0x523B46, 0xFAECF0, 0xC7A7B1, 0xFF9DB8, 0x3A0A1C, 0xA9CC8C, 0x95CC8F, 0xECC078, 0xFF8E86)
        )
        fun presets(dark: Boolean) = PRESETS.filter { it.dark == dark }
        fun preset(id: String?) = PRESETS.find { it.id == id }
    }
}

/** 클로드 에디션 색: window surface surface2 line ctl text sub accent onAccent accent2 marker good warn danger */
object ClaudeLook {
    val LIGHT = intArrayOf(0xF3EFE6, 0xFBF8F1, 0xEAE4D7, 0xD5CCBA, 0x877C69, 0x26242C, 0x625C58, 0xA8492A, 0xFFFAF2, 0x2A6468, 0xF0D68A, 0x3A6B3C, 0x855600, 0xA32B34)
    val DARK = intArrayOf(0x1D1B20, 0x27242A, 0x332F36, 0x443F46, 0x857C80, 0xEEE6D8, 0xB5AAA0, 0xEB9670, 0x2A1409, 0x8AC2BC, 0x5C4A1E, 0x93C48C, 0xE3B45F, 0xF2938F)
}

/** 저장하는 테마 이름 (모든 앱 · 플랫폼 공통) */
object ThemeIds {
    val ALL = listOf("auto", "light", "dark", "light-plus", "dark-plus", "claude-light", "claude-dark"); val LIGHT_SIDE = listOf("light", "light-plus", "claude-light"); val DARK_SIDE = listOf("dark", "dark-plus", "claude-dark")
    fun canon(s: String?) = when (s) { "simple-light" -> "light"; "simple-dark" -> "dark"; "system", null -> "auto"; else -> if (s in ALL) s else "auto" }
    fun name(id: String, ko: Boolean) = when (id) { "auto" -> if (ko) "자동" else "Auto"; "light" -> if (ko) "심플 라이트" else "Simple light"; "dark" -> if (ko) "심플 다크" else "Simple dark"; "light-plus" -> if (ko) "라이트 플러스" else "Light Plus"; "dark-plus" -> if (ko) "다크 플러스" else "Dark Plus"; "claude-light" -> if (ko) "클로드 에디션 라이트" else "Claude Edition light"; else -> if (ko) "클로드 에디션 다크" else "Claude Edition dark" }
}

/** 작은 JSON 읽기 (엄격: 틀리면 예외). org.json 은 시험(JVM)에서 못 쓰고 느슨해서 따로 둠 */
internal object MiniJ {
    fun str(s: String) = buildString { append('"'); for (c in s) { if (c == '"' || c == '\\') append('\\').append(c) else if (c < ' ') append("\\u%04x".format(java.util.Locale.ROOT, c.code)) else append(c) }; append('"') }
    fun parse(s: String): Any? { val p = P(s); val v = p.value(0); p.ws(); require(p.i == s.length); return v }
    private class P(val s: String) {
        var i = 0
        fun ws() { while (i < s.length && s[i] in " \t\r\n\uFEFF") i++ }
        fun value(d: Int): Any? {
            require(d <= 8); ws(); val c = s[i]
            if (c == '{') { val o = HashMap<String, Any?>(); i++; ws(); if (s[i] == '}') { i++; return o }; while (true) { ws(); val k = text(); ws(); require(s[i++] == ':'); o[k] = value(d + 1); ws(); val e = s[i++]; if (e == '}') return o; require(e == ',') } }
            if (c == '[') { val l = ArrayList<Any?>(); i++; ws(); if (s[i] == ']') { i++; return l }; while (true) { l += value(d + 1); ws(); val e = s[i++]; if (e == ']') return l; require(e == ',') } }
            if (c == '"') return text()
            for ((w, v) in listOf("true" to true, "false" to false, "null" to null)) if (s.startsWith(w, i)) { i += w.length; return v }
            val st = i; while (i < s.length && s[i] in "+-.eE0123456789") i++; return s.substring(st, i).toDouble()
        }
        fun text(): String {
            require(s[i++] == '"'); val b = StringBuilder()
            while (true) { val c = s[i++]; if (c == '"') return b.toString(); require(c >= ' '); if (c != '\\') { b.append(c); continue }; val e = s[i++]; val k = "\"\\/bfnrt".indexOf(e); if (k >= 0) b.append("\"\\/\b\u000C\n\r\t"[k]) else { require(e == 'u'); val h = s.substring(i, i + 4); require(h.all { it in '0'..'9' || it in 'a'..'f' || it in 'A'..'F' }); b.append(h.toInt(16).toChar()); i += 4 } }
        }
    }
}
