package com.namulabs.zipnow

import android.widget.Toast
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.transformable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.*
import androidx.compose.material.icons.filled.*
import androidx.compose.material.icons.outlined.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/* ───────────── 보기 · 편집: 글 · 16진수 · 그림 · 동영상 · 소리 ───────────── */

internal object View {
    enum class Mode { TEXT, HEX, EDIT, IMAGE, MEDIA }
    var at by mutableStateOf<VPath?>(null); var size = 0L
    /** 실제로 읽는 파일 (압축 파일 안 · 셸로 보는 것은 앱 임시 폴더에 꺼낸 것) */
    var src by mutableStateOf<VPath?>(null)
    var mode by mutableStateOf(Mode.TEXT); var err by mutableStateOf<String?>(null); var info by mutableStateOf<TextFile.Info?>(null)
    var pics by mutableStateOf<List<VPath>>(emptyList())
    /** 그림을 전체 화면으로 */
    var immersive by mutableStateOf(false)
    const val EDIT_MAX = 512 * 1024L

    fun open(ctx: android.content.Context, p: VPath, edit: Boolean = false) {
        at = p; src = null; err = null; info = null; pics = emptyList(); immersive = false
        val k = Kind.of(p.name); mode = if (edit) Mode.EDIT else when (k) { Kind.IMAGE -> Mode.IMAGE; Kind.VIDEO, Kind.AUDIO -> Mode.MEDIA; else -> Mode.TEXT }
        Ui.go(Scr.VIEW)
        Queue.scope.launch {
            try {
                val r = withContext(Dispatchers.IO) {
                    val e = p.stat() ?: throw java.io.FileNotFoundException(t("파일이 없습니다", "The file is gone")); size = e.size
                    val s = if (p.fs === LocalFs || p.fs.remote && (k == Kind.VIDEO || k == Kind.AUDIO) || p.fs is SafFs && (k == Kind.IMAGE || k == Kind.VIDEO || k == Kind.AUDIO)) p else if (p.fs is SafFs && runCatching { p.fs.seek(p.path)?.close() != null }.getOrDefault(false)) p else VPath(LocalFs, Places.cacheCopy(p).path)
                    val i = if (mode == Mode.TEXT || mode == Mode.EDIT) s.fs.read(s.path).use { x -> val b = ByteArray(65536); var n = 0; while (n < b.size) { val c = x.read(b, n, b.size - n); if (c < 0) break; n += c }; TextFile.detect(b.copyOf(n), n < b.size) } else null
                    s to i
                }
                if (at !== p) return@launch
                info = r.second
                if (r.second?.binary == true) mode = Mode.HEX
                if (mode == Mode.EDIT && size > EDIT_MAX) { mode = Mode.TEXT; Cmd.say(t("512KB 까지만 편집할 수 있어 보기로 엽니다", "Only files up to 512 KB can be edited; opened for viewing")) }
                if (mode == Mode.IMAGE) pics = if (p.fs === LocalFs || p.fs is SafFs) Cmd.pane.rows.orEmpty().filter { !it.ent.dir && Kind.of(it.ent.name) == Kind.IMAGE }.map { Cmd.pane.path(it) }.takeIf { l -> l.any { it.key == p.key } } ?: listOf(p) else listOf(r.first)
                src = r.first
            } catch (e: Exception) { if (at === p) err = Transfer.reason(e) }
        }
    }
    fun leave() { immersive = false; Ui.back() }
}

@Composable
internal fun ViewScreen(act: MainActivity) {
    val at = View.at ?: return; val src = View.src; val p = LocalPal.current
    if (View.mode == View.Mode.EDIT && src != null) { EditView(at, src); return }
    BackHandler { if (View.immersive) View.immersive = false else View.leave() }
    if (View.mode == View.Mode.IMAGE && src != null) { ImageView(act); return }
    if (View.mode == View.Mode.MEDIA && src != null) { MediaScreen(act, at, src); return }
    var find by remember(at) { mutableStateOf<String?>(null) }; var cs by remember(View.info) { mutableStateOf(View.info?.charset ?: Charsets.UTF_8) }; var menu by remember { mutableStateOf(false) }
    val st = androidx.compose.foundation.lazy.rememberLazyListState(); val scope = rememberCoroutineScope(); val ctx = LocalContext.current
    val doc = remember(src, cs) { src?.let { TextDoc(it, View.size, cs, if (cs == View.info?.charset) View.info?.bom ?: 0 else 0) } }
    DisposableEffect(doc) { onDispose { doc?.close() } }
    Page(at.name, sizeText(View.size) + if (View.mode == View.Mode.TEXT) " · " + TextFile.name(cs) else t(" · 16진수", " · hex"), { View.leave() }, full = true, actions = {
        if (View.mode == View.Mode.TEXT) IconBtn(Icons.Filled.Search, t("글에서 찾기", "Find in text"), tint = p.sub) { find = if (find == null) "" else null }
        if (View.mode == View.Mode.TEXT && at.fs.writable && at.fs !is ArchiveFs) IconBtn(Icons.Outlined.EditNote, t("편집", "Edit"), tint = p.sub) { if (View.size > View.EDIT_MAX) Cmd.say(t("512KB 까지만 편집할 수 있습니다", "Only files up to 512 KB can be edited")) else View.mode = View.Mode.EDIT }
        Box { IconBtn(Icons.Filled.MoreVert, t("더보기", "More"), tint = p.sub) { menu = true }
            DropdownMenu(menu, { menu = false }, containerColor = p.surface) {
                DropdownMenuItem({ Text(if (View.mode == View.Mode.HEX) t("글로 보기", "View as text") else t("16진수로 보기", "View as hex")) }, { menu = false; View.mode = if (View.mode == View.Mode.HEX) View.Mode.TEXT else View.Mode.HEX })
                DropdownMenuItem({ Text(t("다른 앱으로 열기", "Open with")) }, { menu = false; openWith(ctx, at) }); DropdownMenuItem({ Text(t("공유", "Share")) }, { menu = false; share(ctx, listOf(at)) })
                if (View.mode == View.Mode.TEXT) { HorizontalDivider(); listOf(Charsets.UTF_8, TextFile.CP949, Charsets.UTF_16LE, Charsets.ISO_8859_1).forEach { c -> DropdownMenuItem({ Text(TextFile.name(c)) }, { menu = false; cs = c }, leadingIcon = { Icon(if (cs == c) Icons.Filled.RadioButtonChecked else Icons.Filled.RadioButtonUnchecked, null) }) } }
            } }
    }) {
        if (View.err != null) { Nothing(View.err!!); return@Page }
        if (doc == null) { Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) { Waiting() }; return@Page }
        if (find != null) { var busy by remember { mutableStateOf(false) }
            fun next() { val q = find!!; if (q.isEmpty() || busy) return; busy = true; scope.launch { val from = st.firstVisibleItemIndex; val i = withContext(Dispatchers.IO) { val n = doc.chunks; (1..n).map { (from + it) % n }.firstOrNull { doc.text(it).contains(q, true) } }; busy = false; if (i == null) Cmd.say(t("찾은 글이 없습니다", "Not found")) else st.scrollToItem(i) } }
            Input(find!!, { find = it }, Modifier.padding(horizontal = 12.dp, vertical = 4.dp), hint = t("찾을 글", "Find"), keys = KeyboardOptions(imeAction = androidx.compose.ui.text.input.ImeAction.Search), actions = androidx.compose.foundation.text.KeyboardActions(onSearch = { next() }), trailing = { QuietButton(if (busy) "…" else t("다음", "Next")) { next() } }) }
        BoxWithConstraints(Modifier.weight(1f).fillMaxWidth()) {
            val hex = View.mode == View.Mode.HEX; val per = if (maxWidth > 620.dp) 16 else 8; val mono = androidx.compose.ui.text.font.FontFamily.Monospace
            if (View.size == 0L) Nothing(t("빈 파일입니다.", "The file is empty."))
            else if (!hex && doc.chunks == 0) Nothing(t("이 글자 방식은 8MB 까지만 볼 수 있습니다. 16진수로 보세요.", "This encoding can be viewed up to 8 MB. Use hex view."))
            else androidx.compose.foundation.text.selection.SelectionContainer { LazyColumn(Modifier.fillMaxSize(), state = st, contentPadding = PaddingValues(horizontal = 14.dp, vertical = 8.dp)) {
                if (hex) items(((View.size + TextDoc.HEX - 1) / TextDoc.HEX).coerceAtMost(Int.MAX_VALUE.toLong()).toInt(), key = { "h$it" }) { i ->
                    val s by produceState<String?>(doc.hexHit(i, per), i, per) { if (value == null) value = withContext(Dispatchers.IO) { doc.hex(i, per) } }
                    Text(s ?: "\n".repeat(TextDoc.HEX / per - 1), fontFamily = mono, fontSize = if (per == 16) 13.sp else 12.sp, lineHeight = 18.sp, color = p.text, softWrap = false)
                } else items(doc.chunks, key = { it }) { i ->
                    val s by produceState(doc.textHit(i), i) { if (value == null) value = withContext(Dispatchers.IO) { doc.text(i) } }
                    val q = find
                    if (s == null) Spacer(Modifier.height(900.dp)) else Text(if (q.isNullOrEmpty()) androidx.compose.ui.text.AnnotatedString(s!!) else mark(s!!, q, p.marker), Modifier.fillMaxWidth(), fontSize = 14.sp, lineHeight = 20.sp, color = p.text, fontFamily = mono)
                }
            } }
        }
    }
}
private fun mark(s: String, q: String, c: Color) = androidx.compose.ui.text.buildAnnotatedString { append(s); var i = s.indexOf(q, 0, true); while (i >= 0) { addStyle(androidx.compose.ui.text.SpanStyle(background = c), i, i + q.length); i = s.indexOf(q, i + q.length, true) } }

/** 큰 글 파일을 8KB 조각으로: 화면에 보이는 것만 읽는다. 조각은 줄 끝에서 나눈다 */
private class TextDoc(val src: VPath, val size: Long, val cs: java.nio.charset.Charset, val bom: Int) {
    private val wide = cs == Charsets.UTF_16LE || cs == Charsets.UTF_16BE
    val chunks: Int = if (wide) (if (size <= 8L shl 20) ((size + C - 1) / C).toInt() else 0) else ((size - bom + C - 1) / C).coerceAtMost(Int.MAX_VALUE.toLong()).toInt().coerceAtLeast(if (size > 0) 1 else 0)
    private val cache = android.util.LruCache<String, String>(80)
    private var ch: java.nio.channels.SeekableByteChannel? = null
    @Synchronized private fun at(pos: Long, n: Int): ByteArray {
        val c = ch ?: (src.fs.seek(src.path) ?: throw java.io.IOException("seek")).also { ch = it }
        c.position(pos); val b = java.nio.ByteBuffer.allocate(n); while (b.hasRemaining()) if (c.read(b) <= 0) break
        return b.array().copyOf(b.position())
    }
    @Synchronized fun close() { runCatching { ch?.close() }; ch = null }
    fun textHit(i: Int): String? = cache.get("t$i")
    fun text(i: Int): String = cache.get("t$i") ?: runCatching {
        val from = bom + i.toLong() * C
        if (wide) String(at(from, C), cs)
        else {
            // 앞 조각의 끝 줄이 넘어온 만큼 건너뛰고, 내 끝 줄은 다음 줄바꿈까지 (한 줄이 아주 길면 64KB 에서 자름)
            val b = at(from, C + MORE); val start = if (i == 0) 0 else { val prev = at(from - 1, 1); if (prev.isNotEmpty() && prev[0] == NL) 0 else b.indexOf(NL).let { if (it < 0) (if (b.size > C) C else b.size) else it + 1 } }
            val end = if (b.size <= C) b.size else { var k = C - 1; if (b[k] != NL) { k = C; while (k < b.size && b[k] != NL) k++ }; minOf(k + 1, b.size) }
            if (start >= end || start > C) "" else String(b, start, end - start, cs)
        }.replace("\r\n", "\n").trimEnd('\n')
    }.getOrElse { t("(읽지 못했습니다)", "(couldn't read)") }.also { cache.put("t$i", it) }
    fun hexHit(i: Int, per: Int): String? = cache.get("h$per/$i")
    fun hex(i: Int, per: Int): String = cache.get("h$per/$i") ?: runCatching { val b = at(i.toLong() * HEX, HEX); buildString { for (r in b.indices step per) { if (r > 0) append('\n'); append("%08X  ".format(i.toLong() * HEX + r)); for (k in 0 until per) { if (r + k < b.size) append("%02X ".format(b[r + k])) else append("   "); if (k == per / 2 - 1) append(' ') }; append(' '); for (k in r until minOf(r + per, b.size)) append(b[k].toInt().let { if (it in 32..126) it.toChar() else '.' }) } } }.getOrElse { "?" }.also { cache.put("h$per/$i", it) }
    companion object { const val C = 8192; const val MORE = 65536; const val HEX = 512; const val NL = '\n'.code.toByte() }
}

@Composable
private fun EditView(at: VPath, src: VPath) {
    val p = LocalPal.current; val scope = rememberCoroutineScope()
    var v by remember(at) { mutableStateOf<androidx.compose.ui.text.input.TextFieldValue?>(null) }; var saved by remember(at) { mutableStateOf("") }; var ask by remember { mutableStateOf(false) }; var busy by remember { mutableStateOf(false) }
    val undo = remember(at) { ArrayList<androidx.compose.ui.text.input.TextFieldValue>() }; val redo = remember(at) { ArrayList<androidx.compose.ui.text.input.TextFieldValue>() }; var n by remember { mutableIntStateOf(0) }
    val i = View.info ?: TextFile.Info(Charsets.UTF_8, 0, false, false)
    LaunchedEffect(at) { val s = withContext(Dispatchers.IO) { runCatching { src.fs.read(src.path).use { it.readBytes() }.let { b -> String(b, i.bom, b.size - i.bom, i.charset) }.replace("\r\n", "\n") }.getOrNull() }; if (s == null) View.err = "?" else { saved = s; v = androidx.compose.ui.text.input.TextFieldValue(s) } }
    val dirty = v != null && v!!.text != saved
    fun save(then: () -> Unit = {}) { val s = v?.text ?: return; busy = true; scope.launch {
        val cs = if (i.charset.newEncoder().canEncode(s)) i.charset else Charsets.UTF_8
        val e = withContext(Dispatchers.IO) { runCatching {
            val b = (if (cs == i.charset) src.fs.read(src.path).use { x -> ByteArray(i.bom).also { k -> x.read(k) } } else ByteArray(0)) + (if (i.crlf) s.replace("\n", "\r\n") else s).toByteArray(cs)
            // 임시 이름으로 다 쓴 뒤 바꾼다 → 도중에 꺼져도 원래 글이 남는다
            val part = at.parent!! / (Guard.PART + "edit-" + System.nanoTime().toString(36)); com.namulabs.zipnow.core.Leftover.begin(part)
            try { at.fs.write(part.path).use { o -> o.write(b); at.fs.sync(o) }; if (!at.fs.move(part.path, at.path, true)) at.fs.write(at.path).use { it.write(b) } } finally { runCatching { if (part.exists()) part.fs.delete(part.path) } }
        }.exceptionOrNull() }
        busy = false
        if (e != null) Cmd.say(Transfer.reason(e)) else { saved = s; Cmd.tick++; Cmd.say(if (cs != i.charset) t("저장했습니다 (UTF-8 로 바꿔서)", "Saved (changed to UTF-8)") else t("저장했습니다", "Saved")); then() }
    } }
    fun leave() { if (dirty) ask = true else View.leave() }
    BackHandler { leave() }
    Page(at.name, TextFile.name(i.charset) + (if (i.crlf) " · CRLF" else " · LF") + if (dirty) t(" · 저장 안 됨", " · not saved") else "", { leave() }, full = true, actions = {
        @Suppress("UNUSED_EXPRESSION") n
        IconBtn(Icons.AutoMirrored.Outlined.Undo, t("되돌리기", "Undo"), enabled = undo.isNotEmpty(), tint = p.sub) { v?.let { redo += it }; v = undo.removeAt(undo.size - 1); n++ }
        IconBtn(Icons.AutoMirrored.Outlined.Redo, t("다시 하기", "Redo"), enabled = redo.isNotEmpty(), tint = p.sub) { v?.let { undo += it }; v = redo.removeAt(redo.size - 1); n++ }
        MainButton(t("저장", "Save"), enabled = dirty && !busy) { save() }; Spacer(Modifier.width(8.dp))
    }) {
        val x = v
        if (x == null) Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) { Waiting() }
        else androidx.compose.foundation.text.BasicTextField(x, { new -> if (new.text != x.text) { if (undo.isEmpty() || kotlin.math.abs(undo.last().text.length - new.text.length) > 12 || new.text.endsWith("\n")) { undo += x; if (undo.size > 60) undo.removeAt(0) }; redo.clear(); n++ }; v = new }, Modifier.weight(1f).fillMaxWidth().padding(horizontal = 14.dp),
            textStyle = androidx.compose.ui.text.TextStyle(color = p.text, fontSize = 14.sp, lineHeight = 20.sp, fontFamily = androidx.compose.ui.text.font.FontFamily.Monospace), cursorBrush = androidx.compose.ui.graphics.SolidColor(p.accent), keyboardOptions = KeyboardOptions(autoCorrectEnabled = false))
    }
    if (ask) Sheet({ ask = false }) { SheetTitle(t("저장하지 않은 글이 있습니다", "You have unsaved changes")); SheetButtons { QuietButton(t("버리고 나가기", "Discard"), danger = true) { ask = false; View.leave() }; QuietButton(t("계속 쓰기", "Keep editing")) { ask = false }; MainButton(t("저장하고 나가기", "Save and leave")) { ask = false; save { View.leave() } } } }
}

/* ── 그림 ── */

@Composable
private fun ImageView(act: MainActivity) {
    val p = LocalPal.current; val pics = View.pics; val start = remember(pics) { pics.indexOfFirst { it.key == View.at?.key }.coerceAtLeast(0) }
    val pg = androidx.compose.foundation.pager.rememberPagerState(start) { pics.size }; var zoomed by remember { mutableStateOf(false) }
    val cur = pics.getOrNull(pg.currentPage) ?: return
    LaunchedEffect(pg.currentPage) { zoomed = false }
    Box(Modifier.fillMaxSize().background(Color.Black)) {
        androidx.compose.foundation.pager.HorizontalPager(pg, Modifier.fillMaxSize(), userScrollEnabled = !zoomed, key = { pics[it].key }) { i -> ZoomImage(pics[i], { View.immersive = !View.immersive }) { z -> if (i == pg.currentPage) zoomed = z } }
        if (!View.immersive) {
            Row(Modifier.fillMaxWidth().background(Color.Black.copy(alpha = .55f)).padding(4.dp), verticalAlignment = Alignment.CenterVertically) {
                IconBtn(Icons.Filled.Close, t("닫기", "Close"), tint = Color.White) { View.leave() }
                Column(Modifier.weight(1f)) { Text(cur.name, color = Color.White, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis); Text("${pg.currentPage + 1} / ${pics.size}", color = Color.White.copy(alpha = .75f), fontSize = 12.sp) }
                IconBtn(Icons.Outlined.Share, t("공유", "Share"), tint = Color.White) { share(act, listOf(cur)) }
                IconBtn(Icons.Outlined.Info, t("속성", "Properties"), tint = Color.White) { Queue.scope.launch { val e = withContext(Dispatchers.IO) { cur.stat() }; if (e != null) Cmd.dlg = Dlg.Props(listOf(cur to e)) } }
                if (Places.trash(cur) != null) IconBtn(Icons.Outlined.Delete, t("휴지통으로", "Move to bin"), tint = Color.White) { val at = cur; View.pics = pics.filter { it.key != at.key }; View.at = pics.getOrNull(pg.currentPage + 1) ?: pics.getOrNull(pg.currentPage - 1); Cmd.remove(listOf(at), true); if (View.pics.isEmpty()) View.leave() }
            }
        }
    }
    CmdDialogs(act)
}

@Composable
private fun ZoomImage(at: VPath, onTap: () -> Unit, onZoom: (Boolean) -> Unit) {
    var bmp by remember(at.key) { mutableStateOf<androidx.compose.ui.graphics.ImageBitmap?>(null) }; var bad by remember(at.key) { mutableStateOf(false) }
    LaunchedEffect(at.key) { val b = withContext(Dispatchers.IO) { runCatching { Thumbs.decode(2400) { at.fs.read(at.path) } }.getOrNull() }; if (b == null) bad = true else bmp = b.asImageBitmap() }
    var z by remember(at.key) { mutableFloatStateOf(1f) }; var o by remember(at.key) { mutableStateOf(androidx.compose.ui.geometry.Offset.Zero) }; var box by remember { mutableStateOf(androidx.compose.ui.unit.IntSize.Zero) }
    fun lim(x: androidx.compose.ui.geometry.Offset, s: Float) = androidx.compose.ui.geometry.Offset(x.x.coerceIn(-box.width * (s - 1) / 2, box.width * (s - 1) / 2), x.y.coerceIn(-box.height * (s - 1) / 2, box.height * (s - 1) / 2))
    val st = androidx.compose.foundation.gestures.rememberTransformableState { dz, dp, _ -> z = (z * dz).coerceIn(1f, 12f); o = if (z == 1f) androidx.compose.ui.geometry.Offset.Zero else lim(o + dp, z); onZoom(z > 1.02f) }
    Box(Modifier.fillMaxSize().onSizeChanged { box = it }.pointerInput(at.key) { detectTapGestures(onTap = { onTap() }, onDoubleTap = { if (z > 1f) { z = 1f; o = androidx.compose.ui.geometry.Offset.Zero } else z = 3f; onZoom(z > 1f) }) }.transformable(st, canPan = { z > 1f }), contentAlignment = Alignment.Center) {
        val b = bmp
        if (b != null) androidx.compose.foundation.Image(b, at.name, Modifier.fillMaxSize().graphicsLayer { scaleX = z; scaleY = z; translationX = o.x; translationY = o.y }, contentScale = androidx.compose.ui.layout.ContentScale.Fit)
        else if (bad) Column(horizontalAlignment = Alignment.CenterHorizontally) { val ctx = LocalContext.current; Text(t("이 그림 형식은 여기서 볼 수 없습니다", "This picture format can't be shown here"), color = Color.White); TextButton({ openWith(ctx, at) }) { Text(t("다른 앱으로 열기", "Open with"), color = Color.White) } }
        else CircularProgressIndicator(color = Color.White)
    }
}

/* ── 동영상 · 소리 ── */

@Composable
private fun MediaScreen(act: MainActivity, at: VPath, src: VPath) {
    val p = LocalPal.current; val ctx = LocalContext.current; val video = Kind.of(at.name) == Kind.VIDEO
    var ready by remember(src) { mutableStateOf(false) }; var playing by remember(src) { mutableStateOf(false) }; var pos by remember(src) { mutableIntStateOf(0) }; var dur by remember(src) { mutableIntStateOf(0) }; var ratio by remember(src) { mutableFloatStateOf(16f / 9) }; var bad by remember(src) { mutableStateOf(false) }; var speed by remember(src) { mutableFloatStateOf(1f) }; var seeking by remember { mutableStateOf<Float?>(null) }
    val am = remember { ctx.getSystemService(android.media.AudioManager::class.java) }
    val attr = remember { android.media.AudioAttributes.Builder().setUsage(android.media.AudioAttributes.USAGE_MEDIA).setContentType(if (video) android.media.AudioAttributes.CONTENT_TYPE_MOVIE else android.media.AudioAttributes.CONTENT_TYPE_MUSIC).build() }
    val mp = remember(src) { android.media.MediaPlayer() }
    val focus = remember(src) { android.media.AudioFocusRequest.Builder(android.media.AudioManager.AUDIOFOCUS_GAIN).setAudioAttributes(attr).setOnAudioFocusChangeListener { if (it < 0) { runCatching { if (mp.isPlaying) mp.pause() }; playing = false } }.build() }
    fun toggle() { if (!ready) return; if (playing) { mp.pause(); playing = false } else { am.requestAudioFocus(focus); if (dur > 0 && pos >= dur - 300) mp.seekTo(0); mp.start(); if (speed != 1f) runCatching { mp.playbackParams = mp.playbackParams.setSpeed(speed) }; playing = true } }
    DisposableEffect(src) {
        runCatching {
            mp.setAudioAttributes(attr); mp.setOnPreparedListener { ready = true; dur = it.duration.coerceAtLeast(0); toggle() }; mp.setOnCompletionListener { playing = false; pos = dur }; mp.setOnErrorListener { _, _, _ -> bad = true; true }
            mp.setOnVideoSizeChangedListener { _, w, h -> if (w > 0 && h > 0) ratio = w.toFloat() / h }
            mp.setDataSource(ctx, Places.uriOf(src)); mp.prepareAsync()
        }.onFailure { bad = true }
        onDispose { am.abandonAudioFocusRequest(focus); runCatching { mp.release() } }
    }
    val life = androidx.lifecycle.compose.LocalLifecycleOwner.current
    DisposableEffect(life, src) { val ob = androidx.lifecycle.LifecycleEventObserver { _, e -> if (e == androidx.lifecycle.Lifecycle.Event.ON_STOP && playing) toggle() }; life.lifecycle.addObserver(ob); onDispose { life.lifecycle.removeObserver(ob) } }
    LaunchedEffect(playing) { while (playing) { pos = runCatching { mp.currentPosition }.getOrDefault(pos); delay(250) } }
    Page(at.name, sizeText(View.size) + if (dur > 0) " · " + clock(dur) else "", { View.leave() }, full = true, actions = { IconBtn(Icons.AutoMirrored.Outlined.OpenInNew, t("다른 앱으로 열기", "Open with"), tint = p.sub) { openWith(ctx, at) } }) {
        Box(Modifier.weight(1f).fillMaxWidth().background(if (video) Color.Black else Color.Transparent), contentAlignment = Alignment.Center) {
            if (bad) Nothing(t("이 형식은 여기서 재생할 수 없습니다.", "This format can't be played here."), t("다른 앱으로 열기", "Open with")) { openWith(ctx, at) }
            else if (video) androidx.compose.ui.viewinterop.AndroidView({ c -> android.view.SurfaceView(c).apply { keepScreenOn = true; holder.addCallback(object : android.view.SurfaceHolder.Callback { override fun surfaceCreated(h: android.view.SurfaceHolder) { runCatching { mp.setDisplay(h) } }; override fun surfaceChanged(h: android.view.SurfaceHolder, f: Int, w: Int, x: Int) {}; override fun surfaceDestroyed(h: android.view.SurfaceHolder) { runCatching { mp.setDisplay(null) } } }) } }, Modifier.aspectRatio(ratio).clickable { toggle() })
            else Icon(Icons.Outlined.MusicNote, null, Modifier.size(120.dp), tint = p.accent)
        }
        if (!bad) DockBox { Column {
            Slider(seeking ?: if (dur > 0) pos.toFloat() / dur else 0f, { seeking = it }, enabled = ready && dur > 0, onValueChangeFinished = { seeking?.let { pos = (it * dur).toInt(); runCatching { mp.seekTo(pos.toLong(), android.media.MediaPlayer.SEEK_CLOSEST) } }; seeking = null }, colors = SliderDefaults.colors(inactiveTrackColor = p.surface2))
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(clock((seeking?.let { it * dur } ?: pos.toFloat()).toInt()) + " / " + clock(dur), Modifier.weight(1f), fontSize = 13.sp, color = p.sub)
                IconBtn(Icons.Filled.Replay10, t("10초 뒤로", "Back 10 s"), enabled = ready) { pos = (pos - 10000).coerceAtLeast(0); mp.seekTo(pos) }
                IconBtn(if (playing) Icons.Filled.Pause else Icons.Filled.PlayArrow, if (playing) t("멈춤", "Pause") else t("재생", "Play"), tint = p.accent, enabled = ready) { toggle() }
                IconBtn(Icons.Filled.Forward10, t("10초 앞으로", "Forward 10 s"), enabled = ready) { pos = (pos + 10000).coerceAtMost(dur); mp.seekTo(pos) }
                QuietButton("${if (speed == 1f) "1" else speed.toString()}×") { val l = listOf(1f, 1.25f, 1.5f, 2f, 0.75f); speed = l[(l.indexOf(speed) + 1) % l.size]; if (playing) runCatching { mp.playbackParams = mp.playbackParams.setSpeed(speed) } }
            }
        } }
    }
}
private fun clock(ms: Int): String { val s = ms / 1000; return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s % 3600 / 60, s % 60) else "%d:%02d".format(s / 60, s % 60) }
