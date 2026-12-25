package com.namulabs.zipnow

import android.database.Cursor
import android.database.MatrixCursor
import android.os.CancellationSignal
import android.os.ParcelFileDescriptor
import android.provider.DocumentsContract.Document
import android.provider.DocumentsProvider
import java.io.File

/** 시험판에만 있는 문서 제공자: 앱 폴더의 testdocs. canRename = false 면 이름을 바꿀 수 없는 저장소 흉내 */
class TestDocs : DocumentsProvider() {
    companion object { @JvmField @Volatile var canRename = true }
    private val base get() = File(context!!.filesDir, "testdocs").apply { mkdirs() }
    private fun f(id: String) = if (id == "root") base else File(base, id)
    private fun id(f: File) = f.path.removePrefix(base.path).trimStart('/').ifEmpty { "root" }
    private val cols = arrayOf(Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_MIME_TYPE, Document.COLUMN_SIZE, Document.COLUMN_LAST_MODIFIED, Document.COLUMN_FLAGS)
    private fun MatrixCursor.put(f: File) = newRow().add(Document.COLUMN_DOCUMENT_ID, id(f)).add(Document.COLUMN_DISPLAY_NAME, f.name).add(Document.COLUMN_MIME_TYPE, if (f.isDirectory) Document.MIME_TYPE_DIR else "application/octet-stream").add(Document.COLUMN_SIZE, f.length()).add(Document.COLUMN_LAST_MODIFIED, f.lastModified()).add(Document.COLUMN_FLAGS, Document.FLAG_SUPPORTS_WRITE or Document.FLAG_SUPPORTS_DELETE or Document.FLAG_DIR_SUPPORTS_CREATE or Document.FLAG_SUPPORTS_RENAME)
    override fun onCreate() = true
    override fun queryRoots(p: Array<out String>?): Cursor = MatrixCursor(p ?: arrayOf("root_id"))
    override fun queryDocument(id: String, p: Array<out String>?): Cursor = MatrixCursor(p ?: cols).apply { put(f(id)) }
    override fun queryChildDocuments(id: String, p: Array<out String>?, s: String?): Cursor = MatrixCursor(p ?: cols).apply { f(id).listFiles().orEmpty().forEach { put(it) } }
    override fun isChildDocument(parent: String, id: String) = parent == "root" || id.startsWith("$parent/")
    override fun openDocument(id: String, mode: String, c: CancellationSignal?): ParcelFileDescriptor = ParcelFileDescriptor.open(f(id), ParcelFileDescriptor.parseMode(mode))
    override fun createDocument(parent: String, mime: String, name: String): String { val x = File(f(parent), name); if (mime == Document.MIME_TYPE_DIR) x.mkdirs() else x.createNewFile(); return id(x) }
    override fun renameDocument(id: String, name: String): String { if (!canRename) throw UnsupportedOperationException(); val a = f(id); val b = File(a.parentFile, name); if (b.exists() || !a.renameTo(b)) throw IllegalStateException(name); return id(b) }
    override fun deleteDocument(id: String) { f(id).deleteRecursively() }
}
