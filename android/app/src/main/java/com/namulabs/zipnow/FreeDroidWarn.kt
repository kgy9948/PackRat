// 켤 때 나오는 'Android 개발자 확인' 안내 (모든 Now 앱 공용 · 원본: NowKit/Android/FreeDroidWarn.kt, 넣는 법은 옆의 README.md)
// 본문 두 문장(TEXT_KO · TEXT_EN)과 두 링크는 FreeDroidWarn (github.com/woheller69/FreeDroidWarn, Apache License 2.0) 에서 가져왔고, 창과 세 가지 선택은 새로 만들었음.
//  - 화면 위에 얹는 창 하나라 Compose · View 앱 모두에 쓰고 androidx 없이도 됨 (minSdk 26)
//  - 앱 아이콘으로 켰을 때만 나옴. 알림 · 위젯 · 타일 · 바로가기 · 공유로 열린 화면에는 나오지 않고 다음에 켤 때 나옴
//  - 다른 창(업데이트 안내 · 권한 물음)이 떠 있는 동안에는 기다렸다가, 닫힌 뒤에 나옴
package com.namulabs.zipnow

import android.annotation.SuppressLint
import android.app.Activity
import android.app.Application
import android.app.Dialog
import android.content.Context
import android.content.ContextWrapper
import android.content.Intent
import android.content.res.ColorStateList
import android.content.res.Configuration
import android.graphics.Color
import android.graphics.Rect
import android.graphics.Typeface
import android.graphics.text.LineBreakConfig
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.Window
import android.view.WindowInsets
import android.view.WindowManager
import android.widget.Button
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import java.util.Locale
import java.util.WeakHashMap

object FreeDroidWarn {
    const val MORE = "https://keepandroidopen.org"
    const val SOLUTION = "https://github.com/woheller69/FreeDroidWarn?tab=readme-ov-file#solutions"
    /** 앱의 오픈소스 목록에 넣을 줄 (Apache-2.0 전문은 앱에 이미 있는 것을 씀) */
    const val LICENCE = "FreeDroidWarn — woheller69, Apache License 2.0 (text and links; dialog rewritten)\nhttps://github.com/woheller69/FreeDroidWarn"

    // 원문 그대로 (V1.14). 뜻을 바꾸지 말 것: 지금과 다른 점은 아래 NOTE 에 날짜와 출처를 붙여 따로 적음
    private const val TEXT_KO = "Google은 2026/2027년부터 인증된 Android 기기에서 모든 앱이 개발자가 본인의 개인 신원 정보를 Google에 직접 제출해야 한다고 발표했습니다. 이 앱의 개발자들은 해당 요구 사항에 동의하지 않으므로, 이 앱은 그 시점 이후 인증된 Android 기기에서 더 이상 작동하지 않습니다."
    private const val TEXT_EN = "Google has announced that, starting in 2026/2027, all apps on certified Android devices will require the developer to submit personal identity details directly to Google. Since the developers of this app do not agree to this requirement, this app will no longer work on certified Android devices after that time."
    private const val NOTE_KO = "참고 (2026년 12월 26일 확인, developer.android.com): 2026년 9월 30일 브라질 · 인도네시아 · 싱가포르 · 태국의 일부 앱 스토어에서 시작했고 2027년에 전 세계로 넓어질 예정입니다. 확인받지 않은 개발자의 앱도 기기 설정에서 '고급 절차(advanced flow)'를 한 번 거치거나 ADB를 쓰면 설치 · 업데이트할 수 있습니다."
    private const val NOTE_EN = "Note (checked 26 December 2026, developer.android.com): this began on 30 September 2026 in some app stores in Brazil, Indonesia, Singapore and Thailand and is planned worldwide for 2027. Apps from unverified developers can still be installed and updated after a one-time “advanced flow” in the device settings, or with ADB."

    /** 앱 테마의 색. accent 는 card 위의 글자로 읽히는 색이어야 함 */
    class Look(val card: Int, val text: Int, val sub: Int, val line: Int, val accent: Int, val radius: Float = 20f)
    enum class Choice { ONCE, UPDATE, NEVER }

    /** 앱의 언어 설정이 따로 있으면 바꿔 끼움 */
    var korean: () -> Boolean = { Locale.getDefault().language == "ko" }
    fun t(ko: String, en: String) = if (korean()) ko else en

    // ---- 규칙 (단위 시험: FreeDroidWarnTest.kt) ----
    /** 답해 둔 것과 지금 판을 보고 물을 때인지 */
    fun due(never: Boolean, until: Int, code: Int) = !never && code > until
    /** 앱 아이콘으로 켠 것인지. 알림 · 위젯 등이 여는 인텐트에는 quiet() 를 씌울 것 (아이콘과 똑같이 생긴 것이 많음) */
    fun normal(action: String?, categories: Set<String>?, data: Boolean, quiet: Boolean) =
        !quiet && !data && action == Intent.ACTION_MAIN && categories.orEmpty().any { it == Intent.CATEGORY_LAUNCHER || it == Intent.CATEGORY_LEANBACK_LAUNCHER }
    fun normal(i: Intent?) = i != null && normal(i.action, i.categories, i.data != null, runCatching { i.getBooleanExtra(QUIET, false) }.getOrDefault(true))
    private const val QUIET = "fdw_quiet"
    fun quiet(i: Intent): Intent = i.putExtra(QUIET, true)

    private fun prefs(c: Context) = c.getSharedPreferences("free_droid_warn", Context.MODE_PRIVATE)
    @Suppress("DEPRECATION") private fun code(c: Context) = runCatching { c.packageManager.getPackageInfo(c.packageName, 0).versionCode }.getOrDefault(0)
    fun due(c: Context) = due(prefs(c).getBoolean("never", false), prefs(c).getInt("until", 0), code(c))
    /** 바로 디스크에 씀: 고른 직후 앱이 꺼져도 남게 */
    fun choose(c: Context, v: Choice) {
        val e = prefs(c).edit().clear()
        when (v) { Choice.ONCE -> {}; Choice.UPDATE -> e.putInt("until", code(c)); Choice.NEVER -> e.putBoolean("never", true) }
        e.commit()
    }

    // ---- 붙이기 ----
    private val hosts = WeakHashMap<Activity, Host>()
    private var doneTask = -1   // 이번에 이미 닫은 작업(최근 앱의 한 칸): 앱 안에서 첫 화면을 다시 만들어도 또 묻지 않음

    /** 첫 화면의 onCreate 에서 setContent 다음에 한 번. ready 는 '지금 띄워도 되는 화면인지' (잠금 해제 · 첫 설정 끝 · 울림 · 재생 중 아님). 수시로 부르므로 가벼워야 함 */
    fun attach(a: Activity, saved: Bundle?, look: () -> Look, ready: () -> Boolean = { true }, normal: Boolean = normal(a.intent)) {
        // 저장된 상태가 있어도 그 사이 앱이 업데이트됐으면 새로 켠 것으로 봄
        val stage = if (saved != null && saved.getInt(CODE, -1) == code(a)) saved.getInt(KEY, DONE) else if (normal && a.taskId != doneTask && due(a)) WAIT else DONE
        hosts[a] = Host(a, look, ready, stage)
    }
    /** 첫 화면의 onNewIntent 에서: 알림 · 위젯 등으로 다시 열렸으면 거두고 다음에 켤 때로 미룸 */
    fun newIntent(a: Activity, i: Intent, normal: Boolean = normal(i)) { if (!normal) hosts[a]?.end() }
    /** 설정 '안내 다시 보기': 골라 둔 것을 지우고 바로 보여 줌 */
    fun again(c: Context, look: () -> Look) {
        var x: Context? = c; while (x is ContextWrapper && x !is Activity) x = x.baseContext
        val a = x as? Activity ?: return; choose(a, Choice.ONCE); (hosts[a] ?: Host(a, look, { true }, DONE).also { hosts[a] = it }).ask()
    }
    /** 설정 단추의 글자와 오픈소스 줄 (앱이 번역 방식을 따로 쓰지 않을 때) */
    fun againText() = t("'Android 개발자 확인' 안내 다시 보기", "Show the Android developer verification notice again")
    fun creditText() = t("오픈소스: FreeDroidWarn (woheller69, Apache License 2.0) — 이 안내의 문장과 링크", "Open source: FreeDroidWarn (woheller69, Apache License 2.0) — text and links of that notice")
    /** 지금 떠 있는지 (앱의 다른 안내가 기다릴 때) */
    fun open(a: Activity) = hosts[a]?.dialog != null

    private const val KEY = "free_droid_warn"; private const val CODE = "free_droid_warn_code"
    private const val WAIT = 0; private const val OPEN = 1; private const val DONE = 2; private const val ASKED = 3   // ASKED: 설정에서 부름 (ready 를 보지 않음)
    private const val TICK = 300L

    private class Host(val a: Activity, val look: () -> Look, val ready: () -> Boolean, var stage: Int) : Application.ActivityLifecycleCallbacks {
        var dialog: Dialog? = null
        private val main = Handler(Looper.getMainLooper())
        private var calm = 0; private var had = false; private var covered = 0
        private var shownAt = 0L
        private val tick = object : Runnable { override fun run() { step(); if (stage != DONE) main.postDelayed(this, TICK) } }
        init { a.application.registerActivityLifecycleCallbacks(this) }

        fun ask() { stage = ASKED; main.removeCallbacks(tick); main.post(tick) }
        fun end() { stage = DONE; doneTask = a.taskId; main.removeCallbacks(tick); close() }
        private fun close() { val d = dialog; dialog = null; runCatching { d?.dismiss() } }

        private fun step() {
            if (a.isFinishing || a.isDestroyed) return
            val may = stage == ASKED || ready()
            dialog?.let { d ->
                // 우리 창 위에 앱의 다른 창(새 버전 안내 · 알림 허용 물음)이 뜨면 거두었다가 그 창이 닫힌 뒤에 다시
                if (d.window?.decorView?.hasWindowFocus() == true) { had = true; covered = 0 } else if (had) covered++
                if (!may || covered >= 2) { close(); calm = 0 }
                return
            }
            // 창에 초점이 없으면 다른 창(권한 물음 · 업데이트 안내 등)이 떠 있는 것. 처음에는 두 번 이어서 조용할 때만
            calm = if (may && a.hasWindowFocus()) calm + 1 else 0
            if (calm >= if (stage == WAIT) 3 else 1) show()
        }

        private fun pick(v: Choice) { if (SystemClock.uptimeMillis() - shownAt < 500) return; choose(a, v); end() }   // 뜨는 순간 화면을 누르던 손가락이 고르지 않게
        private fun open(url: String, say: TextView) {
            if (SystemClock.uptimeMillis() - shownAt < 500) return
            runCatching { a.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
                .onFailure { say.text = t("이 주소를 열 앱이 없습니다.\n$url", "No app can open this address.\n$url"); say.visibility = View.VISIBLE }
        }

        private fun show() {
            if (stage == WAIT) stage = OPEN
            val d = Dialog(a, android.R.style.Theme_Material_Dialog_NoActionBar); val root = Root(a)
            root.onOutside = { d.cancel() }; root.onTurn = { fill(root) }; fill(root)
            d.setContentView(root); d.setTitle(title()); d.setCanceledOnTouchOutside(false)
            d.setOnCancelListener { dialog = null; choose(a, Choice.ONCE); end() }
            d.window?.apply {
                setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT)); setLayout(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
                addFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND or WindowManager.LayoutParams.FLAG_DRAWS_SYSTEM_BAR_BACKGROUNDS); setDimAmount(0.55f); bars(this)
                if (Build.VERSION.SDK_INT >= 28) attributes = attributes.apply { layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES }
                if (Build.VERSION.SDK_INT >= 30) setDecorFitsSystemWindows(false)
            }
            shownAt = SystemClock.uptimeMillis(); had = false; covered = 0
            runCatching { d.show(); dialog = d }
        }

        @Suppress("DEPRECATION") private fun bars(w: Window) {   // 아래 시스템 막대 자리가 검게 칠해지지 않게
            w.statusBarColor = Color.TRANSPARENT; w.navigationBarColor = Color.TRANSPARENT
            if (Build.VERSION.SDK_INT >= 29) { w.isNavigationBarContrastEnforced = false; w.isStatusBarContrastEnforced = false }
        }
        /** 한국어 줄바꿈을 낱말 사이에서 (Android 13 부터) */
        private fun whole(v: TextView) { if (Build.VERSION.SDK_INT >= 33) v.setLineBreakWordStyle(LineBreakConfig.LINE_BREAK_WORD_STYLE_PHRASE) }
        private fun title() = t("Android 개발자 확인", "Android developer verification")

        /** 화면 크기 · 글자 크기 · 테마가 바뀔 때마다 새로 채움. 낮고 넓은 화면(가로로 든 폰)은 글과 단추를 나란히, 세로는 글만 밀리고 단추는 늘 보이게 */
        private fun fill(root: Root) {
            val k = look(); val cf = root.resources.configuration; val wide = cf.screenHeightDp < 480 && cf.screenWidthDp >= 560; val pinned = !wide && cf.screenHeightDp >= 560
            fun dp(v: Float) = (v * root.resources.displayMetrics.density + 0.5f).toInt()
            fun words(s: String, size: Float, c: Int) = TextView(a).apply { text = s; textSize = size; setTextColor(c); setLineSpacing(0f, 1.2f); whole(this) }
            fun button(s: String, c: Int, edge: Boolean, run: () -> Unit) = Button(a).apply {
                text = s; textSize = 15f; isAllCaps = false; letterSpacing = 0f; setTextColor(c); typeface = Typeface.DEFAULT; stateListAnimator = null; gravity = Gravity.CENTER
                minWidth = 0; minimumWidth = 0; minHeight = dp(48f); minimumHeight = dp(48f); setPadding(dp(12f), dp(10f), dp(12f), dp(10f))
                val shape = GradientDrawable().apply { cornerRadius = dp(k.radius * 0.6f).toFloat(); setColor(Color.TRANSPARENT); if (edge) setStroke(dp(1f), k.line) }
                background = RippleDrawable(ColorStateList.valueOf(k.accent and 0xFFFFFF or 0x33000000), shape, GradientDrawable().apply { cornerRadius = dp(k.radius * 0.6f).toFloat(); setColor(Color.WHITE) })
                setOnClickListener { run() }; whole(this)
            }
            fun column() = LinearLayout(a).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(20f), dp(18f), dp(20f), dp(18f)) }
            fun row(top: Float) = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = dp(top) }

            val say = words("", 13f, k.text).apply { visibility = View.GONE; setTextIsSelectable(true); accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE }
            val info = column().apply {
                addView(words(title(), 18f, k.text).apply { typeface = Typeface.DEFAULT_BOLD; if (Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true })
                addView(words(t(TEXT_KO, TEXT_EN), 15f, k.text), row(10f))
                addView(words(t(NOTE_KO, NOTE_EN), 13f, k.sub), row(10f))
                addView(words(t("본문 출처: ", "Text from: ") + "FreeDroidWarn, woheller69, Apache-2.0", 12f, k.sub), row(8f))
                val side = cf.fontScale <= 1.4f
                addView(LinearLayout(a).apply {
                    orientation = if (side) LinearLayout.HORIZONTAL else LinearLayout.VERTICAL
                    for ((s, u) in listOf(t("자세히", "Details") to MORE, t("해결책", "Solution") to SOLUTION))
                        addView(button(s, k.accent, false) { open(u, say) }, if (side) LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f) else row(0f))
                }, row(6f))
                addView(say, row(4f))
            }
            // 세 가지 모두 같은 모양: 어느 쪽으로도 이끌지 않음
            val picks = (if (wide || pinned) column() else info).apply {
                if (pinned) setPadding(paddingLeft, dp(4f), paddingRight, paddingBottom)
                for ((i, p) in listOf(Choice.ONCE to t("이번만 닫기", "Close this time only"), Choice.UPDATE to t("다음 업데이트까지 닫기", "Close until the next update"), Choice.NEVER to t("평생 보지 않기", "Never show again")).withIndex())
                    addView(button(p.second, k.text, true) { pick(p.first) }, row(if (i == 0 && (wide || pinned)) 0f else 8f))
            }
            fun scroll(v: View) = ScrollView(a).apply { isScrollbarFadingEnabled = false; isFillViewport = false; addView(v) }
            val card = LinearLayout(a).apply {
                background = GradientDrawable().apply { setColor(k.card); cornerRadius = dp(k.radius).toFloat(); setStroke(dp(1f), k.line) }; clipToOutline = true
                orientation = if (wide) LinearLayout.HORIZONTAL else LinearLayout.VERTICAL
                if (pinned) info.setPadding(info.paddingLeft, info.paddingTop, info.paddingRight, dp(4f))
                if (!wide) addView(scroll(info), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))   // 자리가 모자라면 글 쪽만 줄어듦
                else addView(scroll(info), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1.5f))
                if (pinned) addView(picks)
                if (wide) addView(scroll(picks), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { gravity = Gravity.CENTER_VERTICAL })
            }
            root.removeAllViews(); root.card = card
            val width = minOf(dp(if (wide) 760f else 460f), dp(cf.screenWidthDp - 32f))
            root.addView(card, FrameLayout.LayoutParams(width, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.CENTER))
        }

        override fun onActivityResumed(x: Activity) { if (x === a && stage != DONE) { calm = 0; main.removeCallbacks(tick); main.post(tick) } }
        override fun onActivityPaused(x: Activity) { if (x === a) main.removeCallbacks(tick) }
        override fun onActivityStopped(x: Activity) { if (x === a) close() }   // 돌아왔을 때 잠금 화면이 먼저일 수 있으므로 거두고, 돌아와서 다시 띄움
        override fun onActivitySaveInstanceState(x: Activity, s: Bundle) { if (x === a) { s.putInt(KEY, stage); s.putInt(CODE, code(a)) } }
        override fun onActivityDestroyed(x: Activity) { if (x === a) { main.removeCallbacks(tick); close(); a.application.unregisterActivityLifecycleCallbacks(this); hosts.remove(a) } }
        override fun onActivityCreated(x: Activity, s: Bundle?) {}
        override fun onActivityStarted(x: Activity) {}
    }

    /** 카드를 가운데 두는 바탕: 시스템 막대를 피하고, 카드 밖을 누르면 닫음 */
    @SuppressLint("ViewConstructor")
    private class Root(c: Context) : FrameLayout(c) {
        var card: View? = null; var onOutside = {}; var onTurn = {}
        private var out = false; private val since = SystemClock.uptimeMillis()
        init { val g = (12 * resources.displayMetrics.density).toInt(); setPadding(0, g, 0, g)
            setOnApplyWindowInsetsListener { _, w ->
                if (Build.VERSION.SDK_INT >= 30) { val i = w.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout()); setPadding(i.left, i.top + g, i.right, i.bottom + g) }
                w
            } }
        private fun outside(e: MotionEvent): Boolean { val r = Rect(); card?.getHitRect(r); return !r.contains(e.x.toInt(), e.y.toInt()) }
        @SuppressLint("ClickableViewAccessibility")
        override fun onTouchEvent(e: MotionEvent): Boolean {
            when (e.actionMasked) {
                MotionEvent.ACTION_DOWN -> out = outside(e) && SystemClock.uptimeMillis() - since > 500
                MotionEvent.ACTION_UP -> if (out && outside(e)) onOutside()
            }
            return true
        }
        override fun onConfigurationChanged(n: Configuration) { super.onConfigurationChanged(n); post { onTurn() } }
    }
}
