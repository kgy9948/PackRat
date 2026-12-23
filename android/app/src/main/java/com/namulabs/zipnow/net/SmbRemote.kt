package com.namulabs.zipnow.net

import com.namulabs.zipnow.core.Cancelled
import com.namulabs.zipnow.core.w as t
import com.hierynomus.msdtyp.AccessMask
import com.hierynomus.msfscc.FileAttributes
import com.hierynomus.mssmb2.SMB2CreateDisposition
import com.hierynomus.mssmb2.SMB2ShareAccess
import com.hierynomus.mssmb2.SMBApiException
import com.hierynomus.security.bc.BCSecurityProvider
import com.hierynomus.smbj.SMBClient
import com.hierynomus.smbj.SmbConfig
import com.hierynomus.smbj.auth.AuthenticationContext
import com.hierynomus.smbj.connection.Connection
import com.hierynomus.smbj.session.Session
import com.hierynomus.smbj.share.DiskShare
import java.io.InputStream
import java.io.OutputStream
import java.util.EnumSet
import java.util.concurrent.TimeUnit

/** SMB 2/3 (Windows 공유 폴더 · NAS) — 사이트 경로 = "공유/하위 폴더", 사용자 = "user" 또는 "DOMAIN\user" */
class SmbRemote private constructor(
    private val client: SMBClient, private val conn: Connection, private val session: Session, private val share: DiskShare, override val home: String,
) : Remote {
    override val alive get() = conn.isConnected
    override val canResumeUpload = true

    companion object {
        private val config by lazy {
            SmbConfig.builder().withSecurityProvider(BCSecurityProvider()).withMultiProtocolNegotiate(true)
                .withTimeout(60, TimeUnit.SECONDS).withSoTimeout(120, TimeUnit.SECONDS).withBufferSize(1 shl 20).build()
        }

        fun connect(s: Site): SmbRemote {
            val parts = s.path.replace('\\', '/').trim('/').split('/', limit = 2)
            val shareName = parts[0]
            if (shareName.isEmpty()) throw RemoteException(t("시작 폴더에 공유 이름을 적어 주세요 (예: Public 또는 Public/사진).", "Enter the share name as the start folder (e.g. Public or Public/Photos)."))
            var user = s.user; var domain: String? = null
            val bs = user.indexOf('\\')
            if (bs > 0) { domain = user.substring(0, bs); user = user.substring(bs + 1) }
            val client = SMBClient(config)
            try {
                val conn = client.connect(s.host.trim('\\', '/'), s.realPort)
                val auth = if (user.isEmpty()) AuthenticationContext.anonymous() else AuthenticationContext(user, s.password.toCharArray(), domain)
                val ses = try { conn.authenticate(auth) } catch (e: SMBApiException) { conn.close(); throw if (e.status.name.contains("LOGON") || e.status.name.contains("ACCESS_DENIED")) Remotes.authFailed() else map(e) }
                val share = try { ses.connectShare(shareName) as DiskShare } catch (e: SMBApiException) {
                    ses.close(); conn.close()
                    throw if (e.status.name.contains("BAD_NETWORK_NAME")) RemoteException(t("공유 폴더를 찾을 수 없습니다 (공유 이름을 확인하세요).", "Share not found (check the share name).")) else map(e)
                } catch (e: ClassCastException) { ses.close(); conn.close(); throw RemoteException(t("디스크 공유가 아닙니다.", "Not a disk share.")) }
                return SmbRemote(client, conn, ses, share, RPath.norm(parts.getOrElse(1) { "" }))
            } catch (e: RemoteException) { client.close(); throw e }
            catch (e: Exception) { client.close(); throw RemoteException(Remotes.friendly(e), e) }
        }

        fun map(e: SMBApiException): RemoteException {
            val n = e.status.name
            return when {
                n.contains("NOT_FOUND") || n.contains("NO_SUCH_FILE") -> Remotes.notFound()
                n.contains("ACCESS_DENIED") -> Remotes.denied()
                n.contains("COLLISION") -> RemoteException(t("같은 이름이 이미 있습니다.", "The name already exists."))
                n.contains("DISK_FULL") -> RemoteException(t("서버 저장 공간이 부족합니다.", "Not enough space on the server."))
                n.contains("NOT_EMPTY") -> RemoteException(t("폴더가 비어 있지 않습니다.", "The folder is not empty."))
                n.contains("SHARING_VIOLATION") -> RemoteException(t("다른 프로그램이 쓰고 있습니다.", "The file is in use."))
                else -> RemoteException("SMB $n", e)
            }
        }
    }

    private fun p(path: String) = RPath.norm(path).trim('/').replace('/', '\\')
    private inline fun <T> io(f: () -> T): T = try { f() } catch (e: SMBApiException) { throw map(e) } catch (e: RemoteException) { throw e } catch (e: Cancelled) { throw e }
        catch (e: Exception) { throw RemoteException(Remotes.friendly(e), e) }

    private fun isDir(attr: Long) = attr and FileAttributes.FILE_ATTRIBUTE_DIRECTORY.value != 0L

    override fun list(path: String): List<RItem> = io {
        share.list(p(path)).filter { it.fileName != "." && it.fileName != ".." }.map {
            val d = isDir(it.fileAttributes)
            RItem(it.fileName, d, if (d) 0 else it.endOfFile, it.lastWriteTime.toEpochMillis())
        }
    }

    override fun stat(path: String): RItem? {
        val q = p(path)
        return try {
            val i = share.getFileInformation(q)
            val d = isDir(i.basicInformation.fileAttributes)
            RItem(if (q.isEmpty()) "/" else RPath.name(path), d, if (d) 0 else i.standardInformation.endOfFile, i.basicInformation.lastWriteTime.toEpochMillis())
        } catch (e: SMBApiException) { val m = map(e); if (m.message == Remotes.notFound().message) null else throw m }
    }

    override fun download(path: String, dst: OutputStream, offset: Long, p: Progress) = io {
        share.openFile(p(path), EnumSet.of(AccessMask.GENERIC_READ), null, SMB2ShareAccess.ALL, SMB2CreateDisposition.FILE_OPEN, null).use { f ->
            val buf = ByteArray(1 shl 20)
            var pos = offset
            while (true) {
                val n = f.read(buf, pos)
                if (n <= 0) break
                dst.write(buf, 0, n); pos += n
                if (!p.add(n.toLong())) throw Cancelled()
            }
        }
    }

    override fun upload(src: InputStream, path: String, offset: Long, total: Long, mtime: Long, p: Progress) = io {
        if (offset > 0) { var left = offset; while (left > 0) { val k = src.skip(left); if (k <= 0) throw RemoteException("skip failed"); left -= k } }
        val disp = if (offset > 0) SMB2CreateDisposition.FILE_OPEN_IF else SMB2CreateDisposition.FILE_OVERWRITE_IF
        share.openFile(p(path), EnumSet.of(AccessMask.GENERIC_WRITE), EnumSet.of(FileAttributes.FILE_ATTRIBUTE_NORMAL), SMB2ShareAccess.ALL, disp, null).use { f ->
            val buf = ByteArray(1 shl 20)
            var pos = offset
            while (true) {
                val n = src.read(buf); if (n < 0) break
                if (n == 0) continue
                f.write(buf, pos, 0, n); pos += n
                if (!p.add(n.toLong())) throw Cancelled()
            }
        }
    }

    override fun mkdir(path: String) = io { share.mkdir(p(path)) }
    override fun delete(path: String, isDir: Boolean) = io { if (isDir) share.rmdir(p(path), true) else share.rm(p(path)) }
    override fun setTime(path: String, ms: Long) = io {
        share.open(p(path), EnumSet.of(AccessMask.FILE_WRITE_ATTRIBUTES, AccessMask.FILE_READ_ATTRIBUTES), null, SMB2ShareAccess.ALL, SMB2CreateDisposition.FILE_OPEN, null).use {
            val ft = com.hierynomus.msdtyp.FileTime.ofEpochMillis(ms); val b = it.fileInformation.basicInformation
            it.setFileInformation(com.hierynomus.msfscc.fileinformation.FileBasicInformation(b.creationTime, b.lastAccessTime, ft, ft, b.fileAttributes))
        }
    }
    override fun rename(from: String, to: String) = io {
        share.open(p(from), EnumSet.of(AccessMask.DELETE, AccessMask.GENERIC_READ), null, SMB2ShareAccess.ALL, SMB2CreateDisposition.FILE_OPEN, null).use { it.rename(p(to), false) }
    }
    override fun abort() { try { conn.close(true) } catch (_: Exception) {} }
    override fun close() {
        try { share.close() } catch (_: Exception) {}
        try { session.close() } catch (_: Exception) {}
        try { conn.close() } catch (_: Exception) {}
        try { client.close() } catch (_: Exception) {}
    }
}
