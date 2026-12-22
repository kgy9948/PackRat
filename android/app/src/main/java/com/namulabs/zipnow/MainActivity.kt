package com.namulabs.zipnow

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContract
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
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
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.core.content.ContextCompat
import androidx.core.content.IntentCompat
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.text.DateFormat
import java.util.Date

/** Now 앱 공통 '심플 라이트 · 심플 다크' (포인트 색만 ZipNow 분홍) */
class Pal(val dark: Boolean, val window: Color, val surface: Color, val border: Color, val text: Color, val sub: Color, val accent: Color, val good: Color, val warn: Color, val bad: Color)
private fun c(rgb: Long) = Color(0xFF000000 or rgb)
private val Light = Pal(false, c(0xF5F6FA), c(0xFFFFFF), c(0xE3E5EC), c(0x15171C), c(0x6A6F7E), c(0xE83E74), c(0x2EA043), c(0xD68C00), c(0xD93025))
private val Dark = Pal(true, c(0x111215), c(0x1B1C21), c(0x2E3038), c(0xECECF1), c(0x9A9CAA), c(0xF2628F), c(0x46D17E), c(0xFFC14D), c(0xFF6B6B))
internal val LocalPal = staticCompositionLocalOf { Dark }
internal val Shape = RoundedCornerShape(16.dp)
internal val Btn = RoundedCornerShape(11.dp)

class MainActivity : ComponentActivity() {
    private val notif = registerForActivityResult(ActivityResultContracts.RequestPermission()) {}
    /** 권한을 받으러 간 동안 기다리는 저장소 (돌아오면 바로 연다) */
    private var pendingVol: String? = null
    private val storagePerm = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        Storage.refresh(this); openPending()
    }
    private val safPick = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        val u = r.data?.data ?: return@registerForActivityResult
        val key = Storage.saveSafTree(this, u)
        Storage.refresh(this)
        if (Ui.screen == Scr.SETUP) { pendingVol = null; Toast.makeText(this, t("허용했습니다", "Allowed"), Toast.LENGTH_SHORT).show(); return@registerForActivityResult }
        val v = Storage.byKey(key)
        if (v == null || !Browser.openVol(this, v))
            Browser.open(Place(key, displayName(this, android.provider.DocumentsContract.buildDocumentUriUsingTree(u, android.provider.DocumentsContract.getTreeDocumentId(u))).first,
                tree = u, docId = android.provider.DocumentsContract.getTreeDocumentId(u)))
        pendingVol = null
    }

    private fun openPending() {
        val k = pendingVol ?: return
        if (Ui.screen == Scr.SETUP) { if (Storage.allAccess) pendingVol = null; return }   // 처음 설정 중에는 탐색기로 넘어가지 않음
        if (!Storage.allAccess) return
        pendingVol = null
        Storage.byKey(k)?.let { Browser.openVol(this, it) }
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
        pendingVol = v.key
        try { safPick.launch(Storage.safIntent(v)) } catch (e: Exception) { runCatching { safPick.launch(Intent(Intent.ACTION_OPEN_DOCUMENT_TREE)) } }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        if (savedInstanceState == null) handle(intent)
        // 처음 실행: 처음 설정 (파일을 열거나 공유로 들어온 때는 다음에)
        if (savedInstanceState == null && !Prefs.setupDone && (intent?.action == null || intent.action == Intent.ACTION_MAIN)) Setup.start(Scr.HOME)
        setContent {
            val dark = when (Prefs.theme) { "dark" -> true; "light" -> false; else -> isSystemInDarkTheme() }
            DisposableEffect(dark) {
                enableEdgeToEdge(statusBarStyle = SystemBarStyle.auto(android.graphics.Color.TRANSPARENT, android.graphics.Color.TRANSPARENT) { dark },
                    navigationBarStyle = SystemBarStyle.auto(0xE6FFFFFF.toInt(), 0x801B1B1B.toInt()) { dark })
                onDispose {}
            }
            val p = if (dark) Dark else Light
            CompositionLocalProvider(LocalPal provides p) {
                val scheme = if (dark) darkColorScheme(primary = p.accent, onPrimary = Color.White, background = p.window, surface = p.window, onSurface = p.text, outline = p.border, surfaceContainerHigh = p.surface, secondaryContainer = p.accent.copy(alpha = 0.18f), onSecondaryContainer = p.text)
                             else lightColorScheme(primary = p.accent, onPrimary = Color.White, background = p.window, surface = p.window, onSurface = p.text, outline = p.border, surfaceContainerHigh = p.surface, secondaryContainer = p.accent.copy(alpha = 0.14f), onSecondaryContainer = p.text)
                MaterialTheme(colorScheme = scheme) { Surface(Modifier.fillMaxSize(), color = p.window) { Root(this) } }
            }
        }
        NowBoot.play(this, savedInstanceState, when (Prefs.theme) { "dark" -> true; "light" -> false; else -> NowBoot.systemDark(this) })
    }

    override fun onStart() { super.onStart(); Storage.watch(this) }
    override fun onStop() { Storage.unwatch(this); super.onStop() }
    // 권한 화면에서 돌아왔을 수 있다
    override fun onResume() { super.onResume(); Storage.refresh(this); openPending(); if (Ui.screen == Scr.SETUP) Setup.tick++ }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handle(intent)
    }

    /** 연결 프로그램(VIEW) · 공유(SEND) 로 들어온 파일 */
    private fun handle(i: Intent?) {
        when (i?.action) {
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
}

/** CreateDocument 인데 MIME 을 그때그때 정하는 것 */
private class CreateDoc : ActivityResultContract<Pair<String, String>, Uri?>() {
    override fun createIntent(context: Context, input: Pair<String, String>) = Intent(Intent.ACTION_CREATE_DOCUMENT)
        .addCategory(Intent.CATEGORY_OPENABLE).setType(input.second).putExtra(Intent.EXTRA_TITLE, input.first)
    override fun parseResult(resultCode: Int, intent: Intent?): Uri? = intent?.data
}

@Composable
private fun Root(act: MainActivity) {
    Box(Modifier.fillMaxSize().systemBarsPadding().imePadding()) {
        when (Ui.screen) {
            Scr.HOME -> Home(act)
            Scr.COMPRESS -> CompressScreen(act)
            Scr.ARCHIVE -> { val a = Ui.archive; if (a != null) ArchiveScreen(act, a) else LaunchedEffect(Unit) { Ui.screen = Scr.HOME } }
            Scr.SETTINGS -> SettingsScreen(act)
            Scr.FILES -> FilesScreen(act)
            Scr.SETUP -> SetupScreen(act)
        }
    }
    // 실험실: 작업 중 화면 켜 두기
    val keep = Work.running && Labs.on("keepScreen")
    DisposableEffect(keep) {
        if (keep) act.window.addFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        onDispose { act.window.clearFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) }
    }
    // USB · SD 연결 / 분리
    val ctx = LocalContext.current
    LaunchedEffect(Storage.event?.id) {
        val e = Storage.event ?: return@LaunchedEffect
        Storage.event = null
        if (e.added) {
            Toast.makeText(ctx, t("연결됨: ", "Connected: ") + e.name, Toast.LENGTH_SHORT).show()
            val v = e.vol
            if (v != null && Labs.on("usbOpen") && v.kind != VolKind.INTERNAL && !Work.running && Ui.screen != Scr.COMPRESS) Browser.openVol(ctx, v)
        } else {
            Toast.makeText(ctx, t("분리됨: ", "Removed: ") + e.name, Toast.LENGTH_SHORT).show()
            // 보고 있던 저장소가 빠졌으면 처음 화면으로
            if (Ui.screen == Scr.FILES && Browser.place?.volKey != null && Storage.byKey(Browser.place?.volKey) == null) { Browser.stack.clear(); Ui.screen = Scr.HOME }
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
    Ui.pwAsk?.let { a -> PasswordDialog(a.wrong, onCancel = { Ui.pwAsk = null }) { pw -> Ui.pwAsk = null; a.onOk(pw) } }
}

/* ───────────── 공통 조각 ───────────── */

@Composable
internal fun Card(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    val p = LocalPal.current
    Surface(modifier.fillMaxWidth(), shape = Shape, color = p.surface, border = if (p.dark) null else BorderStroke(1.dp, p.border)) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { content() }
    }
}

@Composable
internal fun TopBar(title: String, sub: String? = null, onBack: (() -> Unit)?, actions: @Composable RowScope.() -> Unit = {}) {
    val p = LocalPal.current
    Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        if (onBack != null) IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, t("뒤로", "Back"), tint = p.text) }
        else Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(title, fontSize = if (onBack == null) 26.sp else 19.sp, fontWeight = FontWeight.Bold, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (sub != null) Text(sub, fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        actions()
    }
}

@Composable
internal fun SectionTitle(s: String) = Text(s, fontWeight = FontWeight.Bold, fontSize = 15.sp, color = LocalPal.current.text)

@Composable
internal fun Chips(options: List<Pair<String, String>>, selected: String, onSelect: (String) -> Unit) {
    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        options.forEach { (k, l) -> FilterChip(selected == k, { onSelect(k) }, label = { Text(l) }) }
    }
}

private fun fileIcon(name: String): ImageVector = when (name.substringAfterLast('.', "").lowercase()) {
    "jpg", "jpeg", "png", "gif", "webp", "heic", "heif", "bmp", "avif", "svg" -> Icons.Outlined.Image
    "mp4", "mkv", "mov", "avi", "webm", "m4v", "3gp" -> Icons.Outlined.Movie
    "mp3", "m4a", "aac", "ogg", "opus", "flac", "wav" -> Icons.Outlined.MusicNote
    "zip", "7z", "rar", "gz", "tgz", "xz", "bz2", "tar", "zst" -> Icons.Outlined.FolderZip
    "apk", "aab", "xapk" -> Icons.Outlined.Android
    "pdf" -> Icons.Outlined.PictureAsPdf
    else -> Icons.Outlined.Description
}

/* ───────────── 홈 ───────────── */

@Composable
private fun Home(act: MainActivity) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    val open = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { u -> if (u != null) { act.askNotif(); openArchive(ctx, u) } }
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(start = 16.dp, end = 16.dp, bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        item {
            TopBar("ZipNow", t("가볍고 빠른 압축 · 풀기", "A light, fast archiver"), null) {
                IconButton(onClick = { Ui.screen = Scr.SETTINGS }) { Icon(Icons.Filled.Settings, t("설정", "Settings"), tint = p.sub) }
            }
        }
        item {
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                BigAction(Modifier.weight(1f), Icons.Outlined.FolderZip, t("압축하기", "Compress"), t("파일 · 폴더를 골라서", "Pick files or a folder")) { Ui.newCompress(emptyList()) }
                BigAction(Modifier.weight(1f), Icons.Outlined.Unarchive, t("열기 · 풀기", "Open · Extract"), "ZIP · 7z · RAR · tar") { open.launch(arrayOf("*/*")) }
            }
        }
        item { StorageSection() }
        item {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(t("최근 압축 파일", "Recent archives"), fontWeight = FontWeight.Bold, color = p.text, modifier = Modifier.weight(1f))
                if (Prefs.recents.isNotEmpty()) TextButton(onClick = { Prefs.clearRecents() }) { Text(t("모두 지우기", "Clear")) }
            }
        }
        if (Prefs.recents.isEmpty()) item {
            Text(t("아직 없습니다. 연 압축 파일과 만든 압축 파일이 여기에 나옵니다.\n다른 앱에서 '공유 › ZipNow' 로 보내면 바로 압축할 수 있어요.",
                   "Nothing yet. Archives you open or create show up here.\nShare files to ZipNow from any app to compress them."), fontSize = 13.sp, color = p.sub)
        }
        items(Prefs.recents.toList(), key = { it.uri.toString() }) { r ->
            Card(Modifier.clickable { act.askNotif(); openArchive(ctx, r.uri) }) {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    Icon(if (r.created) Icons.Outlined.FolderZip else Icons.Outlined.Unarchive, null, tint = p.accent, modifier = Modifier.size(28.dp))
                    Column(Modifier.weight(1f)) {
                        Text(r.name, color = p.text, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Text((if (r.created) t("만듦 · ", "Created · ") else t("열어 봄 · ", "Opened · ")) + DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT).format(Date(r.time)), fontSize = 12.sp, color = p.sub)
                    }
                    IconButton(onClick = { Prefs.removeRecent(r) }) { Icon(Icons.Filled.Close, t("목록에서 빼기", "Remove from list"), tint = p.sub) }
                }
            }
        }
    }
}

@Composable
private fun BigAction(modifier: Modifier, icon: ImageVector, title: String, sub: String, onClick: () -> Unit) {
    val p = LocalPal.current
    Surface(modifier.height(132.dp).clip(Shape).clickable(onClick = onClick), shape = Shape, color = p.surface, border = if (p.dark) null else BorderStroke(1.dp, p.border)) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.SpaceBetween) {
            Box(Modifier.size(44.dp).clip(RoundedCornerShape(12.dp)).background(p.accent), contentAlignment = Alignment.Center) {
                Icon(icon, null, tint = Color.White, modifier = Modifier.size(26.dp))
            }
            Column {
                Text(title, fontWeight = FontWeight.Bold, fontSize = 17.sp, color = p.text)
                Text(sub, fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

/* ───────────── 저장소 · 파일 탐색기 ───────────── */

internal fun volIcon(k: VolKind) = when (k) { VolKind.INTERNAL -> Icons.Outlined.PhoneAndroid; VolKind.SD -> Icons.Outlined.SdCard; VolKind.USB -> Icons.Outlined.Usb }

@Composable
private fun StorageSection() {
    val p = LocalPal.current
    val ctx = LocalContext.current
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(t("저장소 · 파일", "Storage · Files"), fontWeight = FontWeight.Bold, color = p.text)
        Storage.vols.forEach { v ->
            Card(Modifier.clip(Shape).clickable { if (!Browser.openVol(ctx, v)) Ui.volAsk = v }) {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    Icon(volIcon(v.kind), null, tint = p.accent, modifier = Modifier.size(28.dp))
                    Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(v.name + if (v.readOnly) t(" (읽기 전용)", " (read-only)") else "", color = p.text, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        if (v.total > 0) {
                            LinearProgressIndicator(progress = { (1f - v.free.toFloat() / v.total).coerceIn(0f, 1f) }, Modifier.fillMaxWidth().height(5.dp).clip(RoundedCornerShape(3.dp)),
                                color = if (v.free < v.total / 10) p.warn else p.accent, trackColor = p.border, drawStopIndicator = {})
                            Text(Browser.volLabel(v), fontSize = 12.sp, color = p.sub)
                        }
                    }
                    Icon(Icons.Filled.ChevronRight, null, tint = p.sub)
                }
            }
        }
        if (Storage.vols.none { it.kind != VolKind.INTERNAL })
            Text(t("SD 카드나 USB 저장소(OTG)를 연결하면 여기에 나옵니다.", "SD cards and USB drives (OTG) show up here when connected."), fontSize = 12.sp, color = p.sub)
        if (!Storage.allAccess)
            Text(t("저장소를 누르면 접근 방법을 고를 수 있습니다 (모든 파일 접근 · 폴더 하나만).", "Tap a storage to choose how ZipNow may access it (All files · one folder)."), fontSize = 12.sp, color = p.sub)
    }
}

/** 접근 권한이 없는 저장소: 모든 파일 접근(권장) 또는 SAF 로 폴더 하나 */
@Composable
private fun VolAccessDialog(act: MainActivity, v: Vol) {
    val p = LocalPal.current
    Sheet(onDismiss = { Ui.volAsk = null }) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(volIcon(v.kind), null, tint = p.accent); Spacer(Modifier.width(8.dp))
            Text(v.name, fontWeight = FontWeight.Bold, fontSize = 17.sp, color = p.text)
        }
        Text(t("폴더를 둘러보고 그 자리에서 압축 · 풀기를 하려면 저장소에 접근할 권한이 필요합니다. ZipNow 는 파일을 어디로도 보내지 않습니다.",
               "To browse folders and compress or extract in place, ZipNow needs access to this storage. ZipNow never sends your files anywhere."), fontSize = 13.sp, color = p.sub)
        Button(onClick = { Ui.volAsk = null; act.askAllAccess(v) }, shape = Btn, modifier = Modifier.fillMaxWidth()) {
            Text(if (Build.VERSION.SDK_INT >= 30) t("모든 파일 접근 허용 (권장)", "Allow All files access (recommended)") else t("저장소 권한 허용", "Allow storage access"))
        }
        if (Build.VERSION.SDK_INT >= 30)
            Text(t("설정 화면에서 ZipNow 를 켜고 돌아오세요. 내부 저장소 · SD 카드 · USB 를 모두 볼 수 있습니다.",
                   "Turn ZipNow on in the screen that opens, then come back. Internal storage, SD cards and USB drives all become browsable."), fontSize = 12.sp, color = p.sub)
        OutlinedButton(onClick = { Ui.volAsk = null; act.pickSaf(v) }, shape = Btn, modifier = Modifier.fillMaxWidth()) {
            Text(t("이 저장소에서 폴더 하나만 허용", "Allow just one folder on this storage"))
        }
        Text(t("시스템 폴더 고르기 화면에서 폴더를 고르면 그 폴더 안만 봅니다 (USB · SD 카드는 맨 위 폴더도 고를 수 있음).",
               "Pick a folder in the system picker and ZipNow sees only inside it (USB drives and SD cards also allow the top folder)."), fontSize = 12.sp, color = p.sub)
        TextButton(onClick = { Ui.volAsk = null }, modifier = Modifier.align(Alignment.End)) { Text(t("취소", "Cancel")) }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun FilesScreen(act: MainActivity) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    val place = Browser.place
    if (place == null) { LaunchedEffect(Unit) { Ui.screen = Scr.HOME }; return }
    val sel = Browser.selected
    BackHandler { if (sel.isNotEmpty()) sel.clear() else if (!Browser.pop()) Ui.screen = Scr.HOME }
    var items by remember(place) { mutableStateOf<List<FItem>?>(null) }
    LaunchedEffect(place, Browser.sort, Browser.hidden, Browser.tick, Work.running) {
        if (Work.running) return@LaunchedEffect
        items = withContext(Dispatchers.IO) { runCatching { Browser.list(ctx, place) }.getOrDefault(emptyList()) }
    }
    // 실험실: 폴더 크기
    val sizes = remember(place, Browser.tick) { mutableStateMapOf<String, Long>() }
    val showSizes = Labs.on("folderSize") && place.file != null
    if (showSizes) LaunchedEffect(items) {
        items.orEmpty().filter { it.dir && it.file != null && it.key !in sizes }.forEach { f ->
            sizes[f.key] = withContext(Dispatchers.IO) { Browser.folderSize(f.file!!, System.currentTimeMillis() + 3000) }
        }
    }
    val vol = Storage.byKey(place.volKey)
    var menu by remember { mutableStateOf(false) }
    // 파일 탐색기 대화 상자: 이름 바꾸기 · 새 폴더 · 지우기 확인 · 형식 고르기
    var renaming by remember { mutableStateOf<FItem?>(null) }
    var newFolder by remember { mutableStateOf(false) }
    var deleting by remember { mutableStateOf<List<FItem>?>(null) }
    var converting by remember { mutableStateOf<FItem?>(null) }
    var filter by remember(place) { mutableStateOf("") }
    Column(Modifier.fillMaxSize()) {
        TopBar(place.title, vol?.let { v -> v.name + Browser.volLabel(v).let { if (it.isNotEmpty()) " · $it" else "" } }, { if (!Browser.pop()) Ui.screen = Scr.HOME }) {
            Box {
                IconButton(onClick = { menu = true }) { Icon(Icons.Filled.MoreVert, t("보기", "View"), tint = p.sub) }
                DropdownMenu(menu, { menu = false }) {
                    listOf(Sort.NAME to t("이름순", "By name"), Sort.DATE to t("최근 바뀐 순", "Newest first"), Sort.SIZE to t("큰 것부터", "Largest first")).forEach { (k, l) ->
                        DropdownMenuItem(text = { Text(l) }, onClick = { Prefs.saveSort(k); menu = false },
                            leadingIcon = { Icon(if (Browser.sort == k) Icons.Filled.RadioButtonChecked else Icons.Filled.RadioButtonUnchecked, null) })
                    }
                    HorizontalDivider()
                    DropdownMenuItem(text = { Text(t("숨김 파일 보기", "Show hidden files")) }, onClick = { Prefs.saveHidden(!Browser.hidden); menu = false },
                        leadingIcon = { Icon(if (Browser.hidden) Icons.Filled.CheckBox else Icons.Filled.CheckBoxOutlineBlank, null) })
                    DropdownMenuItem(text = { Text(t("새로 고침", "Refresh")) }, onClick = { Browser.tick++; Storage.refresh(ctx); menu = false },
                        leadingIcon = { Icon(Icons.Filled.Refresh, null) })
                    HorizontalDivider()
                    DropdownMenuItem(text = { Text(t("새 폴더", "New folder")) }, onClick = { menu = false; newFolder = true },
                        leadingIcon = { Icon(Icons.Filled.CreateNewFolder, null) })
                }
            }
        }
        // 경로 줄
        Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            Browser.stack.toList().forEachIndexed { i, pl ->
                if (i > 0) Icon(Icons.Filled.ChevronRight, null, tint = p.sub, modifier = Modifier.size(18.dp))
                AssistChip(onClick = { while (Browser.stack.size > i + 1) Browser.stack.removeAt(Browser.stack.size - 1); sel.clear() },
                    label = { Text(pl.title, maxLines = 1) },
                    leadingIcon = if (i == 0) ({ Icon(vol?.let { volIcon(it.kind) } ?: Icons.Filled.Folder, null, Modifier.size(16.dp)) }) else null)
            }
        }
        // 이 폴더에서 이름으로 찾기
        OutlinedTextField(filter, { filter = it }, Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 4.dp), singleLine = true, shape = Btn,
            placeholder = { Text(t("이 폴더에서 찾기", "Filter this folder")) }, leadingIcon = { Icon(Icons.Filled.Search, null) },
            trailingIcon = { if (filter.isNotEmpty()) IconButton(onClick = { filter = "" }) { Icon(Icons.Filled.Close, null) } })
        val list = items?.let { l -> if (filter.isBlank()) l else l.filter { it.name.contains(filter.trim(), true) } }
        if (list == null) Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) { CircularProgressIndicator() }
        else LazyColumn(Modifier.weight(1f), contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp)) {
            if (list.isEmpty()) item { Text(t("비어 있습니다", "Empty"), color = p.sub, modifier = Modifier.padding(16.dp)) }
            items(list, key = { it.key }) { f ->
                val checked = f.key in sel
                Row(Modifier.fillMaxWidth().clip(Btn).background(if (checked) p.accent.copy(alpha = 0.12f) else Color.Transparent)
                    .combinedClickable(
                        onClick = {
                            when {
                                sel.isNotEmpty() -> if (checked) sel.remove(f.key) else sel.add(f.key)
                                f.dir -> Browser.push(place.child(f))
                                f.isArchive -> { act.askNotif(); openArchive(ctx, f.uri, here = place) }
                                else -> Browser.openWith(ctx, f)
                            }
                        },
                        onLongClick = { if (checked) sel.remove(f.key) else sel.add(f.key) })
                    .padding(start = 8.dp, end = 12.dp, top = 8.dp, bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                    if (sel.isNotEmpty()) Checkbox(checked, { if (it) sel.add(f.key) else sel.remove(f.key) }, Modifier.size(36.dp))
                    Icon(if (f.dir) Icons.Filled.Folder else fileIcon(f.name), null, tint = if (f.dir || f.isArchive) p.accent else p.sub, modifier = Modifier.size(26.dp))
                    Spacer(Modifier.width(14.dp))
                    Column(Modifier.weight(1f)) {
                        Text(f.name, color = p.text, maxLines = 2, overflow = TextOverflow.Ellipsis, fontSize = 15.sp)
                        val date = if (f.time > 0) DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT).format(Date(f.time)) else ""
                        val size = if (!f.dir) sizeText(f.size) else if (showSizes) sizes[f.key]?.let { if (it < 0) t("크기: 너무 큼", "size: too big") else sizeText(it) } ?: "…" else ""
                        Text(listOf(size, date).filter { it.isNotEmpty() }.joinToString(" · "), fontSize = 12.sp, color = p.sub)
                    }
                    if (f.dir && sel.isEmpty()) Icon(Icons.Filled.ChevronRight, null, tint = p.sub)
                }
            }
        }
        Surface(color = p.surface, border = if (p.dark) null else BorderStroke(1.dp, p.border), shape = RoundedCornerShape(topStart = 18.dp, topEnd = 18.dp)) {
            Column(Modifier.fillMaxWidth().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                val chosen = list.orEmpty().filter { it.key in sel }
                if (chosen.isNotEmpty()) {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        Button(onClick = { Ui.newCompress(chosen.map { Pick(it.uri, it.name, it.dir, it.size) }, place) }, enabled = !Work.running, shape = Btn, modifier = Modifier.weight(1f).height(48.dp)) {
                            Icon(Icons.Outlined.FolderZip, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("압축 (${chosen.size})", "Compress (${chosen.size})"), maxLines = 1)
                        }
                        if (chosen.all { !it.dir && it.isArchive }) OutlinedButton(onClick = { act.askNotif(); startExtractHere(ctx, chosen.map { it.uri }, place); sel.clear() },
                            enabled = !Work.running, shape = Btn, modifier = Modifier.weight(1f).height(48.dp)) {
                            Icon(Icons.Outlined.Unarchive, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("여기에 풀기", "Extract here"), maxLines = 1)
                        }
                    }
                    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        AssistChip(onClick = { FileOps.clip = Clip(chosen, place, false); sel.clear() }, label = { Text(t("복사", "Copy")) }, leadingIcon = { Icon(Icons.Filled.ContentCopy, null, Modifier.size(16.dp)) })
                        AssistChip(onClick = { FileOps.clip = Clip(chosen, place, true); sel.clear() }, label = { Text(t("이동", "Move")) }, leadingIcon = { Icon(Icons.Filled.DriveFileMove, null, Modifier.size(16.dp)) })
                        if (chosen.size == 1) AssistChip(onClick = { renaming = chosen[0] }, label = { Text(t("이름 바꾸기", "Rename")) }, leadingIcon = { Icon(Icons.Filled.Edit, null, Modifier.size(16.dp)) })
                        if (chosen.size == 1 && chosen[0].isArchive) AssistChip(onClick = { converting = chosen[0] }, label = { Text(t("형식 바꾸기", "Convert")) }, leadingIcon = { Icon(Icons.Filled.SwapHoriz, null, Modifier.size(16.dp)) })
                        if (chosen.any { !it.dir }) AssistChip(onClick = { FileOps.share(ctx, chosen) }, label = { Text(t("공유", "Share")) }, leadingIcon = { Icon(Icons.Filled.Share, null, Modifier.size(16.dp)) })
                        AssistChip(onClick = { deleting = chosen }, label = { Text(t("삭제", "Delete"), color = Color(0xFFE5484D)) }, leadingIcon = { Icon(Icons.Filled.Delete, null, Modifier.size(16.dp), tint = Color(0xFFE5484D)) })
                    }
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(t("${chosen.size}개 고름", "${chosen.size} selected"), fontSize = 12.sp, color = p.sub, modifier = Modifier.weight(1f))
                        TextButton(onClick = { sel.clear(); sel.addAll(list.orEmpty().map { it.key }) }) { Text(t("모두", "All")) }
                        TextButton(onClick = { sel.clear() }) { Text(t("선택 해제", "Clear")) }
                    }
                } else if (FileOps.clip != null) {
                    val c = FileOps.clip!!
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                        Button(onClick = { act.askNotif(); FileOps.paste(ctx, place) }, enabled = !Work.running, shape = Btn, modifier = Modifier.weight(1f).height(48.dp)) {
                            Icon(Icons.Filled.ContentPaste, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp))
                            Text(if (c.move) t("여기로 옮기기 (${c.items.size})", "Move here (${c.items.size})") else t("여기에 붙여넣기 (${c.items.size})", "Paste here (${c.items.size})"), maxLines = 1)
                        }
                        TextButton(onClick = { FileOps.clip = null }) { Text(t("취소", "Cancel")) }
                    }
                } else Text(t("길게 눌러 여러 개 고르기 → 압축 · 풀기 · 복사 · 이동 · 이름 바꾸기 · 형식 바꾸기 · 공유 · 삭제. 압축 파일을 누르면 열어 봅니다.",
                              "Long-press to select → compress, extract, copy, move, rename, convert, share or delete. Tap an archive to open it."), fontSize = 12.sp, color = p.sub)
            }
        }
    }
    renaming?.let { f -> NameDialog(t("이름 바꾸기", "Rename"), f.name, t("바꾸기", "Rename"), { n -> FileOps.rename(ctx, place, f, n).also { if (it == null) sel.clear() } }) { renaming = null } }
    if (newFolder) NameDialog(t("새 폴더", "New folder"), t("새 폴더", "New folder"), t("만들기", "Create"), { n -> FileOps.newFolder(ctx, place, n) }) { newFolder = false }
    deleting?.let { d ->
        AlertDialog(onDismissRequest = { deleting = null }, title = { Text(t("${d.size}개를 지울까요?", "Delete ${d.size} items?")) },
            text = { Text(t("휴지통 없이 바로 지워집니다. 되돌릴 수 없습니다.", "They are deleted right away, without a trash. This can't be undone.") + "\n\n" + d.take(5).joinToString("\n") { "• " + it.name } + if (d.size > 5) "\n…" else "") },
            confirmButton = { TextButton(onClick = { FileOps.deleteAll(ctx, d); deleting = null }) { Text(t("지우기", "Delete"), color = Color(0xFFE5484D)) } },
            dismissButton = { TextButton(onClick = { deleting = null }) { Text(t("취소", "Cancel")) } })
    }
    converting?.let { f ->
        AlertDialog(onDismissRequest = { converting = null }, title = { Text(t("형식 바꾸기", "Convert to")) },
            text = { Column {
                Text(t("'${f.name}' 을(를) 새 형식으로 같은 폴더에 만듭니다 (원본은 그대로).", "Makes a new copy of '${f.name}' in this folder (the original stays)."), fontSize = 13.sp, color = p.sub)
                Spacer(Modifier.height(8.dp))
                listOf(Fmt.ZIP, Fmt.SEVENZ, Fmt.TGZ, Fmt.TXZ, Fmt.TBZ2, Fmt.TAR).filter { !f.name.endsWith("." + it.ext, true) }.forEach { fm ->
                    TextButton(onClick = { converting = null; act.askNotif(); FileOps.convert(ctx, place, f, fm) }, modifier = Modifier.fillMaxWidth()) { Text(fm.label) }
                }
                Text(t("RAR 로 만들기는 지원하지 않습니다 (RAR 은 압축 방식이 공개되지 않은 형식).", "Making RAR isn't supported (RAR is a closed format)."), fontSize = 12.sp, color = p.sub)
            } },
            confirmButton = {}, dismissButton = { TextButton(onClick = { converting = null }) { Text(t("취소", "Cancel")) } })
    }
}

@Composable
private fun NameDialog(title: String, initial: String, ok: String, onDone: (String) -> String?, onClose: () -> Unit) {
    var name by remember { mutableStateOf(androidx.compose.ui.text.input.TextFieldValue(initial, androidx.compose.ui.text.TextRange(0, initial.lastIndexOf('.').let { if (it > 0) it else initial.length }))) }
    var err by remember { mutableStateOf<String?>(null) }
    AlertDialog(onDismissRequest = onClose, title = { Text(title) },
        text = { Column { OutlinedTextField(name, { name = it; err = null }, singleLine = true, isError = err != null, modifier = Modifier.fillMaxWidth()); err?.let { Text(it, color = Color(0xFFE5484D), fontSize = 12.sp) } } },
        confirmButton = { TextButton(onClick = { val e = onDone(name.text); if (e == null) onClose() else err = e }) { Text(ok) } },
        dismissButton = { TextButton(onClick = onClose) { Text(t("취소", "Cancel")) } })
}

/* ───────────── 압축 ───────────── */

internal fun levelNames() = listOf(t("빠르게", "Fast"), t("보통", "Normal"), t("작게", "Small"))

@Composable
private fun CompressScreen(act: MainActivity) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    val backTo = if (Ui.saveHere != null && Browser.place != null) Scr.FILES else Scr.HOME
    BackHandler { Ui.screen = backTo }
    val files = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { l -> Ui.addPicks(l.map { pickOf(ctx, it, false) }) }
    val folder = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { u -> if (u != null) Ui.addPicks(listOf(pickOf(ctx, u, true))) }
    val save = rememberLauncherForActivityResult(CreateDoc()) { u -> if (u != null) startCompress(ctx, u) }
    var showPw by remember { mutableStateOf(false) }

    Column(Modifier.fillMaxSize()) {
        TopBar(t("압축하기", "Compress"), null, { Ui.screen = backTo })
        Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Card {
                SectionTitle(t("넣을 것", "Items") + if (Ui.picks.isNotEmpty()) " ${Ui.picks.size}" else "")
                if (Ui.picks.isEmpty()) Text(t("파일이나 폴더를 추가하세요.", "Add files or a folder."), color = p.sub, fontSize = 13.sp)
                Ui.picks.toList().forEach { k ->
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        Icon(if (k.tree) Icons.Filled.Folder else fileIcon(k.name), null, tint = if (k.tree) p.accent else p.sub, modifier = Modifier.size(22.dp))
                        Column(Modifier.weight(1f)) {
                            Text(k.name, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text(if (k.tree) t("폴더 (안의 것 모두)", "Folder (everything inside)") else sizeText(k.size), fontSize = 12.sp, color = p.sub)
                        }
                        IconButton(onClick = { Ui.picks.remove(k) }) { Icon(Icons.Filled.Close, t("빼기", "Remove"), tint = p.sub) }
                    }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = { files.launch(arrayOf("*/*")) }, shape = Btn) { Icon(Icons.Outlined.NoteAdd, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("파일 추가", "Add files")) }
                    OutlinedButton(onClick = { folder.launch(null) }, shape = Btn) { Icon(Icons.Outlined.CreateNewFolder, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("폴더 추가", "Add folder")) }
                }
            }
            Card {
                SectionTitle(t("형식", "Format"))
                Chips(Fmt.creatable.map { it.name to it.label }, Ui.fmt.name) { k -> Ui.fmt = Fmt.valueOf(k) }
                Text(when (Ui.fmt) {
                    Fmt.ZIP -> t("어디서나 열리는 기본 형식 · 모든 코어로 동시에 압축 · 암호(AES-256) 가능", "Opens anywhere · uses every core · AES-256 password")
                    Fmt.SEVENZ -> t("가장 작게 (LZMA2) · 느림", "Smallest (LZMA2) · slower")
                    Fmt.TXZ -> t("작게 (xz) · 리눅스용", "Small (xz) · for Linux")
                    Fmt.TGZ -> t("빠름 (gzip) · 리눅스용", "Fast (gzip) · for Linux")
                    Fmt.TBZ2 -> t("bzip2 · 리눅스용", "bzip2 · for Linux")
                    else -> t("압축하지 않고 묶기만", "Bundle only, no compression")
                }, fontSize = 12.sp, color = p.sub)
            }
            if (Ui.fmt != Fmt.TAR) Card {
                SectionTitle(t("압축 수준", "Level"))
                Chips(levelNames().mapIndexed { i, s -> i.toString() to s }, Ui.level.toString()) { Ui.level = it.toInt() }
            }
            if (Ui.fmt == Fmt.ZIP) Card {
                SectionTitle(t("암호 (선택)", "Password (optional)"))
                OutlinedTextField(Ui.password, { Ui.password = it }, Modifier.fillMaxWidth(), singleLine = true,
                    placeholder = { Text(t("비워 두면 암호 없음", "Leave empty for none")) },
                    visualTransformation = if (showPw) VisualTransformation.None else PasswordVisualTransformation(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password, autoCorrectEnabled = false),
                    trailingIcon = { IconButton(onClick = { showPw = !showPw }) { Icon(if (showPw) Icons.Filled.VisibilityOff else Icons.Filled.Visibility, null) } })
                Text(t("AES-256 으로 암호화합니다. 암호를 잊으면 풀 수 없습니다.", "Encrypted with AES-256. A forgotten password can't be recovered."), fontSize = 12.sp, color = p.sub)
            }
            Card {
                SectionTitle(t("파일 이름", "File name"))
                OutlinedTextField(Ui.outName, { Ui.outName = it }, Modifier.fillMaxWidth(), singleLine = true, suffix = { Text("." + Ui.fmt.ext, color = p.sub) })
                val here = Ui.saveHere
                if (here != null) {
                    Chips(listOf("here" to t("이 폴더에: ", "Here: ") + here.title, "pick" to t("저장할 곳 고르기", "Choose where")), if (Ui.useHere) "here" else "pick") { Ui.useHere = it == "here" }
                }
                if (here == null || !Ui.useHere) Text(t("다음 화면에서 저장할 곳을 고릅니다.", "You'll choose where to save next."), fontSize = 12.sp, color = p.sub)
                else Text(t("같은 이름이 있으면 \"이름 (2)\" 로 만듭니다.", "If the name exists, \"name (2)\" is used."), fontSize = 12.sp, color = p.sub)
            }
            Spacer(Modifier.height(4.dp))
        }
        Button(onClick = {
            act.askNotif()
            val n = (cleanPath(Ui.outName.trim())?.replace('/', '_') ?: defaultArchiveName(Ui.picks)) + "." + Ui.fmt.ext
            val here = Ui.saveHere
            if (here != null && Ui.useHere) runCatching { Browser.createIn(ctx, here, n, Ui.fmt.mime) }
                .onSuccess { startCompress(ctx, it) }
                .onFailure { Toast.makeText(ctx, errorText(it), Toast.LENGTH_LONG).show() }
            else save.launch(n to Ui.fmt.mime)
        }, enabled = Ui.picks.isNotEmpty() && !Work.running, shape = Btn, modifier = Modifier.fillMaxWidth().padding(16.dp).height(52.dp)) {
            Text(t("압축하기", "Compress"), fontSize = 16.sp, fontWeight = FontWeight.Bold)
        }
    }
}

/* ───────────── 압축 파일 보기 ───────────── */

private class Node(val name: String, val path: String, val dir: Boolean, var size: Long, var count: Int)

/** 평평한 항목 목록 → 폴더별 자식 목록 (빠진 중간 폴더도 만든다) */
private fun buildTree(entries: List<Entry>): Map<String, List<Node>> {
    val dirs = HashMap<String, Node>()
    val kids = HashMap<String, MutableMap<String, Node>>()
    fun ensureDir(path: String): Node? {
        if (path.isEmpty()) return null
        dirs[path]?.let { return it }
        val parent = path.substringBeforeLast('/', "")
        ensureDir(parent)
        val n = Node(path.substringAfterLast('/'), path, true, 0, 0)
        dirs[path] = n
        kids.getOrPut(parent) { LinkedHashMap() }[n.name.lowercase()] = n
        return n
    }
    for (e in entries) {
        if (e.dir) { ensureDir(e.path); continue }
        val parent = e.path.substringBeforeLast('/', "")
        ensureDir(parent)
        val n = Node(e.path.substringAfterLast('/'), e.path, false, e.size, 1)
        kids.getOrPut(parent) { LinkedHashMap() }[n.name.lowercase() + "\u0000f"] = n
        var d = parent
        while (d.isNotEmpty()) { dirs[d]?.let { it.size += maxOf(0, e.size); it.count++ }; d = d.substringBeforeLast('/', "") }
    }
    return kids.mapValues { (_, m) -> m.values.sortedWith(compareBy<Node>({ !it.dir }, { it.name.lowercase() })) }
}

@Composable
private fun ArchiveScreen(act: MainActivity, info: ArchiveInfo) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    val tree = remember(info) { buildTree(info.entries) }
    val sel = Ui.selected
    // 풀 곳을 고른 뒤 할 일
    var pending by remember { mutableStateOf<Set<String>?>(null) }
    val pickDest = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { u ->
        if (u != null) {
            val s = pending
            startExtract(ctx, info, { SafDest(ctx, u) }, s, if (s == null) "" else Ui.folder)
            if (s != null) sel.clear()
        }
    }
    val here = Ui.here
    fun extractHere(s: Set<String>?) {
        val h = here ?: return
        act.askNotif()
        startExtract(ctx, info, { h.dest(ctx) }, s, if (s == null) "" else Ui.folder)
        if (s != null) sel.clear()
    }
    val leave = { Ui.screen = if (Ui.back == Scr.FILES && Browser.place != null) Scr.FILES else Scr.HOME }
    BackHandler {
        if (Ui.folder.isNotEmpty()) { Ui.folder = Ui.folder.substringBeforeLast('/', ""); sel.clear() } else leave()
    }
    val children = tree[Ui.folder].orEmpty()
    Column(Modifier.fillMaxSize()) {
        val ratio = if (info.unpacked > 0 && info.size > 0) " · " + sizeText(info.unpacked) + " → " + sizeText(info.size) else if (info.size > 0) " · " + sizeText(info.size) else ""
        TopBar(info.name, info.fmt.label + t(" · 파일 ${info.files}개", " · ${info.files} files") + ratio, leave) {
            if (info.encrypted) Icon(Icons.Filled.Lock, t("암호", "Encrypted"), tint = p.warn, modifier = Modifier.padding(end = 12.dp).size(20.dp))
        }
        // 경로 줄
        Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            val parts = if (Ui.folder.isEmpty()) emptyList() else Ui.folder.split('/')
            AssistChip(onClick = { Ui.folder = ""; sel.clear() }, label = { Text(baseName(info.name), maxLines = 1) }, leadingIcon = { Icon(Icons.Outlined.FolderZip, null, Modifier.size(16.dp)) })
            parts.forEachIndexed { i, s ->
                Icon(Icons.Filled.ChevronRight, null, tint = p.sub, modifier = Modifier.size(18.dp))
                AssistChip(onClick = { Ui.folder = parts.take(i + 1).joinToString("/"); sel.clear() }, label = { Text(s, maxLines = 1) })
            }
        }
        if (info.cp949) Text(t("옛 한국어(CP949) 이름을 알아서 읽었습니다", "Legacy Korean (CP949) names detected"), fontSize = 11.sp, color = p.sub, modifier = Modifier.padding(horizontal = 16.dp))
        LazyColumn(Modifier.weight(1f), contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp)) {
            if (Ui.folder.isNotEmpty()) item {
                Row(Modifier.fillMaxWidth().clip(Btn).clickable { Ui.folder = Ui.folder.substringBeforeLast('/', ""); sel.clear() }.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Filled.ArrowUpward, null, tint = p.sub); Spacer(Modifier.width(16.dp)); Text(t("위로", "Up"), color = p.sub)
                }
            }
            if (children.isEmpty()) item { Text(t("비어 있습니다", "Empty"), color = p.sub, modifier = Modifier.padding(16.dp)) }
            items(children, key = { it.path + if (it.dir) "/" else "" }) { n ->
                val checked = n.path in sel
                Row(Modifier.fillMaxWidth().clip(Btn).background(if (checked) p.accent.copy(alpha = 0.12f) else Color.Transparent)
                    .clickable { if (n.dir) { Ui.folder = n.path; sel.clear() } else if (checked) sel.remove(n.path) else sel.add(n.path) }
                    .padding(start = 4.dp, end = 12.dp, top = 2.dp, bottom = 2.dp), verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(checked, { if (it) sel.add(n.path) else sel.remove(n.path) })
                    Icon(if (n.dir) Icons.Filled.Folder else fileIcon(n.name), null, tint = if (n.dir) p.accent else p.sub, modifier = Modifier.size(24.dp))
                    Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f)) {
                        Text(n.name, color = p.text, maxLines = 2, overflow = TextOverflow.Ellipsis, fontSize = 15.sp)
                        Text(if (n.dir) t("항목 ${n.count}개 · ", "${n.count} items · ") + sizeText(n.size) else sizeText(n.size), fontSize = 12.sp, color = p.sub)
                    }
                    if (n.dir) Icon(Icons.Filled.ChevronRight, null, tint = p.sub)
                }
            }
        }
        // 아래 도구 모음
        Surface(color = p.surface, border = if (p.dark) null else BorderStroke(1.dp, p.border), shape = RoundedCornerShape(topStart = 18.dp, topEnd = 18.dp)) {
            Column(Modifier.fillMaxWidth().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (sel.isNotEmpty()) {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (here != null) Button(onClick = { extractHere(sel.toSet()) }, enabled = !Work.running, shape = Btn, modifier = Modifier.weight(1f).height(48.dp)) {
                            Text(t("고른 것 여기에 (${sel.size})", "Selected here (${sel.size})"), maxLines = 1)
                        }
                        val other = @Composable { Text(if (here != null) t("다른 곳에…", "Elsewhere…") else t("고른 것 풀기 (${sel.size})", "Extract selected (${sel.size})"), maxLines = 1) }
                        if (here != null) OutlinedButton(onClick = { act.askNotif(); pending = sel.toSet(); pickDest.launch(null) }, enabled = !Work.running, shape = Btn, modifier = Modifier.height(48.dp)) { other() }
                        else Button(onClick = { act.askNotif(); pending = sel.toSet(); pickDest.launch(null) }, enabled = !Work.running, shape = Btn, modifier = Modifier.weight(1f).height(48.dp)) { other() }
                        OutlinedButton(onClick = { sel.clear() }, shape = Btn, modifier = Modifier.height(48.dp)) { Text(t("해제", "Clear")) }
                    }
                } else {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (here != null) {
                            Button(onClick = { extractHere(null) }, enabled = !Work.running, shape = Btn, modifier = Modifier.weight(1f).height(48.dp)) {
                                Icon(Icons.Outlined.Unarchive, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("여기에 풀기", "Extract here"), maxLines = 1)
                            }
                            OutlinedButton(onClick = { act.askNotif(); pending = null; pickDest.launch(null) }, enabled = !Work.running, shape = Btn, modifier = Modifier.height(48.dp)) {
                                Text(t("다른 곳에…", "Elsewhere…"), maxLines = 1)
                            }
                        } else Button(onClick = { act.askNotif(); pending = null; pickDest.launch(null) }, enabled = !Work.running, shape = Btn, modifier = Modifier.weight(1f).height(48.dp)) {
                            Icon(Icons.Outlined.Unarchive, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("모두 풀기", "Extract all"))
                        }
                        OutlinedButton(onClick = { act.askNotif(); startTest(ctx, info) }, enabled = !Work.running, shape = Btn, modifier = Modifier.height(48.dp)) {
                            Icon(Icons.Outlined.FactCheck, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("검사", "Test"))
                        }
                    }
                    Text(t("풀기: 맨 위 항목이 하나면 ${if (here != null) "'${here.title}'" else "고른 폴더"}에 그대로, 여럿이면 '${baseName(info.name)}' 새 폴더에 풉니다.",
                           "Extract: a single top item goes straight into ${if (here != null) "'${here.title}'" else "the folder you pick"}, several go into a new '${baseName(info.name)}' folder."), fontSize = 11.sp, color = p.sub)
                }
            }
        }
    }
}

/* ───────────── 설정 ───────────── */

@Composable
private fun SettingsScreen(act: MainActivity) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    var sysAsk by remember { mutableStateOf(false) }
    var msg by remember { mutableStateOf<String?>(null) }
    BackHandler { Ui.screen = Scr.HOME }
    fun open(url: String) = runCatching { ctx.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
    val version = remember { runCatching { ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName }.getOrNull() ?: "" }
    Column(Modifier.fillMaxSize()) {
        TopBar(t("설정", "Settings"), null, { Ui.screen = Scr.HOME })
        Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Card {
                SectionTitle(t("화면", "Appearance"))
                Chips(listOf("system" to t("자동", "Auto"), "light" to t("라이트", "Light"), "dark" to t("다크", "Dark")), Prefs.theme) { Prefs.saveTheme(it) }
                var boot by androidx.compose.runtime.remember { androidx.compose.runtime.mutableStateOf(NowBoot.wanted(ctx)) }
                Row(verticalAlignment = Alignment.CenterVertically) { Text(t("앱을 켤 때 부팅 애니메이션 보기", "Play the startup animation when the app opens"), Modifier.weight(1f), color = p.text); Switch(boot, { boot = it; NowBoot.setWanted(ctx, it) }) }
                Text(t("자동은 폰의 다크 모드를 따릅니다 (심플 라이트 · 심플 다크).", "Auto follows the phone's dark mode (Simple light · Simple dark)."), fontSize = 12.sp, color = p.sub)
                SectionTitle(t("언어", "Language"))
                Chips(listOf("auto" to t("자동", "Auto"), "ko" to "한국어", "en" to "English"), Prefs.lang) { Prefs.saveLang(it) }
                Text(t("자동은 폰 언어를 따릅니다.", "Auto follows the phone's language."), fontSize = 12.sp, color = p.sub)
            }
            Card {
                SectionTitle(t("처음 설정", "First-run setup"))
                Text(t("처음 실행할 때 본 설정을 다시 엽니다 — 모양 · 파일 접근 · 압축 · 파일 탐색기 · 실험실 (건너뛰어도 됨).",
                       "Opens the first-run setup again — look, file access, compression, file browser, Labs (skippable)."), fontSize = 12.sp, color = p.sub)
                OutlinedButton(onClick = { Setup.start(Scr.SETTINGS) }, shape = Btn) { Icon(Icons.Filled.Tune, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("처음 설정 다시", "Run setup again")) }
            }
            Card {
                SectionTitle(t("기본 압축 형식", "Default format"))
                Chips(Fmt.creatable.map { it.name to it.label }, Prefs.format.name) { Prefs.saveFormat(Fmt.valueOf(it)) }
                SectionTitle(t("기본 압축 수준", "Default level"))
                Chips(levelNames().mapIndexed { i, s -> i.toString() to s }, Prefs.level.toString()) { Prefs.saveLevel(it.toInt()) }
            }
            Card {
                SectionTitle(t("최근 목록", "Recent list"))
                OutlinedButton(onClick = { Prefs.clearRecents(); Toast.makeText(ctx, t("지웠습니다", "Cleared"), Toast.LENGTH_SHORT).show() }, shape = Btn) { Text(t("최근 압축 파일 목록 지우기", "Clear recent archives")) }
            }
            Card {
                SectionTitle(t("저장소 접근", "Storage access"))
                Text(if (Storage.allAccess) t("허용됨 — 내부 저장소 · SD 카드 · USB 를 파일 탐색기로 볼 수 있습니다.", "Allowed — internal storage, SD cards and USB drives are browsable.")
                     else t("허용 안 됨 — 저장소마다 폴더 하나씩만 고를 수 있습니다.", "Not allowed — you can still allow one folder per storage."), fontSize = 13.sp, color = p.sub)
                Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = { act.askAllAccess(null) }, shape = Btn) {
                        Text(if (Storage.allAccess) t("권한 설정 열기", "Open permission settings") else if (Build.VERSION.SDK_INT >= 30) t("모든 파일 접근 허용", "Allow All files access") else t("저장소 권한 허용", "Allow storage access"))
                    }
                }
            }
            // ── 실험실 ──
            Card {
                SectionTitle(t("실험실", "Labs"))
                Text(Labs.warning(), fontSize = 12.sp, color = p.warn)
                Labs.all().forEach { lab ->
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f).padding(end = 8.dp)) {
                            Text("🧪 " + lab.name, color = p.text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                            Text(lab.desc, fontSize = 12.sp, color = p.sub)
                            if (lab.system) Text(t("⚠ 시스템 설정을 바꿉니다 · 켤 때 경고를 보여 줍니다", "⚠ Changes a system setting · shows a warning first"), fontSize = 11.sp, color = p.warn)
                        }
                        Switch(Labs.on(lab.id), { on ->
                            if (lab.id == "fastAnim") {
                                if (on) sysAsk = true
                                else { val e = SysAnim.restore(ctx); if (e == null) Labs.set("fastAnim", false) else msg = e }
                            } else Labs.set(lab.id, on)
                        })
                    }
                }
                OutlinedButton(onClick = {
                    val errs = Labs.resetAll(ctx)
                    msg = if (errs.isEmpty()) t("모든 실험 기능을 끄고, 바꾼 시스템 값을 원래대로 되돌렸습니다.", "All experiments are off and changed system values are restored.")
                          else errs.joinToString("\n")
                }, shape = Btn) { Icon(Icons.Filled.Restore, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("모두 되돌리기", "Undo all")) }
            }
            Card {
                SectionTitle(t("정보", "About"))
                Text("ZipNow $version", color = p.text, fontWeight = FontWeight.SemiBold)
                Text(t("가볍고 빠른 압축 · 풀기 — ZIP · 7z · tar.gz · tar.xz · tar.bz2 · tar 만들기, RAR(4) 까지 풀기", "A light, fast archiver — creates ZIP · 7z · tar.gz · tar.xz · tar.bz2 · tar, extracts up to RAR (v4)"), fontSize = 13.sp, color = p.sub)
                Text("NAMU.LABS · MIT License", fontSize = 13.sp, color = p.sub)
                Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = { open(SITE) }, shape = Btn) { Text(t("웹사이트", "Website")) }
                    OutlinedButton(onClick = { open(GITHUB) }, shape = Btn) { Text("GitHub") }
                    OutlinedButton(onClick = { open("mailto:$MAIL?subject=" + Uri.encode("[ZipNow Android $version]")) }, shape = Btn) { Text(t("이메일", "Email")) }
                }
                Text(t("오픈 소스: Apache Commons Compress · XZ for Java · zip4j · junrar", "Open source: Apache Commons Compress · XZ for Java · zip4j · junrar"), fontSize = 11.sp, color = p.sub)
            }
            Spacer(Modifier.height(12.dp))
        }
    }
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

/** 시스템 튜닝 경고: 무엇을 바꾸는지 · 생길 수 있는 문제 · 되돌리는 법. '이해했고 켭니다' 를 눌러야 켜짐 */
@Composable
internal fun SysAnimDialog(onDismiss: () -> Unit, onOk: () -> Unit) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    var can by remember { mutableStateOf(SysAnim.canWrite(ctx)) }
    val cur = remember { SysAnim.current(ctx) }
    Sheet(onDismiss = onDismiss) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Filled.Warning, null, tint = p.warn); Spacer(Modifier.width(8.dp))
            Text(t("시스템 설정을 바꿉니다", "This changes system settings"), fontWeight = FontWeight.Bold, fontSize = 17.sp, color = p.text)
        }
        Column(Modifier.weight(1f, fill = false).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(t("바꾸는 값 (Settings.Global)", "Values changed (Settings.Global)"), fontWeight = FontWeight.SemiBold, color = p.text, fontSize = 14.sp)
            SysAnim.KEYS.forEach { k -> Text("• $k: ${cur[k] ?: t("(없음 = 1)", "(unset = 1)")} → ${SysAnim.VALUE}", fontSize = 12.sp, color = p.sub) }
            Text(t("생길 수 있는 문제", "Possible problems"), fontWeight = FontWeight.SemiBold, color = p.text, fontSize = 14.sp)
            Text(t("• ZipNow 만이 아니라 폰 전체(다른 앱 · 홈 화면)의 애니메이션이 빨라집니다.\n• 일부 앱의 전환 효과가 어색하거나 끊겨 보일 수 있습니다.\n• 개발자 옵션의 같은 값과 겹칩니다 — 켜 둔 동안 거기서 바꾸면, 끌 때 켜기 전 값으로 돌아갑니다.",
                   "• Animations get faster for the whole phone (other apps, home screen), not just ZipNow.\n• Some apps' transitions may look abrupt or choppy.\n• It shares these values with Developer options — if you change them there while this is on, turning it off goes back to the values from before."), fontSize = 12.sp, color = p.sub)
            Text(t("되돌리는 법", "How to undo"), fontWeight = FontWeight.SemiBold, color = p.text, fontSize = 14.sp)
            Text(t("• 이 스위치를 끄거나 설정 › 실험실 › 모두 되돌리기 → 저장해 둔 원래 값으로 정확히 돌아갑니다.\n• ZipNow 를 지우거나 데이터를 지우기 전에 먼저 끄세요. 이미 지웠다면 개발자 옵션 › 창 애니메이션 배율 · 전환 애니메이션 배율 · Animator 길이 배율을 1x 로 돌리면 됩니다.",
                   "• Turn this switch off, or Settings › Labs › Undo all → the saved original values come back exactly.\n• Turn it off before uninstalling ZipNow or clearing its data. If you already did, set Developer options › Window / Transition / Animator duration scale back to 1x."), fontSize = 12.sp, color = p.sub)
            if (!can) {
                Text(t("필요한 권한", "Permission needed"), fontWeight = FontWeight.SemiBold, color = p.bad, fontSize = 14.sp)
                Text(t("이 기능은 WRITE_SECURE_SETTINGS 권한이 있어야 합니다. 폰에서는 줄 수 없고, USB 디버깅을 켠 뒤 PC 에서 한 번만 아래 명령을 실행하세요:",
                       "This needs the WRITE_SECURE_SETTINGS permission. It can't be granted on the phone — enable USB debugging and run this once from a PC:"), fontSize = 12.sp, color = p.sub)
                SelectionContainerText(SysAnim.GRANT)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = {
                        val cm = ctx.getSystemService(android.content.ClipboardManager::class.java)
                        cm?.setPrimaryClip(android.content.ClipData.newPlainText("adb", SysAnim.GRANT))
                        Toast.makeText(ctx, t("복사했습니다", "Copied"), Toast.LENGTH_SHORT).show()
                    }, shape = Btn) { Text(t("명령 복사", "Copy command")) }
                    OutlinedButton(onClick = { can = SysAnim.canWrite(ctx) }, shape = Btn) { Text(t("다시 확인", "Check again")) }
                }
            }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
            TextButton(onClick = onDismiss) { Text(t("취소", "Cancel")) }
            Button(onClick = onOk, enabled = can, shape = Btn, colors = ButtonDefaults.buttonColors(containerColor = p.warn, contentColor = Color.Black)) { Text(t("이해했고 켭니다", "I understand, turn on")) }
        }
    }
}

@Composable
internal fun SelectionContainerText(s: String) {
    val p = LocalPal.current
    androidx.compose.foundation.text.selection.SelectionContainer {
        Text(s, fontSize = 11.sp, color = p.text, fontFamily = androidx.compose.ui.text.font.FontFamily.Monospace,
            modifier = Modifier.fillMaxWidth().clip(RoundedCornerShape(8.dp)).background(p.window).padding(8.dp))
    }
}

/* ───────────── 창 ───────────── */

@Composable
internal fun Sheet(onDismiss: () -> Unit, dismissable: Boolean = true, content: @Composable ColumnScope.() -> Unit) {
    val p = LocalPal.current
    Dialog(onDismissRequest = onDismiss, properties = DialogProperties(dismissOnBackPress = dismissable, dismissOnClickOutside = dismissable)) {
        Surface(shape = RoundedCornerShape(22.dp), color = p.surface) {
            Column(Modifier.padding(20.dp).fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(10.dp)) { content() }
        }
    }
}

@Composable
private fun ProgressDialog() {
    val p = LocalPal.current
    Sheet(onDismiss = {}, dismissable = false) {
        Text(Work.title, fontWeight = FontWeight.Bold, fontSize = 17.sp, color = p.text, maxLines = 2, overflow = TextOverflow.Ellipsis)
        if (Work.phase.isNotEmpty()) Text(Work.phase, fontSize = 13.sp, color = p.sub)
        val f = Work.fraction
        if (f != null) LinearProgressIndicator(progress = { f }, Modifier.fillMaxWidth()) else LinearProgressIndicator(Modifier.fillMaxWidth())
        Text(Work.cur.ifEmpty { " " }, fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Row {
            Text(sizeText(Work.done) + (if (Work.total > 0) " / " + sizeText(Work.total) else "") + (if (f != null) "  ·  ${(f * 100).toInt()}%" else ""), fontSize = 13.sp, color = p.text, modifier = Modifier.weight(1f))
            if (Work.speed > 0) Text(sizeText(Work.speed) + "/s", fontSize = 13.sp, color = p.sub)
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
            TextButton(onClick = { Work.cancel() }) { Text(t("취소", "Cancel"), color = p.bad) }
        }
    }
}

@Composable
private fun ClashDialog(a: Ask) {
    val p = LocalPal.current
    var all by remember(a) { mutableStateOf(false) }
    Sheet(onDismiss = {}, dismissable = false) {
        Text(t("같은 이름이 이미 있습니다", "A file with this name exists"), fontWeight = FontWeight.Bold, fontSize = 17.sp, color = p.text)
        Text(a.name, fontSize = 13.sp, color = p.sub, maxLines = 3, overflow = TextOverflow.Ellipsis)
        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.clip(Btn).clickable { all = !all }) {
            Checkbox(all, { all = it }); Text(t("남은 항목에도 모두 같게", "Do this for all remaining"), color = p.text, fontSize = 14.sp)
        }
        Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Button(onClick = { a.answer.complete(Clash.OVERWRITE to all) }, shape = Btn, modifier = Modifier.fillMaxWidth()) { Text(t("덮어쓰기", "Overwrite")) }
            OutlinedButton(onClick = { a.answer.complete(Clash.SKIP to all) }, shape = Btn, modifier = Modifier.fillMaxWidth()) { Text(t("건너뛰기", "Skip")) }
            OutlinedButton(onClick = { a.answer.complete(Clash.RENAME to all) }, shape = Btn, modifier = Modifier.fillMaxWidth()) { Text(t("이름 바꾸기", "Keep both (rename)")) }
            TextButton(onClick = { Work.cancel() }, modifier = Modifier.align(Alignment.End)) { Text(t("작업 취소", "Cancel job"), color = p.bad) }
        }
    }
}

@Composable
private fun PasswordDialog(wrong: Boolean, onCancel: () -> Unit, onOk: (String) -> Unit) {
    val p = LocalPal.current
    var pw by remember { mutableStateOf("") }
    var show by remember { mutableStateOf(false) }
    Sheet(onDismiss = onCancel) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Filled.Lock, null, tint = p.accent); Spacer(Modifier.width(8.dp))
            Text(t("암호", "Password"), fontWeight = FontWeight.Bold, fontSize = 17.sp, color = p.text)
        }
        Text(if (wrong) t("암호가 맞지 않습니다. 다시 넣어 주세요.", "Wrong password. Please try again.") else t("이 압축 파일은 암호가 걸려 있습니다.", "This archive is password protected."),
            fontSize = 13.sp, color = if (wrong) p.bad else p.sub)
        OutlinedTextField(pw, { pw = it }, Modifier.fillMaxWidth(), singleLine = true,
            visualTransformation = if (show) VisualTransformation.None else PasswordVisualTransformation(),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password, autoCorrectEnabled = false),
            trailingIcon = { IconButton(onClick = { show = !show }) { Icon(if (show) Icons.Filled.VisibilityOff else Icons.Filled.Visibility, null) } })
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
            TextButton(onClick = onCancel) { Text(t("취소", "Cancel")) }
            Button(onClick = { onOk(pw) }, enabled = pw.isNotEmpty(), shape = Btn) { Text(t("확인", "OK")) }
        }
    }
}

@Composable
private fun ResultDialog(r: Outcome) {
    val p = LocalPal.current
    Sheet(onDismiss = { Work.result = null }) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(if (r.ok) Icons.Filled.CheckCircle else Icons.Filled.Error, null, tint = if (r.ok) p.good else p.bad)
            Spacer(Modifier.width(8.dp))
            Text(r.title, fontWeight = FontWeight.Bold, fontSize = 17.sp, color = p.text)
        }
        if (r.message.isNotEmpty()) Text(r.message, fontSize = 14.sp, color = p.sub)
        if (r.errors.isNotEmpty()) Column(Modifier.heightIn(max = 220.dp).verticalScroll(rememberScrollState())) {
            r.errors.take(200).forEach { Text("• $it", fontSize = 12.sp, color = p.bad) }
            if (r.errors.size > 200) Text("… +${r.errors.size - 200}", fontSize = 12.sp, color = p.sub)
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
            val act = r.onAction
            if (r.ok && r.action != null && act != null) TextButton(onClick = { Work.result = null; act() }) { Text(r.action) }
            Button(onClick = { Work.result = null }, shape = Btn) { Text(t("확인", "OK")) }
        }
    }
}
