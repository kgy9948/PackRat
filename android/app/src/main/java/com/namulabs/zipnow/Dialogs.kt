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
import com.namulabs.zipnow.core.Answer
import com.namulabs.zipnow.core.Policy

@Composable
internal fun ProgressDialog() {
    val p = LocalPal.current
    Sheet(onDismiss = {}, dismissable = false) {
        SheetTitle(Work.title)
        if (Work.phase.isNotEmpty()) Hint(Work.phase)
        val f = Work.fraction
        Bar(f)
        Text(Work.cur.ifEmpty { " " }, fontSize = 12.sp, color = p.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Row {
            Text(sizeText(Work.done) + (if (Work.total > 0) " / " + sizeText(Work.total) else "") + (if (f != null) "  ·  ${(f * 100).toInt()}%" else ""), fontSize = 13.sp, color = p.text, modifier = Modifier.weight(1f))
            if (Work.speed > 0) Text(sizeText(Work.speed) + "/s", fontSize = 13.sp, color = p.sub)
        }
        SheetButtons { if (Work.pausable) SubButton(if (Work.paused) t("계속", "Resume") else t("잠깐 멈춤", "Pause")) { Work.pause(!Work.paused) }; QuietButton(t("취소", "Cancel"), danger = true) { Work.cancel() } }
    }
}

/** 풀기에서 같은 이름이 있을 때 */
@Composable
internal fun ClashDialog(a: Ask) {
    var all by remember(a) { mutableStateOf(false) }
    Sheet(onDismiss = {}, dismissable = false) {
        SheetTitle(t("같은 이름이 이미 있습니다", "A file with this name exists"))
        Hint(a.name)
        CheckLine(t("남은 항목에도 모두 같게", "Do this for all remaining"), all) { all = it }
        MainButton(t("덮어쓰기", "Overwrite"), Modifier.fillMaxWidth()) { a.answer.complete(Clash.OVERWRITE to all) }
        SubButton(t("건너뛰기", "Skip"), Modifier.fillMaxWidth()) { a.answer.complete(Clash.SKIP to all) }
        SubButton(t("둘 다 두기 (이름 바꾸기)", "Keep both (rename)"), Modifier.fillMaxWidth()) { a.answer.complete(Clash.RENAME to all) }
        SheetButtons { QuietButton(t("작업 취소", "Cancel job"), danger = true) { Work.cancel() } }
    }
}

/** 복사 · 이동에서 같은 이름이 있을 때: 두 파일을 나란히 보여 주고 고르게 */
@Composable
internal fun ConflictDialog(j: QJob) {
    val c = j.ask ?: return
    val p = LocalPal.current
    var all by remember(j) { mutableStateOf(false) }
    fun go(x: Policy) = Queue.answer(j, Answer(x, all))
    Sheet(onDismiss = {}, dismissable = false) {
        SheetTitle(t("'${c.dst.name}' 이(가) 이미 있습니다", "'${c.dst.name}' already exists"))
        SheetBody {
            @Composable fun One(label: String, at: com.namulabs.zipnow.core.VPath, e: com.namulabs.zipnow.core.Ent, o: com.namulabs.zipnow.core.Ent) = Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Thumb(at, e, 48)
                Column(Modifier.weight(1f)) {
                    Body(label, bold = true)
                    Hint(if (e.dir) t("폴더", "Folder") else sizeText(e.size) + (if (e.size > o.size && !o.dir) t(" (더 큼)", " (larger)") else ""))
                    if (e.time > 0) Hint(dateText(e.time) + if (e.time > o.time + 2000) t(" (더 새것)", " (newer)") else "")
                    Hint(at.parent?.let { Places.show(it) } ?: "")
                }
            }
            One(t("가져오는 것", "Incoming"), c.src, c.srcEnt, c.dstEnt); HorizontalDivider(color = p.border); One(t("이미 있는 것", "Already there"), c.dst, c.dstEnt, c.srcEnt)
            CheckLine(t("이 작업의 남은 것에도 모두 같게", "Same for everything left in this job"), all) { all = it }
            val file = !c.srcEnt.dir && !c.dstEnt.dir
            if (file) { MainButton(t("덮어쓰기", "Overwrite"), Modifier.fillMaxWidth()) { go(Policy.OVERWRITE) }; SubButton(t("더 새것만 남기기", "Keep the newer one"), Modifier.fillMaxWidth()) { go(Policy.NEWER) } }
            SubButton(t("둘 다 두기 (번호 붙이기)", "Keep both (add a number)"), Modifier.fillMaxWidth()) { go(Policy.RENAME) }
            SubButton(t("건너뛰기", "Skip"), Modifier.fillMaxWidth()) { go(Policy.SKIP) }
        }
        SheetButtons { QuietButton(t("작업 취소", "Cancel job"), danger = true) { Queue.cancel(j) } }
    }
}

/** 앱이 꺼져서 끊긴 작업: 이어 할지 묻는다 */
@Composable
internal fun BrokenJobsDialog() {
    val l = Queue.jobs.filter { it.st == QJob.St.BROKEN }
    if (l.isEmpty()) return
    var later by remember { mutableStateOf(false) }
    if (later) return
    Sheet(onDismiss = { later = true }) {
        SheetTitle(t("끊긴 작업이 있습니다", "Some jobs were interrupted"), Icons.Filled.Restore)
        Hint(t("앱이나 폰이 꺼져 멈춘 작업입니다. 원본과 이미 복사한 것은 그대로 있고, 이어 하면 남은 것만 합니다.", "The app or phone went off in the middle. Originals and finished copies are intact; continuing does only what's left."))
        SheetBody { l.forEach { Body(it.spec.title); Hint(dateText(it.spec.time)) } }
        SheetButtons { QuietButton(t("그만두기", "Drop them"), danger = true) { l.forEach { Queue.forget(it) } }; MainButton(t("이어 하기", "Continue")) { l.forEach { Queue.resume(it) } } }
    }
}

@Composable
internal fun PasswordDialog(wrong: Boolean, onCancel: () -> Unit, onOk: (String) -> Unit) {
    val p = LocalPal.current
    var pw by remember { mutableStateOf("") }
    var show by remember { mutableStateOf(false) }
    Sheet(onDismiss = onCancel) {
        SheetTitle(t("암호", "Password"), Icons.Filled.Lock)
        Hint(if (wrong) t("암호가 맞지 않습니다. 다시 넣어 주세요.", "Wrong password. Please try again.") else t("이 압축 파일은 암호가 걸려 있습니다.", "This archive is password protected."), if (wrong) p.bad else p.sub)
        Input(pw, { pw = it }, visual = if (show) VisualTransformation.None else PasswordVisualTransformation(), keys = KeyboardOptions(keyboardType = KeyboardType.Password, autoCorrectEnabled = false),
            trailing = { IconBtn(if (show) Icons.Filled.VisibilityOff else Icons.Filled.Visibility, t("암호 보기", "Show password"), tint = p.sub) { show = !show } })
        SheetButtons { QuietButton(t("취소", "Cancel"), onClick = onCancel); MainButton(t("확인", "OK"), enabled = pw.isNotEmpty()) { onOk(pw) } }
    }
}

@Composable
internal fun ResultDialog(r: Outcome) {
    val p = LocalPal.current
    Sheet(onDismiss = { Work.result = null }) {
        SheetTitle(r.title, if (r.ok) Icons.Filled.CheckCircle else Icons.Filled.Error, if (r.ok) p.good else p.bad)
        if (r.message.isNotEmpty()) Body(r.message)
        if (r.errors.isNotEmpty()) SheetBody { r.errors.take(200).forEach { Hint("• $it", p.bad) }; if (r.errors.size > 200) Hint("… +${r.errors.size - 200}") }
        SheetButtons {
            val act = r.onAction
            if (r.ok && r.action != null && act != null) QuietButton(r.action) { Work.result = null; act() }
            MainButton(t("확인", "OK")) { Work.result = null }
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
        SheetTitle(t("시스템 설정을 바꿉니다", "This changes system settings"), Icons.Filled.Warning, p.warn)
        Column(Modifier.weight(1f, fill = false).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(t("바꾸는 값 (Settings.Global)", "Values changed (Settings.Global)"), fontWeight = FontWeight.SemiBold, color = p.text, fontSize = 14.sp)
            SysAnim.KEYS.forEach { k -> Text("• $k: ${cur[k] ?: t("(없음 = 1)", "(unset = 1)")} → ${SysAnim.VALUE}", fontSize = 12.sp, color = p.sub) }
            Text(t("생길 수 있는 문제", "Possible problems"), fontWeight = FontWeight.SemiBold, color = p.text, fontSize = 14.sp)
            Text(t("• PackRat 만이 아니라 폰 전체(다른 앱 · 홈 화면)의 애니메이션이 빨라집니다.\n• 일부 앱의 전환 효과가 어색하거나 끊겨 보일 수 있습니다.\n• 개발자 옵션의 같은 값과 겹칩니다 — 켜 둔 동안 거기서 바꾸면, 끌 때 켜기 전 값으로 돌아갑니다.",
                   "• Animations get faster for the whole phone (other apps, home screen), not just PackRat.\n• Some apps' transitions may look abrupt or choppy.\n• It shares these values with Developer options — if you change them there while this is on, turning it off goes back to the values from before."), fontSize = 12.sp, color = p.sub)
            Text(t("되돌리는 법", "How to undo"), fontWeight = FontWeight.SemiBold, color = p.text, fontSize = 14.sp)
            Text(t("• 이 스위치를 끄거나 설정 › 실험실 › 모두 되돌리기 → 저장해 둔 원래 값으로 정확히 돌아갑니다.\n• PackRat 을 지우거나 데이터를 지우기 전에 먼저 끄세요. 이미 지웠다면 개발자 옵션 › 창 애니메이션 배율 · 전환 애니메이션 배율 · Animator 길이 배율을 1x 로 돌리면 됩니다.",
                   "• Turn this switch off, or Settings › Labs › Undo all → the saved original values come back exactly.\n• Turn it off before uninstalling PackRat or clearing its data. If you already did, set Developer options › Window / Transition / Animator duration scale back to 1x."), fontSize = 12.sp, color = p.sub)
            if (!can) {
                Text(t("필요한 권한", "Permission needed"), fontWeight = FontWeight.SemiBold, color = p.bad, fontSize = 14.sp)
                Text(t("이 기능은 WRITE_SECURE_SETTINGS 권한이 있어야 합니다. 폰에서는 줄 수 없고, USB 디버깅을 켠 뒤 PC 에서 한 번만 아래 명령을 실행하세요:",
                       "This needs the WRITE_SECURE_SETTINGS permission. It can't be granted on the phone — enable USB debugging and run this once from a PC:"), fontSize = 12.sp, color = p.sub)
                SelectionContainerText(SysAnim.GRANT)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    SubButton(t("명령 복사", "Copy command")) {
                        ctx.getSystemService(android.content.ClipboardManager::class.java)?.setPrimaryClip(android.content.ClipData.newPlainText("adb", SysAnim.GRANT))
                        Toast.makeText(ctx, t("복사했습니다", "Copied"), Toast.LENGTH_SHORT).show()
                    }
                    if (Labs.on("shell") && Priv.shizuku(ctx) != Priv.St.NONE) SubButton(t("Shizuku 로 허용", "Allow with Shizuku")) { Priv.withShizuku(ctx) { kotlin.concurrent.thread { runCatching { Priv.shizukuProcess("pm grant ${ctx.packageName} android.permission.WRITE_SECURE_SETTINGS").waitFor() }; can = SysAnim.canWrite(ctx) } } }
                    SubButton(t("다시 확인", "Check again")) { can = SysAnim.canWrite(ctx) }
                }
            }
        }
        SheetButtons { QuietButton(t("취소", "Cancel"), onClick = onDismiss); MainButton(t("이해했고 켭니다", "I understand, turn on"), enabled = can, onClick = onOk) }
    }
}
