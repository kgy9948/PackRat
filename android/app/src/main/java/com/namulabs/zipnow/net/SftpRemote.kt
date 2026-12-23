package com.namulabs.zipnow.net

import com.namulabs.zipnow.core.w as t
import com.jcraft.jsch.ChannelSftp
import com.jcraft.jsch.HostKey
import com.jcraft.jsch.HostKeyRepository
import com.jcraft.jsch.JSch
import com.jcraft.jsch.JSchException
import com.jcraft.jsch.Session
import com.jcraft.jsch.SftpATTRS
import com.jcraft.jsch.SftpException
import com.jcraft.jsch.SftpProgressMonitor
import com.jcraft.jsch.UIKeyboardInteractive
import com.jcraft.jsch.UserInfo
import java.io.InputStream
import java.io.OutputStream

/** SFTP (JSch — mwiede 판: curve25519 · ed25519 · aes-gcm · rsa-sha2) */
class SftpRemote private constructor(private val session: Session, private val sftp: ChannelSftp) : Remote {
    override val home: String = try { RPath.norm(sftp.pwd()) } catch (_: Exception) { "/" }
    override val alive get() = session.isConnected && sftp.isConnected
    override val canResumeUpload = true

    companion object {
        init {
            // Android 에는 Java 11/15 의 XDH · EdDSA 가 없을 수 있음 → BouncyCastle 구현을 씀
            JSch.setConfig("xdh", "com.jcraft.jsch.bc.XDH")
            JSch.setConfig("ssh-ed25519", "com.jcraft.jsch.bc.SignatureEd25519")
            JSch.setConfig("ssh-ed448", "com.jcraft.jsch.bc.SignatureEd448")
            JSch.setConfig("keypairgen.eddsa", "com.jcraft.jsch.bc.KeyPairGenEdDSA")
        }

        fun connect(s: Site): SftpRemote {
            val jsch = JSch()
            val pw = s.password
            jsch.hostKeyRepository = TofuRepo(s.host, s.realPort)
            if (s.keyFile.isNotEmpty()) {
                val f = Sites.keyDir().resolve(s.keyFile)
                if (f.exists()) try { jsch.addIdentity(s.keyFile, f.readBytes(), null, if (pw.isNotEmpty()) pw.toByteArray() else null) }
                catch (e: JSchException) { throw RemoteException(t("키 파일을 읽을 수 없습니다: ", "Cannot read the key file: ") + e.message, e) }
            }
            val ses = jsch.getSession(s.user, s.host, s.realPort)
            ses.setConfig("StrictHostKeyChecking", "yes")
            ses.setConfig("PreferredAuthentications", "publickey,keyboard-interactive,password")
            if (pw.isNotEmpty()) ses.setPassword(pw)
            ses.userInfo = Ui(pw)
            ses.setServerAliveInterval(30000)
            try { ses.connect(Remotes.CONNECT_TIMEOUT) }
            catch (e: JSchException) {
                val m = e.message ?: ""
                throw when {
                    m.contains("Auth fail", true) || m.contains("Auth cancel", true) || m.contains("authentication failures", true) -> Remotes.authFailed()
                    m.contains("reject HostKey", true) || m.contains("HostKey has been changed", true) ->
                        RemoteException(t("서버 키를 신뢰하지 않아 연결을 멈췄습니다.", "Stopped: the server key was not trusted."), e)
                    e.cause != null -> RemoteException(Remotes.friendly(e.cause!!), e)
                    else -> RemoteException(m, e)
                }
            }
            val ch = ses.openChannel("sftp") as ChannelSftp
            try { ch.connect(Remotes.CONNECT_TIMEOUT) } catch (e: Exception) { ses.disconnect(); throw RemoteException(Remotes.friendly(e), e) }
            ch.setFilenameEncoding(Charsets.UTF_8)
            return SftpRemote(ses, ch)
        }
    }

    /** known_hosts 대신: 처음 본 키는 지문을 보여 주고 기억, 바뀌면 경고 */
    private class TofuRepo(val host: String, val port: Int) : HostKeyRepository {
        override fun check(h: String?, key: ByteArray): Int = if (Trust.check("ssh", host, port, Trust.sshFp(key))) HostKeyRepository.OK else HostKeyRepository.NOT_INCLUDED
        override fun add(hostkey: HostKey?, ui: UserInfo?) {}
        override fun remove(host: String?, type: String?) {}
        override fun remove(host: String?, type: String?, key: ByteArray?) {}
        override fun getKnownHostsRepositoryID() = "zipnow"
        override fun getHostKey(): Array<HostKey> = emptyArray()
        override fun getHostKey(host: String?, type: String?): Array<HostKey> = emptyArray()
    }

    private class Ui(val pw: String) : UserInfo, UIKeyboardInteractive {
        override fun getPassphrase() = pw
        override fun getPassword() = pw
        // 저장한 비밀번호는 JSch 가 이미 한 번 써 봄. 틀린 것을 되풀이해 보내면 서버가 이 휴대폰을 막으므로 다시 묻지 않음
        override fun promptPassword(message: String?) = false
        private var asked = false
        override fun promptPassphrase(message: String?) = pw.isNotEmpty()
        override fun promptYesNo(message: String?) = false
        override fun showMessage(message: String?) {}
        override fun promptKeyboardInteractive(destination: String?, name: String?, instruction: String?, prompt: Array<out String>, echo: BooleanArray): Array<String>? =
            if (pw.isEmpty() || (asked && prompt.isNotEmpty())) null else { if (prompt.isNotEmpty()) asked = true; Array(prompt.size) { pw } }
    }

    private inline fun <T> io(f: () -> T): T = try { f() } catch (e: SftpException) {
        throw when (e.id) {
            ChannelSftp.SSH_FX_NO_SUCH_FILE -> Remotes.notFound()
            ChannelSftp.SSH_FX_PERMISSION_DENIED -> Remotes.denied()
            else -> if (!alive) RemoteException(t("연결이 끊겼습니다.", "Connection lost."), e) else RemoteException(e.message ?: "SFTP error ${e.id}", e)
        }
    }

    private fun item(name: String, a: SftpATTRS) = RItem(name, a.isDir, a.size, a.mTime.toLong() * 1000)

    override fun list(path: String): List<RItem> = io {
        val out = ArrayList<RItem>()
        for (e in sftp.ls(path)) {
            val le = e as ChannelSftp.LsEntry
            if (le.filename == "." || le.filename == "..") continue
            var a = le.attrs
            if (a.isLink) try { a = sftp.stat(RPath.join(path, le.filename)) } catch (_: Exception) {}
            out.add(item(le.filename, a))
        }
        out
    }

    override fun stat(path: String): RItem? = try { item(RPath.name(path).ifEmpty { "/" }, sftp.stat(path)) } catch (e: SftpException) {
        if (e.id == ChannelSftp.SSH_FX_NO_SUCH_FILE) null else throw RemoteException(e.message ?: "SFTP", e)
    }

    private class Mon(val p: Progress) : SftpProgressMonitor {
        override fun init(op: Int, src: String?, dest: String?, max: Long) {}
        override fun count(count: Long) = p.add(count)
        override fun end() {}
    }

    override fun download(path: String, dst: OutputStream, offset: Long, p: Progress) = io {
        sftp.get(path, dst, Mon(p), if (offset > 0) ChannelSftp.RESUME else ChannelSftp.OVERWRITE, offset)
    }

    override fun upload(src: InputStream, path: String, offset: Long, total: Long, mtime: Long, p: Progress) = io {
        if (offset > 0) {
            var left = offset
            while (left > 0) { val k = src.skip(left); if (k <= 0) throw RemoteException("skip failed"); left -= k }
            sftp.put(src, path, Mon(p), ChannelSftp.APPEND)
        } else sftp.put(src, path, Mon(p), ChannelSftp.OVERWRITE)
        if (mtime > 0) try { sftp.setMtime(path, (mtime / 1000).toInt()) } catch (_: Exception) {}
    }

    override fun mkdir(path: String) = io { sftp.mkdir(path) }
    override fun delete(path: String, isDir: Boolean) = io { if (isDir) Remotes.deleteRecursive(this, path, { sftp.rmdir(it) }, { sftp.rm(it) }) else sftp.rm(path) }
    override fun setTime(path: String, ms: Long) = io { sftp.setMtime(path, (ms / 1000).toInt()) }
    override fun rename(from: String, to: String) = io { sftp.rename(from, to) }
    override fun close() { try { sftp.disconnect() } catch (_: Exception) {}; try { session.disconnect() } catch (_: Exception) {} }
}
