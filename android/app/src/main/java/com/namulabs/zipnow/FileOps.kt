package com.namulabs.zipnow

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.DocumentsContract
import android.webkit.MimeTypeMap
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.FileProvider
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException

/* ───────────── 파일 탐색기 작업: 복사 · 이동 · 이름 바꾸기 · 삭제 · 새 폴더 · 공유 · 형식 바꾸기 ─────────────
   진짜 경로(모든 파일 접근)와 SAF 폴더(허락한 폴더) 둘 다. 서로 다른 종류 사이는 스트림으로 복사한다. */

/** 복사 · 이동할 것 (붙여넣기를 기다리는 중) */
class Clip(val items: List<FItem>, val from: Place, val move: Boolean)

object FileOps {
    var clip by mutableStateOf<Clip?>(null)

    private fun mimeOf(name: String) = MimeTypeMap.getSingleton().getMimeTypeFromExtension(name.substringAfterLast('.', "").lowercase()) ?: "application/octet-stream"

    /** 숨김 · 정렬 설정과 상관없이 안의 것 모두 */
    private fun children(ctx: Context, p: Place): List<FItem> {
        if (p.file != null) return p.file.listFiles()?.map { f -> FItem(f.name, f.isDirectory, if (f.isDirectory) -1 else f.length(), f.lastModified(), Uri.fromFile(f), file = f) }.orEmpty()
        val out = ArrayList<FItem>()
        val q = DocumentsContract.buildChildDocumentsUriUsingTree(p.tree, p.docId)
        ctx.contentResolver.query(q, arrayOf(DocumentsContract.Document.COLUMN_DOCUMENT_ID, DocumentsContract.Document.COLUMN_DISPLAY_NAME,
            DocumentsContract.Document.COLUMN_MIME_TYPE, DocumentsContract.Document.COLUMN_SIZE), null, null, null)?.use { c ->
            while (c.moveToNext()) {
                val id = c.getString(0); val name = c.getString(1) ?: continue
                val dir = c.getString(2) == DocumentsContract.Document.MIME_TYPE_DIR
                out += FItem(name, dir, if (dir || c.isNull(3)) -1 else c.getLong(3), 0, DocumentsContract.buildDocumentUriUsingTree(p.tree, id), docId = id)
            }
        }
        return out
    }

    private fun exists(ctx: Context, p: Place, name: String): Boolean =
        if (p.file != null) File(p.file, name).exists() else children(ctx, p).any { it.name.equals(name, true) }

    /** 같은 이름이 있으면 "이름 (2).확장자" */
    fun unique(ctx: Context, p: Place, name: String): String {
        if (!exists(ctx, p, name)) return name
        val dot = name.indexOf('.', 1).let { if (it < 0) name.length else it }
        val base = name.substring(0, dot); val ext = name.substring(dot)
        var i = 2
        while (exists(ctx, p, "$base ($i)$ext")) i++
        return "$base ($i)$ext"
    }

    fun mkdir(ctx: Context, p: Place, name: String): Place {
        if (p.file != null) {
            val d = File(p.file, name)
            if (!d.mkdirs() && !d.isDirectory) throw IOException(t("폴더를 만들 수 없음: ", "Can't create folder: ") + name)
            return Place(p.volKey, name, file = d)
        }
        val u = DocumentsContract.createDocument(ctx.contentResolver, p.uri, DocumentsContract.Document.MIME_TYPE_DIR, name)
            ?: throw IOException(t("폴더를 만들 수 없음: ", "Can't create folder: ") + name)
        return Place(p.volKey, name, tree = p.tree, docId = DocumentsContract.getDocumentId(u))
    }

    private fun copyFile(ctx: Context, it: FItem, to: Place, name: String, p: Prog) {
        p.cur = it.name
        val out = if (to.file != null) Uri.fromFile(File(to.file, name).also { f -> f.createNewFile() })
                  else DocumentsContract.createDocument(ctx.contentResolver, to.uri, mimeOf(name), name) ?: throw IOException(t("만들 수 없음: ", "Can't create: ") + name)
        try {
            (ctx.contentResolver.openInputStream(it.uri) ?: throw IOException(it.name)).use { i ->
                (ctx.contentResolver.openOutputStream(out, "w") ?: throw IOException(name)).use { o ->
                    val buf = ByteArray(1 shl 20)
                    while (true) { val n = i.read(buf); if (n < 0) break; o.write(buf, 0, n); p.add(n.toLong()) }
                }
            }
            if (to.file != null && it.file != null) File(to.file, name).setLastModified(it.file.lastModified())
        } catch (e: Throwable) { runCatching { delete(ctx, out, to.file?.let { File(it, name) }) }; throw e }
    }

    private fun copyTree(ctx: Context, from: Place, it: FItem, to: Place, name: String, p: Prog) {
        p.check()
        if (!it.dir) { copyFile(ctx, it, to, name, p); return }
        val sub = mkdir(ctx, to, name)
        val src = from.child(it)
        for (c in children(ctx, src)) copyTree(ctx, src, c, sub, c.name, p)
    }

    private fun sizeOf(ctx: Context, from: Place, it: FItem): Long =
        if (!it.dir) it.size.coerceAtLeast(0) else children(ctx, from.child(it)).sumOf { c -> sizeOf(ctx, from.child(it), c) }

    private fun delete(ctx: Context, uri: Uri, file: File?) {
        if (file != null) { if (!file.deleteRecursively()) throw IOException(t("지울 수 없음: ", "Can't delete: ") + file.name); return }
        if (!DocumentsContract.deleteDocument(ctx.contentResolver, uri)) throw IOException(t("지울 수 없음", "Can't delete"))
    }

    /** 붙여넣기: 같은 저장소의 진짜 경로끼리 이동은 이름만 바꿈(즉시), 나머지는 복사(이동이면 다 된 뒤 원본 지움) */
    fun paste(ctx: Context, to: Place) {
        val c = clip ?: return
        Work.start(ctx, if (c.move) t("옮기는 중", "Moving") else t("복사하는 중", "Copying")) { p ->
            val errors = ArrayList<String>(); var n = 0
            withContext(Dispatchers.IO) {
                p.total = c.items.sumOf { runCatching { sizeOf(ctx, c.from, it) }.getOrDefault(0) }
                for (it in c.items) {
                    p.check()
                    try {
                        if (to.file != null && it.file != null && it.file.parentFile?.canonicalPath == to.file.canonicalPath && c.move) { n++; continue }   // 같은 폴더로 옮기기
                        if (to.file != null && it.file != null && to.file.canonicalPath.startsWith(it.file.canonicalPath + File.separator)) throw IOException(t("폴더를 자기 안으로 넣을 수 없습니다", "Can't put a folder inside itself"))
                        val name = unique(ctx, to, it.name)
                        if (c.move && to.file != null && it.file != null && it.file.renameTo(File(to.file, name))) { p.add(sizeOf(ctx, c.from, it)); n++; continue }
                        if (c.move && to.file == null && it.file == null && to.tree == c.from.tree && c.from.docId != null) {
                            val moved = runCatching { DocumentsContract.moveDocument(ctx.contentResolver, it.uri, c.from.uri, to.uri) }.getOrNull()
                            if (moved != null) { p.add(sizeOf(ctx, c.from, it)); n++; continue }
                        }
                        copyTree(ctx, c.from, it, to, name, p)
                        if (c.move) delete(ctx, it.uri, it.file)
                        n++
                    } catch (e: CancelledIO) { throw e }
                    catch (e: Throwable) { errors += it.name + " — " + (e.message ?: e.javaClass.simpleName) }
                }
            }
            withContext(Dispatchers.Main) { if (c.move) clip = null; Browser.tick++; Browser.selected.clear() }
            Outcome(errors.isEmpty(), if (errors.isEmpty()) (if (c.move) t("옮기기 완료", "Moved") else t("복사 완료", "Copied")) else t("일부 항목에 문제가 있습니다", "Some items had problems"),
                t("${n}개를 '${to.title}' 에", "$n items into '${to.title}'"), errors)
        }
    }

    fun deleteAll(ctx: Context, items: List<FItem>) {
        Work.start(ctx, t("지우는 중", "Deleting")) { p ->
            val errors = ArrayList<String>()
            withContext(Dispatchers.IO) { for (it in items) { p.check(); p.cur = it.name; try { delete(ctx, it.uri, it.file) } catch (e: Throwable) { errors += it.name + " — " + (e.message ?: "") } } }
            withContext(Dispatchers.Main) { Browser.tick++; Browser.selected.clear() }
            Outcome(errors.isEmpty(), if (errors.isEmpty()) t("지웠습니다", "Deleted") else t("일부를 지우지 못했습니다", "Some items couldn't be deleted"), t("${items.size - errors.size}개", "${items.size - errors.size} items"), errors)
        }
    }

    /** 이름 바꾸기. 오류 문구 또는 null */
    fun rename(ctx: Context, at: Place, it: FItem, name: String): String? {
        val n = name.trim()
        if (n.isEmpty() || n.contains('/') || n == "." || n == "..") return t("쓸 수 없는 이름입니다", "That name can't be used")
        if (n == it.name) return null
        if (exists(ctx, at, n)) return t("같은 이름이 이미 있습니다", "That name is already taken")
        return runCatching {
            if (it.file != null) { if (!it.file.renameTo(File(it.file.parentFile, n))) throw IOException() }
            else DocumentsContract.renameDocument(ctx.contentResolver, it.uri, n) ?: throw IOException()
            Browser.tick++; null
        }.getOrElse { t("이름을 바꾸지 못했습니다", "Couldn't rename") }
    }

    fun newFolder(ctx: Context, at: Place, name: String): String? {
        val n = name.trim()
        if (n.isEmpty() || n.contains('/')) return t("쓸 수 없는 이름입니다", "That name can't be used")
        if (exists(ctx, at, n)) return t("같은 이름이 이미 있습니다", "That name is already taken")
        return runCatching { mkdir(ctx, at, n); Browser.tick++; null }.getOrElse { it.message ?: t("만들지 못했습니다", "Couldn't create") }
    }

    /** 다른 앱으로 보내기 (파일만) */
    fun share(ctx: Context, items: List<FItem>) {
        val uris = ArrayList(items.filter { !it.dir }.map { f -> f.file?.let { FileProvider.getUriForFile(ctx, ctx.packageName + ".files", it) } ?: f.uri })
        if (uris.isEmpty()) return
        val i = if (uris.size == 1) Intent(Intent.ACTION_SEND).setType(mimeOf(items.first { !it.dir }.name)).putExtra(Intent.EXTRA_STREAM, uris[0])
                else Intent(Intent.ACTION_SEND_MULTIPLE).setType("*/*").putParcelableArrayListExtra(Intent.EXTRA_STREAM, uris)
        ctx.startActivity(Intent.createChooser(i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION), null).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    /** 형식 바꾸기: 임시 폴더에 풀고 → 새 형식으로 같은 폴더에 (원본은 그대로) */
    fun convert(ctx: Context, at: Place, it: FItem, fmt: Fmt, password: String? = null) {
        Work.start(ctx, t("변환하는 중", "Converting") + " · " + it.name) { p ->
            val tmp = File(ctx.cacheDir, "zn-conv-" + System.nanoTime()).apply { mkdirs() }
            try {
                val info = list(ctx, it.uri, password, p)
                if (info.encrypted && password == null) throw NeedPassword(false)
                p.phase = t("푸는 중", "Extracting")
                val x = extract(ctx, info, password ?: info.password, FileDest(tmp), null, "", p)
                if (!x.ok) return@start Outcome(false, t("풀지 못한 항목이 있어 멈췄습니다", "Stopped: some items failed to extract"), "", x.errors)
                val base = it.name.let { n -> listOf(".tar.gz", ".tar.xz", ".tar.bz2", ".tar.zst").firstOrNull { e -> n.endsWith(e, true) }?.let { e -> n.dropLast(e.length) } ?: n.substringBeforeLast('.') }
                val outName = unique(ctx, at, base + "." + fmt.ext)
                val out = Browser.createIn(ctx, at, outName, fmt.mime)
                val picks = tmp.listFiles().orEmpty().map { f -> Pick(Uri.fromFile(f), f.name, f.isDirectory, if (f.isDirectory) -1 else f.length()) }
                p.phase = t("압축하는 중", "Compressing"); p.bytes.set(0)
                val r = compress(ctx, picks, fmt, 1, null, out, outName, p)
                withContext(Dispatchers.Main) { Browser.tick++; Browser.selected.clear() }
                Outcome(r.ok, if (r.ok) t("변환 완료", "Converted") else r.title, t("'${it.name}' → '$outName'", "'${it.name}' → '$outName'"), r.errors)
            } catch (e: NeedPassword) { pwOutcome(e) { pw -> convert(ctx, at, it, fmt, pw) } }
            catch (e: Unsupported) { failOutcome(e) }
            finally { tmp.deleteRecursively() }
        }
    }
}
