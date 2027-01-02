package com.namulabs.zipnow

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
import androidx.compose.material.icons.automirrored.outlined.InsertDriveFile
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
import com.namulabs.zipnow.core.Kind
import java.text.DateFormat
import java.util.Date

internal fun volIcon(k: VolKind) = when (k) { VolKind.INTERNAL -> Icons.Outlined.PhoneAndroid; VolKind.SD -> Icons.Outlined.SdCard; VolKind.USB -> Icons.Outlined.Usb }
internal fun fileIcon(name: String): ImageVector = when (Kind.of(name)) { Kind.IMAGE -> Icons.Outlined.Image; Kind.VIDEO -> Icons.Outlined.Movie; Kind.AUDIO -> Icons.Outlined.MusicNote; Kind.ARCHIVE -> Icons.Outlined.FolderZip; Kind.APP -> Icons.Outlined.Android
    else -> if (name.endsWith(".pdf", true)) Icons.Outlined.PictureAsPdf else if (Kind.isText(name) || Kind.of(name) == Kind.DOC) Icons.Outlined.Description else Icons.AutoMirrored.Outlined.InsertDriveFile }
private var dates: Pair<java.util.Locale, DateFormat>? = null
/** 짧은 날짜 · 시각을 앱 언어로. 형식은 하나를 만들어 돌려 쓴다 (줄마다 새로 만들면 큰 목록이 끊긴다) */
@Synchronized internal fun dateText(t: Long): String {
    if (t <= 0) return ""
    val sys = java.util.Locale.getDefault(); val l = if (isKo()) java.util.Locale.KOREA else if (sys.language == "ko") java.util.Locale.US else sys
    val f = dates?.takeIf { it.first == l }?.second ?: DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT, l).also { dates = l to it }
    return f.format(Date(t))
}

/* ───────────── 홈: 압축 · 풀기 + 저장소 + 최근 ───────────── */

@Composable
internal fun Home(act: MainActivity) {
    val p = LocalPal.current
    val ctx = LocalContext.current
    val open = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { u -> if (u != null) { act.askNotif(); openArchive(ctx, u) } }
    Page("PackRat", t("압축하고, 두 창으로 옮기고, 공간을 비웁니다", "Archive, move files between two panes, free up space"), null, full = true) {
        LazyVerticalGrid(GridCells.Adaptive(280.dp), Modifier.fillMaxSize(), contentPadding = PaddingValues(start = 16.dp, end = 16.dp, bottom = 24.dp), horizontalArrangement = Arrangement.spacedBy(12.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            val all: androidx.compose.foundation.lazy.grid.LazyGridItemSpanScope.() -> GridItemSpan = { GridItemSpan(maxLineSpan) }
            item(span = all) {
                Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    BigAction(Modifier.weight(1f), Icons.Outlined.FolderZip, t("압축하기", "Compress"), t("파일 · 폴더를 골라서", "Pick files or a folder")) { Ui.newCompress(emptyList()) }
                    BigAction(Modifier.weight(1f), Icons.Outlined.Unarchive, t("열기 · 풀기", "Open · Extract"), "ZIP · 7z · RAR · tar") { open.launch(arrayOf("*/*")) }
                }
            }
            item(span = all) { Checks.HomeRow(act) }
            item(span = all) { StashUi.HomeRow(act) }
            item(span = all) { SectionTitle(t("저장소 · 파일", "Storage · Files"), Modifier.padding(top = 8.dp)) }
            items(Storage.vols.toList(), key = { "v" + it.key }) { v -> VolCard(v) { act.askNotif(); if (!Cmd.openVol(v)) Ui.volAsk = v } }
            item(span = all) { Hint(if (!Storage.allAccess) t("저장소를 누르면 접근 방법을 고를 수 있습니다 (모든 파일 접근 · 폴더 하나만).", "Tap a storage to choose how PackRat may access it (All files · one folder).")
                else if (Storage.vols.none { it.kind != VolKind.INTERNAL }) t("SD 카드나 USB 저장소(OTG)를 연결하면 여기에 나옵니다.", "SD cards and USB drives (OTG) show up here when connected.") else t("누르면 파일 화면에서 열립니다.", "Tap to open it in Files.")) }
            if (com.namulabs.zipnow.net.NetUi.places().isNotEmpty()) item(span = all) { SectionTitle(t("서버 · 클라우드", "Servers · Clouds"), Modifier.padding(top = 8.dp)) }
            items(com.namulabs.zipnow.net.NetUi.places(), key = { it.key }) { n -> com.namulabs.zipnow.net.PlaceCard(n) { act.askNotif(); com.namulabs.zipnow.net.NetUi.open(n.key) } }
            item { com.namulabs.zipnow.net.AddCard() }
            item(span = all) {
                Row(Modifier.padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                    SectionTitle(t("최근 압축 파일", "Recent archives"), Modifier.weight(1f))
                    if (Prefs.recents.isNotEmpty()) QuietButton(t("모두 지우기", "Clear")) { Prefs.clearRecents() }
                }
            }
            if (Prefs.recents.isEmpty()) item(span = all) {
                Hint(t("아직 없습니다. 연 압축 파일과 만든 압축 파일이 여기에 나옵니다.\n다른 앱에서 '공유 › PackRat' 으로 보내면 바로 압축할 수 있어요.",
                       "Nothing yet. Archives you open or create show up here.\nShare files to PackRat from any app to compress them."))
            }
            items(Prefs.recents.toList(), key = { it.uri.toString() }) { r ->
                Box2(onClick = { act.askNotif(); openArchive(ctx, r.uri) }, pad = 12.dp) {
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        Icon(if (r.created) Icons.Outlined.FolderZip else Icons.Outlined.Unarchive, null, tint = p.accent, modifier = Modifier.size(26.dp))
                        Column(Modifier.weight(1f)) {
                            Text(r.name, color = p.text, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text((if (r.created) t("만듦 · ", "Created · ") else t("열어 봄 · ", "Opened · ")) + dateText(r.time), fontSize = 12.sp, color = p.sub)
                        }
                        IconBtn(Icons.Filled.Close, t("목록에서 빼기", "Remove from list"), tint = p.sub) { Prefs.removeRecent(r) }
                    }
                }
            }
        }
    }
}

@Composable
internal fun VolCard(v: Vol, onClick: () -> Unit) {
    val p = LocalPal.current
    Box2(onClick = onClick) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Icon(volIcon(v.kind), null, tint = p.accent, modifier = Modifier.size(28.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(5.dp)) {
                Text(v.name + if (v.readOnly) t(" (읽기 전용)", " (read-only)") else "", color = p.text, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                if (v.total > 0) { Bar((1f - v.free.toFloat() / v.total).coerceIn(0f, 1f), color = if (v.free < v.total / 10) p.warn else p.accent); Text(Storage.label(v), fontSize = 12.sp, color = p.sub) }
            }
            Icon(Icons.Filled.ChevronRight, null, tint = p.sub)
        }
    }
}

@Composable
private fun BigAction(modifier: Modifier, icon: ImageVector, title: String, sub: String, onClick: () -> Unit) {
    val p = LocalPal.current
    Surface(modifier.heightIn(min = 128.dp).clip(Shape).clickable(onClick = onClick), shape = Shape, color = p.surface, border = if (p.dark && !p.paper) null else androidx.compose.foundation.BorderStroke(1.dp, p.border)) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            Box(Modifier.size(44.dp).clip(RoundedCornerShape(12.dp)).background(p.accent), contentAlignment = Alignment.Center) { Icon(icon, null, tint = p.onAccent, modifier = Modifier.size(26.dp)) }
            Column {
                Text(title, fontWeight = FontWeight.Bold, fontSize = 17.sp, color = p.text)
                Text(sub, fontSize = 12.sp, lineHeight = 16.sp, color = p.sub, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

/** 접근 권한이 없는 저장소: 모든 파일 접근(권장) 또는 SAF 로 폴더 하나 */
@Composable
internal fun VolAccessDialog(act: MainActivity, v: Vol) {
    val p = LocalPal.current
    Sheet(onDismiss = { Ui.volAsk = null }) {
        SheetTitle(v.name, volIcon(v.kind))
        Text(t("파일을 두 창으로 옮기고, 그 자리에서 압축 · 풀기를 하고, 공간을 차지하는 파일을 찾으려면 저장소에 접근할 권한이 필요합니다. PackRat 은 파일을 어디로도 보내지 않습니다.",
               "To move files between two panes, compress or extract in place, and find what fills your storage, PackRat needs access to it. PackRat never sends your files anywhere."), fontSize = 13.sp, color = p.sub)
        MainButton(if (Build.VERSION.SDK_INT >= 30) t("모든 파일 접근 허용 (권장)", "Allow All files access (recommended)") else t("저장소 권한 허용", "Allow storage access"), Modifier.fillMaxWidth()) { Ui.volAsk = null; act.askAllAccess(v) }
        if (Build.VERSION.SDK_INT >= 30)
            Text(t("설정 화면에서 PackRat 을 켜고 돌아오세요. 내부 저장소 · SD 카드 · USB 를 모두 볼 수 있습니다.",
                   "Turn PackRat on in the screen that opens, then come back. Internal storage, SD cards and USB drives all become browsable."), fontSize = 12.sp, color = p.sub)
        SubButton(t("이 저장소에서 폴더 하나만 허용", "Allow just one folder on this storage"), Modifier.fillMaxWidth()) { Ui.volAsk = null; act.pickSaf(v) }
        Text(t("시스템 폴더 고르기 화면에서 폴더를 고르면 그 폴더 안만 봅니다 (USB · SD 카드는 맨 위 폴더도 고를 수 있음).",
               "Pick a folder in the system picker and PackRat sees only inside it (USB drives and SD cards also allow the top folder)."), fontSize = 12.sp, color = p.sub)
        SheetButtons { QuietButton(t("취소", "Cancel")) { Ui.volAsk = null } }
    }
}
