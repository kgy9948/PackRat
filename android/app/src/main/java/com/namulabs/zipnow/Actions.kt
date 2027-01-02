package com.namulabs.zipnow

import android.content.Context
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.namulabs.zipnow.core.Ent
import com.namulabs.zipnow.core.LocalFs
import com.namulabs.zipnow.core.Paths2
import com.namulabs.zipnow.core.VPath
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

enum class Scr { HOME, COMPRESS, ARCHIVE, SETTINGS, FILES, SETUP, SEARCH, SYNC, RENAME, VIEW, CLEAN, TRASH, CHECK }

/** 암호 묻기 */
class PwAsk(val wrong: Boolean, val onOk: (String) -> Unit)

/** 화면 상태 (회전 · 다시 그리기와 상관없이 유지) */
object Ui {
    /** 지나온 화면. 맨 뒤가 지금 화면 */
    val stack = mutableStateListOf(Scr.HOME)
    val screen: Scr get() = stack.last()
    fun go(s: Scr) { if (s == Scr.FILES) Cmd.ensure(); if (screen == s) return; stack.remove(s); stack += s }
    fun back() { if (stack.size > 1) stack.removeAt(stack.size - 1) }
    fun home() { while (stack.size > 1) stack.removeAt(stack.size - 1) }
    fun swap(s: Scr) { stack.remove(s); if (stack.size > 1) stack[stack.size - 1] = s else stack += s }

    // 압축 화면
    val picks = mutableStateListOf<Pick>()
    var fmt by mutableStateOf(Fmt.ZIP)
    /** 세기와, 직접 골랐을 때의 단계(1~9) */
    var preset by mutableStateOf(Preset.AUTO)
    var level by mutableStateOf(6)
    var password by mutableStateOf("")
    var outName by mutableStateOf("")
    /** 커맨더에서 왔으면 그 폴더와 받는 창의 폴더 (압축 파일을 '여기에 저장') */
    var saveHere by mutableStateOf<VPath?>(null)
    var saveThere by mutableStateOf<VPath?>(null)
    var saveTo by mutableStateOf("here")            // here · there · pick
    // 압축 파일 화면
    var archive by mutableStateOf<ArchiveInfo?>(null)
    var folder by mutableStateOf("")
    val selected = mutableStateListOf<String>()
    var pwAsk by mutableStateOf<PwAsk?>(null)
    /** 압축 파일이 있는 폴더 ('여기에 풀기' 용, 모르면 null) */
    var here by mutableStateOf<VPath?>(null)
    /** 접근 권한이 없는 저장소를 눌렀을 때 묻기 */
    var volAsk by mutableStateOf<Vol?>(null)

    fun newCompress(items: List<Pick>, from: VPath? = null, there: VPath? = null) {
        picks.clear(); picks.addAll(items)
        saveHere = from; saveThere = there?.takeIf { it.key != from?.key && Places.canAsk(it) }; saveTo = if (from != null) "here" else "pick"
        fmt = Prefs.format; preset = Prefs.preset; level = Prefs.ownLevel; password = ""
        outName = if (items.isEmpty()) "" else defaultArchiveName(items)
        go(Scr.COMPRESS)
    }

    fun addPicks(items: List<Pick>) {
        val wasEmpty = picks.isEmpty()
        items.forEach { p -> if (picks.none { it.uri == p.uri }) picks += p }
        if (wasEmpty || outName.isBlank()) outName = defaultArchiveName(picks)
    }

    fun show(info: ArchiveInfo, at: VPath?) { archive = info; folder = ""; selected.clear(); here = at; go(Scr.ARCHIVE) }
}

/** 풀 곳: 진짜 폴더 · 골라 둔 폴더 */
fun destOf(ctx: Context, p: VPath): Dest = when (val f = p.fs) {
    LocalFs -> FileDest(java.io.File(p.path))
    is SafFs -> SafDest(ctx, f.tree, android.provider.DocumentsContract.getDocumentId(f.uri(p.path)))
    else -> if (f.remote) com.namulabs.zipnow.net.NetDest(p) else throw java.io.IOException(t("여기에는 바로 풀 수 없습니다. 복사로 꺼내 주세요", "Can't extract here. Copy the files out instead"))
}
fun pickOf(p: VPath, e: Ent) = Pick(Places.uriOf(p), e.name, e.dir, if (e.dir) -1 else e.size)
/** 폴더 안에 새 파일 (같은 이름이 있으면 "이름 (2)") → 쓸 주소 */
fun createIn(p: VPath, name: String): Uri { val f = p / Paths2.uniqueIn(p, name); if (f.fs.remote) return com.namulabs.zipnow.net.PlacesProvider.create(f); f.fs.write(f.path).close(); return Places.uriOf(f) }

internal fun pwOutcome(e: NeedPassword, retry: (String) -> Unit) = Outcome(
    false, if (e.wrong) t("암호가 맞지 않습니다", "Wrong password") else t("암호가 필요합니다", "Password required"),
    retry = retry, wrongPassword = e.wrong)

internal fun failOutcome(e: Unsupported) = Outcome(false, t("열 수 없습니다", "Can't open"), e.message ?: "")

/** here = 압축 파일이 있는 폴더 (파일 탐색기에서 열었을 때). file:// 이면 알아서 */
fun openArchive(ctx: Context, uri: Uri, password: String? = null, here: VPath? = null) {
    if (displayName(ctx, uri).first.endsWith(com.namulabs.zipnow.core.Stash.EXT, true)) { StashUi.find(ctx, listOf(uri)); return }
    val at = here ?: if (uri.scheme == "file" && Storage.allAccess) uri.path?.let { VPath(LocalFs, it).parent } else null
    Work.start(ctx, t("압축 파일 여는 중", "Opening archive")) { p ->
        try {
            val info = list(ctx, uri, password, p)
            Outcome(true, "", then = { Ui.show(info, at); Prefs.addRecent(ctx, uri, info.name, false) })
        } catch (e: NeedPassword) { pwOutcome(e) { openArchive(ctx, uri, it, at) } }
        catch (e: Unsupported) { failOutcome(e) }
    }
}

/** 풀기: dest = 풀 곳 (고른 폴더 · 여기), selection = null 이면 모두(똑똑하게) */
fun startExtract(ctx: Context, info: ArchiveInfo, dest: () -> Dest, selection: Set<String>?, base: String, password: String? = null) {
    val pw = password ?: info.password
    if (info.encrypted && pw == null) { Ui.pwAsk = PwAsk(false) { startExtract(ctx, info, dest, selection, base, it) }; return }
    Work.start(ctx, t("푸는 중", "Extracting") + " · " + info.name) { p ->
        try {
            extract(ctx, info, pw, dest(), selection, base, p).also { if (pw != null) info.password = pw; Cmd.tick++ }
        } catch (e: BigArchive) { Outcome(false, t("풀지 않았습니다", "Not extracted"), (e.message ?: "") + "\n\n" + t("어디서 받았는지 알고 있을 때만 푸세요.", "Extract it only if you know where it came from."), action = t("그래도 풀기", "Extract anyway"), onAction = { info.bigOk = true; startExtract(ctx, info, dest, selection, base, password) }) }
        catch (e: NeedPassword) { pwOutcome(e) { startExtract(ctx, info, dest, selection, base, it) } }
        catch (e: Unsupported) { failOutcome(e) }
    }
}

/** 파일 탐색기: 고른 압축 파일들을 지금 폴더에 (똑똑하게) 풀기. 암호가 걸린 것은 하나일 때만 묻는다 */
fun startExtractHere(ctx: Context, uris: List<Uri>, place: VPath, password: String? = null) {
    Work.start(ctx, t("여기에 푸는 중", "Extracting here")) { p ->
        var files = 0; var skipped = 0
        val errors = ArrayList<String>()
        for (u in uris) {
            p.check()
            try {
                val info = list(ctx, u, password, p)
                if (info.encrypted && password == null) {
                    if (uris.size == 1) throw NeedPassword(false)
                    errors += info.name + t(" — 암호가 걸려 있어 건너뜀 (하나씩 열어서 푸세요)", " — password protected, skipped (open it to extract)"); continue
                }
                p.bytes.set(0); p.countOut = true
                val r = extract(ctx, info, password, destOf(ctx, place), null, "", p)
                files++
                if (!r.ok) errors += r.errors.map { info.name + ": " + it }
            } catch (e: NeedPassword) {
                if (uris.size == 1) return@start pwOutcome(e) { startExtractHere(ctx, uris, place, it) }
                errors += displayName(ctx, u).first + " — " + t("암호", "password")
            } catch (e: Unsupported) { skipped++; errors += displayName(ctx, u).first + " — " + (e.message ?: "") }
            catch (e: BigArchive) { skipped++; errors += displayName(ctx, u).first + " — " + (e.message ?: "") }
        }
        Cmd.tick++
        Outcome(errors.isEmpty(), if (errors.isEmpty()) t("풀기 완료", "Extracted") else t("일부 항목에 문제가 있습니다", "Some items had problems"),
            t("압축 파일 ${files}개를 '${Places.title(place)}' 에 풀었습니다", "Extracted $files archives into '${Places.title(place)}'"), errors)
    }
}

fun startTest(ctx: Context, info: ArchiveInfo, password: String? = null) {
    val pw = password ?: info.password
    if (info.encrypted && pw == null) { Ui.pwAsk = PwAsk(false) { startTest(ctx, info, it) }; return }
    Work.start(ctx, t("검사하는 중", "Testing") + " · " + info.name) { p ->
        try {
            test(ctx, info, pw, p).also { if (pw != null) info.password = pw }
        } catch (e: NeedPassword) { pwOutcome(e) { startTest(ctx, info, it) } }
        catch (e: Unsupported) { failOutcome(e) }
    }
}

fun startCompress(ctx: Context, out: Uri) {
    val picks = Ui.picks.toList(); val fmt = Ui.fmt; val plan = Presets.of(Ui.preset, Ui.level)
    val pw = Ui.password.takeIf { fmt == Fmt.ZIP && it.isNotEmpty() }
    Work.start(ctx, t("압축하는 중", "Compressing")) { p ->
        val name = displayName(ctx, out).first
        val r = compress(ctx, picks, fmt, plan, pw, out, name, p)
        withContext(Dispatchers.Main) {
            Prefs.addRecent(ctx, out, name, true)
            if (Ui.saveTo == "here" && Ui.saveHere != null) Cmd.pane.reveal = name
            Ui.picks.clear(); Ui.password = ""; Ui.saveHere = null; if (Ui.screen == Scr.COMPRESS) Ui.back()
            Cmd.tick++; Cmd.panes.forEach { it.sel = emptySet() }
        }
        Outcome(r.ok, r.title, r.message, r.errors, action = t("열어 보기", "Open"), onAction = { openArchive(ctx, out, pw) })
    }
}

/** 형식 바꾸기: 임시 폴더에 풀고 → 새 형식으로 같은 폴더에 (원본은 그대로) */
fun convert(ctx: Context, box: VPath, fmt: Fmt, password: String? = null) {
    Work.start(ctx, t("변환하는 중", "Converting") + " · " + box.name) { p ->
        val tmp = java.io.File(ctx.cacheDir, "zn-conv-" + System.nanoTime()).apply { mkdirs() }
        try {
            val info = list(ctx, Places.uriOf(box), password, p)
            if (info.encrypted && password == null) throw NeedPassword(false)
            p.phase = t("푸는 중", "Extracting")
            val x = extract(ctx, info, password ?: info.password, FileDest(tmp), null, "", p)
            if (!x.ok) return@start Outcome(false, t("풀지 못한 항목이 있어 멈췄습니다", "Stopped: some items failed to extract"), "", x.errors)
            val at = box.parent!!; val outName = Paths2.uniqueIn(at, baseName(box.name) + "." + fmt.ext)
            val out = createIn(at, outName)
            val picks = tmp.listFiles().orEmpty().map { f -> Pick(Uri.fromFile(f), f.name, f.isDirectory, if (f.isDirectory) -1 else f.length()) }
            p.phase = t("압축하는 중", "Compressing"); p.bytes.set(0)
            val r = compress(ctx, picks, fmt, Presets.of(Prefs.preset, Prefs.ownLevel), null, out, outName, p)
            withContext(Dispatchers.Main) { Cmd.tick++; Cmd.panes.forEach { it.sel = emptySet() } }
            Outcome(r.ok, if (r.ok) t("변환 완료", "Converted") else r.title, "'${box.name}' → '$outName'", r.errors)
        } catch (e: NeedPassword) { pwOutcome(e) { pw -> convert(ctx, box, fmt, pw) } }
        catch (e: Unsupported) { failOutcome(e) }
        catch (e: BigArchive) { Outcome(false, t("변환하지 않았습니다", "Not converted"), e.message ?: "") }
        finally { tmp.deleteRecursively() }
    }
}

/** 다른 앱에 건넬 주소 (압축 파일 안 · 셸로 보는 것은 임시 파일로 꺼내서). 작업 스레드에서 */
fun shareUri(ctx: Context, p: VPath): Uri = when (val f = p.fs) {
    is SafFs -> f.uri(p.path)
    else -> if (f.remote) com.namulabs.zipnow.net.Net.share(p) else androidx.core.content.FileProvider.getUriForFile(ctx, ctx.packageName + ".files", if (f === LocalFs) java.io.File(p.path) else Places.cacheCopy(p))
}
private fun away(ctx: Context, ps: List<VPath>, go: (List<Uri>) -> android.content.Intent) {
    Queue.scope.launch {
        val r = withContext(Dispatchers.IO) { runCatching { ps.map { shareUri(ctx, it) } } }
        r.onSuccess { l ->
            try { ctx.startActivity(go(l).addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)) } catch (e: Exception) { android.widget.Toast.makeText(ctx, t("열 수 있는 앱이 없습니다", "No app can open this"), android.widget.Toast.LENGTH_SHORT).show() }
        }.onFailure { android.widget.Toast.makeText(ctx, com.namulabs.zipnow.core.Transfer.reason(it), android.widget.Toast.LENGTH_LONG).show() }
    }
}
fun share(ctx: Context, ps: List<VPath>) = away(ctx, ps) { l ->
    val i = if (l.size == 1) android.content.Intent(android.content.Intent.ACTION_SEND).setType(mimeOf(ps[0].name)).putExtra(android.content.Intent.EXTRA_STREAM, l[0])
            else android.content.Intent(android.content.Intent.ACTION_SEND_MULTIPLE).setType("*/*").putParcelableArrayListExtra(android.content.Intent.EXTRA_STREAM, ArrayList(l))
    i.clipData = android.content.ClipData.newRawUri("", l[0]).apply { l.drop(1).forEach { addItem(android.content.ClipData.Item(it)) } }
    android.content.Intent.createChooser(i.addFlags(android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION), null)
}
/** 다른 앱으로 열기. type 을 주면 그 종류로 */
fun openWith(ctx: Context, p: VPath, type: String? = null) = away(ctx, listOf(p)) { l ->
    val w = p.fs.writable && p.fs !is ArchiveFs && p.fs !is ShellFs
    android.content.Intent.createChooser(android.content.Intent(android.content.Intent.ACTION_VIEW).setDataAndType(l[0], type ?: mimeOf(p.name).let { if (it == "application/octet-stream") "*/*" else it })
        .addFlags(android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION or if (w) android.content.Intent.FLAG_GRANT_WRITE_URI_PERMISSION else 0), p.name)
}
/** 홈 화면 바로 가기 */
fun pinShortcut(ctx: Context, p: VPath, dir: Boolean) {
    val i = android.content.Intent(ctx, MainActivity::class.java).setAction(MainActivity.OPEN).putExtra("at", p.key).putExtra("dir", dir)
    val s = androidx.core.content.pm.ShortcutInfoCompat.Builder(ctx, "at-" + Integer.toHexString(p.key.hashCode())).setShortLabel(Places.title(p).take(24)).setLongLabel(Places.title(p)).setIntent(i)
        .setIcon(androidx.core.graphics.drawable.IconCompat.createWithResource(ctx, if (dir) R.drawable.ic_short_folder else R.drawable.ic_short_file)).build()
    if (!androidx.core.content.pm.ShortcutManagerCompat.requestPinShortcut(ctx, s, null)) android.widget.Toast.makeText(ctx, t("이 홈 화면 앱은 바로 가기를 받지 않습니다", "This home screen doesn't accept shortcuts"), android.widget.Toast.LENGTH_SHORT).show()
}
