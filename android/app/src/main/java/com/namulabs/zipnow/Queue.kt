package com.namulabs.zipnow

import android.annotation.SuppressLint
import android.content.Context
import android.content.Intent
import android.media.MediaScannerConnection
import android.os.SystemClock
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.util.concurrent.CompletableFuture
import java.util.concurrent.ExecutionException

/** 줄 선 작업 하나 */
class QJob(val spec: JobSpec) {
    enum class St { WAITING, RUNNING, ASKING, DONE, FAILED, CANCELLED, BROKEN }   // BROKEN = 앱이 꺼져 끊긴 것
    val ctl = Ctl()
    var st by mutableStateOf(St.WAITING)
    var paused by mutableStateOf(false)
    var done by mutableLongStateOf(0L); var total by mutableLongStateOf(-1L); var files by mutableIntStateOf(0); var filesTotal by mutableIntStateOf(-1)
    var cur by mutableStateOf(""); var phase by mutableStateOf(""); var speed by mutableLongStateOf(0L)
    var ask by mutableStateOf<Conflict?>(null)
    var result by mutableStateOf<JobResult?>(null)
    internal var answer: CompletableFuture<Answer>? = null
    internal var onEnd: ((JobResult) -> Unit)? = null
    internal var lastB = 0L; internal var lastT = 0L
    val live get() = st == St.WAITING || st == St.RUNNING || st == St.ASKING
    val fraction: Float? get() = if (total > 0) (done.toFloat() / total).coerceIn(0f, 1f) else if (filesTotal > 0) (files.toFloat() / filesTotal).coerceIn(0f, 1f) else null
    val left: Long get() = if (speed > 0 && total > 0) (total - done).coerceAtLeast(0) / speed else -1
}

/** 복사 · 이동 · 휴지통 · 지우기 줄: 화면을 벗어나도 이어지고(진행 알림), 앱이 꺼지면 다음에 이어 할 수 있다 */
@SuppressLint("StaticFieldLeak")
object Queue {
    private lateinit var app: Context
    val dir get() = File(app.filesDir, "jobs")
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    val jobs = mutableStateListOf<QJob>()
    var parallel by mutableIntStateOf(1)
    private var ticker: Job? = null
    val running get() = jobs.any { it.live }
    val asking get() = jobs.firstOrNull { it.ask != null }

    fun init(ctx: Context) {
        app = ctx.applicationContext; Swap.init(app); com.namulabs.zipnow.core.Leftover.init(java.io.File(app.filesDir, "leftover"))
        parallel = app.getSharedPreferences("zipnow", Context.MODE_PRIVATE).getInt("queue.parallel", 1).coerceIn(1, 3)
        scope.launch {
            // 지난번에 끝나지 못한 작업: 쓰다 만 임시 파일을 치우고, 이어 할지 묻는다
            val l = withContext(Dispatchers.IO) {
                Swap.recover(); com.namulabs.zipnow.core.Leftover.sweep { Places.find(it) }
                Journal.pending(dir) { Places.find(it) }.mapNotNull { (id, s) ->
                    Journal(dir, id).parts().forEach { k -> runCatching { Places.find(k)?.let { p -> if (p.name.startsWith(Guard.PART) && !Transfer.isNetPart(p.name) && p.exists()) p.fs.delete(p.path) } } }
                    if (s == null) { Journal.forget(dir, id); null } else s
                }
            }
            l.forEach { s -> if (jobs.none { it.spec.id == s.id }) jobs += QJob(s).apply { st = QJob.St.BROKEN } }
        }
    }
    fun saveParallel(n: Int) { parallel = n; app.getSharedPreferences("zipnow", Context.MODE_PRIVATE).edit().putInt("queue.parallel", n).apply(); pump() }
    fun newId() = System.currentTimeMillis().toString(36) + (System.nanoTime() and 0xFFF).toString(36)

    fun add(kind: JobKind, items: List<JobItem>, title: String, policy: Policy = Policy.ASK, verify: Boolean = false, why: String = "", onEnd: ((JobResult) -> Unit)? = null): QJob {
        val j = QJob(JobSpec(newId(), kind, items, policy, verify, title, why = why)); j.onEnd = onEnd
        jobs += j; Log.i("줄에 넣음: $kind ${items.size}개"); pump(); return j
    }
    fun resume(j: QJob) { val i = jobs.indexOf(j); if (i >= 0) { jobs[i] = QJob(j.spec); pump() } }
    fun forget(j: QJob) {
        jobs.remove(j)
        scope.launch(Dispatchers.IO) {
            Journal(dir, j.spec.id).parts().forEach { k -> runCatching { Places.find(k)?.let { p -> if (p.name.startsWith(Guard.PART) && p.exists()) p.fs.delete(p.path) } } }
            Journal.forget(dir, j.spec.id)
        }
    }
    fun pause(j: QJob, v: Boolean) { j.paused = v; j.ctl.pause(v) }
    fun pauseAll(v: Boolean) = jobs.filter { it.live }.forEach { pause(it, v) }
    val allPaused get() = jobs.any { it.live } && jobs.filter { it.live }.all { it.paused }
    fun cancel(j: QJob) {
        if (j.st == QJob.St.WAITING) { j.st = QJob.St.CANCELLED; jobs.remove(j); return }
        j.ctl.cancel(); j.answer?.completeExceptionally(Cancelled())
    }
    fun cancelAll() = jobs.filter { it.live }.forEach { cancel(it) }
    fun first(j: QJob) { if (jobs.remove(j)) jobs.add(jobs.indexOfFirst { it.st == QJob.St.WAITING }.let { if (it < 0) jobs.size else it }, j) }
    fun clearDone() { jobs.removeAll { it.st == QJob.St.DONE || it.st == QJob.St.CANCELLED || it.st == QJob.St.FAILED } }
    fun answer(j: QJob, a: Answer) { j.ask = null; if (j.st == QJob.St.ASKING) j.st = QJob.St.RUNNING; j.answer?.complete(a) }

    private fun pump() {
        while (jobs.count { it.st == QJob.St.RUNNING || it.st == QJob.St.ASKING } < parallel) { run(jobs.firstOrNull { it.st == QJob.St.WAITING } ?: break) }
    }

    private fun run(j: QJob) {
        j.st = QJob.St.RUNNING; j.lastT = SystemClock.elapsedRealtime()
        runCatching { ContextCompat.startForegroundService(app, Intent(app, WorkService::class.java)) }
        if (ticker?.isActive != true) ticker = scope.launch { while (jobs.any { it.st == QJob.St.RUNNING || it.st == QJob.St.ASKING }) { jobs.forEach { if (it.live) snap(it) }; delay(250) } }
        scope.launch {
            val media = ArrayList<String>()
            val journal = Journal(dir, j.spec.id)
            val host = object : JobHost {
                override fun ask(c: Conflict): Answer {
                    val f = CompletableFuture<Answer>(); j.answer = f
                    scope.launch { j.ask = c; j.st = QJob.St.ASKING }
                    try { return f.get() } catch (e: ExecutionException) { throw e.cause ?: e } finally { scope.launch { j.ask = null; if (j.st == QJob.St.ASKING) j.st = QJob.St.RUNNING } }
                }
                override fun done(src: VPath, dst: VPath?) {
                    journal.done(src, dst)
                    if (dst != null && dst.fs === LocalFs && media.size < 3000 && Guard.TRASH !in dst.path) media += dst.path
                    if (j.spec.kind != JobKind.COPY && src.fs === LocalFs && media.size < 3000) media += src.path
                }
                override fun doneAt(src: VPath) = journal.doneAt(src)
                override fun plan(src: VPath, dst: VPath) { journal.plan(src, dst) }
                override fun plannedAt(src: VPath) = journal.plannedAt(src)
                override fun part(p: VPath?) { journal.part(p) }
                override fun trash(p: VPath) = Places.trash(p)
            }
            val r = withContext(Dispatchers.IO) {
                try { journal.start(j.spec); Transfer(j.spec, host, j.ctl).run() }
                catch (e: Throwable) { JobResult(0, 0, 0, listOf(errorText(e)), e is Cancelled, emptyList()) }
                finally { journal.close(true) }
            }
            if (media.isNotEmpty()) runCatching { MediaScannerConnection.scanFile(app, media.toTypedArray(), null, null) }
            snap(j); j.ask = null; j.speed = 0
            j.result = r
            j.st = if (r.cancelled) QJob.St.CANCELLED else if (r.errors.isNotEmpty()) QJob.St.FAILED else QJob.St.DONE
            Log.i("작업 끝: ${j.spec.kind} 파일 ${r.files} 건너뜀 ${r.skipped} 오류 ${r.errors.size}" + if (r.cancelled) " 취소" else "")
            r.errors.take(5).forEach { Log.i("  " + it) }
            // 압축 파일을 고쳤으면 다음에 다시 읽게
            Cmd.tick++
            j.onEnd?.invoke(r)
            // 문제없이 끝난 것은 목록에 몇 개만 남긴다
            while (jobs.count { it.st == QJob.St.DONE } > 8) jobs.remove(jobs.first { it.st == QJob.St.DONE })
            pump()
        }
    }

    private fun snap(j: QJob) {
        val c = j.ctl; val now = SystemClock.elapsedRealtime(); val b = c.bytes.get()
        j.done = b; j.total = c.total; j.files = c.files.get(); j.filesTotal = c.filesTotal; j.cur = c.cur; j.phase = c.phase
        if (now - j.lastT >= 1000) { val v = (b - j.lastB) * 1000 / (now - j.lastT); j.speed = if (j.paused) 0 else if (j.speed == 0L) v else (j.speed * 2 + v) / 3; j.lastB = b; j.lastT = now }
    }
}
