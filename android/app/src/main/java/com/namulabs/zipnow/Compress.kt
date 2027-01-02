package com.namulabs.zipnow

import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import android.system.Os
import android.system.OsConstants
import net.lingala.zip4j.model.ZipParameters
import net.lingala.zip4j.model.enums.AesKeyStrength
import net.lingala.zip4j.model.enums.CompressionLevel
import net.lingala.zip4j.model.enums.CompressionMethod
import net.lingala.zip4j.model.enums.EncryptionMethod
import org.apache.commons.compress.archivers.sevenz.SevenZArchiveEntry
import org.apache.commons.compress.archivers.sevenz.SevenZMethod
import org.apache.commons.compress.archivers.sevenz.SevenZMethodConfiguration
import org.apache.commons.compress.archivers.sevenz.SevenZOutputFile
import org.apache.commons.compress.archivers.tar.TarArchiveEntry
import org.apache.commons.compress.archivers.tar.TarArchiveOutputStream
import org.apache.commons.compress.archivers.zip.DefaultBackingStoreSupplier
import org.apache.commons.compress.archivers.zip.ParallelScatterZipCreator
import org.apache.commons.compress.archivers.zip.Zip64Mode
import org.apache.commons.compress.archivers.zip.ZipArchiveEntry
import org.apache.commons.compress.archivers.zip.ZipArchiveOutputStream
import org.apache.commons.compress.compressors.bzip2.BZip2CompressorOutputStream
import org.apache.commons.compress.compressors.gzip.GzipCompressorOutputStream
import org.apache.commons.compress.compressors.gzip.GzipParameters
import org.apache.commons.compress.compressors.xz.XZCompressorOutputStream
import org.tukaani.xz.LZMA2Options
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.ByteArrayInputStream
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.io.RandomAccessFile
import java.nio.channels.SeekableByteChannel
import java.util.Date
import java.util.concurrent.ExecutionException
import java.util.concurrent.Executors
import java.util.zip.ZipEntry

/** 압축할 것으로 고른 항목 (파일 하나 또는 폴더 트리) */
data class Pick(val uri: Uri, val name: String, val tree: Boolean, val size: Long)

/** 압축 파일에 들어갈 항목 하나 */
class Src(val uri: Uri?, val path: String, val size: Long, val time: Long, val dir: Boolean)

/** 이미 압축된 파일: ZIP 에는 다시 압축하지 않고 저장만 */
private val STORED = setOf(
    "jpg", "jpeg", "png", "gif", "webp", "heic", "heif", "avif", "jxl",
    "mp4", "m4v", "mov", "mkv", "webm", "avi", "3gp", "wmv", "flv",
    "mp3", "m4a", "aac", "ogg", "oga", "opus", "flac", "wma",
    "zip", "7z", "rar", "gz", "tgz", "xz", "txz", "bz2", "tbz2", "zst", "lz4", "lzma", "cab",
    "apk", "apks", "aab", "xapk", "jar", "obb",
    "docx", "xlsx", "pptx", "hwpx", "odt", "ods", "odp", "epub", "woff", "woff2",
)
fun isStored(path: String) = path.substringAfterLast('/').substringAfterLast('.', "").lowercase() in STORED

/** 트리(폴더 고르기)면 그 꼭대기, 트리 안 문서(파일 탐색기의 SAF 폴더)면 그 폴더의 문서 ID */
fun folderDocId(ctx: Context, uri: Uri): String =
    if (DocumentsContract.isDocumentUri(ctx, uri)) DocumentsContract.getDocumentId(uri) else DocumentsContract.getTreeDocumentId(uri)

fun pickOf(ctx: Context, uri: Uri, tree: Boolean): Pick {
    if (uri.scheme == "file") { val f = File(uri.path!!); return Pick(uri, f.name, tree, if (tree) -1 else f.length()) }
    if (tree) {
        val doc = DocumentsContract.buildDocumentUriUsingTree(uri, folderDocId(ctx, uri))
        val (n, _) = displayName(ctx, doc)
        return Pick(uri, n, true, -1)
    }
    val (n, s) = displayName(ctx, uri)
    return Pick(uri, n, false, s)
}

/** 고른 파일 · 폴더를 압축 항목 목록으로 펼친다 */
fun gather(ctx: Context, picks: List<Pick>, prog: Prog, missed: MutableList<String> = ArrayList()): List<Src> {
    val out = ArrayList<Src>()
    val used = HashSet<String>()
    fun uniq(name: String): String {
        if (used.add(name.lowercase())) return name
        val dot = name.lastIndexOf('.').let { if (it <= 0) name.length else it }
        var i = 2
        while (true) { val n = "${name.substring(0, dot)} ($i)${name.substring(dot)}"; if (used.add(n.lowercase())) return n; i++ }
    }
    prog.phase = t("파일 목록 만드는 중", "Listing files")
    for (p in picks) {
        prog.check()
        val top = uniq(cleanPath(p.name)?.replace('/', '_') ?: "file")
        if (p.uri.scheme == "file") {
            val f = File(p.uri.path!!)
            if (!p.tree) out += Src(p.uri, top, f.length(), f.lastModified().takeIf { it > 0 } ?: System.currentTimeMillis(), false)
            else { out += Src(null, top, 0, f.lastModified(), true); walkFile(f, top, out, prog, missed) }
        } else if (!p.tree) {
            val (_, size) = displayName(ctx, p.uri)
            out += Src(p.uri, top, size, lastModified(ctx, p.uri), false)
        } else {
            out += Src(null, top, 0, System.currentTimeMillis(), true)
            walk(ctx, p.uri, folderDocId(ctx, p.uri), top, out, prog, missed)
        }
    }
    return out
}

private fun lastModified(ctx: Context, uri: Uri): Long = runCatching {
    ctx.contentResolver.query(uri, arrayOf(DocumentsContract.Document.COLUMN_LAST_MODIFIED), null, null, null)?.use { c ->
        if (c.moveToFirst() && !c.isNull(0)) c.getLong(0) else null
    }
}.getOrNull()?.takeIf { it > 0 } ?: System.currentTimeMillis()

/** 정리한 이름이 겹치면 (2) 를 붙인다: 압축 파일 안에 같은 이름이 둘 생기지 않게 */
private fun one(name: String?, used: MutableSet<String>): String {
    val n0 = name?.let { cleanPath(it) }?.replace('/', '_') ?: "_"
    if (used.add(n0)) return n0
    val dot = n0.lastIndexOf('.').let { if (it <= 0) n0.length else it }; var i = 2
    while (true) { val n = "${n0.substring(0, dot)} ($i)${n0.substring(dot)}"; if (used.add(n)) return n; i++ }
}
private fun unread(prefix: String) = prefix + t(" — 폴더를 읽을 수 없습니다", " — the folder can't be read")

/** 진짜 폴더 (모든 파일 접근) 펼치기 */
private fun walkFile(dir: File, prefix: String, out: MutableList<Src>, prog: Prog, missed: MutableList<String>) {
    val kids = dir.listFiles() ?: run { missed += unread(prefix); return }
    val used = HashSet<String>()
    val dirs = ArrayList<Pair<File, String>>()
    for (f in kids.sortedBy { it.name.lowercase() }) {
        prog.check()
        val name = one(f.name, used)
        val path = "$prefix/$name"
        if (f.isDirectory) { out += Src(null, path, 0, f.lastModified(), true); dirs += f to path }
        else if (f.isFile) out += Src(Uri.fromFile(f), path, f.length(), f.lastModified().takeIf { it > 0 } ?: System.currentTimeMillis(), false)
        prog.cur = path
    }
    for ((f, path) in dirs) walkFile(f, path, out, prog, missed)
}

private fun walk(ctx: Context, tree: Uri, docId: String, prefix: String, out: MutableList<Src>, prog: Prog, missed: MutableList<String>) {
    val used = HashSet<String>()
    val q = DocumentsContract.buildChildDocumentsUriUsingTree(tree, docId)
    val dirs = ArrayList<Pair<String, String>>()
    val rows = runCatching { ctx.contentResolver.query(q, arrayOf(
        DocumentsContract.Document.COLUMN_DOCUMENT_ID, DocumentsContract.Document.COLUMN_DISPLAY_NAME,
        DocumentsContract.Document.COLUMN_MIME_TYPE, DocumentsContract.Document.COLUMN_SIZE,
        DocumentsContract.Document.COLUMN_LAST_MODIFIED), null, null, null) }.getOrNull()
    if (rows == null) missed += unread(prefix)
    rows?.use { c ->
        while (c.moveToNext()) {
            prog.check()
            val id = c.getString(0); val name = one(c.getString(1), used)
            val path = "$prefix/$name"
            val time = if (c.isNull(4)) System.currentTimeMillis() else c.getLong(4)
            if (c.getString(2) == DocumentsContract.Document.MIME_TYPE_DIR) {
                out += Src(null, path, 0, time, true)
                dirs += id to path
            } else {
                out += Src(DocumentsContract.buildDocumentUriUsingTree(tree, id), path, if (c.isNull(3)) -1 else c.getLong(3), time, false)
            }
            prog.cur = path
        }
    }
    for ((id, path) in dirs) walk(ctx, tree, id, path, out, prog, missed)
}


fun defaultArchiveName(picks: List<Pick>): String {
    if (picks.size == 1) return if (picks[0].tree) picks[0].name else baseName(picks[0].name)
    val d = java.text.SimpleDateFormat("yyyyMMdd-HHmm", java.util.Locale.US).format(Date())
    return t("압축", "Archive") + "-" + d
}

/** 압축하기: 고른 것들 → out(만들어 둔 문서) */
suspend fun compress(ctx: Context, picks: List<Pick>, fmt: Fmt, level: Int, password: String?, out: Uri, outName: String, prog: Prog): Outcome = compress(ctx, picks, fmt, Presets.old(level), password, out, outName, prog)
suspend fun compress(ctx: Context, picks: List<Pick>, fmt: Fmt, plan0: Plan, password: String?, out: Uri, outName: String, prog: Prog): Outcome {
    val missed = ArrayList<String>(); val srcs = gather(ctx, picks, prog, missed); val level = if (plan0.kind == Preset.AUTO && plan0.why.isEmpty()) Presets.auto(ctx, fmt, srcs, prog) else plan0
    val files = srcs.count { !it.dir }
    prog.total = srcs.sumOf { if (it.dir || it.size < 0) 0L else it.size }.takeIf { it > 0 } ?: -1
    prog.phase = t("압축하는 중", "Compressing")
    try {
        when (fmt) {
            Fmt.ZIP -> if (!password.isNullOrEmpty()) zipAes(ctx, srcs, level, password, out, prog) else zipParallel(ctx, srcs, level, out, prog)
            Fmt.SEVENZ -> sevenZ(ctx, srcs, level, out, prog)
            Fmt.TAR, Fmt.TGZ, Fmt.TXZ, Fmt.TBZ2 -> tar(ctx, srcs, fmt, level, out, prog)
            else -> throw Unsupported(fmt.label)
        }
    } catch (e: Throwable) {
        // 반쯤 만든 파일은 지운다
        runCatching { if (out.scheme == "file") File(out.path!!).delete() else DocumentsContract.deleteDocument(ctx.contentResolver, out) }
        throw if (e is ExecutionException) (e.cause ?: e) else e
    }
    val (_, size) = displayName(ctx, out)
    val ratio = if (size in 1 until prog.total) " · " + (size * 100 / prog.total) + "%" else ""
    return Outcome(missed.isEmpty(), if (missed.isEmpty()) t("압축 완료", "Compressed") else t("일부를 넣지 못했습니다", "Some items were left out"),
        "$outName\n" + t("파일 ${files}개 · ", nf(files) + " · ") + sizeText(prog.total) + " → " + sizeText(size) + ratio + if (level.why.isNotEmpty()) "\n" + Preset.AUTO.label + ": " + level.why else "", missed)
}

private fun openOut(ctx: Context, uri: Uri): OutputStream =
    runCatching { ctx.contentResolver.openOutputStream(uri, "wt") }.getOrNull()
        ?: ctx.contentResolver.openOutputStream(uri, "w") ?: throw IOException(t("저장할 수 없습니다", "Can't save"))

private fun openSrc(ctx: Context, s: Src, prog: Prog): InputStream =
    CountIn(ctx.contentResolver.openInputStream(s.uri!!) ?: throw IOException(s.path), prog)

/** ZIP (암호 없음): 모든 코어에서 파일마다 따로 압축한 뒤 한 파일로 모은다 */
private fun zipParallel(ctx: Context, srcs: List<Src>, plan: Plan, out: Uri, prog: Prog) {
    val pool = Executors.newFixedThreadPool(plan.threads)
    val tmp = File(ctx.cacheDir, "zn-scatter-" + System.nanoTime()).apply { mkdirs() }
    try {
        // 세기가 다른 것은 만드는 줄을 따로 (한 줄은 한 단계로만 압축함)
        val by = HashMap<Int, ParallelScatterZipCreator>(); fun line(l: Int) = by.getOrPut(l) { ParallelScatterZipCreator(pool, DefaultBackingStoreSupplier(tmp.toPath()), l) }
        for (s in srcs) {
            val lv = if (s.dir) 0 else Presets.each(plan, s.path); val creator = line(if (lv == 0) plan.level else lv)
            val ze = ZipArchiveEntry(if (s.dir) s.path + "/" else s.path)
            ze.method = if (lv == 0) ZipEntry.STORED else ZipEntry.DEFLATED
            ze.time = s.time
            creator.addArchiveEntry(ze) {
                if (s.dir) ByteArrayInputStream(ByteArray(0))
                else { prog.cur = s.path; BufferedInputStream(openSrc(ctx, s, prog), 1 shl 16) }
            }
        }
        openOut(ctx, out).use { os ->
            ZipArchiveOutputStream(BufferedOutputStream(os, 1 shl 17)).wholeNames().use { z ->
                z.setUseZip64(Zip64Mode.AsNeeded)
                by.toSortedMap().values.forEach { it.writeTo(z) }
                prog.phase = t("저장하는 중", "Saving")
            }
        }
    } finally {
        pool.shutdownNow()
        tmp.deleteRecursively()
    }
}

/** ZIP + 암호(AES-256) */
private fun zipAes(ctx: Context, srcs: List<Src>, plan: Plan, password: String, out: Uri, prog: Prog) {
    openOut(ctx, out).use { os ->
        net.lingala.zip4j.io.outputstream.ZipOutputStream(BufferedOutputStream(os, 1 shl 17), password.toCharArray()).use { z ->
            val buf = ByteArray(1 shl 16)
            for (s in srcs) {
                prog.check(); prog.cur = s.path
                val zp = ZipParameters().apply {
                    fileNameInZip = if (s.dir) s.path + "/" else s.path
                    lastModifiedFileTime = s.time
                    if (s.dir) {
                        compressionMethod = CompressionMethod.STORE; isEncryptFiles = false
                    } else {
                        val lv = Presets.each(plan, s.path); compressionMethod = if (lv == 0 && s.size >= 0) CompressionMethod.STORE else CompressionMethod.DEFLATE
                        compressionLevel = if (lv <= 1) CompressionLevel.FASTEST else if (lv <= 7) CompressionLevel.HIGHER else CompressionLevel.ULTRA
                        if (s.size >= 0) entrySize = s.size
                        isEncryptFiles = true
                        encryptionMethod = EncryptionMethod.AES
                        aesKeyStrength = AesKeyStrength.KEY_STRENGTH_256
                    }
                }
                z.putNextEntry(zp)
                if (!s.dir) openSrc(ctx, s, prog).use { i -> copy(i, z, prog, buf) }
                z.closeEntry()
            }
        }
    }
}

/** 앞뒤로 쓸 수 있는 출력 (7z). 진짜 파일이 아니면 임시 파일에 만든 뒤 복사 */
private fun <T> withSeekOut(ctx: Context, uri: Uri, prog: Prog, block: (SeekableByteChannel) -> T): T {
    val pfd = runCatching { ctx.contentResolver.openFileDescriptor(uri, "rwt") }.getOrNull()
        ?: runCatching { ctx.contentResolver.openFileDescriptor(uri, "rw") }.getOrNull()
    if (pfd != null) {
        val regular = runCatching { OsConstants.S_ISREG(Os.fstat(pfd.fileDescriptor).st_mode) }.getOrDefault(false)
        if (regular) {
            val fos = FileOutputStream(pfd.fileDescriptor)
            try { return block(fos.channel) } finally { runCatching { fos.close() }; runCatching { pfd.close() } }
        }
        pfd.close()
    }
    val f = File.createTempFile("zn-", ".7z", ctx.cacheDir)
    try {
        val r = RandomAccessFile(f, "rw").use { raf -> block(raf.channel) }
        prog.phase = t("저장하는 중", "Saving")
        f.inputStream().use { i -> openOut(ctx, uri).use { o -> copy(i, o, prog) } }
        return r
    } finally { f.delete() }
}

private fun sevenZ(ctx: Context, srcs: List<Src>, plan: Plan, out: Uri, prog: Prog) {
    withSeekOut(ctx, out, prog) { ch ->
        SevenZOutputFile(ch).use { sz ->
            sz.setContentMethods(listOf(SevenZMethodConfiguration(SevenZMethod.LZMA2, LZMA2Options(plan.xz))))
            val buf = ByteArray(1 shl 16)
            for (s in srcs) {
                prog.check(); prog.cur = s.path
                val e = SevenZArchiveEntry()
                e.name = s.path
                e.setDirectory(s.dir)
                e.setHasStream(!s.dir)
                e.lastModifiedDate = Date(s.time)
                sz.putArchiveEntry(e)
                if (!s.dir) openSrc(ctx, s, prog).use { i ->
                    while (true) { val n = i.read(buf); if (n < 0) break; sz.write(buf, 0, n) }
                }
                sz.closeArchiveEntry()
            }
            sz.finish()
        }
    }
}

private fun tar(ctx: Context, srcs: List<Src>, fmt: Fmt, level: Plan, out: Uri, prog: Prog) {
    openOut(ctx, out).use { os ->
        tarOut(BufferedOutputStream(os, 1 shl 17), fmt, level).use { tar ->
            val buf = ByteArray(1 shl 16)
            for (s in srcs) {
                prog.check(); prog.cur = s.path
                if (s.dir) {
                    val e = TarArchiveEntry(s.path + "/"); e.setModTime(Date(s.time))
                    tar.putArchiveEntry(e); tar.closeArchiveEntry(); continue
                }
                // tar 는 크기를 먼저 적어야 한다: 크기를 모르면 임시 파일로 받아서 잰다
                var tmp: File? = null
                val size = if (s.size >= 0) s.size else {
                    tmp = File.createTempFile("zn-", ".bin", ctx.cacheDir)
                    ctx.contentResolver.openInputStream(s.uri!!)!!.use { i -> tmp.outputStream().use { o -> copy(i, o, null) } }
                    tmp.length()
                }
                try {
                    val e = TarArchiveEntry(s.path); e.size = size; e.setModTime(Date(s.time))
                    tar.putArchiveEntry(e)
                    (if (tmp != null) CountIn(tmp.inputStream(), prog) else openSrc(ctx, s, prog)).use { i -> copy(i, tar, prog, buf) }
                    tar.closeArchiveEntry()
                } finally { tmp?.delete() }
            }
            tar.finish()
        }
    }
}

/**
 * 이름 · 메모의 마지막 글자가 깨지지 않게: commons-compress 는 자리가 모자라면 늘려 다시 쓰는데, 안드로이드의 글자 변환기는 반쯤 쓴 글자를 들고 있다가 그때 버린다
 * (확장자 없는 '회의록' · '둘째' 같은 이름). UTF-8 바이트를 그대로 주는 것으로 바꿔 끼움
 */
internal fun <Z : Any> Z.wholeNames(): Z = apply { javaClass.getDeclaredField("zipEncoding").apply { isAccessible = true }.set(this, Whole) }
private object Whole : org.apache.commons.compress.archivers.zip.ZipEncoding {
    override fun canEncode(name: String) = true
    override fun encode(name: String): java.nio.ByteBuffer = java.nio.ByteBuffer.wrap(name.toByteArray())
    override fun decode(data: ByteArray) = String(data)
}

/** tar 쓰기 (+ gz · xz · bz2) */
internal fun tarOut(b: OutputStream, fmt: Fmt, level: Int) = tarOut(b, fmt, Presets.old(level))
internal fun tarOut(b: OutputStream, fmt: Fmt, plan: Plan): TarArchiveOutputStream = TarArchiveOutputStream(when (fmt) {
    Fmt.TGZ -> GzipCompressorOutputStream(b, GzipParameters().apply { compressionLevel = plan.level })
    Fmt.TXZ -> XZCompressorOutputStream(b, plan.xz)
    Fmt.TBZ2 -> BZip2CompressorOutputStream(b, plan.level)
    else -> b
}, "UTF-8").wholeNames().apply {
    setLongFileMode(TarArchiveOutputStream.LONGFILE_POSIX); setBigNumberMode(TarArchiveOutputStream.BIGNUMBER_POSIX); setAddPaxHeadersForNonAsciiNames(true)
}
