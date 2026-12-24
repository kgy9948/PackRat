package com.namulabs.zipnow.net

import android.annotation.SuppressLint
import android.content.Context
import android.content.res.AssetFileDescriptor
import android.database.Cursor
import android.database.MatrixCursor
import android.graphics.Point
import android.os.Bundle
import android.os.CancellationSignal
import android.os.Handler
import android.os.HandlerThread
import android.os.ParcelFileDescriptor
import android.os.ProxyFileDescriptorCallback
import android.os.storage.StorageManager
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import android.provider.DocumentsContract.Root
import android.provider.DocumentsProvider
import android.system.ErrnoException
import android.system.OsConstants
import com.namulabs.zipnow.Log
import com.namulabs.zipnow.R
import com.namulabs.zipnow.core.*
import com.namulabs.zipnow.mimeOf
import java.io.File
import java.io.FileNotFoundException
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap

/**
 * 더해 둔 서버 · 클라우드를 폰의 저장소처럼: 모든 앱의 파일 고르기 화면에 나온다.
 * 읽기는 필요한 데만 받아 오고(동영상 넘겨 보기 포함), 쓰기는 앱 폴더에 받아 두었다가 작업 줄로 올린다.
 * 문서 이름표 = 위치 글자 ("net:…|/경로" · "cloud:…|/경로")
 */
class PlacesProvider : DocumentsProvider() {
    private val rootCols = arrayOf(Root.COLUMN_ROOT_ID, Root.COLUMN_DOCUMENT_ID, Root.COLUMN_TITLE, Root.COLUMN_SUMMARY, Root.COLUMN_FLAGS, Root.COLUMN_ICON, Root.COLUMN_MIME_TYPES)
    private val docCols = arrayOf(Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_MIME_TYPE, Document.COLUMN_SIZE, Document.COLUMN_LAST_MODIFIED, Document.COLUMN_FLAGS)
    override fun onCreate() = true

    /** 다른 앱이 부른 것이면 '보이기' 를 껐을 때 막는다 */
    private fun gate() { Net.await(); if (!Net.shown && android.os.Binder.getCallingUid() != android.os.Process.myUid()) throw SecurityException("off") }
    private fun at(id: String): VPath { gate(); val i = id.indexOf('|'); return VPath((if (i > 0) Net.fs(id.substring(0, i)) else null) ?: throw FileNotFoundException(id), id.substring(i + 1)) }
    private fun <T> net(f: () -> T): T = try { f() } catch (e: FileNotFoundException) { throw e } catch (e: SecurityException) { throw e }
        catch (e: Exception) { throw FileNotFoundException(Net.friendly(e)).apply { initCause(e) } }

    override fun queryRoots(projection: Array<out String>?): Cursor {
        Net.await()
        val c = MatrixCursor(projection ?: rootCols)
        c.setNotificationUri(context!!.contentResolver, DocumentsContract.buildRootsUri(Net.auth))
        if (Net.shown) {
            fun add(key: String, title: String, sub: String, ro: Boolean) = c.newRow().add(Root.COLUMN_ROOT_ID, key).add(Root.COLUMN_DOCUMENT_ID, "$key|/").add(Root.COLUMN_TITLE, title).add(Root.COLUMN_SUMMARY, sub).add(Root.COLUMN_ICON, R.mipmap.ic_launcher)
                .add(Root.COLUMN_FLAGS, Root.FLAG_SUPPORTS_IS_CHILD or (if (ro) 0 else Root.FLAG_SUPPORTS_CREATE)).add(Root.COLUMN_MIME_TYPES, "*/*")
            Sites.all.toList().forEach { add("net:" + it.id, it.title(), "PackRat · " + Site.short(it.proto), it.readOnly) }
            Cloud.accts.toList().forEach { add("cloud:" + it.id, it.name, "PackRat · " + Cloud.typeName(it.type), it.readOnly) }
        }
        return c
    }

    private fun row(c: MatrixCursor, p: VPath, e: Ent) {
        val w = p.fs.writable
        val flags = if (!w) 0 else if (e.dir) Document.FLAG_DIR_SUPPORTS_CREATE or (if (p.isRoot) 0 else CHANGE) else Document.FLAG_SUPPORTS_WRITE or CHANGE
        c.newRow().add(Document.COLUMN_DOCUMENT_ID, p.key).add(Document.COLUMN_DISPLAY_NAME, if (p.isRoot) Net.title(p.fs.key) else p.name)
            .add(Document.COLUMN_MIME_TYPE, if (e.dir) Document.MIME_TYPE_DIR else mimeOf(p.name)).add(Document.COLUMN_SIZE, if (e.dir || e.size < 0) null else e.size)
            .add(Document.COLUMN_LAST_MODIFIED, if (e.time > 0) e.time else null).add(Document.COLUMN_FLAGS, flags)
    }

    override fun queryDocument(documentId: String, projection: Array<out String>?): Cursor = net {
        val p = at(documentId)
        MatrixCursor(projection ?: docCols).also { c -> row(c, p, fresh[documentId] ?: p.stat() ?: throw FileNotFoundException(p.name)) }
    }
    override fun queryChildDocuments(parentDocumentId: String, projection: Array<out String>?, sortOrder: String?): Cursor {
        val p = at(parentDocumentId)
        val err = Bundle()
        val c = object : MatrixCursor(projection ?: docCols) { override fun getExtras() = err }
        try { p.fs.each(p.path) { l -> l.forEach { if (!it.name.startsWith(Guard.PART)) runCatching { row(c, p / it.name, it) } } } }
        catch (e: Exception) { err.putString(DocumentsContract.EXTRA_ERROR, Net.friendly(e)); if (android.os.Binder.getCallingUid() == android.os.Process.myUid()) throw IllegalStateException(Net.friendly(e)) }
        c.setNotificationUri(context!!.contentResolver, DocumentsContract.buildChildDocumentsUri(Net.auth, parentDocumentId))
        return c
    }
    override fun isChildDocument(parentDocumentId: String, documentId: String) = runCatching { val c = at(documentId); val p = at(parentDocumentId); c.fs.key == p.fs.key && (p.isRoot || c.path == p.path || c.path.startsWith(p.path + "/")) }.getOrDefault(false)   // 허락받은 폴더 밖을 열지 않게 대소문자까지 똑같이 본다
    override fun getDocumentType(documentId: String): String = net { val p = at(documentId); val e = fresh[documentId] ?: p.stat() ?: throw FileNotFoundException(p.name); if (e.dir) Document.MIME_TYPE_DIR else mimeOf(p.name) }

    override fun openDocument(documentId: String, mode: String, signal: CancellationSignal?): ParcelFileDescriptor = net {
        val p = at(documentId)
        if (mode == "r") read(p, fresh[documentId]) else {
            if (!p.fs.writable) throw FileNotFoundException(w("읽기 전용으로 둔 곳입니다", "This place is read-only"))
            val f = File(Net.outbox(), System.nanoTime().toString(36)).apply { mkdirs() }.let { File(it, p.name) }
            // 통째로 새로 쓰는 것이 아니면 지금 내용을 먼저 받아 온다
            if ('t' !in mode && mode != "w" && !fresh.containsKey(documentId)) (if (p.exists()) p.fs.read(p.path) else null)?.use { i -> f.outputStream().use { i.copyTo(it, 1 shl 18) } }
            if (!f.exists()) f.createNewFile()
            val before = f.lastModified() to f.length(); val was = fresh.containsKey(documentId)
            ParcelFileDescriptor.open(f, ParcelFileDescriptor.parseMode(mode), Handler(context!!.mainLooper)) { e ->
                if (e != null && e !is ParcelFileDescriptor.FileDescriptorDetachedException) { Log.e("다른 앱이 쓰다 멈춤", e); f.parentFile?.deleteRecursively() }
                else if (mode.startsWith("rw") && 't' !in mode && !was && f.length() == before.second && f.lastModified() == before.first) f.parentFile?.deleteRecursively()    // 읽기만 하고 닫음
                else { fresh.remove(documentId); Net.send(f, p) }
            }
        }
    }

    private fun read(p: VPath, new: Ent?): ParcelFileDescriptor {
        if (new != null) return ParcelFileDescriptor.open(File.createTempFile("zn-empty", null, Net.tmp()).also { it.deleteOnExit() }, ParcelFileDescriptor.MODE_READ_ONLY)
        val ch = p.fs.seek(p.path) as? JumpReader
        if (ch == null) {   // 크기를 모르는 것 (Google 문서 등): 앞에서부터 흘려 준다
            val (r, o) = ParcelFileDescriptor.createReliablePipe()
            Thread({ try { ParcelFileDescriptor.AutoCloseOutputStream(o).use { out -> p.fs.read(p.path).use { it.copyTo(out, 1 shl 17) } } } catch (e: Exception) { runCatching { o.closeWithError(Net.friendly(e)) } } }, "net-pipe").start()
            return r
        }
        val th = HandlerThread("net-read").apply { start() }
        val cb = object : ProxyFileDescriptorCallback() {
            override fun onGetSize() = ch.size
            override fun onRead(offset: Long, size: Int, data: ByteArray): Int = try { maxOf(0, ch.readAt(offset, data, 0, size)) } catch (e: Exception) { Log.e("읽기", e); throw ErrnoException("read", OsConstants.EIO) }
            override fun onRelease() { ch.close(); th.quitSafely() }
        }
        return try { context!!.getSystemService(StorageManager::class.java).openProxyFileDescriptor(ParcelFileDescriptor.MODE_READ_ONLY, cb, Handler(th.looper)) } catch (e: IOException) { ch.close(); th.quitSafely(); throw e }
    }

    override fun createDocument(parentDocumentId: String, mimeType: String, displayName: String): String = net {
        val d = at(parentDocumentId)
        val clean = displayName.replace(Regex("""[/\\\u0000-\u001f]"""), "_").trim().ifEmpty { "new" }
        val dir = mimeType == Document.MIME_TYPE_DIR
        // 이름에 확장자가 없으면 종류에 맞춰 붙인다 (시스템 저장소와 같은 방식)
        val ext = if (dir || Paths2.ext(clean).isNotEmpty()) null else android.webkit.MimeTypeMap.getSingleton().getExtensionFromMimeType(mimeType)
        val p = d / Paths2.unique(if (ext != null) "$clean.$ext" else clean) { n -> (d / n).let { fresh.containsKey(it.key) || it.exists() } }
        if (dir) p.fs.mkdir(p.path) else {
            if (!p.fs.writable) throw FileNotFoundException(w("읽기 전용으로 둔 곳입니다", "This place is read-only"))
            fresh[p.key] = Ent(p.name, false, 0, System.currentTimeMillis())    // 실제 파일은 내용을 쓴 다음에 올린다
        }
        changed(d); p.key
    }
    override fun deleteDocument(documentId: String) = net { val p = at(documentId); if (p.isRoot) throw FileNotFoundException(); if (fresh.remove(documentId) == null) { if (p.stat()?.dir == true) p.fs.purge(p.path) else p.fs.delete(p.path) }; revokeDocumentPermission(documentId); changed(p.parent!!) }
    override fun renameDocument(documentId: String, displayName: String): String = net {
        val p = at(documentId); Paths2.badName(displayName)?.let { throw FileNotFoundException(it) }
        val to = p.parent!! / displayName
        val f = fresh.remove(documentId); if (f != null) fresh[to.key] = Ent(displayName, false, 0, f.time) else if (!p.fs.move(p.path, to.path)) throw FileNotFoundException(displayName)
        changed(p.parent!!); to.key
    }
    override fun moveDocument(sourceDocumentId: String, sourceParentDocumentId: String?, targetParentDocumentId: String): String = net {
        val p = at(sourceDocumentId); val d = at(targetParentDocumentId)
        if (p.fs.key != d.fs.key) throw FileNotFoundException(w("다른 곳으로는 옮길 수 없습니다", "Can't move to another place"))
        val to = d / Paths2.uniqueIn(d, p.name); if (!p.fs.move(p.path, to.path)) throw FileNotFoundException(p.name)
        changed(p.parent!!); changed(d); to.key
    }
    private fun changed(d: VPath) = context!!.contentResolver.notifyChange(DocumentsContract.buildChildDocumentsUri(Net.auth, d.key), null)

    companion object {
        private const val CHANGE = Document.FLAG_SUPPORTS_DELETE or Document.FLAG_SUPPORTS_RENAME or Document.FLAG_SUPPORTS_MOVE
        /** 만들었지만 아직 내용을 쓰지 않은 것 */
        internal val fresh = ConcurrentHashMap<String, Ent>()
        /** 앱 안에서 새 파일 자리 만들기 → 쓸 주소. 다 쓰고 닫으면 작업 줄이 올린다 */
        fun create(p: VPath): android.net.Uri { if (!p.fs.writable) throw IOException(w("읽기 전용으로 둔 곳입니다", "This place is read-only")); fresh[p.key] = Ent(p.name, false, 0, System.currentTimeMillis()); return Net.uri(p) }
    }
}
