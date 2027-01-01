package com.namulabs.zipnow

import com.namulabs.zipnow.core.ZipPass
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
import androidx.compose.material.icons.automirrored.outlined.NoteAdd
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

internal fun levelNames() = listOf(t("빠르게", "Fast"), t("보통", "Normal"), t("작게", "Small"))
internal fun fmtHint(f: Fmt) = when (f) {
    Fmt.ZIP -> t("어디서나 열리는 기본 형식 · 모든 코어로 동시에 압축 · 암호(AES-256) 가능", "Opens anywhere · uses every core · AES-256 password")
    Fmt.SEVENZ -> t("가장 작게 (LZMA2) · 느림", "Smallest (LZMA2) · slower")
    Fmt.TXZ -> t("작게 (xz) · 리눅스용", "Small (xz) · for Linux")
    Fmt.TGZ -> t("빠름 (gzip) · 리눅스용", "Fast (gzip) · for Linux")
    Fmt.TBZ2 -> t("bzip2 · 리눅스용", "bzip2 · for Linux")
    else -> t("압축하지 않고 묶기만", "Bundle only, no compression")
}

@Composable
internal fun CompressScreen(act: MainActivity) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    BackHandler { Ui.back() }
    val files = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { l -> Ui.addPicks(l.map { pickOf(ctx, it, false) }) }
    val folder = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { u -> if (u != null) Ui.addPicks(listOf(pickOf(ctx, u, true))) }
    val save = rememberLauncherForActivityResult(CreateDoc()) { u -> if (u != null) startCompress(ctx, u) }
    var showPw by remember { mutableStateOf(false) }; var badPw by remember { mutableStateOf(false) }; var more by remember { mutableStateOf(Ui.password.isNotEmpty()) }
    val scope = rememberCoroutineScope()
    val n = Ui.picks.size; val sum = Ui.picks.sumOf { it.size.coerceAtLeast(0) }
    Page(t("압축하기", "Compress"), if (n == 0) t("넣을 파일이나 폴더를 고르세요.", "Pick files or a folder to put in.") else t("${n}개를 ${Ui.fmt.label} 로 묶습니다.", "${if (n == 1) "1 item" else "$n items"} into ${Ui.fmt.label}."), { Ui.back() }, dock = {
        Dock(if (sum > 0) sizeText(sum) else null) {
            MainButton(t("압축하기", "Compress"), icon = Icons.Outlined.FolderZip, enabled = n > 0 && !Work.running) {
                act.askNotif()
                val name = (cleanPath(Ui.outName.trim())?.replace('/', '_') ?: defaultArchiveName(Ui.picks)) + "." + Ui.fmt.ext
                val at = when (Ui.saveTo) { "here" -> Ui.saveHere; "there" -> Ui.saveThere; else -> null }
                if (at != null) scope.launch {
                    withContext(Dispatchers.IO) { runCatching { createIn(at, name) } }.onSuccess { startCompress(ctx, it) }.onFailure { Toast.makeText(ctx, errorText(it), Toast.LENGTH_LONG).show() }
                } else save.launch(name to Ui.fmt.mime)
            }
        }
    }) {
        Section(t("넣을 것", "Items")) {
            Ui.picks.take(200).forEach { k ->
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    Icon(if (k.tree) Icons.Filled.Folder else fileIcon(k.name), null, tint = if (k.tree) p.accent else p.sub, modifier = Modifier.size(22.dp))
                    Column(Modifier.weight(1f)) {
                        Text(k.name, color = p.text, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Text(if (k.tree) t("폴더 (안의 것 모두)", "Folder (everything inside)") else sizeText(k.size), fontSize = 12.sp, color = p.sub)
                    }
                    IconBtn(Icons.Filled.Close, t("빼기", "Remove"), tint = p.sub) { Ui.picks.remove(k) }
                }
            }
            if (n > 200) Hint(t("… 외 ${n - 200}개", "… and ${n - 200} more"))
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                SubButton(t("파일 추가", "Add files"), icon = Icons.AutoMirrored.Outlined.NoteAdd) { files.launch(arrayOf("*/*")) }
                SubButton(t("폴더 추가", "Add folder"), icon = Icons.Outlined.CreateNewFolder) { folder.launch(null) }
            }
        }
        Section(t("파일 이름 · 저장할 곳", "Name · where to save")) {
            Input(Ui.outName, { Ui.outName = it }, suffix = "." + Ui.fmt.ext)
            val here = Ui.saveHere; val there = Ui.saveThere
            if (here != null) Chips(listOfNotNull("here" to t("이 폴더: ", "Here: ") + Places.title(here), there?.let { "there" to t("받는 창: ", "Other pane: ") + Places.title(it) }, "pick" to t("다른 곳 고르기", "Choose elsewhere")), Ui.saveTo) { Ui.saveTo = it }
            Hint(if (Ui.saveTo == "pick" || here == null) t("다음 화면에서 저장할 곳을 고릅니다.", "You'll choose where to save next.") else t("같은 이름이 있으면 \"이름 (2)\" 로 만듭니다.", "If the name exists, \"name (2)\" is used."))
        }
        Section(t("형식", "Format")) { Chips(Fmt.creatable.map { it.name to it.label }, Ui.fmt.name) { k -> Ui.fmt = Fmt.valueOf(k) }; Hint(fmtHint(Ui.fmt)); if (n > 0) SubButton(t("미리 재 보기", "Estimate first"), enabled = !Work.running) { startGuess(ctx, Ui.picks.toList(), Ui.level) } }
        if (!more) QuietButton(if (Ui.fmt == Fmt.ZIP) t("암호 · 압축 수준", "Password · level") else t("압축 수준", "Level"), enabled = Ui.fmt != Fmt.TAR) { more = true }
        if (more && Ui.fmt == Fmt.ZIP) Section(t("암호 (선택)", "Password (optional)")) {
            if (badPw) Hint(t("암호에는 영어 · 숫자 · 특수문자만 쓸 수 있습니다 (한글 · 띄어쓰기 · \" · \\ 는 안 됨).", "Passwords can use English letters, digits and symbols only (no spaces, \" or \\)."), LocalPal.current.bad)      // 칸 위에: 자판이 떠 있어도 보이게
            Input(Ui.password, { x -> val y = ZipPass.typable(x); badPw = y != x; Ui.password = y }, hint = t("비워 두면 암호 없음", "Leave empty for none"), visual = if (showPw) VisualTransformation.None else PasswordVisualTransformation(),
                keys = KeyboardOptions(keyboardType = KeyboardType.Password, autoCorrectEnabled = false), trailing = { IconBtn(if (showPw) Icons.Filled.VisibilityOff else Icons.Filled.Visibility, t("암호 보기", "Show password"), tint = p.sub) { showPw = !showPw } })
            Hint(t("AES-256 으로 암호화합니다. 암호를 잊으면 풀 수 없습니다.", "Encrypted with AES-256. A forgotten password can't be recovered."))
        }
        if (more && Ui.fmt != Fmt.TAR) Section(t("압축 수준", "Level")) { Chips(levelNames().mapIndexed { i, s -> i.toString() to s }, Ui.level.toString()) { Ui.level = it.toInt() } }
    }
}
