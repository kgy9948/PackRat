// 압축 파일을 폴더처럼: 들어가 보기 · 꺼내기 · 넣기 · 지우기 · 이름 바꾸기 (압축 엔진은 Archive.kt · Compress.kt 그대로)
package com.namulabs.zipnow

import android.content.Context
import android.net.Uri
import com.namulabs.zipnow.core.Bulk
import com.namulabs.zipnow.core.Ctl
import com.namulabs.zipnow.core.Ent
import com.namulabs.zipnow.core.Exists
import com.namulabs.zipnow.core.Fatal
import com.namulabs.zipnow.core.Fs
import com.namulabs.zipnow.core.Guard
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
    override val writable get() = !nested && box != null && box.fs.writable && when (info.fmt) { Fmt.ZIP -> true; Fmt.SEVENZ -> !info.encrypted; Fmt.TAR, Fmt.TGZ, Fmt.TXZ, Fmt.TBZ2 -> true; else -> false }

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
    override fun mkdir(path: String) { if (stat(path)?.dir != true) edit(listOf(Packed.Add(null, path, true, 0, System.currentTimeMillis())), emptySet(), emptyMap(), Ctl()) }
    override fun delete(path: String) = edit(emptyList(), setOf(path), emptyMap(), Ctl())
    override fun move(from: String, to: String, replace: Boolean): Boolean {
        if (stat(to) != null && !replace) throw Exists(to)
        edit(emptyList(), if (stat(to) != null) setOf(to) else emptySet(), mapOf(from to to), Ctl()); return true
    }

    /** 새 압축 파일을 옆에 다 만들고 → 제대로 열리는지 본 다음 → 원래 것과 바꾼다. 도중에 꺼지면 원래 것이 그대로 남는다 */
    @Synchronized override fun edit(add: List<Packed.Add>, remove: Set<String>, rename: Map<String, String>, ctl: Ctl) {
        if (!writable) throw IOException(w("이 압축 파일은 고칠 수 없습니다 (읽기 전용)", "This archive is read-only"))
        val box = box!!; val dir = box.parent!!
        val partName = Guard.PART + "zip-" + System.nanoTime().toString(36)
        val local = box.fs === LocalFs
        val out = if (local) File((dir / partName).path) else File(ctx.cacheDir, "zn-$partName")
        val part = dir / partName
        try {
            val expect = when {
                info.fmt == Fmt.ZIP && info.encrypted -> zipLocked(out, add, remove, rename, ctl)
                info.fmt == Fmt.ZIP -> zipPlain(out, add, remove, rename, ctl)
                else -> rebuild(out, add, remove, rename, ctl)
            }
            val now = list(ctx, Uri.fromFile(out), info.password, Prog())
            if (now.files != expect) throw IOException(w("새로 만든 압축 파일이 맞지 않아 원래 것을 그대로 두었습니다", "The rebuilt archive didn't check out, so the original was kept"))
            ctl.check()
            if (!local) box.fs.write(part.path).use { o -> out.inputStream().use { i -> val b = ByteArray(1 shl 18); while (true) { ctl.check(); val n = i.read(b); if (n < 0) break; o.write(b, 0, n) } }; box.fs.sync(o) }
            else java.io.RandomAccessFile(out, "rw").use { it.fd.sync() }
            if (!box.fs.move(part.path, box.path, replace = true)) box.fs.write(box.path).use { o -> out.inputStream().use { it.copyTo(o, 1 shl 18) } }
            info = ArchiveInfo(uri, info.name, box.stat()?.size ?: now.size, now.fmt, now.entries, now.encrypted, now.cp949, info.password)
            kids = build(info)
        } finally { out.delete(); if (!local) runCatching { if (part.exists()) box.fs.delete(part.path) } }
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
        openSeek(ctx, uri, null).use { s -> openZip(s).use { zf -> ZipArchiveOutputStream(out).use { z ->
            z.setUseZip64(Zip64Mode.AsNeeded)
            for (ze in zf.entriesInPhysicalOrder.toList()) {
                ctl.check()
                val e = zipEntryOf(ze).first ?: continue
                val p = "/" + e.path
                if (gone(p, remove)) continue
                val n = renamed(p, rename).drop(1) + if (e.dir) "/" else ""
                if (!names.add(n)) continue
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
            z.finish()
        } } }
        return files
    }

    /** 암호 걸린 ZIP: 복사본에서 고친다. 넣는 파일도 같은 암호(AES-256)로 */
    private fun zipLocked(out: File, add: List<Packed.Add>, remove: Set<String>, rename: Map<String, String>, ctl: Ctl): Int {
        val pw = info.password ?: throw IOException(w("암호가 필요합니다", "Password required"))
        ctx.contentResolver.openInputStream(uri)!!.use { i -> out.outputStream().use { o -> val b = ByteArray(1 shl 18); while (true) { ctl.check(); val n = i.read(b); if (n < 0) break; o.write(b, 0, n) } } }
        val z = net.lingala.zip4j.ZipFile(out, pw.toCharArray())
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

    /** 7z · tar: 앱 임시 폴더에 풀어서 고친 뒤 같은 형식으로 다시 묶는다 */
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
