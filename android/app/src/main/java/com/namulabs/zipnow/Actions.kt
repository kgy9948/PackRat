package com.namulabs.zipnow

import android.content.Context
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

enum class Scr { HOME, COMPRESS, ARCHIVE, SETTINGS, FILES, SETUP }

/** 암호 묻기 */
class PwAsk(val wrong: Boolean, val onOk: (String) -> Unit)

/** 화면 상태 (회전 · 다시 그리기와 상관없이 유지) */
object Ui {
    var screen by mutableStateOf(Scr.HOME)
    // 압축 화면
    val picks = mutableStateListOf<Pick>()
    var fmt by mutableStateOf(Fmt.ZIP)
    var level by mutableStateOf(1)
    var password by mutableStateOf("")
    var outName by mutableStateOf("")
    /** 파일 탐색기에서 왔으면 그 폴더 (압축 파일을 '여기에 저장') */
    var saveHere by mutableStateOf<Place?>(null)
    var useHere by mutableStateOf(true)
    // 압축 파일 화면
    var archive by mutableStateOf<ArchiveInfo?>(null)
    var folder by mutableStateOf("")
    val selected = mutableStateListOf<String>()
    var pwAsk by mutableStateOf<PwAsk?>(null)
    /** 압축 파일이 있는 폴더 ('여기에 풀기' 용, 모르면 null) */
    var here by mutableStateOf<Place?>(null)
    /** 압축 파일 화면에서 뒤로 가면 돌아갈 곳 */
    var back by mutableStateOf(Scr.HOME)
    /** 접근 권한이 없는 저장소를 눌렀을 때 묻기 */
    var volAsk by mutableStateOf<Vol?>(null)

    fun newCompress(items: List<Pick>, from: Place? = null) {
        picks.clear(); picks.addAll(items)
        saveHere = from; useHere = from != null
        fmt = Prefs.format; level = Prefs.level; password = ""
        outName = if (items.isEmpty()) "" else defaultArchiveName(items)
        screen = Scr.COMPRESS
    }

    fun addPicks(items: List<Pick>) {
        val wasEmpty = picks.isEmpty()
        items.forEach { p -> if (picks.none { it.uri == p.uri }) picks += p }
        if (wasEmpty || outName.isBlank()) outName = defaultArchiveName(picks)
    }

    fun show(info: ArchiveInfo, at: Place?) {
        back = if (screen == Scr.FILES) Scr.FILES else Scr.HOME
        archive = info; folder = ""; selected.clear(); here = at; screen = Scr.ARCHIVE
    }
}

internal fun pwOutcome(e: NeedPassword, retry: (String) -> Unit) = Outcome(
    false, if (e.wrong) t("암호가 맞지 않습니다", "Wrong password") else t("암호가 필요합니다", "Password required"),
    retry = retry, wrongPassword = e.wrong)

internal fun failOutcome(e: Unsupported) = Outcome(false, t("열 수 없습니다", "Can't open"), e.message ?: "")

/** here = 압축 파일이 있는 폴더 (파일 탐색기에서 열었을 때). file:// 이면 알아서 */
fun openArchive(ctx: Context, uri: Uri, password: String? = null, here: Place? = null) {
    val at = here ?: if (uri.scheme == "file" && Storage.allAccess) uri.path?.let { java.io.File(it).parentFile }?.let { Place(null, it.name, file = it) } else null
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
            extract(ctx, info, pw, dest(), selection, base, p).also { if (pw != null) info.password = pw; Browser.tick++ }
        } catch (e: NeedPassword) { pwOutcome(e) { startExtract(ctx, info, dest, selection, base, it) } }
        catch (e: Unsupported) { failOutcome(e) }
    }
}

/** 파일 탐색기: 고른 압축 파일들을 지금 폴더에 (똑똑하게) 풀기. 암호가 걸린 것은 하나일 때만 묻는다 */
fun startExtractHere(ctx: Context, uris: List<Uri>, place: Place, password: String? = null) {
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
                val r = extract(ctx, info, password, place.dest(ctx), null, "", p)
                files++
                if (!r.ok) errors += r.errors.map { info.name + ": " + it }
            } catch (e: NeedPassword) {
                if (uris.size == 1) return@start pwOutcome(e) { startExtractHere(ctx, uris, place, it) }
                errors += displayName(ctx, u).first + " — " + t("암호", "password")
            } catch (e: Unsupported) { skipped++; errors += displayName(ctx, u).first + " — " + (e.message ?: "") }
        }
        Browser.tick++
        Outcome(errors.isEmpty(), if (errors.isEmpty()) t("풀기 완료", "Extracted") else t("일부 항목에 문제가 있습니다", "Some items had problems"),
            t("압축 파일 ${files}개를 '${place.title}' 에 풀었습니다", "Extracted $files archives into '${place.title}'"), errors)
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
    val picks = Ui.picks.toList(); val fmt = Ui.fmt; val level = Ui.level
    val pw = Ui.password.takeIf { fmt == Fmt.ZIP && it.isNotEmpty() }
    Work.start(ctx, t("압축하는 중", "Compressing")) { p ->
        val name = displayName(ctx, out).first
        val r = compress(ctx, picks, fmt, level, pw, out, name, p)
        withContext(Dispatchers.Main) {
            Prefs.addRecent(ctx, out, name, true)
            val back = if (Ui.saveHere != null && Browser.place != null) Scr.FILES else Scr.HOME
            Ui.picks.clear(); Ui.password = ""; Ui.saveHere = null; Ui.screen = back
            Browser.tick++; Browser.selected.clear()
        }
        Outcome(r.ok, r.title, r.message, r.errors, action = t("열어 보기", "Open"), onAction = { openArchive(ctx, out, pw) })
    }
}
