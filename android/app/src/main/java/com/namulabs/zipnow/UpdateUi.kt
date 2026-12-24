package com.namulabs.zipnow

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.namulabs.zipnow.Updater.State
import com.namulabs.zipnow.core.Release
import com.namulabs.zipnow.core.UpdateCore

@Composable
internal fun UpdateSection() {
    val s = Updater.state
    val news = s is State.Found || s is State.Getting || s is State.Ready
    Section(t("새 버전 받기", "New versions"), when (s) {
        is State.Found -> t("${s.r.version} 을 받을 수 있습니다", "${s.r.version} is out")
        is State.Getting -> t("내려받는 중입니다", "Downloading")
        is State.Ready -> t("${s.r.version} 설치만 남았습니다", "${s.r.version} just needs installing")
        else -> t("쓰고 있는 버전: ", "You have ") + BuildConfig.VERSION_NAME + if (BuildConfig.BETA) t(" 베타", " beta") else ""
    }) {
        OnOff(t("새 버전이 나왔는지 하루 한 번 보기", "Look for a new version once a day"), t("PackRat 을 열 때만 봅니다", "Only when you open PackRat"), Updater.auto) { Updater.saveAuto(it) }
        run { val cx = androidx.compose.ui.platform.LocalContext.current; val re = androidx.compose.runtime.remember { androidx.compose.runtime.mutableStateOf(AfterUpdate.on(cx)) }; OnOff(t("업데이트한 뒤 다시 켜기", "Reopen after updating"), t("PackRat 이 바로 열리지 않으면 알림을 누르세요", "If PackRat does not open by itself, tap the notification"), re.value) { re.value = it; AfterUpdate.setOn(cx, it) } }
        OnOff(t("베타도 받기", "Get betas"), t("먼저 써 보는 버전입니다. 버그가 있을 수 있고, 끄면 다음 정식 버전부터 받습니다", "Early versions that may have bugs. Turn off to wait for the next stable one"), Updater.betas) { Updater.saveBetas(it) }
        SubButton(if (news) t("이어서 보기", "Continue") else t("지금 확인", "Check now")) { if (news) Updater.open = true else Updater.check() }
    }
}

@Composable
internal fun UpdateDialog() {
    if (!Updater.open) return
    val s = Updater.state
    val p = LocalPal.current
    val ctx = LocalContext.current
    val busy = Work.running || Queue.running
    val close = { Updater.open = false }
    @Composable fun Notes(r: Release) {
        Text("${BuildConfig.VERSION_NAME} → ${r.version}" + (if (r.beta) t(" 베타", " beta") else "") + if (r.size > 0) " · " + sizeText(r.size) else "", color = p.accent, fontSize = 15.sp)
        Text(UpdateCore.notes(r.notes, isKo()).ifEmpty { t("달라진 점은 설치한 뒤 사이트에서 볼 수 있습니다.", "See what changed on the website after installing.") }, fontSize = 14.sp, color = p.text)
    }
    Sheet(onDismiss = close) {
        Text(when { Updater.needPermission -> t("PackRat 이 설치할 수 있게 해 주세요", "Let PackRat install it"); s is State.Found || s is State.Getting || s is State.Ready -> t("PackRat 새 버전", "A new PackRat"); else -> t("새 버전 확인", "Check for a new version") }, fontSize = 18.sp, fontWeight = androidx.compose.ui.text.font.FontWeight.Bold, color = p.text)
        Column(Modifier.weight(1f, fill = false).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            when (s) {
                State.Idle, State.Checking -> { Hint(t("새 버전 소식을 읽는 중…", "Reading the release news…")); Bar(null) }
                State.Latest -> Text(t("${BuildConfig.VERSION_NAME} 보다 새 버전은 아직 없습니다.", "Nothing newer than ${BuildConfig.VERSION_NAME} yet."), color = p.text)
                is State.Failed -> Text(s.text, color = p.text)
                is State.Found -> Notes(s.r)
                is State.Getting -> {
                    Bar(if (s.total > 0) (s.done.toFloat() / s.total).coerceIn(0f, 1f) else null)
                    Hint(sizeText(s.done) + if (s.total > 0) " / " + sizeText(s.total) else "")
                    Hint(t("창을 닫아도 앱이 켜져 있는 동안 계속 내려받습니다.", "It keeps downloading behind the scenes while the app is open."))
                }
                is State.Ready -> if (Updater.needPermission) {
                    Text(t("다음 화면에서 PackRat 옆의 '이 출처 허용' 을 켠 뒤 뒤로 가기를 누르세요. 내려받은 파일은 그대로 있습니다.", "On the next screen switch on 'Allow from this source' for PackRat, then go back. The download stays put."), color = p.text)
                } else {
                    Text(t("파일과 서명을 확인했습니다. 설치하는 동안 앱이 닫히고, 설정 · 즐겨찾기 · 휴지통은 그대로 남습니다.", "The file and its signature check out. The app closes while installing; settings, bookmarks and the bin stay."), color = p.text)
                    if (busy) Text(t("파일 작업이 끝난 뒤에 설치할 수 있습니다.", "You can install once the file jobs finish."), color = p.warn)
                    Notes(s.r)
                }
            }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End, verticalAlignment = Alignment.CenterVertically) {
            if (s is State.Found) QuietButton(t("이 버전은 건너뛰기", "Skip this one")) { Updater.skip(s.r) }
            QuietButton(t("닫기", "Close"), onClick = close)
            when (s) {
                is State.Found -> MainButton(t("내려받기", "Download")) { AfterUpdate.ask(ctx); Updater.download(s.r) }
                is State.Getting -> SubButton(t("그만 받기", "Stop")) { Updater.cancel() }
                is State.Ready -> if (Updater.needPermission) MainButton(t("허용하러 가기", "Open that screen")) { Updater.askPermission(ctx) } else MainButton(t("설치", "Install"), enabled = !busy) { Updater.install(ctx) }
                is State.Failed -> MainButton(t("다시", "Try again")) { s.again?.let { Updater.download(it) } ?: Updater.check() }
                else -> {}
            }
        }
    }
}
