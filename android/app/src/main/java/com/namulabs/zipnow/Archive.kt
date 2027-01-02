package com.namulabs.zipnow

import com.namulabs.zipnow.core.Look
import com.namulabs.zipnow.core.ZipPass
import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import android.provider.OpenableColumns
import android.system.Os
import android.system.OsConstants
import com.github.junrar.Archive
import com.github.junrar.exception.CrcErrorException
import com.github.junrar.exception.UnsupportedRarEncryptedException
import com.github.junrar.exception.UnsupportedRarV5Exception
import com.github.junrar.io.SeekableReadOnlyByteChannel
import com.github.junrar.volume.Volume
import com.github.junrar.volume.VolumeManager
import net.lingala.zip4j.exception.ZipException
import org.apache.commons.compress.PasswordRequiredException
import org.apache.commons.compress.archivers.sevenz.SevenZFile
import org.apache.commons.compress.archivers.sevenz.SevenZMethod
import org.apache.commons.compress.archivers.tar.TarArchiveInputStream
import org.apache.commons.compress.archivers.zip.ZipArchiveEntry
import org.apache.commons.compress.archivers.zip.ZipFile
import org.apache.commons.compress.compressors.bzip2.BZip2CompressorInputStream
import org.apache.commons.compress.compressors.gzip.GzipCompressorInputStream
import org.apache.commons.compress.compressors.xz.XZCompressorInputStream
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.Closeable
import java.io.EOFException
import java.io.File
import java.io.FileInputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.io.RandomAccessFile
import java.nio.ByteBuffer
import java.nio.channels.FileChannel
import java.nio.channels.SeekableByteChannel
import java.nio.charset.CharacterCodingException
import java.nio.charset.Charset
import java.nio.charset.CodingErrorAction
import java.util.zip.CRC32

enum class Fmt(val label: String, val ext: String, val mime: String) {
    ZIP("ZIP", "zip", "application/zip"),
    SEVENZ("7z", "7z", "application/x-7z-compressed"),
    TGZ("tar.gz", "tar.gz", "application/gzip"),
    TXZ("tar.xz", "tar.xz", "application/x-xz"),
    TBZ2("tar.bz2", "tar.bz2", "application/x-bzip2"),
    TAR("tar", "tar", "application/x-tar"),
    GZ("gz", "gz", "application/gzip"),
    XZ("xz", "xz", "application/x-xz"),
    BZ2("bz2", "bz2", "application/x-bzip2"),
    RAR("RAR", "rar", "application/vnd.rar"),
    RAR5("RAR5", "rar", "application/vnd.rar"),
    ZSTD("zst", "zst", "application/zstd"),
    UNKNOWN("?", "", "application/octet-stream");

    companion object { val creatable = listOf(ZIP, SEVENZ, TGZ, TXZ, TBZ2, TAR) }
}

/** 압축 파일 안의 항목 하나. path 는 안전하게 다듬은 상대 경로 ("/" 구분, 앞뒤 "/" 없음) */
class Entry(val path: String, val dir: Boolean, val size: Long, val packed: Long, val time: Long, val encrypted: Boolean)

class ArchiveInfo(
    val uri: Uri, val name: String, val size: Long, val fmt: Fmt, val entries: List<Entry>,
    val encrypted: Boolean, val cp949: Boolean, @Volatile var password: String?,
    /** tar 안의 바로 가기(심볼릭 링크) · 장치처럼 풀 수 없어 목록에서 뺀 것의 수 */
    val links: Int = 0,
    /** 이 압축 파일에 맞는 ZIP 암호 바이트 (암호 글자 → 바이트). 한 번 찾으면 다시 쓴다 */
    @Volatile internal var zipKey: Pair<String, ByteArray>? = null,
    /** 목록이 온전하지 않으면 그 까닭 (잘림 · 개수가 맞지 않음). 이런 파일은 고치지 않고, 풀거나 검사하면 꼭 알린다 */
    val broken: String? = null,
    /** 풀기 전에 조심할 것 · 압축 파일에 적힌 메모 */
    val finds: List<String> = emptyList(), val note: String = "",
) {
    /** 지나치게 커져도 된다고 사용자가 답함 */
    @Volatile var bigOk = false
    /** 같은 자리에 항목이 둘 이상인 경로 */
    val twice: Set<String> by lazy { val s = HashSet<String>(); entries.filter { !it.dir }.mapNotNull { if (s.add(it.path)) null else it.path }.toSet() }
    val files get() = entries.count { !it.dir }
    val unpacked get() = Look.total(entries.map { if (it.dir) 0L else it.size })
}

/* ───────────── 이름 · 경로 ───────────── */

val CP949: Charset = listOf("x-windows-949", "windows-949", "MS949", "CP949", "EUC-KR")
    .firstNotNullOfOrNull { runCatching { Charset.forName(it) }.getOrNull() } ?: Charsets.UTF_8

/** UTF-8 표시가 없는 ZIP 이름: 올바른 UTF-8 이면 UTF-8, 아니면 옛 한국어(CP949) */
fun decodeName(raw: ByteArray): Pair<String, Boolean> = try {
    Charsets.UTF_8.newDecoder().onMalformedInput(CodingErrorAction.REPORT).onUnmappableCharacter(CodingErrorAction.REPORT)
        .decode(ByteBuffer.wrap(raw)).toString() to false
} catch (e: CharacterCodingException) {
    String(raw, CP949) to true
}

/** ../ · 절대 경로 · 쓸 수 없는 글자를 걸러낸 상대 경로 (Zip Slip 방지) */
fun cleanPath(p: String): String? {
    val parts = p.replace('\\', '/').split('/')
        .map { it.trim() }
        .filter { it.isNotEmpty() && it != "." && it != ".." }
        .map { s -> buildString { s.forEach { c -> append(if (c < ' ' || Look.turns(c) || c in "\":*?<>|") '_' else c) } }.trimEnd('.').ifEmpty { "_" } }
    // 폴더가 200겹을 넘는 이름은 나머지를 한 이름으로 (끝없이 깊은 폴더로 앱을 멈추게 하는 파일)
    val l = if (parts.size > 200) parts.take(199) + parts.drop(199).joinToString("_").take(200) else parts
    return l.joinToString("/").ifEmpty { null }
}

fun baseName(name: String): String {
    val l = name.lowercase()
    for (e in listOf(".tar.gz", ".tar.xz", ".tar.bz2", ".tar.zst", ".tgz", ".txz", ".tbz2", ".tbz", ".zip", ".7z", ".rar", ".tar", ".gz", ".xz", ".bz2", ".zst"))
        if (l.endsWith(e) && name.length > e.length) return name.substring(0, name.length - e.length)
    return name.substringBeforeLast('.').ifEmpty { name }
}

fun displayName(ctx: Context, uri: Uri): Pair<String, Long> {
    Joined.of(uri)?.let { return it.name to Joined.size(ctx, it) }
    // 파일 탐색기(모든 파일 접근)에서 온 file:// 은 파일에서 바로
    if (uri.scheme == "file") uri.path?.let { val f = File(it); return f.name to (if (f.isFile) f.length() else -1L) }
    var name: String? = null; var size = -1L
    runCatching {
        ctx.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { c ->
            if (c.moveToFirst()) {
                name = c.getString(0)
                if (!c.isNull(1)) size = c.getLong(1)
            }
        }
    }
    if (name == null) name = uri.lastPathSegment?.substringAfterLast('/')
    return (name ?: "archive") to size
}

/* ───────────── 형식 알아내기 ───────────── */

private fun ByteArray.starts(vararg b: Int) = size >= b.size && b.indices.all { this[it] == b[it].toByte() }

private fun readHead(i: InputStream, n: Int): ByteArray {
    val b = ByteArray(n); var r = 0
    while (r < n) { val k = i.read(b, r, n - r); if (k <= 0) break; r += k }
    return b.copyOf(r)
}

fun detect(ctx: Context, uri: Uri, name: String): Fmt {
    val head = openIn(ctx, uri).use { readHead(it, 512) }
    fun inner(kind: Fmt, tar: Fmt): Fmt = runCatching {
        openIn(ctx, uri).use { raw ->
            val h = readHead(decompress(kind, BufferedInputStream(raw)), 512)
            if (h.size >= 263 && TarArchiveInputStream.matches(h, h.size)) tar else kind
        }
    }.getOrDefault(kind)
    val l = name.lowercase()
    return when {
        head.starts(0x50, 0x4B, 0x03, 0x04) || head.starts(0x50, 0x4B, 0x05, 0x06) || head.starts(0x50, 0x4B, 0x07, 0x08) -> Fmt.ZIP
        head.starts(0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C) -> Fmt.SEVENZ
        head.starts(0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x01, 0x00) -> Fmt.RAR5
        head.starts(0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00) -> Fmt.RAR
        head.starts(0x1F, 0x8B) -> inner(Fmt.GZ, Fmt.TGZ)
        head.starts(0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00) -> inner(Fmt.XZ, Fmt.TXZ)
        head.starts(0x42, 0x5A, 0x68) -> inner(Fmt.BZ2, Fmt.TBZ2)
        head.starts(0x28, 0xB5, 0x2F, 0xFD) -> Fmt.ZSTD
        head.size >= 263 && TarArchiveInputStream.matches(head, head.size) -> Fmt.TAR
        l.endsWith(".zip") || l.endsWith(".jar") || l.endsWith(".apk") -> Fmt.ZIP   // 앞에 다른 데이터가 붙은 ZIP
        l.endsWith(".tar") -> Fmt.TAR
        else -> Fmt.UNKNOWN
    }
}

internal fun decompress(f: Fmt, i: InputStream): InputStream = when (f) {
    Fmt.GZ, Fmt.TGZ -> GzipCompressorInputStream(i, true)
    Fmt.XZ, Fmt.TXZ -> XZCompressorInputStream(i, true, memKiB())
    Fmt.BZ2, Fmt.TBZ2 -> BZip2CompressorInputStream(i, true)
    else -> i
}

/** 풀 때 쓸 메모리의 한도 (KiB): 사전 크기를 몇 GB 로 적은 파일이 앱을 죽이지 않게 */
internal fun memKiB() = (Runtime.getRuntime().maxMemory() / 1024 * 3 / 4).coerceAtMost(Int.MAX_VALUE.toLong()).toInt()

/* ───────────── 임의 접근 (ZIP · 7z · RAR) ───────────── */

/** 파일 하나가 아닌 것을 파일처럼 열기: 나뉜 압축 파일(조각들) · 압축 파일 안의 압축 파일(메모리) */
internal object Joined {
    class Set(val name: String, val parts: List<Uri>, val zip: Boolean, val bytes: ByteArray?)
    private val sets = java.util.concurrent.ConcurrentHashMap<String, Set>(); private val n = java.util.concurrent.atomic.AtomicInteger()
    fun of(u: Uri) = if (u.scheme == "zn-joined") sets[u.toString()] else null
    fun put(s: Set): Uri { val u = Uri.parse("zn-joined://x/" + n.incrementAndGet()); sets[u.toString()] = s; return u }
    fun drop(u: Uri) { sets.remove(u.toString()) }
    fun size(ctx: Context, s: Set) = s.bytes?.size?.toLong() ?: s.parts.sumOf { displayName(ctx, it).second }
    fun seek(ctx: Context, s: Set): Seek {
        if (s.bytes != null) return Seek(org.apache.commons.compress.utils.SeekableInMemoryByteChannel(s.bytes), emptyList(), null)
        val l = s.parts.map { openSeek(ctx, it, null) }; val ch = l.map { it.ch }.toTypedArray()
        return Seek(if (s.zip) org.apache.commons.compress.archivers.zip.ZipSplitReadOnlySeekableByteChannel.forOrderedSeekableByteChannels(*ch) else org.apache.commons.compress.utils.MultiReadOnlySeekableByteChannel.forSeekableByteChannels(*ch), l, null)
    }
}
/** 내용을 차례로 읽기 (나뉜 것 · 메모리에 든 것도) */
internal fun openIn(ctx: Context, uri: Uri): InputStream {
    val s = Joined.of(uri) ?: return ctx.contentResolver.openInputStream(uri) ?: throw IOException(uri.lastPathSegment); s.bytes?.let { return java.io.ByteArrayInputStream(it) }
    return java.io.SequenceInputStream(java.util.Collections.enumeration(s.parts.map { u -> object : InputStream() { val i by lazy { ctx.contentResolver.openInputStream(u)!! }; override fun read() = i.read(); override fun read(b: ByteArray, o: Int, l: Int) = i.read(b, o, l); override fun close() = i.close() } as InputStream }))
}

/** 고른 파일을 앞뒤로 오가며 읽기. 진짜 파일이면 그대로, 파이프 · 클라우드면 임시 파일로 복사 */
class Seek(val ch: SeekableByteChannel, private val closers: List<Closeable>, private val temp: File?) : Closeable {
    override fun close() { closers.forEach { runCatching { it.close() } }; temp?.delete() }
}

fun openSeek(ctx: Context, uri: Uri, prog: Prog?): Seek {
    Joined.of(uri)?.let { return Joined.seek(ctx, it) }
    try {
        val pfd = ctx.contentResolver.openFileDescriptor(uri, "r")
        if (pfd != null) {
            if (OsConstants.S_ISREG(Os.fstat(pfd.fileDescriptor).st_mode)) {
                val fis = FileInputStream(pfd.fileDescriptor)
                val ch = fis.channel; ch.position(0)
                return Seek(ch, listOf(fis, pfd), null)
            }
            pfd.close()
        }
    } catch (e: SecurityException) { throw e } catch (e: Exception) { /* 아래에서 복사 */ }
    val f = File.createTempFile("zn-", ".tmp", ctx.cacheDir)
    try {
        prog?.phase = t("임시 파일로 복사하는 중", "Copying to a temp file")
        ctx.contentResolver.openInputStream(uri)!!.use { i -> f.outputStream().use { o -> copy(i, o, prog) } }
        val raf = RandomAccessFile(f, "r")
        return Seek(raf.channel, listOf(raf), f)
    } catch (e: Throwable) { f.delete(); throw e }
}

/** junrar 가 우리 채널을 읽게 하는 다리 */
private class RarChannel(private val ch: SeekableByteChannel) : SeekableReadOnlyByteChannel {
    private var pos = 0L
    private val one = ByteArray(1)
    override fun getPosition() = pos
    override fun setPosition(p: Long) { pos = p }
    override fun read(): Int = if (read(one, 0, 1) <= 0) -1 else one[0].toInt() and 0xFF
    override fun read(b: ByteArray, off: Int, len: Int): Int {
        if (len == 0) return 0
        val bb = ByteBuffer.wrap(b, off, len)
        val n = if (ch is FileChannel) ch.read(bb, pos) else synchronized(ch) { ch.position(pos); ch.read(bb) }
        if (n > 0) pos += n
        return n
    }
    override fun readFully(b: ByteArray, len: Int): Int {
        var r = 0
        while (r < len) { val n = read(b, r, len - r); if (n <= 0) throw EOFException(); r += n }
        return len
    }
    override fun close() {}
}

internal fun openRar(seek: Seek, password: String?): Archive {
    val length = seek.ch.size()
    val vm = object : VolumeManager {
        override fun nextVolume(archive: Archive, last: Volume?): Volume? = if (last != null) null else object : Volume {
            override fun getChannel(): SeekableReadOnlyByteChannel = RarChannel(seek.ch)
            override fun getLength() = length
            override fun getArchive() = archive
        }
    }
    return Archive(vm, null, password)
}

/* ───────────── 목록 ───────────── */

internal fun zipEntryOf(ze: ZipArchiveEntry): Pair<Entry?, Boolean> {
    val (name, cp) = if (ze.nameSource == ZipArchiveEntry.NameSource.NAME) decodeName(ze.rawName ?: ze.name.toByteArray()) else ze.name to false
    val p = cleanPath(name) ?: return null to cp
    return Entry(p, ze.isDirectory, ze.size, ze.compressedSize, ze.time, ze.generalPurposeBit.usesEncryption()) to cp
}

internal fun openZip(seek: Seek): ZipFile = ZipFile.builder().setSeekableByteChannel(seek.ch).setUseUnicodeExtraFields(true).get()

private fun open7z(seek: Seek, name: String, pw: String?): SevenZFile {
    val b = SevenZFile.builder().setSeekableByteChannel(seek.ch).setMaxMemoryLimitKb(memKiB()).setDefaultName(baseName(name)).setUseDefaultNameForUnnamedEntries(true)
    if (pw != null) b.setPassword(pw.toCharArray())
    return b.get()
}

fun singleName(archive: String): String {
    val b = baseName(archive)
    return if (b == archive) "$archive.out" else b
}

class Unsupported(msg: String) : IOException(msg)

/** ZIP 의 끝 레코드에 적힌 항목 수. 끝 레코드가 없으면 -1. ZIP64(4GB · 65,535개 넘음)도 */
internal fun zipCount(ch: SeekableByteChannel): Long {
    fun at(pos: Long, n: Int): ByteBuffer? { if (pos < 0 || pos + n > ch.size()) return null; val b = ByteBuffer.allocate(n).order(java.nio.ByteOrder.LITTLE_ENDIAN); ch.position(pos); while (b.hasRemaining()) if (ch.read(b) < 0) return null; b.flip(); return b }
    val keep = ch.position()
    try {
        val n = minOf(ch.size(), 65557L).toInt(); val b = at(ch.size() - n, n) ?: return -1
        val i = (n - 22 downTo 0).firstOrNull { b.getInt(it) == 0x06054b50 && it + 22 + (b.getShort(it + 20).toInt() and 0xFFFF) == n } ?: (n - 22 downTo 0).firstOrNull { b.getInt(it) == 0x06054b50 } ?: return -1
        val end = ch.size() - n + i
        at(end - 20, 20)?.let { l -> if (l.getInt(0) == 0x07064b50) for (p in longArrayOf(l.getLong(8), end - 76)) at(p, 56)?.let { z -> if (z.getInt(0) == 0x06064b50) return z.getLong(32) } }
        return b.getShort(i + 10).toLong() and 0xFFFF
    } finally { ch.position(keep) }
}

/** ZIP 에 적힌 메모 (없으면 "") */
internal fun zipNote(ch: SeekableByteChannel): ByteArray {
    val keep = ch.position()
    try {
        val n = minOf(ch.size(), 65557L).toInt(); val b = ByteBuffer.allocate(n).order(java.nio.ByteOrder.LITTLE_ENDIAN); ch.position(ch.size() - n); while (b.hasRemaining()) if (ch.read(b) < 0) return ByteArray(0)
        val i = (n - 22 downTo 0).firstOrNull { b.getInt(it) == 0x06054b50 && it + 22 + (b.getShort(it + 20).toInt() and 0xFFFF) == n } ?: return ByteArray(0); return b.array().copyOfRange(i + 22, n)
    } finally { ch.position(keep) }
}

/** 풀기 전에 조심할 것 모으기: 다듬기 전의 이름을 본다 */
private class Watch { private val odd = ArrayList<String>(); private val out = ArrayList<String>(); private val run = ArrayList<String>()
    fun see(raw: String?, dir: Boolean) { val n = raw ?: return; if (Look.outside(n)) out += n; if (dir) return; if (Look.disguised(n)) odd += n else if (Look.runs(n)) run += n }
    private fun line(l: List<String>, ko: String, en: String) = if (l.isEmpty()) null else t(ko, en) + "\n" + l.take(4).joinToString("\n") { "  · " + it.filterNot { c -> c < ' ' || Look.turns(c) }.takeLast(120) } + if (l.size > 4) "\n  " + t("… ${l.size - 4}개 더", "… ${l.size - 4} more") else ""
    fun finds(unpacked: Long, size: Long) = listOfNotNull(if (size > 0 && unpacked > Look.limit(size)) bigText(unpacked, size) else null,
        line(odd, "다른 종류로 보이게 꾸민 이름입니다. 열면 프로그램이 실행될 수 있습니다", "Names made to look like another type. Opening them may run a program"),
        line(out, "푸는 폴더 밖에 쓰려는 이름입니다. PackRat 은 폴더 안으로 옮겨 풉니다", "Names that try to write outside the target folder. PackRat keeps them inside"),
        line(run, "실행되는 파일이 들어 있습니다. 보낸 사람을 아는지 확인하세요", "Contains programs or scripts. Make sure you know who sent them"))
}
/** 풀면 지나치게 커지는 압축 파일 */
class BigArchive(msg: String) : RuntimeException(msg)
private fun bigText(out: Long, size: Long) = t("${sizeText(size)} 짜리 압축 파일인데 풀면 ${sizeText(out)} 가 됩니다. 저장 공간을 가득 채우려고 만든 파일일 수 있습니다", "This ${sizeText(size)} archive grows to ${sizeText(out)}. It may have been made to fill up your storage")

/** 압축된 흐름을 끝까지 읽는다: tar 의 끝 표시 뒤에 있는 gz 의 확인값(CRC)까지 봐야 깨진 것을 안다 */
internal fun drain(i: InputStream, prog: Prog?) { val b = ByteArray(1 shl 16); while (true) { prog?.check(); if (i.read(b) < 0) return } }

private fun cutText(e: Exception) = t("압축 파일이 잘렸거나 손상되어 뒤쪽을 읽지 못했습니다", "The archive is cut off or damaged, so the rest couldn't be read") + (e.message?.let { " ($it)" } ?: "")

/** 압축 파일을 열어 항목 목록 만들기 */
fun list(ctx: Context, uri: Uri, password: String?, prog: Prog): ArchiveInfo {
    val (name, size) = displayName(ctx, uri)
    prog.phase = t("여는 중", "Opening"); prog.cur = name
    val fmt = detect(ctx, uri, name)
    val out = ArrayList<Entry>()
    var cp949 = false; var links = 0; var broken: String? = null; val watch = Watch(); var note = ""
    when (fmt) {
        Fmt.ZIP -> openSeek(ctx, uri, prog).use { s ->
            openZip(s).use { zf ->
                note = decodeName(zipNote(s.ch)).first.trim()
                val all = zf.entries.toList(); val said = zipCount(s.ch)
                // 비었다고 적혀 있는데 내용이 있거나, 적힌 개수와 다르면 목록을 믿지 않는다
                if (said != all.size.toLong() && said != (all.size.toLong() and 0xFFFF) || all.isEmpty() && s.ch.size() > 22) broken = t("압축 파일의 목록이 손상되어 일부만 보일 수 있습니다", "The archive's file list is damaged, so some files may be missing")
                for (ze in all) { prog.check(); watch.see(ze.name, ze.isDirectory); val (e, cp) = zipEntryOf(ze); if (cp) cp949 = true; e?.let { out += it } }
            }
        }
        Fmt.SEVENZ -> openSeek(ctx, uri, prog).use { s ->
            try {
                open7z(s, name, password).use { sz ->
                    for (ze in sz.entries) {
                        watch.see(ze.name, ze.isDirectory)
                        val p = cleanPath(ze.name ?: baseName(name)) ?: continue
                        val enc = runCatching { ze.contentMethods?.any { it.method == SevenZMethod.AES256SHA256 } == true }.getOrDefault(false)
                        out += Entry(p, ze.isDirectory, if (ze.isDirectory) 0 else ze.size, -1, if (ze.hasLastModifiedDate) ze.lastModifiedDate.time else 0, enc)
                    }
                }
            } catch (e: PasswordRequiredException) { throw NeedPassword(false) }
            catch (e: IOException) { if (password != null && e !is CancelledIO) throw NeedPassword(true) else throw e }
        }
        Fmt.RAR -> openSeek(ctx, uri, prog).use { s ->
            try {
                openRar(s, password).use { ar ->
                    if (ar.isEncrypted && password == null) throw NeedPassword(false)    // 헤더까지 암호화된 RAR
                    for (fh in ar.fileHeaders) {
                        watch.see(fh.fileName, fh.isDirectory)
                        val p = cleanPath(fh.fileName) ?: continue
                        out += Entry(p, fh.isDirectory, fh.fullUnpackSize, fh.fullPackSize, fh.mTime?.time ?: 0, fh.isEncrypted)
                    }
                }
            } catch (e: UnsupportedRarV5Exception) { throw rar5() }
            catch (e: UnsupportedRarEncryptedException) { throw NeedPassword(password != null) }
        }
        Fmt.RAR5 -> throw rar5()
        Fmt.ZSTD -> throw Unsupported(t("zstd(.zst) 압축 파일은 아직 열 수 없습니다.", "zstd (.zst) archives can't be opened yet."))
        Fmt.UNKNOWN -> throw Unsupported(t("압축 파일이 아니거나 모르는 형식입니다.", "Not an archive, or an unknown format."))
        Fmt.GZ, Fmt.XZ, Fmt.BZ2 -> out += Entry(cleanPath(singleName(name)) ?: "file", false, -1, size, 0, false)
        Fmt.TAR, Fmt.TGZ, Fmt.TXZ, Fmt.TBZ2 -> {
            prog.total = size; prog.phase = t("목록 읽는 중", "Reading the list")
            openIn(ctx, uri).use { raw ->
                val dec = decompress(fmt, BufferedInputStream(CountIn(raw, prog), 1 shl 16))
                val tin = TarArchiveInputStream(dec, "UTF-8")
                try {
                    while (true) {
                        val te = tin.nextEntry ?: break
                        if (te.odd()) { links++; continue }
                        watch.see(te.name, te.isDirectory)
                        val p = cleanPath(te.name) ?: continue
                        out += Entry(p, te.isDirectory, if (te.isDirectory) 0 else te.size, -1, te.modTime?.time ?: 0, false)
                    }
                    drain(dec, prog)
                } catch (e: IOException) { if (e is CancelledIO || out.isEmpty()) throw e; broken = cutText(e) }   // 읽은 데까지 보여 준다
            }
        }
    }
    val enc = out.any { it.encrypted }
    return ArchiveInfo(uri, name, size, fmt, out, enc, cp949, password, links, broken = broken, finds = watch.finds(Look.total(out.map { if (it.dir) 0L else it.size }), size), note = note)
}

/** 내용이 없는 것 (심볼릭 링크 · 장치 · 파이프) */
internal fun org.apache.commons.compress.archivers.tar.TarArchiveEntry.odd() = !isDirectory && (!isFile || isSymbolicLink || isCharacterDevice || isBlockDevice || isFIFO)

private fun rar5() = Unsupported(t(
    "RAR5 형식은 아직 풀 수 없습니다 (RAR4 까지 지원). PC 의 PackRat 이나 7-Zip 으로 풀어 주세요.",
    "RAR5 archives aren't supported yet (RAR4 only). Please extract it with PackRat on a PC or 7-Zip."))

/* ───────────── 읽기 (풀기 · 검사 공용) ───────────── */

/** pump(out): 항목 데이터를 out 에 쓴다 */
typealias Sink = suspend (Entry, (OutputStream) -> Unit) -> Unit

private fun isPwError(e: Throwable) = e is ZipException && e.type == ZipException.Type.WRONG_PASSWORD

/** 원하는 항목만 순서대로 읽어 sink 에 넘긴다 */
suspend fun read(ctx: Context, info: ArchiveInfo, password: String?, want: (Entry) -> Boolean, prog: Prog, sink: Sink) {
    when (info.fmt) {
        Fmt.ZIP -> if (info.entries.any { it.encrypted && want(it) }) readZipEncrypted(ctx, info, password, want, prog, sink)
                   else openSeek(ctx, info.uri, prog).use { s ->
            openZip(s).use { zf ->
                for (ze in zf.entriesInPhysicalOrder.toList()) {
                    val e = zipEntryOf(ze).first ?: continue
                    if (!want(e)) continue
                    prog.cur = e.path
                    sink(e) { out ->
                        if (!e.dir) zf.getInputStream(ze).use { i ->
                            val crc = CRC32(); val buf = ByteArray(1 shl 16)
                            while (true) { val n = i.read(buf); if (n < 0) break; crc.update(buf, 0, n); out.write(buf, 0, n) }
                            if (ze.crc >= 0 && crc.value != ze.crc) throw EntryError(e.path + t(" — CRC 가 맞지 않습니다 (손상됨)", " — CRC mismatch (damaged)"))
                        }
                    }
                }
            }
        }
        Fmt.SEVENZ -> openSeek(ctx, info.uri, prog).use { s ->
            val pw = password ?: info.password
            try {
                open7z(s, info.name, pw).use { sz ->
                    val ins = object : InputStream() {
                        override fun read(): Int = sz.read()
                        override fun read(b: ByteArray, off: Int, len: Int): Int = sz.read(b, off, len)
                    }
                    while (true) {
                        val ze = sz.nextEntry ?: break
                        val p = cleanPath(ze.name ?: baseName(info.name)) ?: continue
                        val e = Entry(p, ze.isDirectory, ze.size, -1, 0, false)
                        if (!want(e)) continue
                        prog.cur = e.path
                        sink(e) { out ->
                            if (!e.dir) try { copy(ins, out, prog) } catch (x: IOException) {
                                // 7z 는 암호가 틀리면 풀린 데이터가 깨져서 여기서 드러난다
                                if (x is CancelledIO || x is EntryError) throw x
                                if (x is PasswordRequiredException) throw NeedPassword(false)
                                if (pw != null && info.encrypted) throw NeedPassword(true)
                                throw x
                            }
                        }
                    }
                }
            } catch (e: PasswordRequiredException) { throw NeedPassword(false) }
        }
        Fmt.RAR -> openSeek(ctx, info.uri, prog).use { s ->
            try {
                openRar(s, password ?: info.password).use { ar ->
                    for (fh in ar.fileHeaders) {
                        val p = cleanPath(fh.fileName) ?: continue
                        val e = Entry(p, fh.isDirectory, fh.fullUnpackSize, fh.fullPackSize, 0, fh.isEncrypted)
                        if (!want(e)) continue
                        if (e.encrypted && password == null && info.password == null) throw NeedPassword(false)
                        prog.cur = e.path
                        sink(e) { out ->
                            if (!e.dir) try { ar.extractFile(fh, out) }
                            catch (x: CrcErrorException) { throw if (e.encrypted) NeedPassword(true) else EntryError(e.path + t(" — CRC 가 맞지 않습니다 (손상됨)", " — CRC mismatch (damaged)")) }
                            catch (x: com.github.junrar.exception.RarException) { if (prog.cancelled) throw CancelledIO(); throw IOException(x.message ?: "RAR", x) }
                        }
                    }
                }
            } catch (e: UnsupportedRarV5Exception) { throw rar5() }
            catch (e: UnsupportedRarEncryptedException) { throw NeedPassword(password != null) }
        }
        Fmt.GZ, Fmt.XZ, Fmt.BZ2, Fmt.TAR, Fmt.TGZ, Fmt.TXZ, Fmt.TBZ2 -> {
            prog.countOut = false; prog.total = info.size
            openIn(ctx, info.uri).use { raw ->
                val dec = decompress(info.fmt, BufferedInputStream(CountIn(raw, prog), 1 shl 16))
                if (info.fmt == Fmt.GZ || info.fmt == Fmt.XZ || info.fmt == Fmt.BZ2) {
                    val e = info.entries.first()
                    if (want(e)) { prog.cur = e.path; sink(e) { out -> copy(dec, out, prog) } }
                } else {
                    val tin = TarArchiveInputStream(dec, "UTF-8")
                    while (true) {
                        val te = tin.nextEntry ?: break
                        if (te.odd()) continue
                        val p = cleanPath(te.name) ?: continue
                        val e = Entry(p, te.isDirectory, te.size, -1, 0, false)
                        if (!want(e)) continue
                        prog.cur = e.path
                        sink(e) { out -> if (te.isLink) throw EntryError(e.path + t(" — '${te.linkName}' 을(를) 가리키는 하드 링크라 풀지 못했습니다", " — a hard link to '${te.linkName}', can't be extracted")); if (!e.dir) copy(tin, out, prog) }
                    }
                    drain(dec, prog)
                }
            }
        }
        else -> throw Unsupported(info.fmt.label)
    }
}

/** 한글 같은 암호는 만든 프로그램마다 바이트가 다르다 → 맞는 것을 조용히 찾는다 */
internal fun zipKeyOf(ctx: Context, info: ArchiveInfo, pw: String): ByteArray {
    info.zipKey?.let { if (it.first == pw) return it.second }
    return ZipPass.pick(pw) { ctx.contentResolver.openInputStream(info.uri)!! }.also { info.zipKey = pw to it }
}

/** 암호 걸린 ZIP: zip4j 로 앞에서부터 읽기 (AES-256 · ZipCrypto) */
private suspend fun readZipEncrypted(ctx: Context, info: ArchiveInfo, password: String?, want: (Entry) -> Boolean, prog: Prog, sink: Sink) {
    val pw = password ?: info.password ?: throw NeedPassword(false)
    val cs = if (info.cp949) CP949 else Charsets.UTF_8
    val key = zipKeyOf(ctx, info, pw)
    ctx.contentResolver.openInputStream(info.uri)!!.use { raw ->
        val zis = net.lingala.zip4j.io.inputstream.ZipInputStream(BufferedInputStream(raw, 1 shl 16), ZipPass.chars(key), ZipPass.config(cs))
        try {
            while (true) {
                val h = zis.nextEntry ?: break
                val p = cleanPath(h.fileName) ?: continue
                val e = Entry(p, h.isDirectory, h.uncompressedSize, h.compressedSize, 0, h.isEncrypted)
                if (!want(e)) continue
                prog.cur = e.path
                sink(e) { out ->
                    if (!e.dir) try { copy(zis, out, prog) } catch (x: ZipException) {
                        if (isPwError(x)) throw NeedPassword(true)
                        throw EntryError(e.path + " — " + (x.message ?: "CRC"))
                    }
                }
            }
        } catch (x: ZipException) {
            if (isPwError(x)) throw NeedPassword(true) else throw x
        }
    }
}

/* ───────────── 풀 곳 (SAF 폴더 · 파일 경로) ───────────── */

/** 풀 곳: 폴더 · 파일 만들기. 같은 이름은 묻기 · 덮어쓰기 · 건너뛰기 · 이름 바꾸기 */
interface Dest {
    val written: Int
    val skipped: Int
    fun dir(path: String)
    /** 새 폴더 (이미 있으면 "이름 (2)") → 실제 이름 */
    fun newDir(name: String): String
    /** null = 건너뜀. 다 쓰면(또는 실패하면) 바로 end 를 부른다 */
    suspend fun file(path: String): OutputStream?
    /** 방금 연 파일을 마무리: ok 면 제 이름으로, 아니면 쓰다 만 것을 치운다. time = 압축 파일에 적힌 시각 (0 = 모름) */
    fun end(ok: Boolean, time: Long)
}

/** 파일 탐색기에서 '여기에 풀기': 진짜 폴더(모든 파일 접근)에 바로 쓴다 */
class FileDest(private val root: File) : Dest {
    private var always: Clash? = null
    override var written = 0; private set
    override var skipped = 0; private set

    private fun at(path: String) = if (path.isEmpty()) root else File(root, path)
    private fun unique(parent: File, name: String): String {
        val dot = name.lastIndexOf('.').let { if (it <= 0) name.length else it }
        val stem = name.substring(0, dot); val ext = name.substring(dot)
        var i = 2
        while (true) { val n = "$stem ($i)$ext"; if (!File(parent, n).exists()) return n; i++ }
    }
    private val made = HashMap<String, File>()
    private fun dirFile(path: String): File {
        if (path.isEmpty()) return root.also { it.mkdirs() }
        made[path]?.let { return it }
        val parent = dirFile(path.substringBeforeLast('/', ""))
        val name = path.substringAfterLast('/')
        var f = File(parent, name)
        if (f.exists() && !f.isDirectory) f = File(parent, unique(parent, name))
        if (!f.isDirectory && !f.mkdirs()) throw IOException(t("만들 수 없음: ", "Can't create: ") + f.path)
        made[path] = f
        return f
    }
    override fun dir(path: String) { dirFile(path) }
    override fun newDir(name: String): String {
        root.mkdirs()
        val n = if (File(root, name).exists()) unique(root, name) else name
        dirFile(n); return n
    }
    override suspend fun file(path: String): OutputStream? {
        val parent = dirFile(path.substringBeforeLast('/', ""))
        var f = File(parent, path.substringAfterLast('/'))
        if (f.exists()) {
            // 이번에 푼 파일이면 (압축 파일 안의 같은 이름) 묻지 않고 둘 다 남긴다
            val c = if (f.path.lowercase() in mine) Clash.RENAME else always ?: Work.askClash(path).let { (c, all) -> if (all) always = c; c }
            when (c) {
                Clash.SKIP -> { skipped++; return null }
                Clash.OVERWRITE -> if (f.isDirectory) f = File(parent, unique(parent, f.name))
                Clash.RENAME -> f = File(parent, unique(parent, f.name))
            }
        }
        // 임시 이름으로 쓰고 다 되면 바꾼다 → 도중에 멈추거나 압축 파일이 깨졌어도 원래 있던 파일이 남는다
        val p = part; cur = p to f
        return p.outputStream()
    }
    private var cur: Pair<File, File>? = null
    private val mine = HashSet<String>()
    /** 한 번에 하나씩 쓰므로 임시 이름은 하나면 된다 */
    private val part by lazy { root.mkdirs(); File(root, com.namulabs.zipnow.core.Guard.PART + "x-" + System.nanoTime().toString(36)).also { com.namulabs.zipnow.core.Leftover.begin(com.namulabs.zipnow.core.VPath(com.namulabs.zipnow.core.LocalFs, it.path)) } }
    override fun end(ok: Boolean, time: Long) {
        val (p, f) = cur ?: return; cur = null
        if (!ok) { p.delete(); return }
        if (time > 0) p.setLastModified(time)
        try { java.nio.file.Files.move(p.toPath(), f.toPath(), java.nio.file.StandardCopyOption.REPLACE_EXISTING, java.nio.file.StandardCopyOption.ATOMIC_MOVE) } catch (e: Exception) { p.delete(); throw IOException(t("쓸 수 없음: ", "Can't write: ") + f.name, e) }
        mine += f.path.lowercase(); written++
    }
}

/** 고른 폴더(트리) 안에 폴더 · 파일 만들기. rootId 를 주면 트리 안의 그 폴더가 기준 */
class SafDest(private val ctx: Context, private val tree: Uri, rootId: String? = null) : Dest {
    private class Node(val uri: Uri, val dir: Boolean)
    private val cr = ctx.contentResolver
    private val rootDoc = DocumentsContract.buildDocumentUriUsingTree(tree, rootId ?: DocumentsContract.getTreeDocumentId(tree))
    private val dirs = HashMap<String, Uri>().apply { put("", rootDoc) }
    private val kids = HashMap<String, HashMap<String, Node>>()
    private var always: Clash? = null
    override var written = 0; private set
    override var skipped = 0; private set
    val created = ArrayList<Uri>()

    private fun children(path: String, dirUri: Uri): HashMap<String, Node> = kids.getOrPut(path) {
        val m = HashMap<String, Node>()
        val q = DocumentsContract.buildChildDocumentsUriUsingTree(tree, DocumentsContract.getDocumentId(dirUri))
        runCatching {
            cr.query(q, arrayOf(DocumentsContract.Document.COLUMN_DOCUMENT_ID, DocumentsContract.Document.COLUMN_DISPLAY_NAME, DocumentsContract.Document.COLUMN_MIME_TYPE), null, null, null)?.use { c ->
                while (c.moveToNext()) {
                    val nm = c.getString(1) ?: continue
                    m[nm.lowercase()] = Node(DocumentsContract.buildDocumentUriUsingTree(tree, c.getString(0)), c.getString(2) == DocumentsContract.Document.MIME_TYPE_DIR)
                }
            }
        }
        m
    }

    private fun unique(parent: String, name: String): String {
        val m = children(parent, dirs[parent]!!)
        val dot = name.lastIndexOf('.').let { if (it <= 0) name.length else it }
        val stem = name.substring(0, dot); val ext = name.substring(dot)
        var i = 2
        while (true) { val n = "$stem ($i)$ext"; if (!m.containsKey(n.lowercase())) return n; i++ }
    }

    private fun create(parent: String, mime: String, name: String, dir: Boolean): Uri {
        val pUri = dirs[parent]!!
        val u = DocumentsContract.createDocument(cr, pUri, mime, name) ?: throw IOException(t("만들 수 없음: ", "Can't create: ") + name)
        children(parent, pUri)[name.lowercase()] = Node(u, dir)
        if (parent.isEmpty()) created += u
        return u
    }

    override fun dir(path: String) { dirUri(path) }

    private fun dirUri(path: String): Uri {
        dirs[path]?.let { return it }
        val parent = path.substringBeforeLast('/', "")
        val name = path.substringAfterLast('/')
        val pUri = dirUri(parent)
        val ex = children(parent, pUri)[name.lowercase()]
        val u = if (ex != null && ex.dir) ex.uri
                else create(parent, DocumentsContract.Document.MIME_TYPE_DIR, if (ex != null) unique(parent, name) else name, true)
        dirs[path] = u
        return u
    }

    /** 새 폴더 (이미 있으면 "이름 (2)") */
    override fun newDir(name: String): String {
        val n = if (children("", rootDoc).containsKey(name.lowercase())) unique("", name) else name
        dirUri(n); return n
    }

    private var fresh: Uri? = null
    private class Swap(val old: Uri, val parent: String, val name: String)
    private var swap: Swap? = null
    private val mine = HashSet<String>()
    /** 덮어쓰기는 옆에 다 쓴 뒤에 바꾼다: 있던 것의 이름을 바꿔 두고 → 새것에 제 이름 → 있던 것을 지움. 어디서 멈춰도 둘 중 하나는 남는다 */
    override fun end(ok: Boolean, time: Long) {
        val f = fresh; val s = swap; fresh = null; swap = null
        if (!ok) { f?.let { runCatching { DocumentsContract.deleteDocument(cr, it) } }; return }
        if (s != null && f != null) {
            val m = children(s.parent, dirs[s.parent]!!); val aside = "old-" + System.nanoTime().toString(36) + "-" + s.name
            val bak = runCatching { DocumentsContract.renameDocument(cr, s.old, aside) ?: s.old }.getOrNull()
            val now = if (bak == null) null else runCatching { DocumentsContract.renameDocument(cr, f, s.name) ?: f }.getOrNull()
            if (now == null) {
                if (bak != null) runCatching { DocumentsContract.renameDocument(cr, bak, s.name) }.getOrNull()?.let { m[s.name.lowercase()] = Node(it, false) }
                runCatching { DocumentsContract.deleteDocument(cr, f) }
                throw IOException(t("이 폴더에서는 안전하게 덮어쓸 수 없어 있던 파일을 그대로 두었습니다: ", "This folder can't replace files safely, so the existing one was kept: ") + s.name)
            }
            runCatching { DocumentsContract.deleteDocument(cr, bak!!) }; m[s.name.lowercase()] = Node(now, false)
        }
        written++
    }
    override suspend fun file(path: String): OutputStream? {
        val parent = path.substringBeforeLast('/', "")
        val name = path.substringAfterLast('/')
        val pUri = dirUri(parent)
        val ex = children(parent, pUri)[name.lowercase()]
        var target: Uri? = null
        var nm = name
        if (ex != null) {
            val c = if ("$parent/$name".lowercase() in mine) Clash.RENAME else always ?: Work.askClash(path).let { (c, all) -> if (all) always = c; c }
            when (c) {
                Clash.SKIP -> { skipped++; return null }
                Clash.OVERWRITE -> if (!ex.dir) target = ex.uri else nm = unique(parent, name)
                Clash.RENAME -> nm = unique(parent, name)
            }
        }
        mine += "$parent/$nm".lowercase()
        if (target != null) { swap = Swap(target, parent, name); nm = "new-" + System.nanoTime().toString(36) + "-" + name }
        val os = create(parent, "application/octet-stream", nm, false).let { fresh = it; cr.openOutputStream(it, "w") }
        return os ?: throw IOException(t("쓸 수 없음: ", "Can't write: ") + path)
    }
}

/* ───────────── 풀기 · 검사 ───────────── */

/**
 * 풀기. selection == null 이면 모두 (똑똑하게: 맨 위 항목이 하나면 그 자리에, 여럿이면 새 폴더에).
 * selection 이 있으면 base 폴더 기준 상대 경로로 고른 폴더에 바로 푼다.
 */
suspend fun extract(ctx: Context, info: ArchiveInfo, password: String?, dest: Dest, selection: Set<String>?, base: String, prog: Prog): Outcome {
    val want: (Entry) -> Boolean = if (selection == null) { _ -> true } else { e -> selection.any { s -> e.path == s || e.path.startsWith("$s/") } }
    val wanted = info.entries.filter(want); val cap = if (info.bigOk) Long.MAX_VALUE else Look.limit(info.size); var poured = 0L
    Look.total(wanted.map { if (it.dir) 0L else it.size }).let { if (it > cap) throw BigArchive(bigText(it, info.size)) }
    prog.total = Look.total(wanted.map { if (it.dir) 0L else it.size }).takeIf { it > 0 } ?: -1
    prog.phase = t("푸는 중", "Extracting")
    var prefix = ""
    if (selection == null) {
        val tops = info.entries.map { it.path.substringBefore('/') }.toSet()
        if (tops.size > 1) prefix = dest.newDir(baseName(info.name)) + "/"
    }
    val errors = ArrayList<String>(); info.broken?.let { errors += it }
    val times = HashMap<String, Long>(); wanted.forEach { if (it.time > 0) times[it.path] = it.time }
    var seen = 0; val all = wanted.count { !it.dir }
    try {
        read(ctx, info, password, want, prog) { e, pump ->
            val rel = prefix + (if (base.isNotEmpty() && e.path.startsWith("$base/")) e.path.substring(base.length + 1) else e.path)
            if (e.dir) { dest.dir(rel); return@read }
            seen++
            val os = dest.file(rel) ?: return@read
            var ok = false
            try {
                BufferedOutputStream(object : java.io.FilterOutputStream(CountOut(os, prog)) {
                    override fun write(b: ByteArray, off: Int, len: Int) { poured += len; if (poured > cap) throw BigArchive(t("풀린 크기가 ${sizeText(cap)} 를 넘어 멈췄습니다. 저장 공간을 가득 채우려고 만든 파일일 수 있습니다", "Stopped after more than ${sizeText(cap)} came out. The file may have been made to fill up your storage")); out.write(b, off, len) }
                }, 1 shl 16).use { pump(it) }
                ok = true
            } catch (x: EntryError) { errors += x.message ?: rel }
            catch (x: IOException) {
                // ZIP 은 파일마다 따로라 하나가 깨져도 나머지는 풀 수 있다. 취소 · 암호 · 공간 부족은 거기서 멈춘다
                if (prog.cancelled || x is CancelledIO || x is NeedPassword || info.fmt != Fmt.ZIP || info.encrypted || com.namulabs.zipnow.core.Transfer.full(x)) throw x
                errors += rel + " — " + (x.message ?: x.javaClass.simpleName)
            } finally { try { dest.end(ok, times[e.path] ?: 0) } catch (x: IOException) { if (com.namulabs.zipnow.core.Transfer.full(x)) throw x; errors += x.message ?: rel } }   // 하나를 제 이름으로 못 바꿔도 나머지는 계속
        }
    } catch (x: IOException) {
        if (prog.cancelled || x is CancelledIO || x is NeedPassword || x is Unsupported || com.namulabs.zipnow.core.Transfer.full(x) || seen == 0) throw x
        if (info.broken == null) errors += cutText(x)
    }
    if (seen < all) errors += t("파일 ${all}개 중 ${seen}개까지만 읽었습니다", "Read only $seen of $all files")
    val where = prefix.trimEnd('/').ifEmpty { null }
    val msg = buildString {
        append(t("파일 ${dest.written}개를 풀었습니다", "Extracted ${nf(dest.written)}"))
        if (dest.skipped > 0) append(t(" · ${dest.skipped}개 건너뜀", " · skipped ${dest.skipped}"))
        if (info.links > 0 && selection == null) append(t("\n바로 가기(링크) ${info.links}개는 폰에 둘 수 없어 뺐습니다", "\nLeft out ${info.links} links, which phone storage can't hold"))
        if (where != null) append(t("\n새 폴더: $where", "\nNew folder: $where"))
    }
    return Outcome(errors.isEmpty(), if (errors.isEmpty()) t("풀기 완료", "Extracted") else t("일부 항목에 문제가 있습니다", "Some items had problems"), msg, errors)
}

suspend fun test(ctx: Context, info: ArchiveInfo, password: String?, prog: Prog): Outcome {
    prog.total = info.unpacked.takeIf { it > 0 } ?: -1
    prog.phase = t("검사하는 중", "Testing")
    val errors = ArrayList<String>(); info.broken?.let { errors += it }
    var n = 0
    try {
        read(ctx, info, password, { true }, prog) { e, pump ->
            if (e.dir) return@read
            try { pump(CountOut(NullOut, prog)); n++ }
            catch (x: EntryError) { errors += x.message ?: e.path }
            catch (x: IOException) { if (prog.cancelled || x is NeedPassword) throw x; errors += e.path + " — " + (x.message ?: x.javaClass.simpleName) }
        }
    } catch (x: IOException) { if (prog.cancelled || x is CancelledIO || x is NeedPassword || x is Unsupported) throw x; if (info.broken == null) errors += cutText(x) }
    // 하나도 보지 않았거나 목록보다 적게 봤으면 '문제 없음' 이 아니다
    if (errors.isEmpty() && n == 0) errors += t("검사할 파일이 하나도 없습니다 (빈 압축 파일)", "There was no file to check (empty archive)")
    if (errors.isEmpty() && n < info.files) errors += t("파일 ${info.files}개 중 ${n}개만 확인했습니다", "Only $n of ${info.files} files could be checked")
    return if (errors.isEmpty()) Outcome(true, t("문제 없음", "No errors found"), t("파일 ${n}개를 모두 확인했습니다.", "All $n files checked OK."))
           else Outcome(false, t("손상된 항목이 있습니다", "Damaged items found"), t("${errors.size}개 문제", if (errors.size == 1) "1 problem" else "${errors.size} problems"), errors)
}
