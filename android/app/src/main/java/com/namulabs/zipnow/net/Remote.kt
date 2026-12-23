package com.namulabs.zipnow.net

import com.namulabs.zipnow.core.w as t
import com.namulabs.zipnow.core.Cancelled
import java.io.InputStream
import java.io.OutputStream
import java.net.ConnectException
import java.net.NoRouteToHostException
import java.net.SocketTimeoutException
import java.net.UnknownHostException
import java.security.KeyStore
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.SSLHandshakeException
import javax.net.ssl.TrustManagerFactory
import javax.net.ssl.X509TrustManager

data class RItem(val name: String, val isDir: Boolean, val size: Long, val mtime: Long /* ms UTC, 0 = 모름 */)

class RemoteException(msg: String, cause: Throwable? = null) : java.io.IOException(msg, cause)

/** 진행 알림 (더 받은 바이트) — false 를 돌려주면 멈춤 */
fun interface Progress { fun add(n: Long): Boolean }

/** 원격 파일 시스템 연결 하나 (스레드 안전하지 않음 — 동시 전송은 연결을 따로 엶) */
interface Remote : AutoCloseable {
    val home: String
    val alive: Boolean
    fun list(path: String): List<RItem>
    fun stat(path: String): RItem?
    /** offset 부터 끝까지 dst 로 */
    fun download(path: String, dst: OutputStream, offset: Long, p: Progress)
    /** src 를 path 의 offset 부터 (offset > 0 = 이어 올리기, canResumeUpload 가 true 일 때만) */
    fun upload(src: InputStream, path: String, offset: Long, total: Long, mtime: Long, p: Progress)
    val canResumeUpload: Boolean
    val canResumeDownload: Boolean get() = true
    fun mkdir(path: String)
    fun delete(path: String, isDir: Boolean)
    fun rename(from: String, to: String)
    /** 바뀐 시각 적기 (서버가 받지 않으면 아무 일도 없음) */
    fun setTime(path: String, ms: Long) {}
    /** 다른 쪽으로 끊어 진행 중인 작업을 멈추게 (취소) */
    fun abort() { try { close() } catch (_: Exception) {} }
}

object RPath {
    fun join(dir: String, name: String) = if (dir.endsWith("/")) dir + name else "$dir/$name"
    fun parent(p: String): String { val s = p.trimEnd('/'); val i = s.lastIndexOf('/'); return if (i <= 0) "/" else s.substring(0, i) }
    fun name(p: String): String { val s = p.trimEnd('/'); val i = s.lastIndexOf('/'); return if (i < 0) s else s.substring(i + 1) }
    fun norm(p: String?): String {
        val st = ArrayList<String>()
        for (s in (p ?: "/").replace('\\', '/').split('/')) {
            if (s.isEmpty() || s == ".") continue
            if (s == "..") { if (st.isNotEmpty()) st.removeAt(st.size - 1); continue }
            st.add(s)
        }
        return "/" + st.joinToString("/")
    }
}

object Remotes {
    const val CONNECT_TIMEOUT = 15000

    fun connect(site: Site): Remote = try {
        val s = site
        when (s.proto) {
            "sftp" -> SftpRemote.connect(s)
            "ftp", "ftpes", "ftps" -> FtpRemote.connect(s)
            "dav", "davs" -> DavRemote.connect(s)
            "smb" -> SmbRemote.connect(s)
            "now" -> NowRemote.connect(s)
            else -> throw RemoteException("unknown protocol ${s.proto}")
        }
    } catch (e: RemoteException) { throw e } catch (e: Exception) { throw RemoteException(friendly(e), e) }

    fun friendly(e0: Throwable): String {
        var e = e0
        while (e.cause != null && e !is RemoteException && e.message.isNullOrBlank()) e = e.cause!!
        return when {
            e is RemoteException -> e.message ?: "?"
            e is ConnectException || e.message?.contains("ECONNREFUSED") == true -> t("서버가 연결을 거부했습니다 (서버가 꺼져 있거나 포트가 다름).", "The server refused the connection (server off or wrong port).")
            e is SocketTimeoutException || e.message?.contains("timeout", true) == true -> t("응답이 없습니다 (주소 · 방화벽을 확인하세요).", "No response (check the address and firewall).")
            e is UnknownHostException -> t("서버 이름을 찾을 수 없습니다.", "Server name not found.")
            e is NoRouteToHostException -> t("네트워크에 닿을 수 없습니다.", "Network unreachable.")
            e is SSLHandshakeException || e.cause is CertificateException -> t("보안 연결에 실패했습니다 (서버 인증서를 신뢰하지 않음).", "Secure connection failed (server certificate not trusted).")
            else -> e.message ?: e.javaClass.simpleName
        }
    }

    fun authFailed() = RemoteException(t("로그인 실패: 사용자 이름 또는 비밀번호가 틀렸습니다.", "Login failed: wrong user name or password."))
    fun notFound() = RemoteException(t("파일이나 폴더가 없습니다.", "File or folder not found."))
    fun denied() = RemoteException(t("권한이 없습니다.", "Permission denied."))

    /** 폴더 통째로 지우기 (재귀 삭제를 못 하는 프로토콜용) */
    fun deleteRecursive(r: Remote, path: String, rmdir: (String) -> Unit, rm: (String) -> Unit) {
        for (c in r.list(path)) {
            val cp = RPath.join(path, c.name)
            if (c.isDir) deleteRecursive(r, cp, rmdir, rm) else rm(cp)
        }
        rmdir(path)
    }

    /** 시스템 인증서로 먼저 확인, 안 되면 지문으로 (처음이면 묻고 기억, 바뀌면 경고) */
    class TofuTrust(private val proto: String, private val host: String, private val port: Int) : X509TrustManager {
        private val sys: X509TrustManager = TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm()).run {
            init(null as KeyStore?); trustManagers.first { it is X509TrustManager } as X509TrustManager
        }
        @Volatile var acceptedFp: String? = null
        @Volatile var systemOk = false
        override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) = throw CertificateException()
        override fun getAcceptedIssuers(): Array<X509Certificate> = sys.acceptedIssuers
        override fun checkServerTrusted(chain: Array<out X509Certificate>, authType: String) {
            try { sys.checkServerTrusted(chain, authType); systemOk = true; return } catch (_: CertificateException) {}
            val fp = Trust.tlsFp(chain[0].encoded)
            if (fp == acceptedFp) return
            if (!Trust.check(proto, host, port, fp)) throw CertificateException("untrusted")
            acceptedFp = fp
        }
        /** 시스템이 믿는 인증서면 이름 확인도 시스템 방식, 지문으로 받아들인 것이면 이름은 보지 않음 */
        fun verifyHost(hostname: String, session: javax.net.ssl.SSLSession): Boolean {
            val c = try { session.peerCertificates.firstOrNull() } catch (_: Exception) { null } ?: return false
            val fp = Trust.tlsFp(c.encoded)
            if (fp == acceptedFp || Trust.get(Trust.key(proto, host, port)) == fp) return true
            return javax.net.ssl.HttpsURLConnection.getDefaultHostnameVerifier().verify(hostname, session)
        }
    }
}
