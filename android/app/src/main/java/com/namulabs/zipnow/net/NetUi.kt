package com.namulabs.zipnow.net

import androidx.compose.foundation.background
import androidx.compose.foundation.shape.RoundedCornerShape
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ChevronRight
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.outlined.*
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import com.namulabs.zipnow.*
import com.namulabs.zipnow.core.Cancelled
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.util.concurrent.CompletableFuture

internal class PlaceItem(val key: String, val title: String, val sub: String, val icon: ImageVector)

/** 서버 · 클라우드 화면들의 상태. 창은 한 번에 하나 */
internal object NetUi {
    sealed interface S {
        data object Add : S
        data object More : S
        class Server(val site: Site, val new: Boolean, val note: String = "") : S
        class CloudForm(val type: String, val old: Acct?) : S
        class Manage(val key: String) : S
    }
    var sheet by mutableStateOf<S?>(null)
    /** 잇는 중 · 로그인 중 (이름, 멈추기) */
    var busy by mutableStateOf<Pair<String, () -> Unit>?>(null)
    var problem by mutableStateOf<Triple<String, String, String?>?>(null)    // 제목, 까닭, 고칠 곳(위치 이름표)
    class Q(val f: Field, val err: String) { val answer = CompletableFuture<String>() }
    var question by mutableStateOf<Q?>(null)

    fun places(): List<PlaceItem> = Sites.all.map { PlaceItem("net:" + it.id, it.title(), Site.short(it.proto) + (if (it.name.isNotBlank()) " · " + it.host else "") + ro(it.readOnly), serverIcon(it.proto)) } +
        Cloud.accts.map { PlaceItem("cloud:" + it.id, it.name, Cloud.typeName(it.type) + t(" · 시험 중", " · in testing") + ro(it.readOnly), cloudIcon(it.type)) }
    private fun ro(v: Boolean) = if (v) t(" · 읽기 전용", " · read-only") else ""
    fun serverIcon(p: String) = when (p) { "smb" -> Icons.Outlined.Computer; "now" -> Icons.Outlined.Bolt; "dav", "davs" -> Icons.Outlined.Language; else -> Icons.Outlined.Dns }
    fun cloudIcon(t: String) = when (t) { "crypt" -> Icons.Outlined.EnhancedEncryption; "union", "combine" -> Icons.Outlined.Hub; "s3", "b2" -> Icons.Outlined.Storage; else -> Icons.Outlined.Cloud }
    fun add() { sheet = S.Add }

    /** 이어서 지금 창에 연다 */
    fun open(key: String) {
        if (busy != null) return
        val pane = Cmd.active
        var job: Job? = null
        job = Queue.scope.launch {
            busy = t("'${Net.title(key)}' 에 잇는 중", "Connecting to '${Net.title(key)}'") to { job?.cancel(); busy = null }
            val r = withContext(Dispatchers.IO) { runCatching { Net.start(key).also { it.fs.list(it.path) } } }
            busy = null
            r.onSuccess { Cmd.open(it, pane = pane) }.onFailure { Log.e("잇기", it); problem = Triple(t("'${Net.title(key)}' 에 이을 수 없습니다", "Can't connect to '${Net.title(key)}'"), Net.friendly(it), key) }
        }
    }
    /** 저장하기 전에 정말 이어지는지 본다 → 문제 (null = 됨) */
    suspend fun test(s: Site): String? = withContext(Dispatchers.IO) { runCatching { Remotes.connect(s).use { r -> r.list(if (s.path.isNotBlank() && s.proto !in setOf("smb", "dav", "davs")) RPath.norm(s.path) else r.home) } }.exceptionOrNull()?.let { Net.friendly(it) } }

    /** 붙여 넣은 주소(sftp://사용자@서버:포트/폴더 · \\서버\공유)를 칸에 나눠 넣는다 */
    fun parse(s0: String, b: Site): Site? {
        val s = s0.trim()
        if (s.startsWith("\\\\")) { val p = s.drop(2).split('\\').filter { it.isNotEmpty() }; return if (p.isEmpty()) null else b.copy(proto = "smb", host = p[0], path = p.drop(1).joinToString("/")) }
        val m = Regex("""^(sftp|ssh|ftp|ftpes|ftps|smb|now|dav|davs|webdav|webdavs|http|https)://(?:([^@/:]+)(?::[^@/]*)?@)?(\[[^\]]+]|[^:/]+)(?::(\d+))?(/.*)?$""", RegexOption.IGNORE_CASE).find(s) ?: return null
        val (pr, u, h, port, path) = m.destructured
        val proto = when (pr.lowercase()) { "ssh" -> "sftp"; "webdav", "http" -> "dav"; "webdavs", "https" -> "davs"; else -> pr.lowercase() }
        return b.copy(proto = proto, user = u.ifEmpty { b.user }.let { runCatching { java.net.URLDecoder.decode(it.replace("+", "%2B"), "UTF-8") }.getOrDefault(it) }, host = h.trim('[', ']'), port = port.toIntOrNull() ?: 0, path = path.trim('/'))
    }
    /** SNCNow (PC) 의 sites.json. 비밀번호는 그 PC 에서만 풀 수 있어 오지 않는다 → 더한 개수 */
    fun import(text: String): Int {
        val x = text.trim().removePrefix("\uFEFF")
        val a = if (x.startsWith("[")) JSONArray(x) else JSONObject(x).let { o -> o.optJSONArray("sites") ?: o.optJSONArray("Sites") ?: JSONArray().put(o) }
        var n = 0
        for (i in 0 until a.length()) {
            val o = a.optJSONObject(i) ?: continue
            fun s(vararg k: String) = k.firstNotNullOfOrNull { o.optString(it).ifEmpty { null } } ?: ""
            val proto = s("proto", "Proto").lowercase(); val host = s("host", "Host")
            if (proto !in Site.Protos || host.isEmpty() || Sites.all.any { it.proto == proto && it.host.equals(host, true) && it.user == s("user", "User") && it.path == s("path", "Path").trim('/') }) continue
            Sites.save(Site(name = s("name", "Name"), proto = proto, host = host, port = s("port", "Port").toIntOrNull() ?: 0, user = s("user", "User"), path = s("path", "Path"))); n++
        }
        if (n > 0) Net.roots()
        return n
    }

    /** 로그인(필요하면 브라우저) → 만들기 → 열기 */
    fun connect(act: MainActivity, type: String, name: String, params: Map<String, String>, ro: Boolean, old: Acct?, login: Boolean) {
        if (busy != null) return
        var stopped = false
        val stop = { stopped = true; Cloud.cancelSignIn(); question?.answer?.completeExceptionally(Cancelled()); question = null; busy = null }
        busy = (if (login) t("브라우저에서 로그인해 주세요.\n끝나면 여기로 돌아오면 됩니다.", "Sign in with your browser.\nCome back here when it's done.") else t("클라우드를 확인하는 중", "Checking the cloud")) to stop
        Queue.scope.launch {
            val r = withContext(Dispatchers.IO) {
                runCatching {
                    val p = HashMap(params)
                    if (login) p["token"] = Cloud.signIn(type, p["client_id"] ?: "", p["client_secret"] ?: "", params.filterKeys { it == "scope" || it == "region" }) { u -> act.runOnUiThread { browse(act, u); runCatching { ContextCompat.startForegroundService(act.applicationContext, Intent(act.applicationContext, WorkService::class.java)) } } }
                    act.runOnUiThread { if (!stopped) busy = t("클라우드를 확인하는 중", "Checking the cloud") to stop }
                    if (stopped) throw Cancelled()
                    Cloud.create(type, name, p, ro, old) { f, e -> val q = Q(f, e); act.runOnUiThread { question = q }; try { q.answer.get() } catch (x: java.util.concurrent.ExecutionException) { throw x.cause ?: x } }
                }
            }
            if (stopped) { r.getOrNull()?.let { a -> if (old == null) withContext(Dispatchers.IO) { runCatching { Cloud.remove(a) } } }; return@launch }
            busy = null; question = null
            r.onSuccess { sheet = null; Net.changed("cloud:" + it.id); open("cloud:" + it.id) }
             .onFailure { if (it !is Cancelled) { Log.i("클라우드 더하기 안 됨: $type"); problem = Triple(t("${Cloud.typeName(type)} 에 이을 수 없습니다", "Can't connect to ${Cloud.typeName(type)}"), Net.friendly(it), null) } }
        }
    }
    /** 앱 안 브라우저 창(사용자의 브라우저가 그린다). 로그인 정보는 브라우저만 본다 */
    private fun browse(act: MainActivity, url: String) {
        val i = Intent(Intent.ACTION_VIEW, Uri.parse(url)).putExtras(Bundle().apply { putBinder("android.support.customtabs.extra.SESSION", null) }).putExtra("android.support.customtabs.extra.TITLE_VISIBILITY", 1)
        runCatching { act.startActivity(i) }.onFailure { Toast.makeText(act, t("브라우저가 없습니다", "No browser found"), Toast.LENGTH_LONG).show(); Cloud.cancelSignIn() }
    }
}

@Composable
internal fun PlaceCard(n: PlaceItem, onClick: () -> Unit) {
    val p = LocalPal.current
    Box2(onClick = onClick, pad = 12.dp) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Icon(n.icon, null, tint = p.accent, modifier = Modifier.size(28.dp))
            Column(Modifier.weight(1f)) {
                Text(n.title, color = p.text, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(n.sub, fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            IconBtn(Icons.Filled.MoreVert, t("${n.title} 설정", "${n.title} settings"), tint = p.sub) { NetUi.sheet = NetUi.S.Manage(n.key) }
        }
    }
}
@Composable
internal fun AddCard() {
    val p = LocalPal.current
    Box2(onClick = { NetUi.add() }, pad = 12.dp) {
        Row(Modifier.heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Icon(Icons.Outlined.AddLink, null, tint = p.accent, modifier = Modifier.size(28.dp))
            Column(Modifier.weight(1f)) {
                Text(t("서버 · 클라우드 더하기", "Add a server or cloud"), color = p.text, fontWeight = FontWeight.SemiBold)
                Text(t("NAS · PC 공유 · SFTP · Google 드라이브 · OneDrive …", "NAS, PC shares, SFTP, Google Drive, OneDrive…"), fontSize = 12.sp, color = p.sub, maxLines = 2)
            }
        }
    }
}

@Composable
private fun Pickable(icon: ImageVector, title: String, sub: String?, f: () -> Unit) {
    val p = LocalPal.current
    Row(Modifier.fillMaxWidth().clip(Btn).clickable(onClick = f).heightIn(min = 52.dp).padding(horizontal = 6.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Icon(icon, null, tint = p.accent); Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) { Text(title, fontSize = 15.sp, color = p.text); if (!sub.isNullOrEmpty()) Text(sub, fontSize = 12.sp, lineHeight = 16.sp, color = p.sub) }
        Icon(Icons.Filled.ChevronRight, null, tint = p.sub)
    }
}

/** 겹쳐 뜨는 창들 (MainActivity 가 한 번 부른다) */
@Composable
internal fun NetSheets(act: MainActivity) {
    val close = { NetUi.sheet = null }
    when (val s = NetUi.sheet) {
        NetUi.S.Add -> AddSheet(act, close)
        NetUi.S.More -> MoreSheet(close)
        is NetUi.S.Server -> key(s) { ServerSheet(s, close) }
        is NetUi.S.CloudForm -> key(s) { CloudSheet(act, s, close) }
        is NetUi.S.Manage -> key(s) { ManageSheet(act, s.key, close) }
        null -> {}
    }
    NetUi.busy?.let { (what, stop) -> Sheet({}, false) { Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(16.dp)) { Waiting(); Body(what, Modifier.weight(1f)) }; SheetButtons { QuietButton(t("멈추기", "Stop"), onClick = stop) } } }
    NetUi.question?.let { q -> key(q) { QuestionSheet(q) } }
    NetUi.problem?.let { (title, why, key) ->
        Sheet({ NetUi.problem = null }) {
            SheetTitle(title, Icons.Outlined.CloudOff); Body(why)
            SheetButtons {
                if (key != null) QuietButton(t("설정 보기", "Settings")) { NetUi.problem = null; NetUi.sheet = NetUi.S.Manage(key) }
                if (key != null) MainButton(t("다시 하기", "Try again")) { NetUi.problem = null; NetUi.open(key) } else MainButton(t("닫기", "Close")) { NetUi.problem = null }
            }
        }
    }
    Trust.pending?.let { a ->
        Sheet({ a.answer(false) }, false) {
            SheetTitle(if (a.old == null) t("처음 잇는 서버입니다", "First time with this server") else t("서버의 키가 바뀌었습니다", "The server's key has changed"), if (a.old == null) Icons.Outlined.Key else Icons.Outlined.GppMaybe, if (a.old == null) LocalPal.current.accent else LocalPal.current.bad)
            Body(if (a.old == null) t("${a.host} 의 지문입니다. 서버에 적힌 것과 같으면 믿어도 됩니다.", "This is the fingerprint of ${a.host}. Trust it if it matches the one shown on the server.")
                else t("${a.host} 가 전과 다른 키를 내놓았습니다. 서버를 새로 설치했다면 괜찮지만, 아니라면 누군가 가로채고 있을 수 있습니다.", "${a.host} presented a different key than before. That's fine if the server was reinstalled; otherwise someone may be intercepting the connection."))
            SelectionContainerText(a.fp)
            if (a.old != null) Hint(t("전에 믿은 지문: ", "Trusted before: ") + a.old)
            SheetButtons { QuietButton(t("잇지 않기", "Don't connect")) { a.answer(false) }; MainButton(if (a.old == null) t("믿고 잇기", "Trust and connect") else t("새 키를 믿기", "Trust the new key"), danger = a.old != null) { a.answer(true) } }
        }
    }
}

@Composable
private fun AddSheet(act: MainActivity, close: () -> Unit) {
    var found by remember { mutableStateOf<List<Discover.Found>?>(null) }
    if (Labs.on("now")) LaunchedEffect(Unit) { found = withContext(Dispatchers.IO) { runCatching { Discover.run(2500) }.getOrDefault(emptyList()) } }
    val file = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { u ->
        if (u != null) { val r = runCatching { NetUi.import(act.contentResolver.openInputStream(u)!!.use { it.readBytes().toString(Charsets.UTF_8) }) }
            Toast.makeText(act, r.fold({ if (it == 0) t("새로 더할 서버가 없습니다", "No new servers in that file") else t("서버 ${it}개를 더했습니다. 비밀번호는 처음 열 때 적어 주세요", "$it servers added. Enter their passwords when you first open them") }, { t("서버 목록 파일이 아닙니다", "That isn't a server list") }), Toast.LENGTH_LONG).show(); if (r.getOrDefault(0) > 0) close() }
    }
    fun server(proto: String) { NetUi.sheet = NetUi.S.Server(Site(proto = proto), true) }
    Sheet(close) {
        SheetTitle(t("서버 · 클라우드 더하기", "Add a server or cloud"), Icons.Outlined.AddLink)
        SheetBody {
            found?.takeIf { it.isNotEmpty() }?.let { l ->
                SectionTitle(t("가까이 있는 SyncPier", "SyncPier nearby"))
                l.forEach { f -> val o = f.options().sortedBy { if (it.first == "now") 0 else 1 }.firstOrNull() ?: return@forEach
                    Pickable(if (f.isAndroid) Icons.Outlined.PhoneAndroid else Icons.Outlined.Computer, f.name, f.address + " · " + f.options().joinToString(" · ") { Site.short(it.first) }) { NetUi.sheet = NetUi.S.Server(Site(name = f.name, proto = o.first, host = f.address, port = if (o.second == Site.defaultPort(o.first)) 0 else o.second), true) } }
            }
            SectionTitle(t("내 서버 · PC · NAS", "Your server, PC or NAS"))
            Pickable(Icons.Outlined.Computer, t("PC · NAS 공유 폴더 (SMB)", "PC or NAS share (SMB)"), t("시험 중 · Windows 공유 폴더 · Synology · 공유기 저장소", "In testing · Windows shares, Synology, router storage")) { server("smb") }
            Pickable(Icons.Outlined.Dns, "SFTP", t("리눅스 서버 · SSH 가 되는 기기", "Linux servers and anything with SSH")) { server("sftp") }
            Pickable(Icons.Outlined.Dns, "FTP · FTPS", null) { server("ftp") }
            Pickable(Icons.Outlined.Language, "WebDAV · Nextcloud", null) { server("davs") }
            if (Labs.on("now")) Pickable(Icons.Outlined.Bolt, t("SyncPier (NOW 고속 연결)", "SyncPier (NOW fast link)"), null) { server("now") }
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) { SectionTitle(t("클라우드", "Clouds")); Text(t("시험 중", "in testing"), Modifier.clip(RoundedCornerShape(6.dp)).background(LocalPal.current.marker).padding(horizontal = 6.dp, vertical = 2.dp), fontSize = 11.sp, color = LocalPal.current.text) }
            if (!Cloud.available) Hint(t("이 기기(32비트)에서는 클라우드 엔진이 돌아가지 않아 서버만 더할 수 있습니다.", "The cloud engine doesn't run on this 32-bit device, so only servers can be added."))
            else {
                Cloud.types.forEach { c -> if (c.type !in setOf("crypt", "union") || Cloud.accts.isNotEmpty()) Pickable(NetUi.cloudIcon(c.type), c.title, c.note.ifEmpty { null }) { NetUi.sheet = NetUi.S.CloudForm(c.type, null) } }
                Pickable(Icons.Outlined.MoreHoriz, t("다른 클라우드 모두 보기", "All other clouds"), t("rclone 이 아는 40가지쯤", "About 40 kinds that rclone knows")) { NetUi.sheet = NetUi.S.More }
            }
            SectionTitle(t("가져오기", "Import"))
            Pickable(Icons.Outlined.UploadFile, t("SyncPier 의 서버 목록 (sites.json)", "Server list from SNCNow (sites.json)"), t("비밀번호는 옮겨지지 않습니다", "Passwords are not included")) { runCatching { file.launch(arrayOf("*/*")) } }
        }
        SheetButtons { QuietButton(t("닫기", "Close"), onClick = close) }
    }
}

@Composable
private fun MoreSheet(close: () -> Unit) {
    var all by remember { mutableStateOf<Result<Map<String, Pair<String, List<Field>>>>?>(null) }; var find by remember { mutableStateOf("") }
    LaunchedEffect(Unit) { all = withContext(Dispatchers.IO) { runCatching { Cloud.providers() } } }
    Sheet(close) {
        SheetTitle(t("다른 클라우드", "Other clouds"), Icons.Outlined.Cloud)
        val r = all
        if (r == null) Waiting() else if (r.isFailure) Body(Net.friendly(r.exceptionOrNull()!!)) else {
            Input(find, { find = it }, hint = t("이름으로 찾기", "Search by name"))
            SheetBody { r.getOrThrow().filter { (k, v) -> Cloud.types.none { it.type == k } && (find.isBlank() || find.trim().lowercase() in (k + " " + v.first).lowercase()) }.toSortedMap().forEach { (k, v) -> Pickable(Icons.Outlined.Cloud, v.first.ifEmpty { k }, k) { NetUi.sheet = NetUi.S.CloudForm(k, null) } } }
        }
        SheetButtons { QuietButton(t("뒤로", "Back")) { NetUi.sheet = NetUi.S.Add } }
    }
}

@Composable
private fun Secret(value: String, onChange: (String) -> Unit, label: String, hint: String? = null) {
    var show by remember { mutableStateOf(false) }
    Input(value, onChange, label = label, hint = hint, visual = if (show) VisualTransformation.None else PasswordVisualTransformation(), keys = KeyboardOptions(keyboardType = KeyboardType.Password, autoCorrectEnabled = false),
        trailing = { IconBtn(if (show) Icons.Outlined.VisibilityOff else Icons.Outlined.Visibility, if (show) t("가리기", "Hide") else t("보기", "Show"), tint = LocalPal.current.sub) { show = !show } })
}

@Composable
private fun ServerSheet(s: NetUi.S.Server, close: () -> Unit) {
    val ctx = LocalContext.current; val scope = rememberCoroutineScope()
    var site by remember { mutableStateOf(s.site) }; var port by remember { mutableStateOf(if (s.site.port > 0) s.site.port.toString() else "") }
    var pw by remember { mutableStateOf("") }; var checking by remember { mutableStateOf(false) }; var err by remember { mutableStateOf<String?>(null) }
    val plain = KeyboardOptions(capitalization = KeyboardCapitalization.None, autoCorrectEnabled = false)
    val keyPick = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { u ->
        if (u != null) runCatching {
            val b = ctx.contentResolver.openInputStream(u)!!.use { it.readBytes() }; require(b.size in 1..65536)
            val n = java.util.UUID.randomUUID().toString(); Sites.keyDir().resolve(n).writeBytes(b); site = site.copy(keyFile = n)
        }.onFailure { err = t("키 파일을 읽을 수 없습니다", "Can't read the key file") }
    }
    val group = when (site.proto) { "ftp", "ftpes", "ftps" -> listOf("ftp", "ftpes", "ftps"); "dav", "davs" -> listOf("davs", "dav"); else -> emptyList() }
    fun built() = site.copy(port = port.toIntOrNull() ?: 0, host = site.host.trim(), user = site.user.trim(), passEnc = if (pw.isNotEmpty()) Crypto.encrypt(pw) else site.passEnc)
    fun save(b: Site) { Sites.save(b); Net.changed("net:" + b.id); close() }
    Sheet(close, !checking) {
        SheetTitle(if (s.new) t("${Site.short(site.proto)} 서버 더하기", "Add ${if (site.proto.startsWith("dav") || site.proto == "now") "a" else "an"} ${Site.short(site.proto)} server") else t("서버 고치기", "Edit server"), NetUi.serverIcon(site.proto))
        SheetBody {
            if (group.isNotEmpty()) Chips(group.map { it to Site.label(it) }, site.proto) { site = site.copy(proto = it) }
            if (site.proto == "ftp" || site.proto == "dav") Hint(t("암호화되지 않습니다. 집 안 네트워크에서만 쓰세요.", "Not encrypted. Use it only on your home network."), LocalPal.current.warn)
            Input(site.host, { v -> val x = if ("://" in v || v.startsWith("\\\\")) NetUi.parse(v, site) else null; if (x != null) { site = x; port = if (x.port > 0) x.port.toString() else "" } else site = site.copy(host = v) }, label = t("주소", "Address"), hint = if (site.proto == "davs") "cloud.example.com" else "192.168.0.10", keys = plain.copy(keyboardType = KeyboardType.Uri))
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Input(site.user, { site = site.copy(user = it) }, Modifier.weight(1f), label = t("사용자 이름", "User name"), keys = plain)
                Input(port, { port = it.filter { c -> c.isDigit() }.take(5) }, Modifier.width(110.dp), label = t("포트", "Port"), hint = Site.defaultPort(site.proto).toString(), keys = KeyboardOptions(keyboardType = KeyboardType.Number))
            }
            Secret(pw, { pw = it }, t("비밀번호", "Password"), if (site.passEnc.isNotEmpty()) t("저장됨 (바꿀 때만 적기)", "Saved (type only to change)") else null)
            Input(site.path, { site = site.copy(path = it) }, label = when (site.proto) { "smb" -> t("공유 이름 / 폴더", "Share name / folder"); "dav", "davs" -> t("WebDAV 경로", "WebDAV path"); else -> t("처음 열 폴더 (비우면 내 폴더)", "Start folder (blank = home)") }, hint = when (site.proto) { "smb" -> "Public"; "dav", "davs" -> "remote.php/dav/files/" + site.user.ifBlank { t("사용자", "user") }; else -> null }, keys = plain)
            if (site.proto == "davs" || site.proto == "dav") Hint(t("Nextcloud 는 'remote.php/dav/files/사용자' 이고, 2단계 인증을 쓰면 앱 비밀번호를 만들어 적습니다.", "For Nextcloud use 'remote.php/dav/files/user'. With two-step sign-in, create an app password."))
            if (site.proto == "sftp") Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Hint(if (site.keyFile.isEmpty()) t("개인 키로 로그인하려면 키 파일을 고르세요.", "Pick a key file to sign in with a private key.") else t("키 파일 있음. 키에 암호가 있으면 비밀번호 칸에 적습니다.", "Key file set. If it has a passphrase, type it as the password."), modifier = Modifier.weight(1f))
                if (site.keyFile.isEmpty()) SubButton(t("키 파일", "Key file")) { runCatching { keyPick.launch(arrayOf("*/*")) } } else QuietButton(t("빼기", "Remove")) { site = site.copy(keyFile = "") }
            }
            Input(site.name, { site = site.copy(name = it) }, label = t("보일 이름 (비우면 주소)", "Name to show (blank = address)"))
            OnOff(t("읽기 전용", "Read-only"), t("이 서버에는 올리거나 지우지 못하게 합니다", "Blocks uploading, renaming and deleting on this server"), site.readOnly) { site = site.copy(readOnly = it) }
        }
        err?.let { Hint(it, LocalPal.current.bad) }      // 굴러가는 칸 밖: 자판이 떠 있어도 보이게
        SheetButtons {
            QuietButton(t("취소", "Cancel"), enabled = !checking) { close() }
            if (err != null) SubButton(t("그래도 저장", "Save anyway"), enabled = !checking) { save(built()) }
            MainButton(if (checking) t("이어 보는 중", "Connecting") else t("이어 보고 저장", "Connect and save"), enabled = !checking && site.host.isNotBlank()) { checking = true; err = null; val b = built(); scope.launch { val e = NetUi.test(b); checking = false; if (e == null) { save(b); if (s.new) NetUi.open("net:" + b.id) } else err = e } }
        }
    }
}

private fun MainActivity.web(u: String) { runCatching { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(u))) } }

/** Google 클라이언트 ID 만들기: 그 화면을 바로 여는 단추와 함께 */
@Composable
private fun DriveGuide(act: MainActivity) = Box2(pad = 12.dp) {
    val c = "https://console.cloud.google.com/"
    listOf(
        Triple(t("1. 프로젝트를 하나 만듭니다 (이름은 아무거나).", "1. Create a project (any name)."), t("프로젝트 만들기", "New project"), c + "projectcreate"),
        Triple(t("2. Google Drive API 화면에서 '사용' 을 누릅니다.", "2. Press Enable on the Google Drive API page."), "Drive API", c + "apis/library/drive.googleapis.com"),
        Triple(t("3. 앱 이름과 메일을 적고 대상은 '외부' 로 고릅니다. 만든 뒤 '대상' 화면에서 '앱 게시' 를 누릅니다 (안 누르면 7일마다 다시 로그인).", "3. Enter an app name and e-mail, choose External. Then press Publish app on the Audience page (otherwise you sign in again every 7 days)."), t("동의 화면", "Consent screen"), c + "auth/overview"),
        Triple(t("4. 종류를 '데스크톱 앱' 으로 만들고, 나온 ID 와 보안 비밀을 위에 붙여 넣습니다.", "4. Create a client of type Desktop app and paste its ID and secret above."), t("클라이언트 만들기", "Create client"), c + "auth/clients/create"),
    ).forEach { (what, btn, url) -> Column { Body(what); QuietButton(btn) { act.web(url) } } }
    Hint(t("로그인할 때 '확인되지 않은 앱' 이라고 나오면 방금 만든 내 앱이라 그렇습니다. '고급' 에서 계속할 수 있습니다.", "Google may say the app is unverified: it's the one you just made. Continue under Advanced."))
}

/** 엔진의 영어 칸 이름을 우리말로 (모르는 것은 그대로) */
private fun fieldName(n: String) = when (n) {
    "user", "username" -> t("사용자 이름 · 메일", "User name or e-mail"); "pass", "password" -> t("비밀번호", "Password"); "password2" -> t("두 번째 암호 (소금)", "Second password (salt)"); "provider" -> t("서비스", "Service")
    "access_key_id" -> t("액세스 키 ID", "Access key ID"); "secret_access_key" -> t("비밀 액세스 키", "Secret access key"); "region" -> t("지역", "Region"); "endpoint" -> t("엔드포인트 (주소)", "Endpoint"); "account" -> t("키 ID", "Key ID"); "key" -> t("애플리케이션 키", "Application key")
    "url" -> t("주소", "Address"); "host" -> t("서버", "Host"); "port" -> t("포트", "Port"); "2fa" -> t("2단계 인증 번호", "Two-step code"); "remote" -> t("암호화할 곳", "Folder to encrypt"); "upstreams" -> t("합칠 곳들", "Places to combine")
    "filename_encryption" -> t("파일 이름 암호화", "Encrypt file names"); "directory_name_encryption" -> t("폴더 이름도 암호화", "Encrypt folder names too"); "vendor" -> t("서버 종류", "Server kind"); else -> n.replace('_', ' ')
}

@Composable
private fun CloudSheet(act: MainActivity, s: NetUi.S.CloudForm, close: () -> Unit) {
    val p = LocalPal.current; val type = Cloud.types.firstOrNull { it.type == s.type }
    var login by remember { mutableStateOf(type?.login) }
    var fields by remember { mutableStateOf<List<Field>?>(if (type?.login == true) emptyList() else null) }; var err by remember { mutableStateOf<String?>(null) }
    LaunchedEffect(Unit) { if (fields == null) withContext(Dispatchers.IO) { runCatching { Cloud.needsLogin(s.type) to (Cloud.providers()[s.type]?.second ?: emptyList()) } }.onSuccess { login = it.first; fields = it.second }.onFailure { err = Net.friendly(it) } }
    val v = remember { mutableStateMapOf<String, String>() }
    var name by remember { mutableStateOf(s.old?.name ?: Cloud.newName(s.type)) }; var ro by remember { mutableStateOf(s.old?.readOnly ?: false) }
    var own by remember { mutableStateOf(s.type == "drive" || s.old?.ownId == true) }; var more by remember { mutableStateOf(false) }; var guide by remember { mutableStateOf(false) }
    val title = type?.title ?: s.type
    Sheet(close) {
        SheetTitle(if (s.old == null) t("$title 더하기", "Add $title") else t("$title 다시 로그인", "Sign in to $title again"), NetUi.cloudIcon(s.type))
        SheetBody {
            if (fields == null && err == null) Waiting()
            if (login == true) {
                Hint(t("로그인은 브라우저에서만 합니다. PackRat 은 비밀번호를 보지 않고, 받은 허용 표는 이 기기 안에 암호화해 둡니다.", "You sign in only in your browser. PackRat never sees your password; the access token is stored encrypted on this device."))
                if (s.type == "drive") Hint(t("Google 은 앱마다 자기 '클라이언트 ID' 를 쓰도록 바꾸고 있습니다. 한 번 만들면 계속 쓸 수 있습니다 (무료).", "Google now wants every user of this engine to have their own 'client ID'. You make it once and keep it (free)."), p.warn)
                OnOff(t("내 클라이언트 ID 쓰기", "Use my own client ID"), t("남들과 나눠 쓰지 않아 느려지거나 막히지 않습니다", "Not shared with others, so it isn't slowed down or blocked"), own) { own = it }
                if (own) {
                    Input(v["client_id"] ?: "", { v["client_id"] = it.trim() }, label = t("클라이언트 ID", "Client ID"), keys = KeyboardOptions(autoCorrectEnabled = false))
                    Secret(v["client_secret"] ?: "", { v["client_secret"] = it.trim() }, t("클라이언트 보안 비밀", "Client secret"))
                    QuietButton(if (guide) t("방법 접기", "Hide the steps") else t("만드는 방법 보기 (5분)", "How to make one (5 minutes)")) { if (s.type == "drive") guide = !guide else act.web("https://rclone.org/" + s.type.replace(" ", "") + "/#getting-your-own-client-id-and-key") }
                    if (guide) DriveGuide(act)
                } else if (s.type == "drive") Hint(t("끄면 엔진의 공용 ID 로 해 봅니다. 2026년 안에 막힐 예정이라 안 될 수 있습니다.", "Off: tries the engine's shared ID. It is being shut down during 2026, so it may not work."))
            }
            val pv = v["provider"] ?: ""
            val fit = fields.orEmpty().filter { it.name !in setOf("token", "client_id", "client_secret", "auth_url", "token_url", "client_credentials", "env_auth", "acl", "location_constraint") && it.fits(pv) }.distinctBy { it.name }
            fit.filter { !it.advanced }.forEach { f -> FieldInput(f, v) }
            if (more) fit.filter { it.advanced }.forEach { f -> FieldInput(f, v) } else if (fit.any { it.advanced } && type == null) QuietButton(t("세부 설정 모두 보기", "Show every option")) { more = true }
            if (s.type == "crypt") Hint(t("암호를 잊으면 아무도 풀 수 없습니다. 꼭 따로 적어 두세요.", "If you forget the password nobody can decrypt the files. Write it down."), p.warn)
            Input(name, { name = it }, label = t("보일 이름", "Name to show"))
            OnOff(t("읽기 전용", "Read-only"), t("이 클라우드에는 올리거나 지우지 못하게 합니다", "Blocks uploading, renaming and deleting on this cloud"), ro) { ro = it }
        }
        err?.let { Hint(it, p.bad) }
        SheetButtons {
            QuietButton(t("뒤로", "Back")) { NetUi.sheet = if (s.old == null) NetUi.S.Add else NetUi.S.Manage("cloud:" + s.old.id) }
            val miss = fields.orEmpty().any { it.required && !it.advanced && it.fits(v["provider"] ?: "") && v[it.name].isNullOrBlank() && it.def.isEmpty() } || login == true && own && (v["client_id"].isNullOrBlank() || v["client_secret"].isNullOrBlank())
            MainButton(if (login == true) t("브라우저에서 로그인", "Sign in with browser") else t("잇기", "Connect"), enabled = !miss && login != null && fields != null) {
                val m = HashMap(v.filterValues { it.isNotEmpty() }); if (!own) { m.remove("client_id"); m.remove("client_secret") }
                if (s.type == "drive") m["scope"] = "drive"
                NetUi.connect(act, s.type, name.trim(), m, ro, s.old, login == true)
            }
        }
    }
}

@Composable
private fun FieldInput(f: Field, v: MutableMap<String, String>) {
    val label = fieldName(f.name) + if (f.required) "" else t(" (선택)", " (optional)")
    val help = f.help.substringBefore("\n").trim()
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        when {
            f.name == "remote" || f.name == "upstreams" -> {
                Hint(fieldName(f.name)); val cur = v[f.name] ?: ""
                Cloud.accts.filter { it.type != "crypt" || f.name == "upstreams" }.let { l -> if (f.name == "remote") {
                    val id = cur.substringBefore(':'); Chips(l.map { it.id to it.name }, id) { v[f.name] = it + ":" + cur.substringAfter(':', "PackRat-crypt") }
                    if (id.isNotEmpty()) Input(cur.substringAfter(':'), { v[f.name] = id + ":" + it.trimStart('/') }, label = t("그 안의 폴더", "Folder in it"))
                } else l.forEach { a -> val on = cur.split(' ').any { it == a.id + ":" }; CheckLine(a.name, on) { x -> v[f.name] = (cur.split(' ').filter { it.isNotEmpty() && it != a.id + ":" } + if (x) listOf(a.id + ":") else emptyList()).joinToString(" ") } } }
            }
            f.secret -> Secret(v[f.name] ?: "", { v[f.name] = it }, label)
            f.bool -> OnOff(fieldName(f.name), help, (v[f.name] ?: f.def) == "true") { v[f.name] = it.toString() }
            f.examples.isNotEmpty() -> ChoiceInput(label, v[f.name] ?: "", f) { v[f.name] = it; if (f.name == "provider") listOf("region", "endpoint").forEach { k -> v.remove(k) } }
            else -> Input(v[f.name] ?: "", { v[f.name] = it }, label = label, hint = f.def.ifEmpty { null }, keys = KeyboardOptions(capitalization = KeyboardCapitalization.None, autoCorrectEnabled = false))
        }
        if (!f.bool && fieldName(f.name) == f.name.replace('_', ' ') && help.isNotEmpty()) Hint(help)
    }
}
/** 고르기 + (정해진 것만이 아니면) 직접 적기 */
@Composable
private fun ChoiceInput(label: String, cur: String, f: Field, set: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    val now = f.examples.firstOrNull { it.first == cur }
    if (f.exclusive) { Hint(label); SubButton(now?.second?.lineSequence()?.first()?.ifEmpty { null } ?: now?.first ?: f.def.ifEmpty { t("고르기", "Choose") }, Modifier.fillMaxWidth(), Icons.Outlined.UnfoldMore) { open = true } }
    else Input(cur, set, label = label, hint = f.def.ifEmpty { null }, keys = KeyboardOptions(capitalization = KeyboardCapitalization.None, autoCorrectEnabled = false), trailing = { IconBtn(Icons.Outlined.UnfoldMore, t("고르기", "Choose"), tint = LocalPal.current.sub) { open = true } })
    if (open) Sheet({ open = false }) {
        var find by remember { mutableStateOf("") }
        SheetTitle(label); if (f.examples.size > 12) Input(find, { find = it }, hint = t("찾기", "Search"))
        SheetBody { f.examples.filter { find.isBlank() || find.lowercase() in (it.first + it.second).lowercase() }.take(80).forEach { (a, b) -> CheckLine(b.lineSequence().first().ifEmpty { a }, a == cur, if (b.isNotEmpty() && a.isNotEmpty() && a != b) a else null) { set(a); open = false } } }
        SheetButtons { QuietButton(t("닫기", "Close")) { open = false } }
    }
}

/** 로그인한 뒤 엔진이 더 묻는 것 (여러 드라이브 가운데 고르기 등) */
@Composable
private fun QuestionSheet(q: NetUi.Q) {
    var a by remember { mutableStateOf(q.f.def.ifEmpty { q.f.examples.firstOrNull()?.first ?: "" }) }
    fun done(v: String) { NetUi.question = null; q.answer.complete(v) }
    Sheet({}, false) {
        SheetTitle(when { "drive" in q.f.name && q.f.examples.isNotEmpty() -> t("어느 드라이브를 쓸까요?", "Which drive?"); "2fa" in q.f.name -> t("2단계 인증 번호", "Two-step code"); else -> t("하나만 더 정해 주세요", "One more thing") }, Icons.Outlined.Cloud)
        if (q.err.isNotEmpty()) Hint(q.err, LocalPal.current.bad)
        SheetBody {
            Hint(q.f.help)
            if (q.f.examples.isNotEmpty() && (q.f.exclusive || q.f.examples.size > 1)) q.f.examples.forEach { (v, h) -> CheckLine(h.lineSequence().first().ifEmpty { v }, a == v) { a = v } }
            else if (q.f.secret) Secret(a, { a = it }, "") else Input(a, { a = it })
        }
        SheetButtons { QuietButton(t("그만두기", "Cancel")) { NetUi.busy?.second?.invoke() }; MainButton(t("다음", "Next"), enabled = !q.f.required || a.isNotBlank()) { done(a) } }
    }
}

@Composable
private fun ManageSheet(act: MainActivity, key: String, close: () -> Unit) {
    var sure by remember { mutableStateOf(false) }; var note by remember { mutableStateOf<String?>(null) }; var gone by remember { mutableStateOf(false) }
    val site = if (key.startsWith("net:")) Sites.get(key.drop(4)) else null; val acct = if (site == null) Cloud.get(key.drop(6)) else null
    if (site == null && acct == null && !gone) { LaunchedEffect(Unit) { close() }; return }
    if (gone) { Sheet(close) { SheetTitle(t("지웠습니다", "Removed")); note?.let { Body(it) }; SheetButtons { MainButton(t("닫기", "Close"), onClick = close) } }; return }
    var name by remember { mutableStateOf(acct?.name ?: "") }
    var space by remember { mutableStateOf<String?>(null) }
    if (acct != null) LaunchedEffect(key) { space = withContext(Dispatchers.IO) { runCatching { Net.fs(key)?.space("/")?.let { t("${sizeText(it.total)} 가운데 ${sizeText(it.free)} 남음", "${sizeText(it.free)} free of ${sizeText(it.total)}") } }.getOrNull() } }
    Sheet({ if (acct != null && name.isNotBlank() && name != acct.name) Cloud.update(acct.copy(name = name.trim())); close() }) {
        SheetTitle(site?.title() ?: acct!!.name, if (site != null) NetUi.serverIcon(site.proto) else NetUi.cloudIcon(acct!!.type))
        SheetBody {
            Hint(site?.url() ?: (Cloud.typeName(acct!!.type) + (space?.let { " · $it" } ?: "")))
            if (acct != null) Input(name, { name = it }, label = t("보일 이름", "Name to show"))
            OnOff(t("읽기 전용", "Read-only"), t("올리기 · 이름 바꾸기 · 지우기를 막습니다", "Blocks uploading, renaming and deleting"), site?.readOnly ?: acct!!.readOnly) { v -> if (site != null) Sites.save(site.copy(readOnly = v)) else Cloud.update(acct!!.copy(readOnly = v)); Net.roots() }
            if (sure) {
                Body(if (site != null) t("이 서버를 목록에서 뺍니다. 서버의 파일은 그대로 있습니다.", "Removes this server from the list. Files on the server stay.") else t("이 클라우드의 로그인을 지웁니다. 클라우드의 파일은 그대로 있습니다.", "Deletes this cloud's sign-in. Files in the cloud stay."))
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    QuietButton(t("아니요", "No")) { sure = false }
                    MainButton(t("지우기", "Remove"), danger = true) {
                        if (site != null) { Sites.remove(site); Trust.remove(Trust.key(if (site.proto == "sftp") "ssh" else site.proto, site.host, site.realPort)); Net.changed(key); leave(key); close() }
                        else { NetUi.busy = t("지우는 중", "Removing") to { NetUi.busy = null }; Queue.scope.launch { val r = withContext(Dispatchers.IO) { runCatching { Cloud.remove(acct!!) } }; NetUi.busy = null; r.onSuccess { note = it; gone = true; Net.changed(key); leave(key); if (it == null) close() }.onFailure { e -> NetUi.problem = Triple(t("지우지 못했습니다", "Couldn't remove it"), Net.friendly(e), null) } } }
                    }
                }
            }
        }
        SheetButtons {
            if (!sure) QuietButton(t("지우기", "Remove"), danger = true) { sure = true }
            if (site != null) SubButton(t("고치기", "Edit")) { NetUi.sheet = NetUi.S.Server(site, false) }
            else if (acct!!.type !in setOf("crypt", "union")) SubButton(t("다시 로그인", "Sign in again")) { NetUi.sheet = NetUi.S.CloudForm(acct.type, acct) }
            MainButton(t("열기", "Open")) { if (acct != null && name.isNotBlank() && name != acct.name) Cloud.update(acct.copy(name = name.trim())); close(); NetUi.open(key) }
        }
    }
}
/** 지운 곳을 보고 있던 창은 기기 저장소로 */
private fun leave(key: String) { val home = Storage.vols.firstNotNullOfOrNull { Places.ofVol(it) } ?: return; Cmd.panes.forEach { pn -> if (pn.at?.fs?.key == key) pn.go(home) } }

@Composable
internal fun NetSettings() {
    var on by remember { mutableStateOf(Net.shown) }
    Section(t("서버 · 클라우드", "Servers and clouds"), t("홈에서 더합니다. 비밀번호와 로그인은 이 기기 안에 암호화해 둡니다.", "Add them on the home screen. Passwords and sign-ins are stored encrypted on this device.")) {
        NetUi.places().forEach { n -> Pickable(n.icon, n.title, n.sub) { NetUi.sheet = NetUi.S.Manage(n.key) } }
        SubButton(t("더하기", "Add"), icon = Icons.Outlined.AddLink) { NetUi.add() }
        OnOff(t("다른 앱의 파일 고르기에 보이기", "Show in other apps' file pickers"), t("더해 둔 곳이 폰의 저장소처럼 나옵니다. 다른 앱은 직접 고른 파일만 볼 수 있습니다", "Your places appear like storage on the phone. Other apps only get the files you pick"), on) { on = it; Net.shown = it }
    }
}
