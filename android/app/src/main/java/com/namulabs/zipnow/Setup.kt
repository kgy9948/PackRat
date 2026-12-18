package com.namulabs.zipnow

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Folder
import androidx.compose.material.icons.filled.Notifications
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat

/**
 * 처음 설정: 모양 → 파일 접근 → 압축 → 파일 탐색기 → 실험실 → 준비 완료.
 * 고르는 즉시 저장 (설정 화면과 같은 값). 아무것도 안 바꾸고 넘어가면 동작이 바뀌지 않는다.
 * 열자마자 '본 것' 으로 표시 → 중간에 나가도, 업데이트 뒤에도 다시 뜨지 않음. 설정 › 처음 설정 다시 로 언제든 다시.
 */
object Setup {
    var step by mutableIntStateOf(0)
    /** 권한 화면 · 폴더 고르기에서 돌아오면 올려서 허용 상태를 다시 읽게 함 */
    var tick by mutableIntStateOf(0)
    private var from = Scr.HOME

    fun steps() = listOf(t("모양", "Look"), t("파일 접근", "File access"), t("압축", "Compression"), t("파일 탐색기", "File browser"), t("실험실", "Labs"), t("준비 완료", "All set"))

    fun start(back: Scr) {
        from = back; step = 0
        Prefs.markSetupDone()
        Ui.screen = Scr.SETUP
    }

    fun finish() { Ui.screen = from }
}

@Composable
internal fun SetupScreen(act: MainActivity) {
    val p = LocalPal.current
    val steps = Setup.steps()
    val step = Setup.step.coerceIn(0, steps.size - 1)
    val last = step == steps.size - 1
    var sysAsk by remember { mutableStateOf(false) }
    var msg by remember { mutableStateOf<String?>(null) }
    BackHandler { if (step > 0) Setup.step = step - 1 else Setup.finish() }
    Column(Modifier.fillMaxSize()) {
        TopBar(t("처음 설정", "Setup"), t("${step + 1} / ${steps.size} 단계 · ", "Step ${step + 1} of ${steps.size} · ") + steps[step], { if (step > 0) Setup.step = step - 1 else Setup.finish() }) {
            if (!last) TextButton(onClick = { Setup.step = steps.size - 1 }) { Text(t("모두 건너뛰기", "Skip all")) }
        }
        LinearProgressIndicator(progress = { (step + 1f) / steps.size }, Modifier.fillMaxWidth().padding(horizontal = 16.dp).height(5.dp).clip(RoundedCornerShape(3.dp)),
            color = p.accent, trackColor = p.border, drawStopIndicator = {})
        Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            when (step) {
                0 -> SetupLook()
                1 -> SetupAccess(act)
                2 -> SetupCompress()
                3 -> SetupBrowser()
                4 -> SetupLabs(onSys = { sysAsk = true }, onMsg = { msg = it })
                else -> SetupDone()
            }
        }
        Row(Modifier.fillMaxWidth().padding(16.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            if (step > 0) OutlinedButton(onClick = { Setup.step = step - 1 }, shape = Btn, modifier = Modifier.height(52.dp)) { Text(t("이전", "Back")) }
            Button(onClick = { if (last) Setup.finish() else Setup.step = step + 1 }, shape = Btn, modifier = Modifier.weight(1f).height(52.dp)) {
                Text(if (last) t("시작하기", "Get started") else t("다음", "Next"), fontSize = 16.sp, fontWeight = FontWeight.Bold)
            }
        }
    }
    val ctx = LocalContext.current
    // 시스템을 건드리는 실험은 설정 화면과 같은 경고를 그대로 거침
    if (sysAsk) SysAnimDialog(onDismiss = { sysAsk = false }) {
        sysAsk = false
        val e = SysAnim.apply(ctx)
        if (e == null) Labs.set("fastAnim", true) else msg = e
    }
    msg?.let { m ->
        Sheet(onDismiss = { msg = null }) {
            Text(m, fontSize = 14.sp, color = p.text)
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) { Button(onClick = { msg = null }, shape = Btn) { Text(t("확인", "OK")) } }
        }
    }
}

@Composable
private fun Hint(s: String) = Text(s, fontSize = 12.sp, color = LocalPal.current.sub)

@Composable
private fun SetupLook() {
    val p = LocalPal.current
    Text(t("ZipNow 에 오신 것을 환영합니다. 몇 가지만 정하면 바로 쓸 수 있습니다 — 아무것도 바꾸지 않고 넘어가면 지금 기본값 그대로입니다.",
           "Welcome to ZipNow. Pick a few things and you're ready — if you change nothing, the current defaults stay as they are."), fontSize = 14.sp, color = p.text)
    Card {
        SectionTitle(t("테마", "Theme"))
        Chips(listOf("system" to t("자동", "Auto"), "light" to t("심플 라이트", "Simple light"), "dark" to t("심플 다크", "Simple dark")), Prefs.theme) { Prefs.saveTheme(it) }
        Hint(t("자동은 폰의 다크 모드를 따릅니다.", "Auto follows the phone's dark mode."))
        SectionTitle(t("언어", "Language"))
        Chips(listOf("auto" to t("자동", "Auto"), "ko" to "한국어", "en" to "English"), Prefs.lang) { Prefs.saveLang(it) }
        Hint(t("자동은 폰 언어를 따릅니다. 바꾸면 바로 적용됩니다.", "Auto follows the phone's language. Changes apply right away."))
    }
    Hint(t("언제든 '모두 건너뛰기' 를 누르면 지금 기본값 그대로 시작합니다. 모든 값은 설정에서 다시 바꿀 수 있습니다.",
           "Tap 'Skip all' at any time to start with the current defaults. Everything can be changed later in Settings."))
}

@Composable
private fun SetupAccess(act: MainActivity) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    @Suppress("UNUSED_VARIABLE") val tick = Setup.tick
    Text(t("파일 탐색기로 내부 저장소 · SD 카드 · USB 저장소(OTG)를 둘러보고 그 자리에서 압축 · 풀기를 하려면 저장소 접근 권한이 필요합니다. ZipNow 는 파일을 어디로도 보내지 않습니다.",
           "To browse internal storage, SD cards and USB drives (OTG) and compress or extract in place, ZipNow needs storage access. ZipNow never sends your files anywhere."), fontSize = 14.sp, color = p.text)
    Card {
        Row(verticalAlignment = Alignment.CenterVertically) {
            SectionTitle(if (Build.VERSION.SDK_INT >= 30) t("모든 파일 접근 (권장)", "All files access (recommended)") else t("저장소 권한 (권장)", "Storage permission (recommended)"))
            Spacer(Modifier.weight(1f))
            if (Storage.allAccess) Icon(Icons.Filled.CheckCircle, t("허용됨", "Allowed"), tint = p.good)
        }
        Hint(t("모든 저장소를 진짜 경로로 볼 수 있습니다. 설정 화면이 열리면 ZipNow 를 켜고 돌아오세요.",
               "Every storage becomes browsable. When the settings screen opens, turn ZipNow on and come back."))
        if (Storage.allAccess) Text(t("허용됨", "Allowed"), color = p.good, fontWeight = FontWeight.SemiBold, fontSize = 13.sp)
        else Button(onClick = { act.askAllAccess(null) }, shape = Btn, modifier = Modifier.fillMaxWidth()) {
            Text(if (Build.VERSION.SDK_INT >= 30) t("모든 파일 접근 허용", "Allow All files access") else t("저장소 권한 허용", "Allow storage access"))
        }
    }
    if (!Storage.allAccess) Card {
        SectionTitle(t("또는: 저장소마다 폴더 하나만", "Or: one folder per storage"))
        Hint(t("시스템 폴더 고르기 화면에서 고른 폴더 안만 봅니다 (USB · SD 카드는 맨 위 폴더도 고를 수 있음).",
               "ZipNow sees only inside the folder you pick in the system picker (USB drives and SD cards also allow the top folder)."))
        Storage.vols.forEach { v ->
            val ok = Storage.safTree(ctx, v.key) != null
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Icon(Icons.Filled.Folder, null, tint = p.accent)
                Text(v.name, color = p.text, modifier = Modifier.weight(1f))
                if (ok) Icon(Icons.Filled.CheckCircle, t("허용됨", "Allowed"), tint = p.good)
                OutlinedButton(onClick = { act.pickSaf(v) }, shape = Btn) { Text(if (ok) t("다시 고르기", "Pick again") else t("폴더 고르기", "Pick a folder")) }
            }
        }
    }
    if (Build.VERSION.SDK_INT >= 33) Card {
        val granted = ContextCompat.checkSelfPermission(ctx, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED
        Row(verticalAlignment = Alignment.CenterVertically) {
            SectionTitle(t("진행 알림", "Progress notification"))
            Spacer(Modifier.weight(1f))
            if (granted) Icon(Icons.Filled.CheckCircle, t("허용됨", "Allowed"), tint = p.good)
        }
        Hint(t("큰 압축 · 풀기를 화면을 벗어나도 이어서 하고, 진행 상황을 알림으로 보여 줍니다 (거절해도 작업은 됩니다).",
               "Big jobs keep running when you leave the app and show their progress as a notification (jobs work even if you decline)."))
        if (!granted) OutlinedButton(onClick = { act.askNotif() }, shape = Btn) { Icon(Icons.Filled.Notifications, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("알림 허용", "Allow notifications")) }
    }
    Hint(t("나중에 해도 됩니다 — 홈의 저장소를 누르면 다시 물어봅니다. 설정 › 저장소 접근에서도 바꿀 수 있습니다.",
           "You can do this later — tapping a storage on the home screen asks again. Also in Settings › Storage access."))
}

@Composable
private fun SetupCompress() {
    Card {
        SectionTitle(t("기본 압축 형식", "Default format"))
        Chips(Fmt.creatable.map { it.name to it.label }, Prefs.format.name) { Prefs.saveFormat(Fmt.valueOf(it)) }
        Hint(when (Prefs.format) {
            Fmt.ZIP -> t("어디서나 열리는 기본 형식 · 모든 코어로 동시에 압축 · 암호(AES-256) 가능", "Opens anywhere · uses every core · AES-256 password")
            Fmt.SEVENZ -> t("가장 작게 (LZMA2) · 느림", "Smallest (LZMA2) · slower")
            Fmt.TXZ -> t("작게 (xz) · 리눅스용", "Small (xz) · for Linux")
            Fmt.TGZ -> t("빠름 (gzip) · 리눅스용", "Fast (gzip) · for Linux")
            Fmt.TBZ2 -> t("bzip2 · 리눅스용", "bzip2 · for Linux")
            else -> t("압축하지 않고 묶기만", "Bundle only, no compression")
        })
        SectionTitle(t("기본 압축 수준", "Default level"))
        Chips(levelNames().mapIndexed { i, s -> i.toString() to s }, Prefs.level.toString()) { Prefs.saveLevel(it.toInt()) }
    }
    Hint(t("압축할 때마다 화면에서 형식 · 수준 · 암호를 바꿀 수 있습니다. 다른 앱에서 '공유 › ZipNow' 로 보내면 바로 압축합니다.",
           "You can still change format, level and password each time you compress. Share files to ZipNow from any app to compress them right away."))
}

@Composable
private fun SetupBrowser() {
    val p = LocalPal.current
    Card {
        SectionTitle(t("정렬", "Sort"))
        Chips(listOf(Sort.NAME.name to t("이름순", "By name"), Sort.DATE.name to t("최근 바뀐 순", "Newest first"), Sort.SIZE.name to t("큰 것부터", "Largest first")), Browser.sort.name) { Prefs.saveSort(Sort.valueOf(it)) }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(t("숨김 파일 보기", "Show hidden files"), color = p.text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                Hint(t("이름이 . 으로 시작하는 파일 · 폴더", "Files and folders whose names start with ."))
            }
            Switch(Browser.hidden, { Prefs.saveHidden(it) })
        }
    }
    Hint(t("파일 탐색기: 길게 눌러 여러 개 고르기 → 압축 · 여기에 풀기, 압축 파일을 누르면 열어 봅니다. USB · SD 를 꽂거나 뽑으면 목록이 바로 바뀝니다. 탐색기의 ⋮ 메뉴에서도 바꿀 수 있습니다.",
           "File browser: long-press to select → compress or extract here; tap an archive to open it. The list updates as soon as a USB drive or SD card is plugged in or removed. Also changeable from the browser's ⋮ menu."))
}

@Composable
private fun SetupLabs(onSys: () -> Unit, onMsg: (String) -> Unit) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    Text(Labs.warning(), fontSize = 13.sp, color = p.warn)
    Card {
        Hint(t("모두 기본 꺼짐 · 설정 맨 아래 실험실에서도 켜고 끌 수 있습니다.", "All off by default · also in Labs at the bottom of Settings."))
        Labs.all().forEach { lab ->
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f).padding(end = 8.dp)) {
                    Text("🧪 " + lab.name, color = p.text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                    Hint(lab.desc)
                    if (lab.system) Text(t("⚠ 시스템 설정을 바꿉니다 · 켤 때 경고를 보여 줍니다", "⚠ Changes a system setting · shows a warning first"), fontSize = 11.sp, color = p.warn)
                }
                Switch(Labs.on(lab.id), { on ->
                    if (lab.id == "fastAnim") {
                        if (on) onSys()
                        else { val e = SysAnim.restore(ctx); if (e == null) Labs.set("fastAnim", false) else onMsg(e) }
                    } else Labs.set(lab.id, on)
                })
            }
        }
    }
}

@Composable
private fun SetupDone() {
    val p = LocalPal.current
    Text(t("다 됐습니다. 고른 내용은 설정에서 언제든 바꿀 수 있습니다.", "Done. You can change any of this in Settings at any time."), fontSize = 14.sp, color = p.text)
    val theme = when (Prefs.theme) { "light" -> t("심플 라이트", "Simple light"); "dark" -> t("심플 다크", "Simple dark"); else -> t("자동", "Auto") }
    val lang = when (Prefs.lang) { "ko" -> "한국어"; "en" -> "English"; else -> t("자동", "Auto") }
    val access = if (Storage.allAccess) t("모든 파일 접근", "All files access") else t("저장소마다 폴더 하나 (또는 나중에)", "One folder per storage (or later)")
    val sort = when (Browser.sort) { Sort.DATE -> t("최근 바뀐 순", "Newest first"); Sort.SIZE -> t("큰 것부터", "Largest first"); else -> t("이름순", "By name") }
    Card {
        SectionTitle(t("고른 내용", "Your choices"))
        listOf(
            t("모양", "Look") to "$theme · $lang",
            t("파일 접근", "File access") to access,
            t("압축", "Compression") to Prefs.format.label + " · " + levelNames()[Prefs.level],
            t("파일 탐색기", "File browser") to sort + if (Browser.hidden) t(" · 숨김 파일 보기", " · hidden files shown") else "",
            t("실험실", "Labs") to t("${Labs.all().count { Labs.on(it.id) }}개 켜짐", "${Labs.all().count { Labs.on(it.id) }} on"),
        ).forEach { (k, v) ->
            Row { Text(k, color = p.sub, fontSize = 13.sp, modifier = Modifier.width(110.dp)); Text(v, color = p.text, fontSize = 13.sp, modifier = Modifier.weight(1f)) }
        }
    }
    Hint(t("이 설정은 설정 › 처음 설정 다시 에서 언제든 다시 열 수 있습니다.", "You can open this setup again at any time from Settings › Run setup again."))
}
