// 압축 파일을 폴더처럼: 들어가 보기 · 꺼내기 · 넣기 · 지우기 · 이름 바꾸기 (압축 엔진은 Archive.kt · Compress.kt 그대로)
package com.namulabs.zipnow

import com.namulabs.zipnow.core.ZipPass
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import org.apache.commons.compress.archivers.tar.TarArchiveEntry
import org.apache.commons.compress.archivers.tar.TarArchiveInputStream
import android.content.Context
import android.net.Uri
import com.namulabs.zipnow.core.Bulk
import com.namulabs.zipnow.core.Ctl
import com.namulabs.zipnow.core.Ent
import com.namulabs.zipnow.core.Exists
import com.namulabs.zipnow.core.Fatal
import com.namulabs.zipnow.core.Fs
import com.namulabs.zipnow.core.Guard
import com.namulabs.zipnow.core.Leftover
import com.namulabs.zipnow.core.LocalFs
import com.namulabs.zipnow.core.Packed
import com.namulabs.zipnow.core.Paths2
import com.namulabs.zipnow.core.VPath
import com.namulabs.zipnow.core.w
import kotlinx.coroutines.runBlocking
import net.lingala.zip4j.model.ZipParameters
import net.lingala.zip4j.model.enums.AesKeyStrength
import net.lingala.zip4j.model.enums.CompressionMethod
import net.lingala.zip4j.model.enums.EncryptionMethod
import org.apache.commons.compress.archivers.zip.Zip64Mode
import org.apache.commons.compress.archivers.zip.ZipArchiveEntry
import org.apache.commons.compress.archivers.zip.ZipArchiveOutputStream
import java.io.File
import java.io.FileNotFoundException
import java.io.FilterInputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.util.zip.ZipEntry

/** box = 압축 파일이 있는 자리 (밖에서 받은 것이면 null → 읽기만) */
class ArchiveFs(private val ctx: Context, val box: VPath?, val uri: Uri, info0: ArchiveInfo, private val nested: Boolean = false) : Fs, Bulk, Packed {
    override val key = "arc:" + Uri.encode(box?.key ?: uri.toString())
    @Volatile var info = info0; private set
    @Volatile private var kids: Map<String, Map<String, Ent>> = build(info0)
    override val writable get() = !nested && info.broken == null && box != null && box.fs.writable && when (info.fmt) { Fmt.ZIP -> true; Fmt.SEVENZ -> !info.encrypted; Fmt.TAR, Fmt.TGZ, Fmt.TXZ, Fmt.TBZ2 -> true; else -> false }

    private fun build(i: ArchiveInfo): Map<String, Map<String, Ent>> {
        val m = HashMap<String, LinkedHashMap<String, Ent>>().apply { put("/", LinkedHashMap()) }
        fun dir(p: String, time: Long) {
            if (p == "/" ) return
            val up = p.substringBeforeLast('/').ifEmpty { "/" }; val n = p.substringAfterLast('/')
            val l = m[up] ?: run { dir(up, 0); m[up]!! }
            if (l[n]?.dir != true || time > 0) l[n] = Ent(n, true, -1, time)
            m.getOrPut(p) { LinkedHashMap() }
        }
        for (e in i.entries) {
            val p = "/" + e.path
            if (e.dir) { dir(p, e.time); continue }
            val up = p.substringBeforeLast('/').ifEmpty { "/" }
            if (up !in m) dir(up, 0)
            m[up]!!.getOrPut(p.substringAfterLast('/')) { Ent(p.substringAfterLast('/'), false, e.size, e.time) }
        }
        return m
    }
    fun count(path: String): Int = kids[path]?.values?.sumOf { if (it.dir) count(Paths2.join(path, it.name)) else 1 } ?: 0

    override fun list(path: String) = kids[path]?.values?.toList() ?: throw FileNotFoundException(path.substringAfterLast('/'))
    override fun stat(path: String): Ent? = if (path == "/") Ent("", true, -1, 0) else kids[path.substringBeforeLast('/').ifEmpty { "/" }]?.get(path.substringAfterLast('/'))

    override fun readAll(want: (String) -> Boolean, sink: (String, (OutputStream) -> Unit) -> Unit, ctl: Ctl) {
        val prog = Prog()
        ctl.onCancel = { prog.cancelled = true }
        val seen = HashSet<String>()
        try {
            runBlocking { read(ctx, info, info.password, { !it.dir && want("/" + it.path) }, prog) { e, pump ->
                if (seen.add(e.path)) sink("/" + e.path) { o -> try { pump(o) } catch (x: NeedPassword) { throw Fatal(w("암호가 맞지 않습니다", "Wrong password"), x) } } } }
        } catch (x: NeedPassword) { throw Fatal(w("암호가 맞지 않습니다", "Wrong password"), x) }
        finally { ctl.onCancel = null }
    }
    /** 항목 하나: 앱의 임시 파일에 풀어서 읽는다 */
    override fun read(path: String): InputStream {
        val f = File.createTempFile("zn-one", ".tmp", ctx.cacheDir)
        try {
            var hit = false
            readAll({ it == path }, { _, pump -> hit = true; f.outputStream().buffered(1 shl 16).use(pump) }, Ctl())
            if (!hit) throw FileNotFoundException(path.substringAfterLast('/'))
            return object : FilterInputStream(f.inputStream()) { override fun close() { super.close(); f.delete() } }
        } catch (e: Throwable) { f.delete(); throw e }
    }
    override fun write(path: String): OutputStream = throw IOException(w("압축 파일 안에는 복사로 넣어 주세요", "Copy files in to change an archive"))
    override fun hides(paths: Set<String>) = info.links > 0 && paths.any { stat(it)?.dir == true } || info.twice.any { t -> paths.any { p -> "/$t" == p || "/$t".startsWith("$p/") } }
    override fun mkdir(path: String) { if (stat(path)?.dir != true) edit(listOf(Packed.Add(null, path, true, 0, System.currentTimeMillis())), emptySet(), emptyMap(), Ctl()) }
    override fun delete(path: String) = edit(emptyList(), setOf(path), emptyMap(), Ctl())
    override fun move(from: String, to: String, replace: Boolean): Boolean {
        if (stat(to) != null && !replace) throw Exists(to)
        edit(emptyList(), if (stat(to) != null) setOf(to) else emptySet(), mapOf(from to to), Ctl()); return true
    }

    /** 새 압축 파일을 옆에 다 만들고 → 제대로 열리는지 본 다음 → 원래 것과 바꾼다. 도중에 꺼지면 원래 것이 그대로 남는다 */
    @Synchronized override fun edit(add: List<Packed.Add>, remove: Set<String>, rename: Map<String, String>, ctl: Ctl, verify: Boolean) {
        if (!writable) throw IOException(w("이 압축 파일은 고칠 수 없습니다 (읽기 전용)", "This archive is read-only"))
        val box = box!!; val dir = box.parent!!
        val partName = Guard.PART + "zip-" + System.nanoTime().toString(36)
        val local = box.fs === LocalFs
        val out = if (local) File((dir / partName).path) else File(ctx.cacheDir, "zn-$partName")
        val part = dir / partName; Leftover.begin(part)
        try {
            val expect = when {
                info.fmt == Fmt.ZIP && info.encrypted -> zipLocked(out, add, remove, rename, ctl)
                info.fmt == Fmt.ZIP -> zipPlain(out, add, remove, rename, ctl)
                info.fmt == Fmt.SEVENZ -> rebuild(out, add, remove, rename, ctl)
                else -> rebuildTar(out, add, remove, rename, ctl)
            }
            val now = list(ctx, Uri.fromFile(out), info.password, Prog())
            if (now.broken != null || now.files != expect) throw IOException(w("새로 만든 압축 파일이 맞지 않아 원래 것을 그대로 두었습니다", "The rebuilt archive didn't check out, so the original was kept"))
            // 바꾸기 전에 새 압축 파일을 늘 처음부터 끝까지 다시 읽어 본다
            if (expect > 0) runBlocking { val p = Prog(); ctl.onCancel = { p.cancelled = true }; ctl.phase = w("새 압축 파일을 확인하는 중", "Checking the new archive"); try { test(ctx, now, info.password, p) } finally { ctl.onCancel = null } }.let { if (!it.ok) throw IOException(w("새로 만든 압축 파일에 문제가 있어 원래 것을 그대로 두었습니다", "The rebuilt archive has errors, so the original was kept")) }
            ctl.check()
            if (!local) box.fs.write(part.path).use { o -> out.inputStream().use { i -> val b = ByteArray(1 shl 18); while (true) { ctl.check(); val n = i.read(b); if (n < 0) break; o.write(b, 0, n) } }; box.fs.sync(o) }
            else java.io.RandomAccessFile(out, "rw").use { it.fd.sync() }
            // 바꿔치기가 안 되는 저장소(일부 클라우드)에서는 덮어쓰다 끊기면 원래 것까지 잃는다 → 고치지 않는다
            if (!box.fs.move(part.path, box.path, replace = true)) throw IOException(w("이 저장소에서는 압축 파일을 안전하게 바꿀 수 없어 그대로 두었습니다. 내부 저장소로 복사해서 고쳐 주세요", "This storage can't swap files safely, so the archive was left as it was. Copy it to internal storage to edit it"))
            info = ArchiveInfo(uri, info.name, box.stat()?.size ?: now.size, now.fmt, now.entries, now.encrypted, now.cp949, info.password, now.links, finds = now.finds, note = now.note)
            kids = build(info)
        } finally { out.delete(); if (!local) runCatching { if (part.exists()) box.fs.delete(part.path) }; Leftover.end(part) }
    }

    private fun gone(p: String, remove: Set<String>) = remove.any { p == it || p.startsWith("$it/") }
    private fun renamed(p: String, m: Map<String, String>): String { for ((a, b) in m) { if (p == a) return b; if (p.startsWith("$a/")) return b + p.substring(a.length) }; return p }
    private fun counted(i: InputStream, ctl: Ctl) = object : FilterInputStream(i) {
        override fun read(): Int { val r = super.read(); if (r >= 0) ctl.add(1); return r }
        override fun read(b: ByteArray, off: Int, len: Int): Int { val n = super.read(b, off, len); if (n > 0) ctl.add(n.toLong()); return n }
    }

    /** 암호 없는 ZIP: 그대로인 항목은 다시 압축하지 않고 옮겨 적는다. 돌려줌 = 들어 있어야 할 파일 수 */
    private fun zipPlain(out: File, add: List<Packed.Add>, remove: Set<String>, rename: Map<String, String>, ctl: Ctl): Int {
        var files = 0; val names = HashSet<String>()
        openSeek(ctx, uri, null).use { s -> openZip(s).use { zf -> ZipArchiveOutputStream(out).wholeNames().use { z ->
            z.setUseZip64(Zip64Mode.AsNeeded)
            for (ze in zf.entriesInPhysicalOrder.toList()) {
                ctl.check()
                val e = zipEntryOf(ze).first ?: throw odd()
                val p = "/" + e.path
                if (gone(p, remove)) continue
                val n = renamed(p, rename).drop(1) + if (e.dir) "/" else ""
                if (!names.add(n)) { if (e.dir) continue else throw odd() }
                val c = ZipArchiveEntry(n).apply { method = ze.method; crc = ze.crc; size = ze.size; compressedSize = ze.compressedSize; time = ze.time; if (ze.unixMode != 0) unixMode = ze.unixMode; ze.comment?.let { comment = it } }
                z.addRawArchiveEntry(c, zf.getRawInputStream(ze)); if (!e.dir) files++
            }
            val b = ByteArray(1 shl 17)
            for (a in add) {
                ctl.check()
                val n = a.path.drop(1) + if (a.dir) "/" else ""
                if (!names.add(n)) { if (a.dir) continue else throw Exists(a.path) }
                z.putArchiveEntry(ZipArchiveEntry(n).apply { method = if (a.dir || isStored(n)) ZipEntry.STORED else ZipEntry.DEFLATED; time = if (a.time > 0) a.time else System.currentTimeMillis(); if (a.dir) { size = 0; crc = 0 } })
                if (!a.dir) { ctl.cur = a.path; a.src!!.fs.read(a.src.path).use { i -> while (true) { val k = i.read(b); if (k < 0) break; z.write(b, 0, k); ctl.add(k.toLong()) } }; files++ }
                z.closeArchiveEntry()
            }
            val about = nextNote ?: decodeName(zipNote(s.ch)).first; if (about.isNotEmpty()) z.setComment(about)   // ZIP 에 적힌 메모도 그대로
            z.finish()
        } } }
        return files
    }
    private var nextNote: String? = null
    /** ZIP 의 메모를 바꿈 ("" = 지움) */
    @Synchronized fun setNote(text: String, ctl: Ctl) { if (text.toByteArray().size > 65535) throw IOException(w("메모가 너무 깁니다", "The note is too long")); nextNote = text; try { edit(emptyList(), emptySet(), emptyMap(), ctl) } finally { nextNote = null } }

    /** 암호 걸린 ZIP: 복사본에서 고친다. 넣는 파일도 같은 암호(AES-256)로 */
    private fun zipLocked(out: File, add: List<Packed.Add>, remove: Set<String>, rename: Map<String, String>, ctl: Ctl): Int {
        val pw = info.password ?: throw IOException(w("암호가 필요합니다", "Password required"))
        ctx.contentResolver.openInputStream(uri)!!.use { i -> out.outputStream().use { o -> val b = ByteArray(1 shl 18); while (true) { ctl.check(); val n = i.read(b); if (n < 0) break; o.write(b, 0, n) } } }
        val z = net.lingala.zip4j.ZipFile(out, ZipPass.chars(zipKeyOf(ctx, info, pw))).apply { isUseUtf8CharsetForPasswords = false }   // 넣는 파일도 있던 것과 같은 바이트로
        if (info.cp949) z.charset = CP949
        z.use {
            val heads = z.fileHeaders.toList()
            val del = heads.filter { h -> cleanPath(h.fileName)?.let { gone("/$it", remove) } == true }.map { it.fileName }
            if (del.isNotEmpty()) z.removeFiles(del)
            for (h in z.fileHeaders.toList()) { val p = "/" + (cleanPath(h.fileName) ?: continue); val n = renamed(p, rename); if (n != p) z.renameFile(h, n.drop(1) + if (h.isDirectory) "/" else "") }
            for (a in add) {
                ctl.check(); ctl.cur = a.path
                val zp = ZipParameters().apply {
                    fileNameInZip = a.path.drop(1) + if (a.dir) "/" else ""; lastModifiedFileTime = a.time
                    if (!a.dir) { isEncryptFiles = true; encryptionMethod = EncryptionMethod.AES; aesKeyStrength = AesKeyStrength.KEY_STRENGTH_256; if (isStored(a.path) && a.size >= 0) { compressionMethod = CompressionMethod.STORE; entrySize = a.size } } else compressionMethod = CompressionMethod.STORE
                }
                if (a.dir) z.addStream(ByteArray(0).inputStream(), zp) else counted(a.src!!.fs.read(a.src.path), ctl).use { z.addStream(it, zp) }
            }
            return z.fileHeaders.count { !it.isDirectory && cleanPath(it.fileName) != null }
        }
    }

    private fun odd() = IOException(w("이름이 겹치거나 잘못된 항목이 든 압축 파일이라 고치지 않았습니다. 풀어서 새로 압축해 주세요", "This archive has duplicate or invalid names, so it wasn't changed. Extract it and compress again"))

    /** tar 계열: 앞에서부터 옮겨 적으며 고친다. 권한 · 링크 · 시각은 그대로 남는다 */
    private fun rebuildTar(out: File, add: List<Packed.Add>, remove: Set<String>, rename: Map<String, String>, ctl: Ctl): Int {
        var files = 0; val names = HashSet<String>(); val b = ByteArray(1 shl 17)
        fun pump(i: InputStream, o: OutputStream, count: Boolean) { while (true) { ctl.check(); val k = i.read(b); if (k < 0) break; o.write(b, 0, k); if (count) ctl.add(k.toLong()) } }
        BufferedInputStream(ctx.contentResolver.openInputStream(uri)!!, 1 shl 17).use { raw -> tarOut(BufferedOutputStream(out.outputStream(), 1 shl 17), info.fmt, 1).use { z ->
            val dec = decompress(info.fmt, raw); val tin = TarArchiveInputStream(dec, "UTF-8")
            while (true) {
                ctl.check()
                val te = tin.nextEntry ?: break
                val p = cleanPath(te.name)?.let { "/$it" }
                if (p != null) {
                    if (gone(p, remove)) continue
                    if (te.isSparse) throw odd()
                    // 하드 링크가 가리키는 것을 지우거나 이름을 바꾸면 내용이 사라진다
                    if (te.isLink && cleanPath(te.linkName)?.let { gone("/$it", remove) || renamed("/$it", rename) != "/$it" } == true) throw odd()
                    val n = renamed(p, rename); if (n != p) te.name = n.drop(1) + if (te.isDirectory) "/" else ""
                    if (!names.add(n)) { if (te.isDirectory) continue else throw odd() }
                    if (!te.isDirectory && !te.odd()) files++
                }
                z.putArchiveEntry(te); if (te.size > 0) pump(tin, z, false); z.closeArchiveEntry()
            }
            drain(dec, null)   // 원래 것이 끝까지 온전한지 (gz 확인값까지)
            for (a in add) {
                ctl.check()
                if (!names.add(a.path)) { if (a.dir) continue else throw Exists(a.path) }
                ctl.cur = a.path
                if (a.dir) { z.putArchiveEntry(TarArchiveEntry(a.path.drop(1) + "/").apply { if (a.time > 0) setModTime(java.util.Date(a.time)) }); z.closeArchiveEntry(); continue }
                // tar 는 크기를 먼저 적는다. 그사이 크기가 바뀌면 putArchiveEntry · close 가 예외를 내고 원래 것이 남는다
                val size = if (a.size >= 0) a.size else a.src!!.fs.read(a.src.path).use { i -> var t = 0L; while (true) { ctl.check(); val k = i.read(b); if (k < 0) break; t += k }; t }
                z.putArchiveEntry(TarArchiveEntry(a.path.drop(1)).apply { this.size = size; if (a.time > 0) setModTime(java.util.Date(a.time)) })
                a.src!!.fs.read(a.src.path).use { pump(it, z, true) }; z.closeArchiveEntry(); files++
            }
            z.finish()
        } }
        return files
    }

    /** 7z: 앱 임시 폴더에 풀어서 고친 뒤 같은 형식으로 다시 묶는다 */
    private fun rebuild(out: File, add: List<Packed.Add>, remove: Set<String>, rename: Map<String, String>, ctl: Ctl): Int {
        val tmp = File(ctx.cacheDir, "zn-re-" + System.nanoTime()).apply { mkdirs() }
        val prog = Prog(); ctl.onCancel = { prog.cancelled = true }
        try {
            val tops = info.entries.map { it.path.substringBefore('/') }.toSet()
            if (tops.isNotEmpty()) runBlocking { extract(ctx, info, info.password, FileDest(tmp), tops, "", prog) }.let { if (!it.ok) throw IOException(it.errors.firstOrNull() ?: it.title) }
            for (r in remove) File(tmp, r).deleteRecursively()
            for ((a, b) in rename) { val t = File(tmp, b); t.parentFile?.mkdirs(); if (!File(tmp, a).renameTo(t)) throw IOException(a) }
            for (a in add) {
                val t = File(tmp, a.path); ctl.check(); ctl.cur = a.path
                if (a.dir) t.mkdirs() else { t.parentFile?.mkdirs(); counted(a.src!!.fs.read(a.src.path), ctl).use { i -> t.outputStream().use { i.copyTo(it, 1 shl 18) } }; if (a.time > 0) t.setLastModified(a.time) }
            }
            val n = tmp.walkTopDown().count { it.isFile }
            val picks = tmp.listFiles().orEmpty().map { Pick(Uri.fromFile(it), it.name, it.isDirectory, if (it.isDirectory) -1 else it.length()) }
            if (picks.isEmpty()) throw IOException(w("이 형식은 빈 압축 파일을 만들 수 없습니다. 압축 파일 자체를 지워 주세요", "This format can't be empty. Delete the archive itself instead"))
            out.createNewFile()
            val r = runBlocking { compress(ctx, picks, info.fmt, 1, null, Uri.fromFile(out), out.name, prog) }
            if (!r.ok) throw IOException(r.title)
            return n
        } finally { ctl.onCancel = null; tmp.deleteRecursively() }
    }
}
