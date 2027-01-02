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
import androidx.compose.material.icons.automirrored.outlined.FactCheck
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
internal fun ArchiveScreen(act: MainActivity, info: ArchiveInfo) {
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
        startExtract(ctx, info, { destOf(ctx, h) }, s, if (s == null) "" else Ui.folder)
        if (s != null) sel.clear()
    }
    BackHandler { if (Ui.folder.isNotEmpty()) { Ui.folder = Ui.folder.substringBeforeLast('/', ""); sel.clear() } else Ui.back() }
    val children = tree[Ui.folder].orEmpty()
    val ratio = if (info.unpacked > 0 && info.size > 0) " · " + sizeText(info.unpacked) + " → " + sizeText(info.size) else if (info.size > 0) " · " + sizeText(info.size) else ""
    Page(info.name, info.fmt.label + t(" · 파일 ${info.files}개", " · ${nf(info.files)}") + ratio + if (info.cp949) t(" · 옛 한국어(CP949) 이름", " · legacy Korean (CP949) names") else "", { Ui.back() }, full = true, actions = {
        if (info.encrypted) Icon(Icons.Filled.Lock, t("암호", "Encrypted"), tint = p.warn, modifier = Modifier.padding(end = 12.dp).size(20.dp))
        if (StashUi.canNote(info, here)) IconBtn(Icons.Outlined.EditNote, t("메모", "Note")) { StashUi.editNote(info, here!!) }
        IconBtn(Icons.Outlined.Widgets, t("나눠 두기", "Stash in pieces")) { StashUi.split = StashUi.Job(info.uri, info.name, info.size, here) }
        if (here != null) IconBtn(Icons.Outlined.VerticalSplit, t("파일 화면에서 열기 (넣기 · 지우기 · 이름 바꾸기)", "Open in Files (add, delete, rename)")) {
            val box = info.uri.path?.takeIf { info.uri.scheme == "file" }?.let { com.namulabs.zipnow.core.VPath(com.namulabs.zipnow.core.LocalFs, it) } ?: (here / info.name)
            Cmd.open(here, focus = info.name); Cmd.enterArchive(ctx, Cmd.pane, box, info.password)
        }
    }, dock = {
        if (sel.isNotEmpty()) Dock(t("${sel.size}개 고름", "${sel.size} selected")) {
            QuietButton(t("해제", "Clear")) { sel.clear() }
            SubButton(if (here != null) t("다른 곳에…", "Elsewhere…") else t("고른 것 풀기", "Extract selected"), enabled = !Work.running) { act.askNotif(); pending = sel.toSet(); pickDest.launch(null) }
            if (here != null) MainButton(t("여기에 풀기", "Extract here"), enabled = !Work.running) { extractHere(sel.toSet()) }
        } else Dock(null) {
            SubButton(t("검사", "Test"), icon = Icons.AutoMirrored.Outlined.FactCheck, enabled = !Work.running) { act.askNotif(); Checks.start(ctx, listOf(info.uri), Ui.here, listOfNotNull(info.password)) }
            if (here != null) SubButton(t("다른 곳에…", "Elsewhere…"), enabled = !Work.running) { act.askNotif(); pending = null; pickDest.launch(null) }
            MainButton(if (here != null) t("여기에 풀기", "Extract here") else t("모두 풀기", "Extract all"), icon = Icons.Outlined.Unarchive, enabled = !Work.running) { if (here != null) extractHere(null) else { act.askNotif(); pending = null; pickDest.launch(null) } }
        }
    }) {
        Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            val parts = if (Ui.folder.isEmpty()) emptyList() else Ui.folder.split('/')
            QuietButton(baseName(info.name)) { Ui.folder = ""; sel.clear() }
            parts.forEachIndexed { i, s ->
                Icon(Icons.Filled.ChevronRight, null, tint = p.sub, modifier = Modifier.size(18.dp))
                QuietButton(s) { Ui.folder = parts.take(i + 1).joinToString("/"); sel.clear() }
            }
        }
        // 온전하지 않은 목록이면 여는 순간 알림 (풀거나 검사할 때만이 아니라)
        info.broken?.let { Hint(it + ". " + t("찾은 것만 보이고, 고칠 수는 없습니다", "Only what was found is shown, and it can't be edited"), p.warn, Modifier.padding(horizontal = 16.dp, vertical = 4.dp)) }
        if (info.finds.isNotEmpty() || info.note.isNotEmpty()) StashUi.Finds(info, here)
        LazyColumn(Modifier.weight(1f), contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp)) {
            if (Ui.folder.isNotEmpty()) item {
                Row(Modifier.fillMaxWidth().clip(Btn).clickable { Ui.folder = Ui.folder.substringBeforeLast('/', ""); sel.clear() }.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Filled.ArrowUpward, null, tint = p.sub); Spacer(Modifier.width(16.dp)); Text(t("위로", "Up"), color = p.sub)
                }
            }
            if (children.isEmpty()) item { Nothing(t("이 폴더에는 아무것도 없습니다.", "Nothing in this folder.")) }
            items(children, key = { it.path + if (it.dir) "/" else "" }) { n ->
                val checked = n.path in sel
                Row(Modifier.fillMaxWidth().marked(checked).clickable { if (n.dir) { Ui.folder = n.path; sel.clear() } else if (checked) sel.remove(n.path) else sel.add(n.path) }
                    .heightIn(min = 52.dp).padding(start = 4.dp, end = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Box(Modifier.size(48.dp).clickable { if (checked) sel.remove(n.path) else sel.add(n.path) }, contentAlignment = Alignment.Center) { Tick(checked) }
                    Icon(if (n.dir) Icons.Filled.Folder else fileIcon(n.name), null, tint = if (n.dir) p.accent else p.sub, modifier = Modifier.size(24.dp))
                    Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f)) {
                        Text(n.name, color = p.text, maxLines = 2, overflow = TextOverflow.Ellipsis, fontSize = 15.sp)
                        Text(if (n.dir) t("항목 ${n.count}개 · ", "${n.count} items · ") + sizeText(n.size) else sizeText(n.size), fontSize = 12.sp, color = p.sub)
                    }
                    if (n.dir) Icon(Icons.Filled.ChevronRight, null, tint = p.sub)
                }
            }
            item { Hint(t("모두 풀기: 맨 위 항목이 하나면 그대로, 여럿이면 '${baseName(info.name)}' 새 폴더에 풉니다.", "Extract all: a single top item goes in as it is, several go into a new '${baseName(info.name)}' folder."), modifier = Modifier.padding(16.dp)) }
        }
    }
}
