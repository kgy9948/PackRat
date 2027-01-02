package com.namulabs.zipnow

import com.namulabs.theme.LocalLook
import com.namulabs.theme.NowLook
import com.namulabs.theme.NowThemes
import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.DocumentsContract
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContract
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import androidx.core.content.IntentCompat
import com.namulabs.zipnow.core.VPath

class MainActivity : ComponentActivity() {
    private val notif = registerForActivityResult(ActivityResultContracts.RequestPermission()) {}
    /** 권한을 받으러 간 동안 기다리는 저장소 (돌아오면 바로 연다) */
    private var pendingVol: String? = null
    private var pickingExtra = false
    private val storagePerm = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { Storage.refresh(this); openPending() }
    private val safPick = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        val u = r.data?.data ?: return@registerForActivityResult
        val extra = pickingExtra; pickingExtra = false
        if (extra) { val p = Places.addExtra(u); pendingVol = null; if (Ui.screen != Scr.SETUP) Cmd.open(p); return@registerForActivityResult }
        val key = Storage.saveSafTree(this, u)
        Storage.refresh(this)
        pendingVol = null
        if (Ui.screen == Scr.SETUP) { Toast.makeText(this, t("허용했습니다", "Allowed"), Toast.LENGTH_SHORT).show(); return@registerForActivityResult }
        val v = Storage.byKey(key)
        if (v == null || !Cmd.openVol(v)) Cmd.open(VPath(Places.saf(u), "/"))
    }

    private fun openPending() {
        val k = pendingVol ?: return
        if (Ui.screen == Scr.SETUP) { if (Storage.allAccess) pendingVol = null; return }   // 처음 설정 중에는 커맨더로 넘어가지 않음
        if (!Storage.allAccess) return
        pendingVol = null
        Storage.byKey(k)?.let { Cmd.openVol(it) }
    }

    /** 모든 파일 접근 (Android 11+) 또는 저장소 권한 (Android 10 이하) 받기 */
    fun askAllAccess(v: Vol?) {
        pendingVol = v?.key
        if (Build.VERSION.SDK_INT >= 30) {
            try { startActivity(Storage.allAccessIntent(this)) }
            catch (e: Exception) { runCatching { startActivity(Intent(android.provider.Settings.ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION)) } }
        } else storagePerm.launch(arrayOf(Manifest.permission.READ_EXTERNAL_STORAGE, Manifest.permission.WRITE_EXTERNAL_STORAGE))
    }

    /** 이 저장소의 폴더 하나만 SAF 로 고르기 */
    fun pickSaf(v: Vol) {
        pendingVol = v.key; pickingExtra = false
        try { safPick.launch(Storage.safIntent(v)) } catch (e: Exception) { runCatching { safPick.launch(Intent(Intent.ACTION_OPEN_DOCUMENT_TREE)) } }
    }
    /** 다른 앱 · 클라우드가 내주는 폴더 더하기. at 을 주면 그 자리에서 시작 (Android 12 까지의 Android/data/<앱>) */
    fun pickExtra(at: String? = null) {
        pickingExtra = true
        val i = Intent(Intent.ACTION_OPEN_DOCUMENT_TREE)
        if (at != null) i.putExtra(DocumentsContract.EXTRA_INITIAL_URI, DocumentsContract.buildDocumentUriUsingTree(DocumentsContract.buildTreeDocumentUri("com.android.externalstorage.documents", "primary:Android/data"), "primary:$at"))
        runCatching { safPick.launch(i) }.onFailure { Toast.makeText(this, t("이 기기에는 폴더 고르기 화면이 없습니다", "This device has no folder picker"), Toast.LENGTH_SHORT).show() }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState); AfterUpdate.korean = { isKo() }; AfterUpdate.seen(this)
        enableEdgeToEdge()
        if (savedInstanceState == null) handle(intent)
        // 처음 실행: 처음 설정 (파일을 열거나 공유로 들어온 때는 다음에)
        if (savedInstanceState == null && !Prefs.setupDone && (intent?.action == null || intent.action == Intent.ACTION_MAIN)) Setup.start()
        setContent {
            NowLook { ZipTheme(palOf(LocalLook.current)) { Root(this) } }
        }
        NowBoot.play(this, savedInstanceState, NowThemes.isDark(this))
        // 'Android 개발자 확인' 안내: 아이콘으로 켰을 때만. 다른 앱에서 연 압축 파일 · 공유, 작업 중, 암호나 결과를 묻는 동안에는 나오지 않음
        FreeDroidWarn.korean = { isKo() }
        FreeDroidWarn.attach(this, savedInstanceState, { warnLook(this) }, ready = {
            Prefs.setupDone && !NowBoot.showing && Ui.screen in setOf(Scr.HOME, Scr.FILES, Scr.CLEAN, Scr.TRASH, Scr.SETTINGS) && !Work.running && !Queue.running && Work.ask == null && Work.result == null && Ui.pwAsk == null && Queue.asking == null && Ui.volAsk == null && !Updater.open
        })
        if (savedInstanceState == null) { Clean.autoEmpty(); if (Prefs.setupDone && Ui.screen != Scr.SETUP) Updater.quiet() }
    }

    override fun onStart() { super.onStart(); com.namulabs.zipnow.net.Trust.visible = true; Storage.watch(this) }
    override fun onStop() { com.namulabs.zipnow.net.Trust.visible = false; Storage.unwatch(this); super.onStop() }
    // 권한 화면에서 돌아왔을 수 있다 · 다른 앱이 파일을 바꿨을 수 있다
    override fun onResume() { super.onResume(); Storage.refresh(this); openPending(); if (Ui.screen == Scr.SETUP) Setup.tick++; Priv.tick++; Cmd.tick++; Updater.resumed(this) }

    override fun onNewIntent(intent: Intent) { FreeDroidWarn.newIntent(this, intent); super.onNewIntent(intent); setIntent(intent); handle(intent) }

    /** 연결 프로그램(VIEW) · 공유(SEND) · 홈 화면 바로 가기로 들어온 것 */
    private fun handle(i: Intent?) {
        when (i?.action) {
            OPEN -> {
                val p = i.getStringExtra("at")?.let { Places.find(it) }
                when {
                    p == null || (p.fs === com.namulabs.zipnow.core.LocalFs && !Storage.hasAllAccess(this)) -> Toast.makeText(this, t("이 바로 가기의 자리를 열 수 없습니다", "This shortcut's place can't be opened"), Toast.LENGTH_LONG).show()
                    i.getBooleanExtra("dir", true) -> Cmd.open(p)
                    else -> Cmd.open(p.parent ?: p, focus = p.name).also { View.open(this, p) }
                }
            }
            Intent.ACTION_VIEW -> i.data?.let { if (!Work.running) openArchive(this, it) }
            Intent.ACTION_SEND -> {
                val u = IntentCompat.getParcelableExtra(i, Intent.EXTRA_STREAM, Uri::class.java)
                if (u != null) Ui.newCompress(listOf(pickOf(this, u, false)))
                else Toast.makeText(this, t("압축할 파일이 없습니다", "No files to compress"), Toast.LENGTH_SHORT).show()
            }
            Intent.ACTION_SEND_MULTIPLE -> {
                val l = IntentCompat.getParcelableArrayListExtra(i, Intent.EXTRA_STREAM, Uri::class.java).orEmpty()
                if (l.isNotEmpty()) Ui.newCompress(l.map { pickOf(this, it, false) })
            }
        }
    }

    /** 진행 알림을 위해 한 번만 알림 권한을 묻는다 (거절해도 작업은 됨) */
    fun askNotif() {
        if (Build.VERSION.SDK_INT < 33) return
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED) return
        val sp = getSharedPreferences("zipnow", MODE_PRIVATE)
        if (sp.getBoolean("askedNotif", false)) return
        sp.edit().putBoolean("askedNotif", true).apply()
        notif.launch(Manifest.permission.POST_NOTIFICATIONS)
    }
    companion object { const val OPEN = "com.namulabs.zipnow.OPEN" }
}

/** 안내 창의 색을 지금 테마로 */
internal fun warnLook(c: Context): FreeDroidWarn.Look { val p = palOf(NowThemes.lookNow(c)); return FreeDroidWarn.Look(p.surface.toArgb(), p.text.toArgb(), p.sub.toArgb(), p.border.toArgb(), p.accent.toArgb(), p.radius.toFloat()) }

/** CreateDocument 인데 MIME 을 그때그때 정하는 것 */
internal class CreateDoc : ActivityResultContract<Pair<String, String>, Uri?>() {
    override fun createIntent(context: Context, input: Pair<String, String>) = Intent(Intent.ACTION_CREATE_DOCUMENT)
        .addCategory(Intent.CATEGORY_OPENABLE).setType(input.second).putExtra(Intent.EXTRA_TITLE, input.first)
    override fun parseResult(resultCode: Int, intent: Intent?): Uri? = intent?.data
}

/* ───────────── 큰 메뉴: 좁으면 아래 줄, 넓으면 왼쪽 세로 줄 ───────────── */

private class Dest1(val scr: Scr, val label: String, val icon: ImageVector)
private fun dests() = listOf(Dest1(Scr.HOME, t("압축", "Archive"), Icons.Outlined.FolderZip), Dest1(Scr.FILES, t("파일", "Files"), Icons.Outlined.VerticalSplit), Dest1(Scr.CLEAN, t("공간 정리", "Clean up"), Icons.Outlined.CleaningServices),
    Dest1(Scr.TRASH, t("휴지통", "Bin"), Icons.Outlined.DeleteOutline), Dest1(Scr.SETTINGS, t("설정", "Settings"), Icons.Outlined.Settings))

@Composable
private fun NavItem(d: Dest1, on: Boolean, side: Boolean, modifier: Modifier) {
    val p = LocalPal.current
    val tab = if (side) RoundedCornerShape(topStart = 10.dp, bottomStart = 10.dp) else RoundedCornerShape(bottomStart = 10.dp, bottomEnd = 10.dp)
    Column(modifier.then(if (p.paper) Modifier.clip(tab).background(if (on) p.accent else Color.Transparent) else Modifier.clip(RoundedCornerShape(12.dp)))
        .selectable(on, role = Role.Tab) { if (!on) { Ui.home(); if (d.scr == Scr.CLEAN) Clean.cat = null; Ui.go(d.scr) } }.heightIn(min = 56.dp).padding(horizontal = 2.dp, vertical = 6.dp),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
        val tint = if (on) (if (p.paper) p.onAccent else p.accent) else p.sub
        Icon(d.icon, null, Modifier.size(24.dp), tint = tint)
        Text(d.label, fontSize = 11.sp, lineHeight = 14.sp, color = if (on && !p.paper) p.text else tint, fontWeight = if (on) FontWeight.SemiBold else null, textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun Shell(content: @Composable () -> Unit) {
    val p = LocalPal.current; val w = wide(); val s = Ui.screen; val ds = dests()
    val main = ds.any { it.scr == s }
    val rail = w == Wide.EXPANDED && s != Scr.VIEW && s != Scr.SETUP || w == Wide.MEDIUM && main && s != Scr.FILES
    val bar = w == Wide.COMPACT && main && !(s == Scr.FILES && Cmd.pane.sel.isNotEmpty()) && !(s == Scr.CLEAN && Clean.cat != null) && !WindowInsets.isImeVisible
    Row(Modifier.fillMaxSize()) {
        if (rail) {
            Column(Modifier.width(76.dp).fillMaxHeight().verticalScroll(rememberScrollState()).padding(start = 4.dp, end = if (p.paper) 0.dp else 4.dp, top = 12.dp, bottom = 12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { ds.forEach { NavItem(it, it.scr == (if (main) s else Ui.stack.lastOrNull { x -> ds.any { d -> d.scr == x } }), true, Modifier.fillMaxWidth()) } }
            VerticalDivider(color = p.border)
        }
        Column(Modifier.weight(1f)) {
            Box(Modifier.weight(1f)) { content() }
            if (bar) { HorizontalDivider(color = p.border); Row(Modifier.fillMaxWidth().background(if (p.paper) p.window else p.surface).padding(start = 4.dp, end = 4.dp, bottom = 4.dp), horizontalArrangement = Arrangement.spacedBy(4.dp)) { ds.forEach { NavItem(it, it.scr == s, false, Modifier.weight(1f)) } } }
        }
    }
}

@Composable
private fun Root(act: MainActivity) {
    val full = Ui.screen == Scr.VIEW && View.immersive
    Box(Modifier.fillMaxSize().then(if (full) Modifier else Modifier.safeDrawingPadding())) {
        Shell {
            when (Ui.screen) {
                Scr.HOME -> Home(act)
                Scr.COMPRESS -> CompressScreen(act)
                Scr.ARCHIVE -> { val a = Ui.archive; if (a != null) ArchiveScreen(act, a) else LaunchedEffect(Unit) { Ui.home() } }
                Scr.SETTINGS -> SettingsScreen(act)
                Scr.FILES -> CommanderScreen(act)
                Scr.SETUP -> SetupScreen(act)
                Scr.SEARCH -> SearchScreen()
                Scr.SYNC -> SyncScreen()
                Scr.RENAME -> RenameScreen()
                Scr.VIEW -> ViewScreen(act)
                Scr.CLEAN -> CleanScreen(act)
                Scr.TRASH -> TrashScreen()
                Scr.CHECK -> CheckScreen(act)
            }
        }
    }
    // 실험실: 작업 중 화면 켜 두기
    val keep = (Work.running || Queue.running) && Labs.on("keepScreen")
    DisposableEffect(keep) {
        if (keep) act.window.addFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        onDispose { act.window.clearFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) }
    }
    // USB · SD 연결 / 분리
    val ctx = LocalContext.current
    LaunchedEffect(Prefs.lang) { Storage.refresh(ctx) }   // 저장소 이름도 그 언어로
    LaunchedEffect(Storage.event?.id) {
        val e = Storage.event ?: return@LaunchedEffect
        Storage.event = null
        if (e.added) {
            Toast.makeText(ctx, t("연결됨: ", "Connected: ") + e.name, Toast.LENGTH_SHORT).show()
            val v = e.vol
            if (v != null && Labs.on("usbOpen") && v.kind != VolKind.INTERNAL && !Work.running && Ui.screen != Scr.COMPRESS) Cmd.openVol(v)
        } else {
            Toast.makeText(ctx, t("분리됨: ", "Removed: ") + e.name, Toast.LENGTH_SHORT).show()
            // 보고 있던 저장소가 빠졌으면 다른 저장소로
            val home = Storage.vols.firstNotNullOfOrNull { Places.ofVol(it) }
            Cmd.panes.forEach { pn -> pn.at?.let { a -> if (Places.vol(a) == null && a.fs === com.namulabs.zipnow.core.LocalFs && a.path.startsWith("/storage/") && home != null) pn.go(home) } }
        }
    }
    Ui.volAsk?.let { VolAccessDialog(act, it) }
    // 겹쳐 뜨는 창들
    if (Work.running) ProgressDialog()
    Work.ask?.let { ClashDialog(it) }
    Work.result?.let { r ->
        val retry = r.retry
        if (retry != null) PasswordDialog(r.wrongPassword, onCancel = { Work.result = null }) { pw -> Work.result = null; retry(pw) }
        else ResultDialog(r)
    }
    StashUi.Sheets(act); BenchUi.Sheets(act); Checks.Sheets(act)
    Ui.pwAsk?.let { a -> PasswordDialog(a.wrong, onCancel = { Ui.pwAsk = null }) { pw -> Ui.pwAsk = null; a.onOk(pw) } }
    Queue.asking?.let { ConflictDialog(it) }
    com.namulabs.zipnow.net.NetSheets(act)
    if (Ui.screen != Scr.SETUP) BrokenJobsDialog()
    UpdateDialog()
}
