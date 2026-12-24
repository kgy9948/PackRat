// 부팅 애니메이션: 앱을 켤 때 작은 로고가 움직인 뒤 로고 자리에서 원이 열리며 실제 화면이 드러남.
//  - 앱마다 다른 부분은 BootScene.kt (NowKit/Boot/gen_boot.py 가 만듦). 이 파일은 패키지 이름만 다르고 모든 앱이 같음
//  - 화면 위에 얹는 View 하나라 Compose · View 앱 모두에 쓰고, 화면을 누르거나 뒤로 가면 바로 건너뜀
//  - 설정에서 껐거나 휴대폰의 애니메이션을 끈 경우에는 나오지 않음
package com.namulabs.zipnow

import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.app.Activity
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PathMeasure
import android.graphics.RectF
import android.graphics.Shader
import android.os.Bundle
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.animation.LinearInterpolator
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin
import kotlin.math.sqrt

object NowBoot {
    private var played = false
    /** 지금 재생 중 (처음 안내 창은 끝난 뒤에 띄울 것) */
    var showing = false; internal set
    private fun sp(c: Context) = c.getSharedPreferences("now_boot", Context.MODE_PRIVATE)
    /** '앱을 켤 때 부팅 애니메이션 보기' (기본 켜짐) */
    fun wanted(c: Context) = sp(c).getBoolean("on", true)
    fun setWanted(c: Context, v: Boolean) { sp(c).edit().putBoolean("on", v).apply() }

    /** 화면을 붙인 뒤(setContent · setContentView 다음)에 부름. 프로세스를 새로 켰을 때 한 번만 나옴 */
    fun play(a: Activity, saved: Bundle?, dark: Boolean) {
        if (played) return
        played = true
        if (saved != null || !wanted(a) || !ValueAnimator.areAnimatorsEnabled()) return
        val v = BootView(a, if (dark) 0xFF101216.toInt() else 0xFFF4F5F9.toInt())
        a.addContentView(v, ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        showing = true; v.start()
    }
    fun systemDark(c: Context) = c.resources.configuration.uiMode and android.content.res.Configuration.UI_MODE_NIGHT_MASK == android.content.res.Configuration.UI_MODE_NIGHT_YES
}

@SuppressLint("ViewConstructor")
internal class BootView(c: Context, private val back: Int) : View(c) {
    private val dp = resources.displayMetrics.density
    private val logo = BootLogo()
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val ring = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private val hole = Path()
    private val total = BootScene.MS + OPEN
    private var anim: ValueAnimator? = null
    var ms = 0f

    init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO; elevation = 100 * dp; outlineProvider = null }

    fun start() {
        var last = 0L
        anim = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = 60000; interpolator = LinearInterpolator()
            // 켜는 중 바빠서 늦어져도 건너뛰지 않게 한 번에 최대 1/30초만 진행
            addUpdateListener { val now = System.nanoTime(); if (last != 0L) ms += min((now - last) / 1e6f, 33f); last = now; if (ms >= total) finish() else invalidate() }
            start()
        }
    }
    /** 이름을 end 로 하면 apply 안에서 ValueAnimator.end 가 불려 끝없이 되풀이됨 */
    private fun halt() { val a = anim ?: return; anim = null; a.removeAllUpdateListeners(); a.cancel() }
    private fun finish() { if (anim == null) return; halt(); post { (parent as? ViewGroup)?.removeView(this) } }
    override fun onDetachedFromWindow() { halt(); NowBoot.showing = false; super.onDetachedFromWindow() }
    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(e: MotionEvent): Boolean { if (e.actionMasked == MotionEvent.ACTION_DOWN) finish(); return true }

    override fun onDraw(g: Canvas) {
        val cx = width / 2f; val cy = height / 2f
        val size = min(LOGO * dp, min(width, height) * 0.36f); val u = size / 72f
        val open = BootLogo.inOut(BootLogo.seg(ms, BootScene.MS, total))
        if (open <= 0f) g.drawColor(back) else {
            val r = size * 0.3f + open * (hypot(cx, cy) + size * 0.2f)
            hole.rewind(); hole.fillType = Path.FillType.EVEN_ODD
            hole.addRect(-2f, -2f, width + 2f, height + 2f, Path.Direction.CW); hole.addCircle(cx, cy, r, Path.Direction.CW)
            fill.shader = null; fill.color = back; g.drawPath(hole, fill)
            ring.strokeWidth = max(1f, u * 5 * (1 - open))
            for (i in 0 until if (logo.rings) 3 else 1) { ring.color = BootLogo.alpha(if (i == 0) BootScene.LIGHT else BootScene.DARK, (0.95f - 0.28f * i) * (1 - open)); g.drawCircle(cx, cy, r + i * u * 9, ring) }
        }
        // 작은 로고: 톡 나타나고, 화면이 열릴 때 살짝 커지며 사라짐
        val leave = BootLogo.seg(ms, BootScene.MS, BootScene.MS + OPEN * 0.42f)
        val a = BootLogo.seg(ms, 0f, 130f) * (1 - leave); if (a <= 0f) return
        val s = u * (0.7f + 0.3f * BootLogo.back(BootLogo.seg(ms, 0f, 280f))) * (1 + 0.25f * BootLogo.out(leave)); val h = size * 1.6f
        val n = if (a < 1f) g.saveLayerAlpha(cx - h, cy - h, cx + h, cy + h, (a * 255).toInt()) else g.save()
        g.translate(cx, cy); g.scale(s, s); g.translate(-54f, -54f); logo.draw(g, ms); g.restoreToCount(n)
    }
    companion object { const val OPEN = 420f; const val LOGO = 84f }
}

/** 로고 움직임. 문법은 NowKit/Kit/NowBoot.cs 의 BootLogo 설명과 같음 */
internal class BootLogo {
    private class Anim(val k: String, val a: Float, val b: Float, val from: Float, val to: Float, val ease: String)
    private class Part(val kind: Char, val path: Path, val at: Float, val col: Int = Color.WHITE) { var px = 54f; var py = 54f; val anims = ArrayList<Anim>() }
    private val parts = BootScene.PARTS.map { line ->
        val c = line.split('|')
        if (c[0] == "W") Part('W', Path(), c[1].toFloat()) else Part(c[0][0], svg(c[1]), 0f, c[0].indexOf('#').let { if (it < 0) Color.WHITE else c[0].substring(it + 1).toInt(16) or 0xFF000000.toInt() }).apply {
            if (c[0].contains('#')) path.fillType = Path.FillType.EVEN_ODD
            for (s in c[2].split(';')) { val w = s.trim().split(' '); if (w.size < 3) continue
                if (w[0] == "p") { px = w[1].toFloat(); py = w[2].toFloat() }
                else anims += Anim(w[0], w[1].toFloat(), w[2].toFloat(), w[3].toFloat(), w.getOrNull(4)?.toFloat() ?: 0f, w.getOrNull(5) ?: "o") }
        }
    }
    /** 나이테 아이콘: T#RRGGBB 타일 모양과 바탕색, #RRGGBB 그 색으로 채운 조각 */
    private val leaf = parts.firstOrNull { it.kind == 'T' }
    val rings get() = leaf != null
    private val tile = Paint(Paint.ANTI_ALIAS_FLAG).apply { shader = LinearGradient(18f, 18f, 90f, 90f, BootScene.LIGHT, BootScene.DARK, Shader.TileMode.CLAMP) }
    private val pen = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeWidth = 6f; strokeCap = Paint.Cap.ROUND; strokeJoin = Paint.Join.ROUND }
    private val ink = Paint(Paint.ANTI_ALIAS_FLAG)
    private val wave = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private val box = RectF(); private val cut = Path(); private val pm = PathMeasure()

    fun draw(g: Canvas, ms: Float) {
        for (w in parts) { if (w.kind != 'W') continue
            val k = seg(ms, w.at, w.at + 330); if (k <= 0f || k >= 1f) continue
            val r = 36 + 30 * out(k); wave.color = alpha(BootScene.LIGHT, 0.7f * (1 - k)); wave.strokeWidth = 4.5f * (1 - k * 0.6f)
            if (leaf != null) { g.save(); g.scale(r / 36, r / 36, 54f, 54f); g.drawPath(leaf.path, wave); g.restore(); continue }
            box.set(54 - r, 54 - r, 54 + r, 54 + r); val c = 16 + (r - 36) * 0.9f; g.drawRoundRect(box, c, c, wave) }
        box.set(18f, 18f, 90f, 90f); g.save()
        if (leaf != null) { ink.color = leaf.col; g.drawPath(leaf.path, ink) } else { g.drawRoundRect(box, 16f, 16f, tile); g.clipRect(box); g.scale(0.88f, 0.88f, 54f, 54f) }
        for (p in parts) { if (p.kind == 'W' || p.kind == 'T') continue
            var x = 0f; var y = 0f; var r = 0f; var sx = 1f; var sy = 1f; var a = 1f; var tr = 1f
            for (n in p.anims) { val t = seg(ms, n.a, n.b); val v = n.from + (n.to - n.from) * ease(n.ease, t)
                when (n.k) { "x" -> x += v; "y" -> y += v; "r" -> r += v; "s" -> { sx *= v; sy *= v }; "sx" -> sx *= v; "sy" -> sy *= v; "a" -> a *= v; "tr" -> tr *= v
                    "sh" -> if (t > 0 && t < 1) r += (sin((ms - n.a) / 1000 * PI * 22) * n.from * (1 - t)).toFloat()
                    "bo" -> if (t > 0 && t < 1) y -= (abs(sin(t * PI * 2)) * n.from * (1 - t)).toFloat() } }
            if (a <= 0.004f || tr <= 0.002f || abs(sx) < 0.01f || abs(sy) < 0.01f) continue
            g.save(); if (leaf != null && (x != 0f || y != 0f)) g.clipPath(leaf.path); g.translate(p.px + x, p.py + y); g.rotate(r); g.scale(sx, sy); g.translate(-p.px, -p.py)
            val col = alpha(p.col, a)
            if (p.kind == 'F' || p.kind == '#') { ink.color = col; g.drawPath(p.path, ink) } else { pen.color = col
                if (tr >= 1f) g.drawPath(p.path, pen) else { cut.rewind(); pm.setPath(p.path, false); do { pm.getSegment(0f, pm.length * tr, cut, true) } while (pm.nextContour()); g.drawPath(cut, pen) } }
            g.restore() }
        g.restore()
    }

    companion object {
        fun seg(ms: Float, a: Float, b: Float) = ((ms - a) / (b - a)).coerceIn(0f, 1f)
        fun out(t: Float) = 1 - (1 - t) * (1 - t) * (1 - t)
        fun inOut(t: Float) = if (t < 0.5f) 4 * t * t * t else 1 - (2 - 2 * t).let { it * it * it } / 2
        fun back(t: Float): Float { val s = 1.5f; val q = t - 1; return q * q * ((s + 1) * q + s) + 1 }
        fun ease(e: String, t: Float) = when (e) { "l" -> t; "i" -> t * t * t; "io" -> inOut(t); "b" -> back(t); else -> out(t) }
        fun alpha(c: Int, a: Float) = (c and 0xFFFFFF) or ((255 * a.coerceIn(0f, 1f)).toInt() shl 24)

        private fun svg(d: String): Path {
            val g = Path(); var i = 0; var c = 'M'; var x = 0f; var y = 0f; var x0 = 0f; var y0 = 0f
            fun more(): Boolean { while (i < d.length && (d[i] == ' ' || d[i] == ',')) i++; return i < d.length && !d[i].isLetter() }
            fun num(): Float { more(); val s = i; if (d[i] == '-') i++; while (i < d.length && (d[i].isDigit() || d[i] == '.')) i++; return d.substring(s, i).toFloat() }
            while (true) {
                if (!more()) { if (i >= d.length) break; c = d[i++]; if (c == 'z' || c == 'Z') { g.close(); x = x0; y = y0; continue } }
                val rel = c.isLowerCase(); val bx = if (rel) x else 0f; val by = if (rel) y else 0f
                when (c.uppercaseChar()) {
                    'M' -> { x = bx + num(); y = by + num(); x0 = x; y0 = y; g.moveTo(x, y); c = if (rel) 'l' else 'L' }
                    'L' -> { x = bx + num(); y = by + num(); g.lineTo(x, y) }
                    'H' -> { x = bx + num(); g.lineTo(x, y) }
                    'V' -> { y = by + num(); g.lineTo(x, y) }
                    'C' -> { val a = bx + num(); val b = by + num(); val e = bx + num(); val f = by + num(); x = bx + num(); y = by + num(); g.cubicTo(a, b, e, f, x, y) }
                    'A' -> {
                        var rx = num().toDouble(); var ry = num().toDouble(); num(); val large = num() != 0f; val sweep = num() != 0f; val a = bx + num(); val b = by + num()
                        val dx = (x - a) / 2.0; val dy = (y - b) / 2.0; val l = dx * dx / (rx * rx) + dy * dy / (ry * ry); if (l > 1) { rx *= sqrt(l); ry *= sqrt(l) }
                        val q = rx * rx * dy * dy + ry * ry * dx * dx; val m = if (q <= 0) 0.0 else sqrt(max(0.0, (rx * rx * ry * ry - q) / q)) * (if (large == sweep) -1 else 1)
                        val ux = m * rx * dy / ry; val uy = -m * ry * dx / rx; val ox = ux + (x + a) / 2; val oy = uy + (y + b) / 2
                        val t0 = atan2((dy - uy) / ry, (dx - ux) / rx); var dt = atan2((-dy - uy) / ry, (-dx - ux) / rx) - t0
                        if (sweep && dt < 0) dt += PI * 2; if (!sweep && dt > 0) dt -= PI * 2
                        val n = max(1, kotlin.math.ceil(abs(dt) / (PI / 2) - 1e-6).toInt()); val st = dt / n; val h = 4.0 / 3 * kotlin.math.tan(st / 4)
                        for (s in 0 until n) { val p = t0 + st * s; val c0 = cos(p); val s0 = sin(p); val c1 = cos(p + st); val s1 = sin(p + st)
                            g.cubicTo((ox + rx * (c0 - h * s0)).toFloat(), (oy + ry * (s0 + h * c0)).toFloat(), (ox + rx * (c1 + h * s1)).toFloat(), (oy + ry * (s1 - h * c1)).toFloat(), (ox + rx * c1).toFloat(), (oy + ry * s1).toFloat()) }
                        x = a; y = b
                    }
                }
            }
            return g
        }
    }
}
