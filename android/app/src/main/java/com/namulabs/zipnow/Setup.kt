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
 * 처음 설정: 모양 → 파일 접근 → 압축 → 커맨더 → 지우기 · 새 판 → 실험실 → 준비 완료.
 * 고르는 즉시 저장 (설정 화면과 같은 값). 아무것도 안 바꾸고 넘어가면 동작이 바뀌지 않는다.
 * 열자마자 '본 것' 으로 표시 → 중간에 나가도, 업데이트 뒤에도 다시 뜨지 않음. 설정 › 처음 설정 다시 로 언제든 다시.
 */
object Setup {
    var step by mutableIntStateOf(0)
    /** 권한 화면 · 폴더 고르기에서 돌아오면 올려서 허용 상태를 다시 읽게 함 */
    var tick by mutableIntStateOf(0)

    fun steps() = listOf(t("모양", "Look"), t("파일 접근", "File access"), t("압축", "Compression"), t("커맨더", "Files"), t("지우기 · 새 판", "Deleting · updates"), t("실험실", "Labs"), t("준비 완료", "All set"))

    fun start() {
        step = 0
        Prefs.markSetupDone()
        Ui.go(Scr.SETUP)
    }

    fun finish() { Ui.back() }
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
    Page(t("처음 설정", "Setup"), t("${step + 1} / ${steps.size} 단계 · ", "Step ${step + 1} of ${steps.size} · ") + steps[step], { if (step > 0) Setup.step = step - 1 else Setup.finish() },
        actions = { if (!last) QuietButton(t("모두 건너뛰기", "Skip all")) { Setup.step = steps.size - 1 } },
        dock = { Dock(null) {
            if (step > 0) SubButton(t("이전", "Back")) { Setup.step = step - 1 }
            MainButton(if (last) t("시작하기", "Get started") else t("다음", "Next"), Modifier.widthIn(min = 140.dp)) { if (last) Setup.finish() else Setup.step = step + 1 }
        } }) {
        Bar((step + 1f) / steps.size)
        when (step) {
            0 -> SetupLook()
            1 -> SetupAccess(act)
            2 -> SetupCompress()
            3 -> { FileSettings(); Hint(t("길게 눌러 고르고, 끌어서 다른 창에 놓으면 복사 · 이동합니다. 압축 파일은 폴더처럼 들어갑니다.", "Long-press to select, drag onto the other pane to copy or move. Archives open like folders.")) }
            4 -> SetupBin()
            5 -> { Hint(Labs.warning(), p.warn); Section(null) { Hint(t("모두 기본 꺼짐. 설정 › 실험실에서도 켜고 끌 수 있습니다.", "All off by default. Also in Settings › Labs.")); LabRows({ sysAsk = true }) { msg = it } } }
            else -> SetupDone()
        }
    }
    LabDialogs(sysAsk, msg, { sysAsk = false }) { msg = it }
}

@Composable
private fun SetupBin() {
    Section(t("지울 때 휴지통으로", "Delete to the bin"), t("잘못 지워도 되돌릴 수 있습니다. 저장소마다 숨김 폴더 하나(.zipnow-trash)를 씁니다.", "Mistakes can be undone. Uses one hidden folder (.zipnow-trash) per storage.")) {
        OnOff(t("휴지통 쓰기", "Use the bin"), null, Cmd.useBin) { Cmd.useBin = it; Cmd.save() }
        Hint(t("오래된 것 자동 비우기", "Empty old items automatically"))
        Chips(listOf(7, 30, 90, 0).map { it.toString() to if (it == 0) t("안 함", "Never") else t("${it}일 뒤", "After $it days") }, Cmd.binDays.toString()) { Cmd.binDays = it.toInt(); Cmd.save() }
    }
    Section(t("새 판", "New versions")) {
        OnOff(t("새 판이 나왔는지 하루 한 번 보기", "Look for a new version once a day"), null, Updater.auto) { Updater.saveAuto(it) }
        OnOff(t("베타도 받기", "Get betas"), t("먼저 써 보는 판입니다. 버그가 있을 수 있습니다", "Early versions that may have bugs"), Updater.betas) { Updater.saveBetas(it) }
    }
}

@Composable
private fun SetupLook() {
    val p = LocalPal.current
    Text(t("ZipNow 에 오신 것을 환영합니다. 몇 가지만 정하면 바로 쓸 수 있습니다 — 아무것도 바꾸지 않고 넘어가면 지금 기본값 그대로입니다.",
           "Welcome to ZipNow. Pick a few things and you're ready — if you change nothing, the current defaults stay as they are."), fontSize = 14.sp, color = p.text)
    Section(null) {
        SectionTitle(t("테마", "Theme"))
        ThemePicker()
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
    Text(t("두 창으로 내부 저장소 · SD 카드 · USB(OTG)의 파일을 옮기고, 그 자리에서 압축 · 풀기를 하고, 공간을 차지하는 파일을 찾으려면 저장소 접근 권한이 필요합니다. ZipNow 는 파일을 어디로도 보내지 않습니다.",
           "To move files between two panes across internal storage, SD cards and USB drives, compress or extract in place, and find what fills your storage, ZipNow needs storage access. ZipNow never sends your files anywhere."), fontSize = 14.sp, color = p.text)
    Section(null) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            SectionTitle(if (Build.VERSION.SDK_INT >= 30) t("모든 파일 접근 (권장)", "All files access (recommended)") else t("저장소 권한 (권장)", "Storage permission (recommended)"))
            Spacer(Modifier.weight(1f))
            if (Storage.allAccess) Icon(Icons.Filled.CheckCircle, t("허용됨", "Allowed"), tint = p.good)
        }
        Hint(t("모든 저장소를 진짜 경로로 볼 수 있습니다. 설정 화면이 열리면 ZipNow 를 켜고 돌아오세요.",
               "Every storage becomes browsable. When the settings screen opens, turn ZipNow on and come back."))
        if (Storage.allAccess) Text(t("허용됨", "Allowed"), color = p.good, fontWeight = FontWeight.SemiBold, fontSize = 13.sp)
        else MainButton(if (Build.VERSION.SDK_INT >= 30) t("모든 파일 접근 허용", "Allow All files access") else t("저장소 권한 허용", "Allow storage access")) { act.askAllAccess(null) }
    }
    if (!Storage.allAccess) Section(null) {
        SectionTitle(t("또는: 저장소마다 폴더 하나만", "Or: one folder per storage"))
        Hint(t("시스템 폴더 고르기 화면에서 고른 폴더 안만 봅니다 (USB · SD 카드는 맨 위 폴더도 고를 수 있음).",
               "ZipNow sees only inside the folder you pick in the system picker (USB drives and SD cards also allow the top folder)."))
        Storage.vols.forEach { v ->
            val ok = Storage.safTree(ctx, v.key) != null
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Icon(Icons.Filled.Folder, null, tint = p.accent)
                Text(v.name, color = p.text, modifier = Modifier.weight(1f))
                if (ok) Icon(Icons.Filled.CheckCircle, t("허용됨", "Allowed"), tint = p.good)
                SubButton(if (ok) t("다시 고르기", "Pick again") else t("폴더 고르기", "Pick a folder")) { act.pickSaf(v) }
            }
        }
    }
    if (Build.VERSION.SDK_INT >= 33) Section(null) {
        val granted = ContextCompat.checkSelfPermission(ctx, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED
        Row(verticalAlignment = Alignment.CenterVertically) {
            SectionTitle(t("진행 알림", "Progress notification"))
            Spacer(Modifier.weight(1f))
            if (granted) Icon(Icons.Filled.CheckCircle, t("허용됨", "Allowed"), tint = p.good)
        }
        Hint(t("큰 압축 · 풀기를 화면을 벗어나도 이어서 하고, 진행 상황을 알림으로 보여 줍니다 (거절해도 작업은 됩니다).",
               "Big jobs keep running when you leave the app and show their progress as a notification (jobs work even if you decline)."))
        if (!granted) SubButton(t("알림 허용", "Allow notifications"), icon = Icons.Filled.Notifications) { act.askNotif() }
    }
    Hint(t("나중에 해도 됩니다 — 홈의 저장소를 누르면 다시 물어봅니다. 설정 › 저장소 접근에서도 바꿀 수 있습니다.",
           "You can do this later — tapping a storage on the home screen asks again. Also in Settings › Storage access."))
}

@Composable
private fun SetupCompress() {
    Section(null) {
        SectionTitle(t("기본 압축 형식", "Default format"))
        Chips(Fmt.creatable.map { it.name to it.label }, Prefs.format.name) { Prefs.saveFormat(Fmt.valueOf(it)) }
        Hint(fmtHint(Prefs.format))
        SectionTitle(t("기본 압축 수준", "Default level"))
        Chips(levelNames().mapIndexed { i, s -> i.toString() to s }, Prefs.level.toString()) { Prefs.saveLevel(it.toInt()) }
    }
    Hint(t("압축할 때마다 화면에서 형식 · 수준 · 암호를 바꿀 수 있습니다. 다른 앱에서 '공유 › ZipNow' 로 보내면 바로 압축합니다.",
           "You can still change format, level and password each time you compress. Share files to ZipNow from any app to compress them right away."))
}

@Composable
private fun SetupDone() {
    val p = LocalPal.current
    Text(t("다 됐습니다. 고른 내용은 설정에서 언제든 바꿀 수 있습니다.", "Done. You can change any of this in Settings at any time."), fontSize = 14.sp, color = p.text)
    val theme = themeNames(null).firstOrNull { it.first == Prefs.theme }?.second ?: t("자동", "Auto")
    val lang = when (Prefs.lang) { "ko" -> "한국어"; "en" -> "English"; else -> t("자동", "Auto") }
    val access = if (Storage.allAccess) t("모든 파일 접근", "All files access") else t("저장소마다 폴더 하나 (또는 나중에)", "One folder per storage (or later)")
    val sort = when (Cmd.sort) { Sort.DATE -> t("최근 바뀐 순", "Newest first"); Sort.SIZE -> t("큰 것부터", "Largest first"); Sort.EXT -> t("종류순", "By type"); else -> t("이름순", "By name") }
    Section(null) {
        SectionTitle(t("고른 내용", "Your choices"))
        listOf(
            t("모양", "Look") to "$theme · $lang",
            t("파일 접근", "File access") to access,
            t("압축", "Compression") to Prefs.format.label + " · " + levelNames()[Prefs.level],
            t("커맨더", "Files") to sort + if (Cmd.hidden) t(" · 숨김 파일 보기", " · hidden files shown") else "",
            t("지우기", "Deleting") to (if (Cmd.useBin) t("휴지통으로", "To the bin") else t("바로 완전히", "For good")) + if (Cmd.binDays > 0) t(" · ${Cmd.binDays}일 뒤 비움", " · emptied after ${Cmd.binDays} days") else "",
            t("실험실", "Labs") to t("${Labs.all().count { Labs.on(it.id) }}개 켜짐", "${Labs.all().count { Labs.on(it.id) }} on"),
        ).forEach { (k, v) ->
            Row { Text(k, color = p.sub, fontSize = 13.sp, modifier = Modifier.width(110.dp)); Text(v, color = p.text, fontSize = 13.sp, modifier = Modifier.weight(1f)) }
        }
    }
    Hint(t("이 설정은 설정 › 처음 설정 다시 에서 언제든 다시 열 수 있습니다.", "You can open this setup again at any time from Settings › Run setup again."))
}
