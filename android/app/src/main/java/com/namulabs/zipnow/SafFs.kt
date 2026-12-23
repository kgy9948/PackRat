package com.namulabs.zipnow

import com.namulabs.zipnow.core.VPath
import android.content.Context
import android.net.Uri
import android.os.ParcelFileDescriptor
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import android.system.Os
import android.system.OsConstants
import android.webkit.MimeTypeMap
import com.namulabs.zipnow.core.Ent
import com.namulabs.zipnow.core.Exists
import com.namulabs.zipnow.core.Fs
import com.namulabs.zipnow.core.Guard
import com.namulabs.zipnow.core.Paths2
import com.namulabs.zipnow.core.Space
import com.namulabs.zipnow.core.w
import java.io.FileInputStream
import java.io.FileNotFoundException
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.nio.channels.SeekableByteChannel
import java.util.concurrent.ConcurrentHashMap

fun mimeOf(name: String) = MimeTypeMap.getSingleton().getMimeTypeFromExtension(Paths2.ext(name)) ?: "application/octet-stream"

/** 사용자가 고른 폴더 하나 (시스템 폴더 고르기). 경로 "/" = 고른 폴더. 다른 앱 · 클라우드가 내주는 폴더도 같다 */
class SafFs(private val ctx: Context, val tree: Uri) : Fs {
    override val key = "saf:" + tree.toString().replace("|", "%7C")
    private val cr = ctx.contentResolver
    val rootId: String = DocumentsContract.getTreeDocumentId(tree)
    /** 내부 저장소 · SD · USB 를 내주는 시스템 폴더: 문서 번호가 곧 경로라 바로 만들 수 있다 */
    private val plain = tree.authority == "com.android.externalstorage.documents"
    private val ids = ConcurrentHashMap<String, String>()
    val volKey get() = if (plain) rootId.substringBefore(':') else null

    private fun quick(path: String) = if (path == "/") rootId else if (plain) rootId + (if (rootId.endsWith(":")) "" else "/") + path.drop(1) else null
    private fun id(path: String): String? {
        quick(path)?.let { return it }
        ids[path]?.let { return it }
        val parent = path.substringBeforeLast('/').ifEmpty { "/" }
        runCatching { list(parent) }
        return ids[path]
    }
    fun uri(path: String): Uri = DocumentsContract.buildDocumentUriUsingTree(tree, id(path) ?: throw FileNotFoundException(w("파일이 없습니다: ", "Missing: ") + path.substringAfterLast('/')))

    private val cols = arrayOf(Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_MIME_TYPE, Document.COLUMN_SIZE, Document.COLUMN_LAST_MODIFIED)
    private fun ent(c: android.database.Cursor, name: String = c.getString(1) ?: "?"): Ent {
        val dir = c.getString(2) == Document.MIME_TYPE_DIR
        return Ent(name, dir, if (dir || c.isNull(3)) -1 else c.getLong(3), if (c.isNull(4)) 0 else c.getLong(4))
    }
    private inline fun <T> safe(f: () -> T): T = try { f() } catch (e: SecurityException) { throw IOException(w("폴더를 볼 권한이 없어졌습니다. 다시 골라 주세요", "Access to this folder was revoked. Pick it again"), e) }
        catch (e: IllegalArgumentException) { throw FileNotFoundException(e.message) }

    override fun list(path: String): List<Ent> { val out = ArrayList<Ent>(); each(path) { out += it }; return out }
    override fun each(path: String, sink: (List<Ent>) -> Unit) = safe {
        val q = DocumentsContract.buildChildDocumentsUriUsingTree(tree, id(path) ?: throw FileNotFoundException(path))
        val c = cr.query(q, cols, null, null, null) ?: throw IOException(w("폴더를 읽을 수 없습니다", "Can't read the folder"))
        c.use {
            var l = ArrayList<Ent>()
            while (it.moveToNext()) {
                val n = it.getString(1)?.replace('/', '_') ?: continue
                if (!plain) ids[Paths2.join(path, n)] = it.getString(0)
                l += ent(it, n); if (l.size >= 500) { sink(l); l = ArrayList() }
            }
            sink(l)
        }
    }
    override fun stat(path: String): Ent? {
        val i = id(path) ?: return null
        return try {
            cr.query(DocumentsContract.buildDocumentUriUsingTree(tree, i), cols, null, null, null)?.use { if (it.moveToFirst()) ent(it) else null }
        } catch (e: Exception) { null } ?: run { ids.remove(path); null }
    }
    override fun read(path: String): InputStream = safe { cr.openInputStream(uri(path)) ?: throw FileNotFoundException(path.substringAfterLast('/')) }
    override fun write(path: String): OutputStream = safe {
        val u = if (stat(path) != null) uri(path) else create(path, "application/octet-stream")
        val pfd = runCatching { cr.openFileDescriptor(u, "wt") }.getOrNull() ?: cr.openFileDescriptor(u, "w") ?: throw IOException(w("쓸 수 없습니다: ", "Can't write: ") + path.substringAfterLast('/'))
        ParcelFileDescriptor.AutoCloseOutputStream(pfd)
    }
    override fun sync(out: OutputStream) { out.flush(); runCatching { (out as? FileOutputStream)?.fd?.sync() } }   // 클라우드는 지원하지 않을 수 있음
    private fun create(path: String, mime: String): Uri {
        val u = DocumentsContract.createDocument(cr, uri(path.substringBeforeLast('/').ifEmpty { "/" }), mime, path.substringAfterLast('/')) ?: throw IOException(w("만들 수 없습니다: ", "Can't create: ") + path.substringAfterLast('/'))
        ids[path] = DocumentsContract.getDocumentId(u); return u
    }
    override fun mkdir(path: String) { safe { val e = stat(path); if (e == null) create(path, Document.MIME_TYPE_DIR) else if (!e.dir) throw Exists(path) } }
    override fun delete(path: String) { safe {
        val e = stat(path) ?: return
        // 문서 지우기는 폴더 안까지 다 지운다 → 빈 폴더일 때만
        if (e.dir && list(path).isNotEmpty()) throw IOException(w("폴더가 비어 있지 않습니다: ", "Folder isn't empty: ") + e.name)
        if (!DocumentsContract.deleteDocument(cr, uri(path))) throw IOException(w("지울 수 없습니다: ", "Can't delete: ") + e.name)
        forget(path)
    } }
    private fun forget(path: String) { ids.keys.removeAll { it == path || it.startsWith("$path/") } }

    override fun move(from: String, to: String, replace: Boolean): Boolean = safe {
        val e = stat(from) ?: throw FileNotFoundException(from.substringAfterLast('/'))
        val caseOnly = from != to && from.equals(to, true)
        val old = if (caseOnly) null else stat(to)
        if (old != null && (!replace || old.dir)) throw Exists(to)
        val fd = from.substringBeforeLast('/').ifEmpty { "/" }; val td = to.substringBeforeLast('/').ifEmpty { "/" }
        var u = uri(from)
        var bak: Uri? = null
        fun rename(x: Uri, n: String): Uri = DocumentsContract.renameDocument(cr, x, n) ?: x
        try {
            // 덮어쓸 때: 옛 파일을 잠깐 다른 이름으로 비켜 두었다가 성공한 뒤에 지운다
            if (old != null) { val n = Guard.PART + "old-" + System.nanoTime().toString(36); Swap.begin(this, to, n); bak = rename(uri(to), n) }
            if (fd != td) u = DocumentsContract.moveDocument(cr, u, uri(fd), uri(td)) ?: return@safe back(bak, to).also { Swap.end() }
            if (e.name != to.substringAfterLast('/')) u = rename(u, to.substringAfterLast('/'))
        } catch (x: Exception) {
            back(bak, to); Swap.end()
            if (x is UnsupportedOperationException || x is IllegalStateException || x is FileNotFoundException || x is IllegalArgumentException) return@safe false
            throw x
        }
        forget(from); forget(to); if (!plain) ids[to] = DocumentsContract.getDocumentId(u)
        bak?.let { runCatching { DocumentsContract.deleteDocument(cr, it) } }
        if (old != null) Swap.end()
        true
    }
    private fun back(bak: Uri?, to: String): Boolean { if (bak != null) runCatching { DocumentsContract.renameDocument(cr, bak, to.substringAfterLast('/')) }; return false }

    override fun space(path: String): Space? = volKey?.let { k -> Storage.byKey(k) }?.takeIf { it.total > 0 }?.let { v -> v.dir?.let { runCatching { android.os.StatFs(it.path) }.getOrNull() }?.let { Space(it.availableBytes, it.totalBytes) } ?: Space(v.free, v.total) }
    override fun seek(path: String): SeekableByteChannel? = safe {
        val pfd = cr.openFileDescriptor(uri(path), "r") ?: return@safe null
        if (OsConstants.S_ISREG(Os.fstat(pfd.fileDescriptor).st_mode)) FileInputStream(pfd.fileDescriptor).channel.let { ch -> object : SeekableByteChannel by ch { override fun close() { ch.close(); pfd.close() } } }
        else { pfd.close(); null }
    }
}

/**
 * 덮어쓰는 짧은 순간(옛 파일을 비켜 두고 → 새 파일에 제 이름을 붙이고 → 옛 파일을 지움)에 꺼졌을 때를 위한 쪽지.
 * 다음에 켤 때 제 이름의 파일이 없으면 옛 파일을 제자리로 돌려놓는다
 */
internal object Swap {
    private var f: java.io.File? = null
    private val open = java.util.concurrent.ConcurrentHashMap<Thread, String>()
    fun init(ctx: Context) { f = java.io.File(ctx.filesDir, "swap") }
    @Synchronized private fun save() { val x = f ?: return; if (open.isEmpty()) x.delete() else x.writeText(open.values.joinToString("\n")) }
    fun begin(fs: Fs, to: String, bak: String) { open[Thread.currentThread()] = VPath(fs, to).key + "\t" + bak; save() }
    fun end() { if (open.remove(Thread.currentThread()) != null) save() }
    /** 켤 때 한 번 (작업을 이어 하기 전에) */
    fun recover() {
        val x = f?.takeIf { it.exists() } ?: return
        for (s in runCatching { x.readLines() }.getOrDefault(emptyList())) runCatching {
            val (k, b) = s.split('\t'); val to = Places.find(k)!!; val bak = to.parent!! / b
            if (bak.exists()) { if (to.exists()) bak.fs.delete(bak.path) else to.fs.move(bak.path, to.path) }
        }
        x.delete()
    }
}
