package com.namulabs.zipnow

import com.namulabs.theme.NowThemes
import com.namulabs.theme.ThemeIds
import com.namulabs.theme.ThemeSettings
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.widget.Toast
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material.icons.outlined.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

private class Group1(val id: String, val title: String, val icon: ImageVector, val body: @Composable (MainActivity) -> Unit)

private fun groups() = listOf(
    Group1("look", t("화면 · 언어", "Look · language"), Icons.Outlined.Palette) { LookSettings() },
    Group1("files", t("파일", "Files"), Icons.Outlined.VerticalSplit) { FileSettings() },
    Group1("bin", t("지우기 · 휴지통", "Deleting · bin"), Icons.Outlined.DeleteOutline) { BinSettings() },
    Group1("zip", t("압축", "Compression"), Icons.Outlined.FolderZip) { ZipSettings() },
    Group1("access", t("저장소 접근", "Storage access"), Icons.Outlined.Folder) { AccessSettings(it) },
    Group1("net", t("서버 · 클라우드", "Servers · clouds"), Icons.Outlined.Cloud) { com.namulabs.zipnow.net.NetSettings() },
    Group1("update", t("새 버전 받기", "New versions"), Icons.Outlined.SystemUpdate) { UpdateSection() },
    Group1("labs", t("실험실", "Labs"), Icons.Outlined.Science) { LabSettings() },
    Group1("about", t("정보 · 문의", "About · contact"), Icons.Outlined.Info) { AboutSettings() },
)
private var picked by mutableStateOf("look")
/** 좁은 화면에서 연 묶음 (null = 목록) */
private var opened by mutableStateOf<String?>(null)
private fun brief(id: String): String = when (id) {
    "look" -> ThemeIds.name(NowThemes.id, isKo()) + " · " + when (Prefs.lang) { "ko" -> "한국어"; "en" -> "English"; else -> t("폰 언어", "phone's language") }
    "files" -> t("두 창, 목록, 복사 · 이동", "Panes, list, copy and move")
    "bin" -> if (!Cmd.useBin) t("바로 완전히 지움", "Deletes for good") else if (Cmd.binDays > 0) t("휴지통으로, ${Cmd.binDays}일 뒤 비움", "To the bin, emptied after ${Cmd.binDays} days") else t("휴지통으로", "To the bin")
    "zip" -> Prefs.format.label + " · " + Prefs.preset.label
    "access" -> if (Storage.allAccess) t("모든 파일 접근 허용됨", "All files access allowed") else t("고른 폴더만", "Picked folders only")
    "net" -> com.namulabs.zipnow.net.NetUi.places().size.let { if (it == 0) t("SFTP, NAS, Google 드라이브 …", "SFTP, NAS, Google Drive…") else t("${it}곳", "$it places") }
    "update" -> BuildConfig.VERSION_NAME + if (BuildConfig.BETA) t(" 베타", " beta") else ""
    "labs" -> Labs.all().count { Labs.on(it.id) }.let { if (it == 0) t("모두 꺼짐", "All off") else t("${it}개 켜짐", "$it on") }
    else -> t("버그 리포트, 이메일, X, 후원", "Bug report, email, X, support")
}

/** 좁으면 목록 → 묶음 하나씩, 넓으면 왼쪽 목록 + 오른쪽 내용 */
@Composable
internal fun SettingsScreen(act: MainActivity) {
    val p = LocalPal.current; val gs = groups(); val wideNow = wide() == Wide.EXPANDED; val one = if (wideNow) null else gs.firstOrNull { it.id == opened }
    BackHandler { if (one != null) opened = null else Ui.back() }
    if (one != null) key(one.id) { Page(one.title, null, { opened = null }) { one.body(act) } }
    else if (!wideNow) Page(t("설정", "Settings"), null, { Ui.back() }.takeIf { Ui.stack.size > 2 }) {
        Column { gs.forEach { g -> Row(Modifier.fillMaxWidth().clip(Btn).clickable { opened = g.id; picked = g.id }.heightIn(min = 64.dp).padding(horizontal = 8.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(g.icon, null, Modifier.size(26.dp), tint = p.accent); Spacer(Modifier.width(16.dp)); Column(Modifier.weight(1f)) { Body(g.title, bold = true); Hint(brief(g.id)) }; Icon(Icons.Filled.ChevronRight, null, tint = p.sub) } } }
    }
    else Page(t("설정", "Settings"), null, null, full = true) {
        Row(Modifier.fillMaxSize()) {
            Column(Modifier.width(260.dp).fillMaxHeight().verticalScroll(rememberScrollState()).padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                gs.forEach { g -> Row(Modifier.fillMaxWidth().clip(Btn).marked(picked == g.id).clickable { picked = g.id }.heightIn(min = 52.dp).padding(horizontal = 14.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(g.icon, null, tint = if (picked == g.id) p.accent else p.sub); Spacer(Modifier.width(12.dp)); Body(g.title, bold = picked == g.id) } }
            }
            VerticalDivider(color = p.border)
            key(picked) { Column(Modifier.weight(1f).fillMaxHeight().verticalScroll(rememberScrollState()).padding(20.dp).widthIn(max = 760.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) { (gs.firstOrNull { it.id == picked } ?: gs[0]).body(act) } }
        }
    }
}

@Composable
private fun LookSettings() {
    val ctx = LocalContext.current
    Section(t("테마", "Theme")) {
        ThemeSettings()
        var boot by remember { mutableStateOf(NowBoot.wanted(ctx)) }
        OnOff(t("앱을 켤 때 부팅 애니메이션 보기", "Play the startup animation when the app opens"), null, boot) { boot = it; NowBoot.setWanted(ctx, it) }
    }
    Section(t("언어", "Language"), t("자동은 폰 언어를 따릅니다.", "Auto follows the phone's language.")) { Chips(listOf("auto" to t("자동", "Auto"), "ko" to "한국어", "en" to "English"), Prefs.lang) { Prefs.saveLang(it) } }
    Section(t("처음 설정", "First-run setup"), t("처음 실행할 때 본 설정을 한 단계씩 다시 봅니다.", "Goes through the first-run steps again.")) { SubButton(t("처음 설정 다시", "Run setup again"), icon = Icons.Filled.Tune) { Setup.start() } }
}

@Composable
internal fun FileSettings() {
    Section(t("두 창", "Two panes")) {
        Chips(listOf("auto" to t("넓을 때만 나란히", "Side by side when wide"), "both" to t("늘 두 창", "Always both"), "one" to t("늘 하나씩", "One at a time")), Cmd.layout) { Cmd.layout = it; Cmd.save() }
        Hint(t("하나씩 볼 때는 옆으로 밀거나 위의 탭으로 바꾸고, 아래에 받는 창이 보입니다.", "One at a time: swipe or use the tabs on top; the target pane shows at the bottom."))
    }
    Section(t("목록", "List")) {
        Chips(listOf(Sort.NAME.name to t("이름순", "By name"), Sort.EXT.name to t("종류순", "By type"), Sort.SIZE.name to t("큰 것부터", "Largest first"), Sort.DATE.name to t("최근 바뀐 순", "Newest first")), Cmd.sort.name) { Cmd.sort = Sort.valueOf(it); Cmd.desc = false; Cmd.save(); Cmd.tick++ }
        OnOff(t("숨김 파일 보기", "Show hidden files"), t("이름이 . 으로 시작하는 파일 · 폴더", "Files and folders whose names start with ."), Cmd.hidden) { Cmd.toggleHidden(it) }
        OnOff(t("사진 · 동영상 미리보기", "Photo and video thumbnails"), null, Cmd.thumbs) { Cmd.thumbs = it; Cmd.save() }
        OnOff(t("폴더 크기 보기", "Show folder sizes"), t("폴더마다 안에 든 것을 더해 보여 줍니다. 큰 폴더는 조금 걸립니다", "Adds up what's inside each folder. Big ones take a moment"), Cmd.folderSizes) { Cmd.folderSizes = it; Cmd.save(); Cmd.tick++ }
        OnOff(t("줄을 촘촘하게", "Compact rows"), null, Cmd.dense) { Cmd.dense = it; Cmd.save() }
    }
    Section(t("복사 · 이동", "Copy · move")) {
        OnOff(t("복사한 뒤 내용 확인", "Verify copies"), t("다 쓴 파일을 다시 읽어 원본과 같은지 봅니다. 시간이 더 걸립니다", "Reads each copy back and compares it. Takes longer"), Cmd.verify) { Cmd.verify = it; Cmd.save() }
        Hint(t("한꺼번에 할 작업 수", "Jobs at the same time")); Chips(listOf("1" to "1", "2" to "2", "3" to "3"), Queue.parallel.toString()) { Queue.saveParallel(it.toInt()) }
        Hint(t("같은 저장소에서는 하나씩 하는 것이 보통 더 빠릅니다.", "One at a time is usually faster on a single storage."))
    }
}

@Composable
private fun BinSettings() {
    Section(t("지우기", "Deleting"), t("지운 파일은 저장소마다 있는 PackRat 휴지통에 들어갑니다. 공간은 휴지통을 비워야 생깁니다.", "Deleted files go to PackRat's bin on the same storage. Space is freed when the bin is emptied.")) {
        OnOff(t("지울 때 휴지통으로", "Delete to the bin"), t("끄면 바로 완전히 지웁니다. 공간 정리는 끄더라도 늘 휴지통을 거칩니다", "Off: deletes for good right away. Clean up always uses the bin anyway"), Cmd.useBin) { Cmd.useBin = it; Cmd.save() }
        Hint(t("휴지통 자동 비우기", "Empty old items automatically"))
        Chips(listOf(7, 30, 90, 0).map { it.toString() to if (it == 0) t("안 함", "Never") else t("${it}일 뒤", "After $it days") }, Cmd.binDays.toString()) { Cmd.binDays = it.toInt(); Cmd.save() }
        SubButton(t("휴지통 열기", "Open the bin")) { Ui.go(Scr.TRASH) }
    }
}

@Composable
private fun ZipSettings() {
    val ctx = LocalContext.current
    Section(t("기본 압축 형식", "Default format")) { Chips(Fmt.creatable.map { it.name to it.label }, Prefs.format.name) { Prefs.saveFormat(Fmt.valueOf(it)) }; Hint(fmtHint(Prefs.format)) }
    Section(t("기본 세기", "Default strength")) { Chips(Preset.entries.map { it.name to it.label }, Prefs.preset.name) { Prefs.savePreset(Preset.valueOf(it)) }; Hint(Prefs.preset.say); if (Prefs.preset == Preset.OWN) { Chips((1..9).map { "$it" to "$it" }, "${Prefs.ownLevel}") { Prefs.saveLevel(it.toInt()) }; Hint(t("1 은 빠르게, 9 는 가장 작게", "1 is fast, 9 is the smallest")) } }
    Section(t("성능 테스트", "Speed test")) { Hint(t("이 폰이 형식과 세기마다 얼마나 빨리, 얼마나 작게 압축하는지 잽니다.", "Measures how fast and how small this phone compresses with each format and strength.")); SubButton(t("성능 테스트…", "Speed test…")) { BenchUi.open = true } }
    Section(t("최근 목록", "Recent list")) { SubButton(t("최근 압축 파일 목록 지우기", "Clear recent archives")) { Prefs.clearRecents(); Toast.makeText(ctx, t("지웠습니다", "Cleared"), Toast.LENGTH_SHORT).show() } }
}

@Composable
private fun AccessSettings(act: MainActivity) {
    val p = LocalPal.current; val ctx = LocalContext.current
    Section(t("저장소 접근", "Storage access"), if (Storage.allAccess) t("허용됨. 내부 저장소 · SD 카드 · USB 를 모두 볼 수 있습니다.", "Allowed. Internal storage, SD cards and USB drives are all open to PackRat.")
            else t("허용 안 됨. 저장소마다 고른 폴더 하나씩만 볼 수 있습니다.", "Not allowed. PackRat sees only the folder you pick on each storage.")) {
        SubButton(if (Storage.allAccess) t("권한 설정 열기", "Open permission settings") else if (Build.VERSION.SDK_INT >= 30) t("모든 파일 접근 허용", "Allow All files access") else t("저장소 권한 허용", "Allow storage access")) { act.askAllAccess(null) }
    }
    Section(t("더한 폴더", "Added folders"), t("클라우드 · 다른 앱이 내주는 폴더를 파일 화면에 더합니다.", "Adds folders offered by cloud and other apps to Files.")) {
        Places.extras.forEach { e -> Row(verticalAlignment = Alignment.CenterVertically) { Icon(Icons.Outlined.FolderShared, null, tint = p.accent); Spacer(Modifier.width(10.dp)); Column(Modifier.weight(1f)) { Body(e.name); Hint(e.tree.authority ?: "") }; IconBtn(Icons.Filled.Close, t("빼기", "Remove"), tint = p.sub) { Places.removeExtra(e) } } }
        SubButton(t("폴더 더하기", "Add a folder"), icon = Icons.Outlined.CreateNewFolder) { act.pickExtra() }
    }
    if (!Labs.on("shell")) return
    @Suppress("UNUSED_VARIABLE") val tick = Priv.tick
    val st = Priv.shizuku(ctx)
    Section(t("Android/data 보기", "Seeing Android/data"), t("Android 11부터 앱 전용 폴더(Android/data · obb)는 앱이 볼 수 없습니다. 폰에 Shizuku 가 켜져 있으면 그 권한으로 봅니다.", "Since Android 11 apps can't see Android/data and obb. If Shizuku runs on this phone, PackRat can use it.")) {
        Body(when (st) { Priv.St.READY -> t("Shizuku 를 쓸 수 있습니다", "Shizuku is ready"); Priv.St.ASK -> t("Shizuku 가 켜져 있습니다. PackRat 을 허용해 주세요", "Shizuku is running. Allow PackRat"); Priv.St.STOPPED -> t("Shizuku 가 꺼져 있습니다. 앱에서 '시작' 을 눌러 주세요", "Shizuku is off. Tap Start in its app"); Priv.St.NONE -> t("Shizuku 가 없습니다", "Shizuku isn't installed") })
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            SubButton(when (st) { Priv.St.READY -> t("Android/data 열기", "Open Android/data"); Priv.St.ASK -> t("허용하기", "Allow"); Priv.St.STOPPED -> t("Shizuku 열기", "Open Shizuku"); Priv.St.NONE -> t("Shizuku 사이트", "Shizuku website") }) { Priv.withShizuku(ctx) { openData(Places.shizuku) } }
            if (Priv.hasSu) SubButton(t("루트로 열기", "Open as root")) { Queue.scope.launch { if (withContext(Dispatchers.IO) { runCatching { Places.root.stat("/data")?.dir }.getOrNull() } == true) openData(Places.root) else Toast.makeText(ctx, t("루트 권한을 받지 못했습니다", "Root access wasn't granted"), Toast.LENGTH_SHORT).show() } }
        }
    }
}
internal fun openData(fs: com.namulabs.zipnow.core.Fs) = Cmd.open(com.namulabs.zipnow.core.VPath(fs, "/storage/emulated/0/Android/data"))

@Composable
internal fun LabRows(onSys: () -> Unit, onMsg: (String) -> Unit) {
    val p = LocalPal.current; val ctx = LocalContext.current
    Labs.all().forEach { lab ->
        OnOff(lab.name, lab.desc + if (lab.system) t("\n시스템 설정을 바꿉니다. 켤 때 경고를 보여 줍니다", "\nChanges a system setting; shows a warning first") else "", Labs.on(lab.id)) { on ->
            if (lab.id == "fastAnim") { if (on) onSys() else { val e = SysAnim.restore(ctx); if (e == null) Labs.set("fastAnim", false) else onMsg(e) } } else Labs.set(lab.id, on)
        }
        HorizontalDivider(color = p.border)
    }
}
@Composable
private fun LabSettings() {
    val ctx = LocalContext.current
    var sysAsk by remember { mutableStateOf(false) }
    var msg by remember { mutableStateOf<String?>(null) }
    Section(t("실험실", "Labs"), Labs.warning()) {
        LabRows({ sysAsk = true }) { msg = it }
        SubButton(t("모두 되돌리기", "Undo all"), icon = Icons.Filled.Restore) {
            val errs = Labs.resetAll(ctx)
            msg = if (errs.isEmpty()) t("모든 실험 기능을 끄고, 바꾼 시스템 값을 원래대로 되돌렸습니다.", "All experiments are off and changed system values are restored.") else errs.joinToString("\n")
        }
    }
    LabDialogs(sysAsk, msg, { sysAsk = false }) { msg = it }
}
@Composable
internal fun LabDialogs(sysAsk: Boolean, msg: String?, closeSys: () -> Unit, say: (String?) -> Unit) {
    val ctx = LocalContext.current
    if (sysAsk) SysAnimDialog(onDismiss = closeSys) { closeSys(); val e = SysAnim.apply(ctx); if (e == null) Labs.set("fastAnim", true) else say(e) }
    if (msg != null) Sheet(onDismiss = { say(null) }) { Body(msg); SheetButtons { MainButton(t("확인", "OK")) { say(null) } } }
}

@Composable
private fun AboutSettings() {
    val ctx = LocalContext.current
    var report by remember { mutableStateOf(false) }
    fun open(url: String) { runCatching { ctx.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) } }
    Section(t("정보", "About")) {
        Body("PackRat ${BuildConfig.VERSION_NAME}" + if (BuildConfig.BETA) t(" 베타", " beta") else "", bold = true)
        Hint(t("압축 · 풀기, 두 창 파일 관리, 공간 정리. ZIP · 7z · tar.gz · tar.xz · tar.bz2 · tar 만들기, RAR(4) 까지 풀기", "Archiver, two-pane file commander and storage cleaner. Creates ZIP · 7z · tar.gz · tar.xz · tar.bz2 · tar, extracts up to RAR (v4)"))
        Hint("NAMU.LABS · MIT License")
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            SubButton(t("버그 리포트", "Bug report"), icon = Icons.Outlined.BugReport) { report = true }
            SubButton(t("이메일", "Email")) { open("mailto:$MAIL?subject=" + Uri.encode("[PackRat Android ${BuildConfig.VERSION_NAME}]")) }
            SubButton("X") { open(X_URL) }
            SubButton(t("후원", "Support")) { open(DONATE) }
            SubButton(t("웹사이트", "Website")) { open(SITE) }
            SubButton("GitHub") { open(GITHUB) }
        }
        Hint(t("오픈 소스: ", "Open source: ") + "Apache Commons Compress · XZ for Java · zip4j · junrar · Shizuku API · AndroidX · rclone · JSch · Commons Net · OkHttp · smbj · Bouncy Castle · FreeDroidWarn (woheller69, Apache License 2.0, text and links)")
        QuietButton(FreeDroidWarn.againText()) { FreeDroidWarn.again(ctx) { warnLook(ctx) } }
        QuietButton(t("클라우드 엔진(rclone)의 라이선스", "Licences of the cloud engine (rclone)")) { runCatching { val f = java.io.File(ctx.cacheDir, "open/engine-licenses.txt"); f.parentFile!!.mkdirs(); ctx.assets.open("engine-licenses.txt").use { i -> f.outputStream().use { i.copyTo(it) } }; View.open(ctx, com.namulabs.zipnow.core.VPath(com.namulabs.zipnow.core.LocalFs, f.path)) } }
    }
    if (report) {
        var what by remember { mutableStateOf("") }
        Sheet(onDismiss = { report = false }) {
            SheetTitle(t("버그 리포트", "Bug report"), Icons.Outlined.BugReport)
            Hint(t("앱 안의 짧은 기록을 파일 이름 · 경로를 가린 채 ZIP 으로 만들어 메일 쓰기 화면에 붙입니다. 보내기 전에 직접 볼 수 있습니다.", "Packs PackRat's short log into a ZIP, with file names and paths masked, and attaches it to an email draft. You can check it before sending."))
            Input(what, { what = it }, hint = t("무엇을 하다가 어떤 문제가 생겼나요?", "What were you doing, and what went wrong?"), single = false, modifier = Modifier.heightIn(min = 96.dp))
            SelectionContainerText(Log.device(ctx))
            SheetButtons { QuietButton(t("취소", "Cancel")) { report = false }; MainButton(t("메일 쓰기", "Write the email")) { report = false; Log.report(ctx, what) } }
        }
    }
}
