package com.namulabs.zipnow.net

import com.namulabs.zipnow.core.Cancelled
import com.namulabs.zipnow.core.w as t
import org.apache.commons.net.ftp.FTP
import org.apache.commons.net.ftp.FTPClient
import org.apache.commons.net.ftp.FTPFile
import org.apache.commons.net.ftp.FTPReply
import org.apache.commons.net.ftp.FTPSClient
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.text.SimpleDateFormat
import java.time.Duration
import java.util.Date
import java.util.Locale
import java.util.TimeZone
import javax.net.ssl.SSLException

/** FTP · FTPS (명시적 AUTH TLS / 암묵적 990) — 패시브, UTF-8, MLSD (없으면 LIST), REST 이어받기 · 이어 올리기 */
class FtpRemote private constructor(private val c: FTPClient) : Remote {
    private var mlsd = false
    private var mfmt = false
    override var home = "/"; private set
    override val alive get() = c.isConnected
    override val canResumeUpload = true

    companion object {
        /**
         * FTPS 는 TLS 1.2 로 먼저: 1.3 은 서버가 연결 뒤에 세션 표를 더 보내는데, 올리기만 하는 데이터 연결은 그것을 읽지 않고 닫아
         * 연결이 끊긴 것으로 처리되고(RST) 서버가 받던 끝부분을 잃음. 1.3 만 받는 서버면 기본 설정으로 다시
         */
        fun connect(s: Site): FtpRemote = if (s.proto == "ftp") open(s, false) else try { open(s, true) } catch (e: RemoteException) {
            if (generateSequence<Throwable>(e) { it.cause }.any { it is SSLException && (it.message ?: "").contains("protocol", true) }) open(s, false) else throw e
        }

        private fun open(s: Site, tls12: Boolean): FtpRemote {
            val mode = when (s.proto) { "ftpes" -> 1; "ftps" -> 2; else -> 0 }
            val c: FTPClient = if (mode == 0) FTPClient() else FTPSClient(mode == 2).apply {
                val tm = Remotes.TofuTrust("ftps", s.host, s.realPort)
                trustManager = tm
                if (tls12) setEnabledProtocols(arrayOf("TLSv1.2"))
                setHostnameVerifier { h, ses -> tm.verifyHost(h, ses) }
            }
            c.controlEncoding = "UTF-8"
            c.setConnectTimeout(Remotes.CONNECT_TIMEOUT)
            c.setDefaultTimeout(30000)
            c.setDataTimeout(Duration.ofSeconds(120))
            c.setControlKeepAliveTimeout(Duration.ofSeconds(60))
            try {
                c.connect(s.host, s.realPort)
                if (!FTPReply.isPositiveCompletion(c.replyCode)) throw RemoteException("FTP: " + c.replyString.trim())
                c.soTimeout = 60000
                if (!c.login(s.user.ifEmpty { "anonymous" }, s.password.ifEmpty { if (s.user.isEmpty()) "zipnow@" else "" })) {
                    val code = c.replyCode
                    c.disconnectQuietly()
                    throw if (code == 530 || code == 430) Remotes.authFailed() else RemoteException("FTP: " + c.replyString.trim())
                }
                if (c is FTPSClient) { c.execPBSZ(0); c.execPROT("P") }
                val r = FtpRemote(c)
                try {
                    if (c.features()) {
                        r.mlsd = c.hasFeature("MLSD") || c.hasFeature("MLST")
                        r.mfmt = c.hasFeature("MFMT")
                        if (c.hasFeature("UTF8")) c.sendCommand("OPTS UTF8 ON")
                    }
                } catch (_: Exception) {}
                c.enterLocalPassiveMode()
                c.setFileType(FTP.BINARY_FILE_TYPE)
                c.bufferSize = 256 * 1024
                r.home = try { RPath.norm(c.printWorkingDirectory()) } catch (_: Exception) { "/" }
                return r
            } catch (e: RemoteException) { c.disconnectQuietly(); throw e }
            catch (e: Exception) { c.disconnectQuietly(); throw RemoteException(Remotes.friendly(e), e) }
        }
        private fun FTPClient.disconnectQuietly() { try { if (isConnected) disconnect() } catch (_: Exception) {} }
    }

    private fun fail(): Nothing {
        val code = c.replyCode; val msg = c.replyString?.trim() ?: ""
        throw when {
            !c.isConnected -> RemoteException(t("연결이 끊겼습니다.", "Connection lost."))
            code == 550 && (msg.contains("denied", true) || msg.contains("permission", true)) -> Remotes.denied()
            code == 550 -> RemoteException(t("실패: ", "Failed: ") + msg)
            code == 552 -> RemoteException(t("서버 저장 공간이 부족합니다.", "Not enough space on the server."))
            else -> RemoteException("FTP $msg")
        }
    }
    private inline fun <T> io(f: () -> T): T = try { f() } catch (e: RemoteException) { throw e } catch (e: IOException) { throw RemoteException(Remotes.friendly(e), e) }

    private fun item(f: FTPFile) = RItem(f.name, f.isDirectory, f.size.coerceAtLeast(0), f.timestamp?.timeInMillis ?: 0)

    override fun list(path: String): List<RItem> = io {
        val files = if (mlsd) c.mlistDir(path) else {
            if (!c.changeWorkingDirectory(path)) fail()
            c.listFiles()
        }
        if (files == null) fail()
        files.filterNotNull().filter { it.name != "." && it.name != ".." && it.name.isNotEmpty() }.map { item(it) }
    }

    override fun stat(path: String): RItem? = io {
        val p = RPath.norm(path)
        if (p == "/") return@io RItem("/", true, 0, 0)
        if (mlsd) { val f = c.mlistFile(p); return@io f?.let { RItem(RPath.name(p), it.isDirectory, it.size.coerceAtLeast(0), it.timestamp?.timeInMillis ?: 0) } }
        try { list(RPath.parent(p)).firstOrNull { it.name == RPath.name(p) } } catch (_: RemoteException) { null }
    }

    override fun download(path: String, dst: OutputStream, offset: Long, p: Progress) = io {
        c.restartOffset = offset
        val ins = c.retrieveFileStream(path) ?: fail()
        val buf = ByteArray(256 * 1024)
        var ok = false
        try {
            while (true) {
                val n = ins.read(buf); if (n < 0) break
                dst.write(buf, 0, n)
                if (!p.add(n.toLong())) { c.abort(); throw Cancelled() }
            }
            ok = true
        } finally {
            try { ins.close() } catch (_: Exception) {}
            if (ok && !c.completePendingCommand()) fail()
        }
    }

    override fun upload(src: InputStream, path: String, offset: Long, total: Long, mtime: Long, p: Progress) = io {
        if (offset > 0) { var left = offset; while (left > 0) { val k = src.skip(left); if (k <= 0) throw RemoteException("skip failed"); left -= k } }
        c.restartOffset = offset
        val out = c.storeFileStream(path) ?: fail()
        val buf = ByteArray(256 * 1024)
        var ok = false
        try {
            while (true) {
                val n = src.read(buf); if (n < 0) break
                out.write(buf, 0, n)
                if (!p.add(n.toLong())) { c.abort(); throw Cancelled() }
            }
            ok = true
        } finally {
            try { out.close() } catch (_: Exception) {}
            if (ok && !c.completePendingCommand()) fail()
        }
        if (mtime > 0 && mfmt) try {
            c.setModificationTime(path, SimpleDateFormat("yyyyMMddHHmmss", Locale.US).apply { timeZone = TimeZone.getTimeZone("UTC") }.format(Date(mtime)))
        } catch (_: Exception) {}
    }

    override fun mkdir(path: String) = io { if (!c.makeDirectory(path)) fail() }
    override fun delete(path: String, isDir: Boolean) = io {
        if (isDir) Remotes.deleteRecursive(this, path, { if (!c.removeDirectory(it)) fail() }, { if (!c.deleteFile(it)) fail() })
        else if (!c.deleteFile(path)) fail()
    }
    override fun setTime(path: String, ms: Long) { if (mfmt) c.setModificationTime(path, SimpleDateFormat("yyyyMMddHHmmss", Locale.US).apply { timeZone = TimeZone.getTimeZone("UTC") }.format(Date(ms))) }
    override fun rename(from: String, to: String) = io { if (!c.rename(from, to)) fail() }
    override fun abort() { try { c.disconnect() } catch (_: Exception) {} }
    override fun close() { try { if (c.isConnected) { try { c.logout() } catch (_: Exception) {}; c.disconnect() } } catch (_: Exception) {} }
}
