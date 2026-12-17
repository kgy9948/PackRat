package com.namulabs.zipnow

import android.content.Context
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

enum class Scr { HOME, COMPRESS, ARCHIVE, SETTINGS }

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
    // 압축 파일 화면
    var archive by mutableStateOf<ArchiveInfo?>(null)
    var folder by mutableStateOf("")
    val selected = mutableStateListOf<String>()
    var pwAsk by mutableStateOf<PwAsk?>(null)

    fun newCompress(items: List<Pick>) {
        picks.clear(); picks.addAll(items)
        fmt = Prefs.format; level = Prefs.level; password = ""
        outName = if (items.isEmpty()) "" else defaultArchiveName(items)
        screen = Scr.COMPRESS
    }

    fun addPicks(items: List<Pick>) {
        val wasEmpty = picks.isEmpty()
        items.forEach { p -> if (picks.none { it.uri == p.uri }) picks += p }
        if (wasEmpty || outName.isBlank()) outName = defaultArchiveName(picks)
    }

    fun show(info: ArchiveInfo) {
        archive = info; folder = ""; selected.clear(); screen = Scr.ARCHIVE
    }
}

private fun pwOutcome(e: NeedPassword, retry: (String) -> Unit) = Outcome(
    false, if (e.wrong) t("암호가 맞지 않습니다", "Wrong password") else t("암호가 필요합니다", "Password required"),
    retry = retry, wrongPassword = e.wrong)

private fun failOutcome(e: Unsupported) = Outcome(false, t("열 수 없습니다", "Can't open"), e.message ?: "")

fun openArchive(ctx: Context, uri: Uri, password: String? = null) {
    Work.start(ctx, t("압축 파일 여는 중", "Opening archive")) { p ->
        try {
            val info = list(ctx, uri, password, p)
            Outcome(true, "", then = { Ui.show(info); Prefs.addRecent(ctx, uri, info.name, false) })
        } catch (e: NeedPassword) { pwOutcome(e) { openArchive(ctx, uri, it) } }
        catch (e: Unsupported) { failOutcome(e) }
    }
}

/** 풀기: tree = 고른 폴더, selection = null 이면 모두(똑똑하게) */
fun startExtract(ctx: Context, info: ArchiveInfo, tree: Uri, selection: Set<String>?, base: String, password: String? = null) {
    val pw = password ?: info.password
    if (info.encrypted && pw == null) { Ui.pwAsk = PwAsk(false) { startExtract(ctx, info, tree, selection, base, it) }; return }
    Work.start(ctx, t("푸는 중", "Extracting") + " · " + info.name) { p ->
        try {
            extract(ctx, info, pw, tree, selection, base, p).also { if (pw != null) info.password = pw }
        } catch (e: NeedPassword) { pwOutcome(e) { startExtract(ctx, info, tree, selection, base, it) } }
        catch (e: Unsupported) { failOutcome(e) }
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
            Ui.picks.clear(); Ui.password = ""; Ui.screen = Scr.HOME
        }
        Outcome(r.ok, r.title, r.message, r.errors, action = t("열어 보기", "Open"), onAction = { openArchive(ctx, out, pw) })
    }
}
