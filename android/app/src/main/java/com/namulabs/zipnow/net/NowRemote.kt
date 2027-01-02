package com.namulabs.zipnow.net

import com.namulabs.zipnow.BuildConfig
import com.namulabs.zipnow.core.Cancelled
import com.namulabs.zipnow.core.w as t
import android.os.Build
import org.json.JSONObject
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.EOFException
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.InetSocketAddress
import java.net.Socket
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket

/**
 * PC · Android 의 SNCNow 와 쓰는 NOW 고속 연결 "NOW1" (TLS 위).
 * 요청 · 응답 = [u32 JSON 길이 (big endian)][JSON][본문 "len" 바이트]. 연결 하나로 (PC 판의 여러 연결 조각 전송은 하지 않음)
 */
class NowRemote private constructor(private val sock: SSLSocket) : Remote {
    private val out = BufferedOutputStream(sock.outputStream, 256 * 1024)
    private val ins = BufferedInputStream(sock.inputStream, 256 * 1024)
    @Volatile private var dead = false
    var server: String? = null; private set
    override val home = "/"
    override val alive get() = !dead
    override val canResumeUpload = true

    companion object {
        const val MAGIC = "NOW1"

        fun connect(s: Site): NowRemote {
            val raw = Socket()
            try {
                raw.tcpNoDelay = true
                raw.connect(InetSocketAddress(s.host, s.realPort), Remotes.CONNECT_TIMEOUT)
                raw.soTimeout = 30000
                val tm = Remotes.TofuTrust("now", s.host, s.realPort)
                val ctx = SSLContext.getInstance("TLS"); ctx.init(null, arrayOf(tm), null)
                val ssl = ctx.socketFactory.createSocket(raw, s.host, s.realPort, true) as SSLSocket
                try { ssl.startHandshake() } catch (e: IOException) {
                    throw RemoteException(if (tm.acceptedFp == null && !tm.systemOk) t("서버 인증서를 신뢰하지 않아 연결을 멈췄습니다.", "Stopped: the server certificate was not trusted.") else Remotes.friendly(e), e)
                }
                if (!tm.verifyHost(s.host, ssl.session)) throw RemoteException(t("서버 인증서의 이름이 주소와 다릅니다.", "The certificate name does not match the address."))
                val r = NowRemote(ssl)
                r.out.write(MAGIC.toByteArray(Charsets.US_ASCII))
                val h = JSONObject().put("op", "hello").put("client", "PackRat Android " + BuildConfig.VERSION_NAME + " (" + Build.MODEL + ")")
                    .put("user", s.user).put("pass", s.password)
                val resp = r.call(h)
                r.server = resp.optString("server").ifEmpty { null }
                raw.soTimeout = 120000; ssl.soTimeout = 120000
                return r
            } catch (e: RemoteException) { try { raw.close() } catch (_: Exception) {}; throw e }
            catch (e: Exception) { try { raw.close() } catch (_: Exception) {}; throw RemoteException(Remotes.friendly(e), e) }
        }

        fun frame(head: JSONObject): ByteArray {
            val j = head.toString().toByteArray(Charsets.UTF_8)
            val b = ByteArray(4 + j.size)
            b[0] = (j.size ushr 24).toByte(); b[1] = (j.size ushr 16).toByte(); b[2] = (j.size ushr 8).toByte(); b[3] = j.size.toByte()
            System.arraycopy(j, 0, b, 4, j.size)
            return b
        }

        fun readFrame(s: InputStream): JSONObject? {
            val h = ByteArray(4)
            var got = 0
            while (got < 4) { val r = s.read(h, got, 4 - got); if (r <= 0) { if (got == 0) return null; throw EOFException() }; got += r }
            val n = (h[0].toInt() and 0xff shl 24) or (h[1].toInt() and 0xff shl 16) or (h[2].toInt() and 0xff shl 8) or (h[3].toInt() and 0xff)
            if (n <= 0 || n > 16 shl 20) throw IOException("bad frame")
            val j = ByteArray(n); readFully(s, j, n)
            return JSONObject(String(j, Charsets.UTF_8))
        }

        private fun readFully(s: InputStream, b: ByteArray, n: Int) { var off = 0; while (off < n) { val r = s.read(b, off, n - off); if (r <= 0) throw EOFException(); off += r } }
    }

    private fun lost(e: Exception? = null): RemoteException { kill(); return RemoteException(t("연결이 끊겼습니다.", "Connection lost."), e) }
    private fun kill() { dead = true; try { sock.close() } catch (_: Exception) {} }

    private fun call(req: JSONObject): JSONObject {
        val r = try { out.write(frame(req)); out.flush(); readFrame(ins) } catch (e: IOException) { throw lost(e) } ?: throw lost()
        check(r)
        return r
    }

    private fun check(r: JSONObject) {
        if (r.optBoolean("ok")) return
        val code = r.optString("code"); val err = r.optString("err", "?")
        throw when (code) {
            "auth" -> Remotes.authFailed()
            "NoSuchFile" -> Remotes.notFound()
            "Denied", "ReadOnly" -> RemoteException(t("권한이 없습니다 (읽기 전용).", "Permission denied (read-only)."))
            "Exists" -> RemoteException(t("같은 이름이 이미 있습니다.", "The name already exists."))
            "NotEmpty" -> RemoteException(t("폴더가 비어 있지 않습니다.", "The folder is not empty."))
            "NoSpace" -> RemoteException(t("서버 저장 공간이 부족합니다.", "Not enough space on the server."))
            "limit" -> RemoteException(t("연결이 너무 많습니다: ", "Too many connections: ") + err)
            else -> RemoteException(err)
        }
    }

    private fun item(o: JSONObject) = RItem(o.optString("n"), o.optBoolean("d"), o.optLong("s"), o.optLong("m"))

    override fun list(path: String): List<RItem> {
        val a = call(JSONObject().put("op", "list").put("path", path)).optJSONArray("items") ?: return emptyList()
        return (0 until a.length()).map { item(a.getJSONObject(it)) }
    }

    override fun stat(path: String): RItem? = try {
        val it = item(call(JSONObject().put("op", "stat").put("path", path)))
        if (path.trim('/').isEmpty()) it.copy(name = "/") else it
    } catch (e: RemoteException) { if (dead) throw e; null }

    override fun download(path: String, dst: OutputStream, offset: Long, p: Progress) {
        val r = call(JSONObject().put("op", "get").put("path", path).put("off", offset).put("log", true))
        var n = r.optLong("len")
        val buf = ByteArray(1 shl 20)
        try {
            while (n > 0) {
                val k = ins.read(buf, 0, minOf(buf.size.toLong(), n).toInt())
                if (k <= 0) throw EOFException()
                dst.write(buf, 0, k); n -= k
                if (!p.add(k.toLong())) { kill(); throw Cancelled() }
            }
        } catch (e: IOException) { throw lost(e) }
    }

    override fun upload(src: InputStream, path: String, offset: Long, total: Long, mtime: Long, p: Progress) {
        if (total < 0) {
            // 크기를 모르는 원본 → 캐시에 받아 크기를 안 뒤 보냄
            val tmp = File.createTempFile("upload", ".tmp", Sites.app.cacheDir)
            try { tmp.outputStream().use { src.copyTo(it) }; tmp.inputStream().use { upload(it, path, offset, tmp.length(), mtime, p) } } finally { tmp.delete() }
            return
        }
        if (offset > 0) { var left = offset; while (left > 0) { val k = src.skip(left); if (k <= 0) throw RemoteException("skip failed"); left -= k } }
        val len = total - offset
        // total 은 보내지 않음 (-1): 서버가 크기를 미리 잡으면 끊겼을 때 이어 올릴 위치를 알 수 없음
        val req = JSONObject().put("op", "put").put("path", path).put("off", offset).put("len", len).put("total", -1).put("last", true).put("log", true)
        if (offset == 0L) req.put("trunc", true)
        if (mtime > 0) req.put("m", mtime)
        val buf = ByteArray(1 shl 20)
        val r = try {
            out.write(frame(req))
            var n = len
            while (n > 0) {
                val k = src.read(buf, 0, minOf(buf.size.toLong(), n).toInt())
                if (k <= 0) { kill(); throw RemoteException(t("올리는 중에 원본 파일이 바뀌었습니다.", "The source file changed while uploading.")) }
                out.write(buf, 0, k); n -= k
                if (!p.add(k.toLong())) { kill(); throw Cancelled() }
            }
            out.flush()
            readFrame(ins)
        } catch (e: IOException) { throw lost(e) } ?: throw lost()
        check(r)
    }

    override fun mkdir(path: String) { call(JSONObject().put("op", "mkdir").put("path", path)) }
    override fun delete(path: String, isDir: Boolean) { call(JSONObject().put("op", "delete").put("path", path).put("recursive", true)) }
    override fun rename(from: String, to: String) { call(JSONObject().put("op", "rename").put("path", from).put("to", to)) }
    override fun abort() = kill()
    override fun close() = kill()
}
