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
import java.text.DateFormat
import java.util.Date

/** Now 앱 공통 '심플 라이트 · 심플 다크' (포인트 색만 ZipNow 분홍) */
class Pal(val dark: Boolean, val window: Color, val surface: Color, val border: Color, val text: Color, val sub: Color, val accent: Color, val good: Color, val warn: Color, val bad: Color)
private fun c(rgb: Long) = Color(0xFF000000 or rgb)
private val Light = Pal(false, c(0xF5F6FA), c(0xFFFFFF), c(0xE3E5EC), c(0x15171C), c(0x6A6F7E), c(0xE83E74), c(0x2EA043), c(0xD68C00), c(0xD93025))
private val Dark = Pal(true, c(0x111215), c(0x1B1C21), c(0x2E3038), c(0xECECF1), c(0x9A9CAA), c(0xF2628F), c(0x46D17E), c(0xFFC14D), c(0xFF6B6B))
private val LocalPal = staticCompositionLocalOf { Dark }
private val Shape = RoundedCornerShape(16.dp)
private val Btn = RoundedCornerShape(11.dp)

class MainActivity : ComponentActivity() {
    private val notif = registerForActivityResult(ActivityResultContracts.RequestPermission()) {}

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        if (savedInstanceState == null) handle(intent)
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
    }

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
            Scr.SETTINGS -> SettingsScreen()
        }
    }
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
private fun Card(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    val p = LocalPal.current
    Surface(modifier.fillMaxWidth(), shape = Shape, color = p.surface, border = if (p.dark) null else BorderStroke(1.dp, p.border)) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { content() }
    }
}

@Composable
private fun TopBar(title: String, sub: String? = null, onBack: (() -> Unit)?, actions: @Composable RowScope.() -> Unit = {}) {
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
private fun SectionTitle(s: String) = Text(s, fontWeight = FontWeight.Bold, fontSize = 15.sp, color = LocalPal.current.text)

@Composable
private fun Chips(options: List<Pair<String, String>>, selected: String, onSelect: (String) -> Unit) {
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

/* ───────────── 압축 ───────────── */

private fun levelNames() = listOf(t("빠르게", "Fast"), t("보통", "Normal"), t("작게", "Small"))

@Composable
private fun CompressScreen(act: MainActivity) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    BackHandler { Ui.screen = Scr.HOME }
    val files = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { l -> Ui.addPicks(l.map { pickOf(ctx, it, false) }) }
    val folder = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { u -> if (u != null) Ui.addPicks(listOf(pickOf(ctx, u, true))) }
    val save = rememberLauncherForActivityResult(CreateDoc()) { u -> if (u != null) startCompress(ctx, u) }
    var showPw by remember { mutableStateOf(false) }

    Column(Modifier.fillMaxSize()) {
        TopBar(t("압축하기", "Compress"), null, { Ui.screen = Scr.HOME })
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
                Text(t("다음 화면에서 저장할 곳을 고릅니다.", "You'll choose where to save next."), fontSize = 12.sp, color = p.sub)
            }
            Spacer(Modifier.height(4.dp))
        }
        Button(onClick = {
            act.askNotif()
            val n = (cleanPath(Ui.outName.trim())?.replace('/', '_') ?: defaultArchiveName(Ui.picks)) + "." + Ui.fmt.ext
            save.launch(n to Ui.fmt.mime)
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
            startExtract(ctx, info, u, s, if (s == null) "" else Ui.folder)
            if (s != null) sel.clear()
        }
    }
    BackHandler {
        if (Ui.folder.isNotEmpty()) { Ui.folder = Ui.folder.substringBeforeLast('/', ""); sel.clear() } else Ui.screen = Scr.HOME
    }
    val children = tree[Ui.folder].orEmpty()
    Column(Modifier.fillMaxSize()) {
        val ratio = if (info.unpacked > 0 && info.size > 0) " · " + sizeText(info.unpacked) + " → " + sizeText(info.size) else if (info.size > 0) " · " + sizeText(info.size) else ""
        TopBar(info.name, info.fmt.label + t(" · 파일 ${info.files}개", " · ${info.files} files") + ratio, { Ui.screen = Scr.HOME }) {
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
                        Button(onClick = { act.askNotif(); pending = sel.toSet(); pickDest.launch(null) }, enabled = !Work.running, shape = Btn, modifier = Modifier.weight(1f).height(48.dp)) {
                            Text(t("고른 것 풀기 (${sel.size})", "Extract selected (${sel.size})"), maxLines = 1)
                        }
                        OutlinedButton(onClick = { sel.clear() }, shape = Btn, modifier = Modifier.height(48.dp)) { Text(t("선택 해제", "Clear")) }
                    }
                } else {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        Button(onClick = { act.askNotif(); pending = null; pickDest.launch(null) }, enabled = !Work.running, shape = Btn, modifier = Modifier.weight(1f).height(48.dp)) {
                            Icon(Icons.Outlined.Unarchive, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("모두 풀기", "Extract all"))
                        }
                        OutlinedButton(onClick = { act.askNotif(); startTest(ctx, info) }, enabled = !Work.running, shape = Btn, modifier = Modifier.height(48.dp)) {
                            Icon(Icons.Outlined.FactCheck, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text(t("검사", "Test"))
                        }
                    }
                    Text(t("모두 풀기: 맨 위 항목이 하나면 고른 폴더에 그대로, 여럿이면 '${baseName(info.name)}' 새 폴더에 풉니다.",
                           "Extract all: a single top item goes straight into the folder you pick, several go into a new '${baseName(info.name)}' folder."), fontSize = 11.sp, color = p.sub)
                }
            }
        }
    }
}

/* ───────────── 설정 ───────────── */

@Composable
private fun SettingsScreen() {
    val p = LocalPal.current
    val ctx = LocalContext.current
    BackHandler { Ui.screen = Scr.HOME }
    fun open(url: String) = runCatching { ctx.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
    val version = remember { runCatching { ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName }.getOrNull() ?: "" }
    Column(Modifier.fillMaxSize()) {
        TopBar(t("설정", "Settings"), null, { Ui.screen = Scr.HOME })
        Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Card {
                SectionTitle(t("화면", "Appearance"))
                Chips(listOf("system" to t("자동", "Auto"), "light" to t("라이트", "Light"), "dark" to t("다크", "Dark")), Prefs.theme) { Prefs.saveTheme(it) }
                Text(t("자동은 폰의 다크 모드를 따릅니다 (심플 라이트 · 심플 다크).", "Auto follows the phone's dark mode (Simple light · Simple dark)."), fontSize = 12.sp, color = p.sub)
                Text(t("언어: 폰 언어를 따릅니다 (한국어 · English)", "Language: follows the phone (Korean · English)"), fontSize = 12.sp, color = p.sub)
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
}

/* ───────────── 창 ───────────── */

@Composable
private fun Sheet(onDismiss: () -> Unit, dismissable: Boolean = true, content: @Composable ColumnScope.() -> Unit) {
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
