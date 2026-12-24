// Android/data 처럼 앱이 직접 볼 수 없는 폴더: 폰에 깔린 Shizuku(무선 디버깅 권한) 또는 루트가 있을 때만 셸 명령으로 본다
package com.namulabs.zipnow

import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.namulabs.zipnow.core.Ent
import com.namulabs.zipnow.core.Exists
import com.namulabs.zipnow.core.Fs
import com.namulabs.zipnow.core.LocalFs
import com.namulabs.zipnow.core.Space
import com.namulabs.zipnow.core.w
import rikka.shizuku.Shizuku
import java.io.File
import java.io.FileNotFoundException
import java.io.FilterInputStream
import java.io.FilterOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.TimeZone

object Priv {
    const val SHIZUKU_PKG = "moe.shizuku.privileged.api"
    private const val REQ = 5190
    enum class St { NONE, STOPPED, ASK, READY }
    var tick by mutableStateOf(0)
    private var after: (() -> Unit)? = null
    private val listener = Shizuku.OnRequestPermissionResultListener { code, res -> if (code == REQ) { tick++; if (res == PackageManager.PERMISSION_GRANTED) after?.invoke(); after = null } }
    private var listening = false

    fun shizuku(ctx: Context): St = when {
        !runCatching { Shizuku.pingBinder() }.getOrDefault(false) -> if (runCatching { ctx.packageManager.getPackageInfo(SHIZUKU_PKG, 0) }.isSuccess) St.STOPPED else St.NONE
        runCatching { Shizuku.isPreV11() }.getOrDefault(true) -> St.STOPPED
        runCatching { Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED }.getOrDefault(false) -> St.READY
        else -> St.ASK
    }
    /** Shizuku 허용을 받고 이어서 한다. 꺼져 있으면 Shizuku 앱을 열어 준다 */
    fun withShizuku(ctx: Context, then: () -> Unit) {
        when (shizuku(ctx)) {
            St.READY -> then()
            St.ASK -> { if (!listening) { Shizuku.addRequestPermissionResultListener(listener); listening = true }; after = then; runCatching { Shizuku.requestPermission(REQ) } }
            St.STOPPED -> ctx.packageManager.getLaunchIntentForPackage(SHIZUKU_PKG)?.let { ctx.startActivity(it.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
            St.NONE -> runCatching { ctx.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("https://shizuku.rikka.app/")).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
        }
    }
    val hasSu by lazy { listOf("/system/bin/su", "/system/xbin/su", "/sbin/su", "/su/bin/su", "/data/adb/ksu/bin/su", "/product/bin/su").any { File(it).exists() } || (System.getenv("PATH") ?: "").split(':').any { File(it, "su").exists() } }

    /** Shizuku API 13 은 newProcess 를 숨겨 두어 리플렉션으로 부른다 */
    fun shizukuProcess(cmd: String): Process {
        val m = Shizuku::class.java.getDeclaredMethod("newProcess", Array<String>::class.java, Array<String>::class.java, String::class.java)
        m.isAccessible = true
        try { return m.invoke(null, arrayOf("sh", "-c", cmd), null, null) as Process }
        catch (e: java.lang.reflect.InvocationTargetException) { throw IOException("Shizuku: " + (e.cause?.message ?: ""), e.cause) }
    }
}

class ShellFs(override val key: String, private val start: (String) -> Process) : Fs {
    private fun q(p: String) = "'" + p.replace("'", "'\\''") + "'"
    private fun run(cmd: String): Pair<Int, String> {
        val p = start(cmd)
        try {
            p.outputStream.close()
            val err = StringBuilder(); val t = Thread { runCatching { err.append(p.errorStream.bufferedReader().readText()) } }.apply { start() }
            val out = p.inputStream.bufferedReader().readText(); val code = p.waitFor(); t.join(500)
            return code to out.ifEmpty { err.toString() }
        } finally { runCatching { p.destroy() } }
    }
    private fun must(cmd: String, what: String) { val (c, o) = run(cmd); if (c != 0) throw IOException(what + o.trim().takeIf { it.isNotEmpty() }?.let { " (" + it.take(160) + ")" }.orEmpty()) }

    override fun list(path: String): List<Ent> {
        val (c, o) = run("cd ${q(path)} && find . -mindepth 1 -maxdepth 1 -exec stat -c '%f %s %Y %n' {} +")
        val l = parse(o)
        if (l.isEmpty() && c != 0) throw IOException(w("폴더를 읽을 수 없습니다: ", "Can't read folder: ") + path + o.trim().takeIf { it.isNotEmpty() }?.let { " (" + it.take(160) + ")" }.orEmpty())
        return l
    }
    override fun stat(path: String): Ent? { val (c, o) = run("stat -c '%f %s %Y %n' ${q(path)}"); return if (c != 0) null else parse(o).firstOrNull() }

    override fun read(path: String): InputStream { val p = start("exec cat ${q(path)}"); runCatching { p.outputStream.close() }; return object : FilterInputStream(p.inputStream) { override fun close() { runCatching { super.close() }; runCatching { p.destroy() } } } }
    override fun write(path: String): OutputStream {
        val p = start("cat > ${q(path)} && { fsync ${q(path)} 2>/dev/null || true; }")
        return object : FilterOutputStream(p.outputStream) {
            private var done = false
            override fun write(b: ByteArray, off: Int, len: Int) { out.write(b, off, len) }
            override fun close() { if (done) return; done = true; super.close(); val c = p.waitFor(); val e = runCatching { p.errorStream.bufferedReader().readText().trim() }.getOrDefault(""); p.destroy(); if (c != 0) throw IOException(w("쓰지 못했습니다: ", "Couldn't write: ") + e.take(160)) }
        }
    }
    override fun mkdir(path: String) = must("[ -d ${q(path)} ] || mkdir ${q(path)}", w("폴더를 만들 수 없습니다", "Can't create the folder"))
    override fun delete(path: String) = must("if [ -d ${q(path)} ] && [ ! -L ${q(path)} ]; then rmdir ${q(path)}; else rm -f ${q(path)}; fi", w("지울 수 없습니다", "Can't delete"))
    override fun move(from: String, to: String, replace: Boolean): Boolean {
        val old = if (from.equals(to, true)) null else stat(to)
        if (old != null && (!replace || old.dir)) throw Exists(to)
        val td = to.substringBeforeLast('/').ifEmpty { "/" }
        val (c, o) = run("[ \"$(stat -c %d ${q(from)})\" = \"$(stat -c %d ${q(td)})\" ] || exit 77; mv -f ${q(from)} ${q(to)}")
        if (c == 77) return false
        if (c != 0) { if (stat(from) == null) throw FileNotFoundException(from.substringAfterLast('/')); throw IOException(o.trim().take(160)) }
        return true
    }
    override fun setTime(path: String, time: Long) {
        if (time <= 0) return
        val f = SimpleDateFormat("yyyyMMddHHmm.ss", Locale.US).apply { timeZone = TimeZone.getTimeZone("UTC") }.format(Date(time))
        runCatching { run("TZ=UTC touch -c -m -t $f ${q(path)}") }
    }
    override fun space(path: String): Space? = LocalFs.space(if (path.startsWith("/storage/emulated")) "/storage/emulated/0" else path)

    companion object {
        private val LINE = Regex("""^([0-9a-f]{1,8}) (\d+) (-?\d+) (.*)$""")
        /** stat 의 '%f %s %Y %n' 줄들. 이름에 줄바꿈이 있으면 다음 줄까지 이어진다 */
        fun parse(o: String): List<Ent> {
            val out = ArrayList<Array<String>>()
            for (l in o.split('\n')) { val m = LINE.find(l); if (m != null) out += m.groupValues.drop(1).toTypedArray() else if (out.isNotEmpty() && l.isNotEmpty()) out.last()[3] += "\n" + l }
            return out.map { (m, s, t, n) -> val mode = m.toInt(16) and 0xF000; Ent(n.trimEnd('/').substringAfterLast('/'), mode == 0x4000, if (mode == 0x4000) -1 else s.toLong(), t.toLong() * 1000, mode == 0xA000) }
        }
    }
}
