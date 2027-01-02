package com.namulabs.zipnow

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import android.os.SystemClock
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.FilterInputStream
import java.io.FilterOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.util.concurrent.atomic.AtomicLong

/** 사용자가 '취소'를 눌렀음 (core 의 것과 같은 것) */
typealias CancelledIO = com.namulabs.zipnow.core.Cancelled
/** 항목 하나의 문제 (CRC 등) — 기록하고 다음 항목으로 */
class EntryError(msg: String) : IOException(msg)
/** 암호가 필요하거나 틀림 */
class NeedPassword(val wrong: Boolean) : IOException("password")

/** 작업 진행 상황: 작업 스레드(여러 개)에서 쓰고, 화면은 0.25초마다 읽는다 */
/** parent = 여러 일을 나란히 할 때의 전체: 그만 · 잠깐 멈춤을 물려받는다 */
class Prog(private val parent: Prog? = null) {
    @Volatile var cancelled = false; get() = field || parent?.cancelled == true
    @Volatile var paused = false; get() = field || parent?.paused == true
    val bytes = AtomicLong()
    @Volatile var total = -1L
    @Volatile var cur = ""
    @Volatile var phase = ""
    @Volatile var countOut = true      // 풀 때: 쓴 바이트로 셀지(ZIP·7z·RAR), 읽은 압축 바이트로 셀지(tar.*)
    fun add(n: Long) { check(); bytes.addAndGet(n) }
    fun check() { while (paused && !cancelled) Thread.sleep(80); if (cancelled) throw CancelledIO() }
}

class CountIn(i: InputStream, private val p: Prog, private val on: Boolean = true) : FilterInputStream(i) {
    override fun read(): Int { val r = super.read(); if (r >= 0 && on) p.add(1) else p.check(); return r }
    override fun read(b: ByteArray, off: Int, len: Int): Int { val n = super.read(b, off, len); if (n > 0 && on) p.add(n.toLong()) else p.check(); return n }
    override fun skip(n: Long): Long { val s = super.skip(n); if (s > 0 && on) p.add(s); return s }
}

class CountOut(o: OutputStream, private val p: Prog) : FilterOutputStream(o) {
    override fun write(b: Int) { out.write(b); if (p.countOut) p.add(1) else p.check() }
    override fun write(b: ByteArray, off: Int, len: Int) { out.write(b, off, len); if (p.countOut) p.add(len.toLong()) else p.check() }
}

object NullOut : OutputStream() {
    override fun write(b: Int) {}
    override fun write(b: ByteArray, off: Int, len: Int) {}
}

fun copy(i: InputStream, o: OutputStream, p: Prog?, buf: ByteArray = ByteArray(1 shl 16)): Long {
    var total = 0L
    while (true) {
        p?.check()
        val n = i.read(buf); if (n < 0) break
        if (n > 0) { o.write(buf, 0, n); total += n }
    }
    return total
}

enum class Clash { OVERWRITE, SKIP, RENAME }
class Ask(val name: String, val answer: CompletableDeferred<Pair<Clash, Boolean>>)

/** 끝난 작업 결과 */
class Outcome(
    val ok: Boolean, val title: String, val message: String = "",
    val errors: List<String> = emptyList(),
    /** 암호를 받아서 다시 하기 (null 이면 암호 문제 아님) */
    val retry: ((String) -> Unit)? = null, val wrongPassword: Boolean = false,
    /** 성공하면 화면에서 할 일 (결과 창 없이) */
    val then: (() -> Unit)? = null,
    /** 결과 창의 추가 버튼 (예: 만든 압축 파일 열어 보기) */
    val action: String? = null, val onAction: (() -> Unit)? = null,
)

/** 지금 하는 작업 하나 (화면 회전 · 다른 앱으로 가도 이어서 함) */
object Work {
    var running by mutableStateOf(false); private set
    var title by mutableStateOf("")
    var phase by mutableStateOf("")
    var cur by mutableStateOf("")
    var done by mutableLongStateOf(0L)
    var total by mutableLongStateOf(-1L)
    var speed by mutableLongStateOf(0L)
    var result by mutableStateOf<Outcome?>(null)
    var ask by mutableStateOf<Ask?>(null)
    private var prog: Prog? = null
    /** 잠깐 멈출 수 있는 작업인지 · 멈췄는지 (검사 · 성능 테스트) */
    var pausable by mutableStateOf(false)
    var paused by mutableStateOf(false); private set
    fun pause(v: Boolean) { paused = v; prog?.paused = v }
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    val fraction: Float? get() = if (total > 0) (done.toFloat() / total).coerceIn(0f, 1f) else null

    fun start(ctx: Context, title: String, block: suspend (Prog) -> Outcome) {
        if (running) return
        val p = Prog(); prog = p
        this.title = title; phase = ""; cur = ""; done = 0; total = -1; speed = 0; result = null; ask = null; pausable = false; paused = false
        running = true
        val app = ctx.applicationContext
        runCatching { ContextCompat.startForegroundService(app, Intent(app, WorkService::class.java)) }
        scope.launch {
            val t0 = SystemClock.elapsedRealtime()
            val ticker = launch {
                var lastB = 0L; var lastT = t0
                while (isActive) {
                    delay(250)
                    val b = p.bytes.get(); val now = SystemClock.elapsedRealtime()
                    done = b; total = p.total; cur = p.cur; phase = p.phase
                    if (now - lastT >= 1000) {
                        val inst = (b - lastB) * 1000 / (now - lastT)
                        speed = if (speed == 0L) inst else (speed * 2 + inst) / 3
                        lastB = b; lastT = now
                    }
                }
            }
            val r = try {
                withContext(Dispatchers.IO) { block(p) }
            } catch (e: Throwable) {
                if (p.cancelled || e is kotlinx.coroutines.CancellationException) Outcome(false, t("취소했습니다", "Cancelled"))
                else Outcome(false, t("실패했습니다", "Failed"), errorText(e))
            }
            ticker.cancel()
            done = p.bytes.get()
            ask?.answer?.cancel(); ask = null
            running = false
            prog = null
            if (r.then != null && r.ok) r.then.invoke() else result = r
        }
    }

    fun cancel() {
        prog?.cancelled = true
        ask?.answer?.completeExceptionally(CancelledIO())
    }

    /** 같은 이름이 있을 때 화면에 묻기 */
    suspend fun askClash(name: String): Pair<Clash, Boolean> {
        val d = CompletableDeferred<Pair<Clash, Boolean>>()
        withContext(Dispatchers.Main) { ask = Ask(name, d) }
        try { return d.await() } finally { withContext(Dispatchers.Main + kotlinx.coroutines.NonCancellable) { if (ask?.answer === d) ask = null } }
    }
}

fun errorText(e: Throwable): String {
    val root = generateSequence(e) { it.cause }.last()
    val m = (e.message ?: root.message ?: "").take(300)
    return when (e) {
        is OutOfMemoryError -> t("메모리가 모자랍니다. 압축 수준을 '빠르게'로 바꿔 보세요.", "Out of memory. Try the 'Fast' level.")
        is SecurityException -> t("파일에 접근할 권한이 없습니다. 다시 골라 주세요.", "No permission for this file. Please pick it again.")
        is com.namulabs.zipnow.core.Fatal, is com.namulabs.zipnow.core.Exists -> e.message ?: ""
        else -> if (e is IOException && generateSequence<Throwable>(e) { it.cause }.any { x -> x.message?.let { m1 -> listOf("ENOSPC", "No space", "EACCES", "EROFS", "EIO", "EFBIG", "ENODEV").any { it in m1 } } == true }) (if (com.namulabs.zipnow.core.Transfer.full(e)) t("저장 공간이 가득 찼습니다.", "Storage is full.") else com.namulabs.zipnow.core.Transfer.reason(e))
            else (root::class.java.simpleName + if (m.isNotEmpty()) ": $m" else "")
    }
}

/** 영어: 1 file · 2 files */
fun nf(n: Int) = if (n == 1) "1 file" else "$n files"

fun sizeText(b: Long): String {
    if (b < 0) return "—"
    if (b < 1024) return "$b B"
    val u = listOf("KB", "MB", "GB", "TB")
    var v = b / 1024.0; var i = 0
    while (v >= 1024 && i < u.size - 1) { v /= 1024; i++ }
    return if (v >= 100) "%.0f %s".format(v, u[i]) else if (v >= 10) "%.1f %s".format(v, u[i]) else "%.2f %s".format(v, u[i])
}

/** 작업 중에는 앱이 뒤로 가도 멈추지 않도록 하는 진행 알림 서비스 (압축 · 풀기 + 복사 줄) */
class WorkService : Service() {
    private var loop: Job? = null
    private val ui = MainScope()

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_CANCEL -> { Work.cancel(); Queue.cancelAll(); return START_NOT_STICKY }
            ACTION_PAUSE -> { Queue.pauseAll(!Queue.allPaused); notif()?.notify(ID, build()); return START_NOT_STICKY }
        }
        notif()?.createNotificationChannel(NotificationChannel(CH, t("파일 작업 진행", "File job progress"), NotificationManager.IMPORTANCE_LOW))
        try {
            if (Build.VERSION.SDK_INT >= 29) startForeground(ID, build(), ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
            else startForeground(ID, build())
        } catch (e: Exception) { stopSelf(); return START_NOT_STICKY }
        loop?.cancel()
        loop = ui.launch {
            while (Work.running || Queue.running || com.namulabs.zipnow.net.Cloud.loggingIn) { runCatching { notif()?.notify(ID, build()) }; delay(1000) }
            stopForeground(STOP_FOREGROUND_REMOVE); stopSelf()
        }
        return START_NOT_STICKY
    }
    private fun notif() = getSystemService(NotificationManager::class.java)

    /** Android 15+: 하루 6시간이 넘으면 멈추라고 한다 → 줄은 잠시 멈춰 두고 (앱을 열면 이어 할 수 있음) */
    override fun onTimeout(startId: Int, fgsType: Int) { Work.cancel(); Queue.pauseAll(true); loop?.cancel(); stopForeground(STOP_FOREGROUND_REMOVE); stopSelf() }

    override fun onDestroy() { ui.cancel(); super.onDestroy() }

    private fun build(): Notification {
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE)
        fun act(n: Int, a: String) = PendingIntent.getService(this, n, Intent(this, WorkService::class.java).setAction(a), PendingIntent.FLAG_IMMUTABLE)
        val j = if (Work.running) null else Queue.jobs.firstOrNull { it.st == QJob.St.ASKING } ?: Queue.jobs.firstOrNull { it.st == QJob.St.RUNNING }
        val f = if (j == null) Work.fraction else j.fraction
        val text = if (j == null) Work.cur.ifEmpty { Work.phase } else if (j.st == QJob.St.ASKING) t("같은 이름이 있습니다. 눌러서 정해 주세요", "A name is taken. Tap to decide") else if (j.paused) t("잠시 멈춤", "Paused") else j.phase + " · " + j.cur.substringAfterLast('/')
        val more = Queue.jobs.count { it.live } - 1
        return NotificationCompat.Builder(this, CH)
            .setSmallIcon(R.drawable.ic_stat)
            .setContentTitle((if (j == null && !Work.running && com.namulabs.zipnow.net.Cloud.loggingIn) t("브라우저에서 로그인하는 중", "Signing in with your browser") else if (j == null) Work.title else j.spec.title).ifEmpty { "PackRat" })
            .setContentText(text)
            .setSubText(if (j != null && more > 0) t("뒤에 ${more}개 더", "$more more waiting") else null)
            .setProgress(100, ((f ?: 0f) * 100).toInt(), f == null)
            .setOngoing(true).setOnlyAlertOnce(true).setSilent(true)
            .setContentIntent(open)
            .apply { if (j != null) addAction(0, if (Queue.allPaused) t("이어 하기", "Resume") else t("잠시 멈춤", "Pause"), act(2, ACTION_PAUSE)) }
            .addAction(0, t("취소", "Cancel"), act(1, ACTION_CANCEL))
            .build()
    }

    companion object {
        const val CH = "work"
        const val ID = 7
        const val ACTION_CANCEL = "com.namulabs.zipnow.CANCEL"
        const val ACTION_PAUSE = "com.namulabs.zipnow.PAUSE"
    }
}
