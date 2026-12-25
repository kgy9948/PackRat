// 파일 시스템 하나로 보기: 내부 저장소 · SD · USB(SAF) · 압축 파일 안 · 셸(Shizuku/루트)을 같은 방법으로 다룬다.
// 이 폴더(core)는 Android 를 쓰지 않아 PC 에서 단위 시험을 돌릴 수 있다.
package com.namulabs.zipnow.core

import java.io.File
import java.io.FileInputStream
import java.io.FileNotFoundException
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.nio.channels.SeekableByteChannel
import java.nio.file.AtomicMoveNotSupportedException
import java.nio.file.Files
import java.nio.file.LinkOption
import java.nio.file.NoSuchFileException
import java.nio.file.Paths
import java.nio.file.StandardCopyOption
import java.nio.file.StandardOpenOption
import java.nio.file.attribute.BasicFileAttributes
import java.nio.file.attribute.FileTime
import java.util.concurrent.Callable
import java.util.concurrent.Executors
import java.util.concurrent.Future

/** 글: 앱이 언어를 정해 준다 (시험에서는 한국어) */
object Say { @Volatile var ko: () -> Boolean = { true } }
fun w(ko: String, en: String) = if (Say.ko()) ko else one(en)
private val ONE = Regex("""(?<![\d.,])1 (file|folder|archive|item|part|job|set|app|difference|link|place|photo|name|problem)s\b""")
/** 영어에서 하나일 때 "1 files" 가 아니라 "1 file" */
fun one(en: String) = if ("1 " in en) ONE.replace(en, "1 $1") else en

/** 사용자가 멈춤 (라이브러리 안에서도 흘러나가도록 IOException) */
class Cancelled : IOException("cancelled")
/** 더 해 봐야 소용없는 문제 (공간 부족 · 저장소가 빠짐): 작업 전체를 멈춘다 */
class Fatal(msg: String, cause: Throwable? = null) : IOException(msg, cause)
/** 연결이 끊김: 잠시 뒤 다시 하면 될 수 있는 문제 (서버 · 클라우드) */
class Lost(msg: String, cause: Throwable? = null) : IOException(msg, cause)
class Exists(val path: String) : IOException(w("같은 이름이 이미 있습니다: ", "Already exists: ") + path.substringAfterLast('/'))

/** 파일 · 폴더 하나. link = 심볼릭 링크 (따라가지 않는다). size -1 = 모름 */
class Ent(val name: String, val dir: Boolean, val size: Long, val time: Long, val link: Boolean = false) {
    val hidden get() = name.startsWith(".")
}

class Space(val free: Long, val total: Long)

/** 경로는 늘 "/" 로 시작하고 "/" 로 끝나지 않는다 (맨 위만 "/") */
interface Fs {
    /** 저장했다가 다시 찾을 수 있는 이름 ("file", "saf:…", "arc:…", "sh:…") */
    val key: String
    val writable: Boolean get() = true
    fun list(path: String): List<Ent>
    /** 큰 폴더: 읽히는 대로 조금씩 넘겨준다 */
    fun each(path: String, sink: (List<Ent>) -> Unit) = sink(list(path))
    /** 없으면 null. 링크는 링크 자체를 본다 */
    fun stat(path: String): Ent?
    fun read(path: String): InputStream
    /** 새로 만들거나 비우고 쓰기 */
    fun write(path: String): OutputStream
    /** 쓴 내용을 저장 장치까지 내려보낸다 (원본을 지우기 전에) */
    fun sync(out: OutputStream) {}
    fun mkdir(path: String)
    /** 파일 · 빈 폴더 · 링크 하나. 안에 든 것이 있으면 실패해야 한다 */
    fun delete(path: String)
    /** 같은 저장소 안에서 자리 · 이름 바꾸기. false = 이 방법으로는 안 됨 (복사해야 함). 있는 것 위에는 replace 일 때만 */
    fun move(from: String, to: String, replace: Boolean = false): Boolean
    fun setTime(path: String, time: Long) {}
    fun space(path: String): Space? = null
    /** 앞뒤로 오가며 읽기 (안 되면 null) */
    fun seek(path: String): SeekableByteChannel? = null

    /* 네트워크 너머 (서버 · 클라우드) 를 위한 것. 기기 안의 저장소는 기본값 그대로 */
    val remote: Boolean get() = false
    /** 다 올라간 뒤에야 나타나는 곳 (클라우드): 임시 이름을 거치지 않고 바로 쓴다 */
    val atomic: Boolean get() = false
    /** from 바이트부터 읽기 */
    fun read(path: String, from: Long): InputStream = read(path).also { i -> var n = from; while (n > 0) { val k = i.skip(n); if (k <= 0) { i.close(); throw IOException("skip") }; n -= k } }
    /** 크기 · 시각을 미리 알 때 (-1 · 0 = 모름). 적힌 크기만큼 오지 않으면 실패해야 한다 */
    fun write(path: String, size: Long, time: Long): OutputStream = write(path)
    /** 쓰다 만 파일의 at 부터 이어 쓰기. 할 수 없으면 null */
    fun append(path: String, at: Long, size: Long, time: Long): OutputStream? = null
    /** 이 저장소가 직접 옮길 수 있으면 (클라우드 엔진 · 서버 안 복사) 하고 true. 진행은 ctl 에 */
    fun direct(src: VPath, dst: VPath, e: Ent, ctl: Ctl): Boolean = false
    /** 폴더를 안의 것까지 한 번에 지울 수 있으면 하고 true (클라우드는 폴더째 그쪽 휴지통으로 간다) */
    fun purge(path: String): Boolean = false
}

/** 한 번에 앞에서부터 읽어야 빠른 것 (압축 파일) */
interface Bulk {
    fun readAll(want: (String) -> Boolean, sink: (path: String, pump: (OutputStream) -> Unit) -> Unit, ctl: Ctl)
}
/** 넣기 · 지우기 · 이름 바꾸기를 한 번에 하는 것 (압축 파일). 새 파일을 다 만든 뒤에만 원래 것과 바꾼다 */
interface Packed {
    /** verify = 새 압축 파일을 처음부터 끝까지 다시 읽어 본 뒤에만 바꾼다 (원본을 지울 이동에서) */
    fun edit(add: List<Add>, remove: Set<String>, rename: Map<String, String>, ctl: Ctl, verify: Boolean = false)
    /** 이 경로들을 꺼낸 뒤 지우면 꺼내지 못한 내용까지 사라지는지 (같은 이름이 둘 · 링크) → 옮기기여도 압축 파일 안의 것은 남긴다 */
    fun hides(paths: Set<String>): Boolean = false
    class Add(val src: VPath?, val path: String, val dir: Boolean, val size: Long, val time: Long)
}

/** 위치 하나 = 저장소 + 경로 */
class VPath(val fs: Fs, path: String) {
    val path = Paths2.norm(path)
    val name get() = path.substringAfterLast('/')
    val isRoot get() = path == "/"
    val parent: VPath? get() = if (isRoot) null else VPath(fs, path.substringBeforeLast('/').ifEmpty { "/" })
    operator fun div(name: String) = VPath(fs, if (isRoot) "/$name" else "$path/$name")
    val key get() = fs.key + "|" + path
    fun stat() = fs.stat(path)
    fun exists() = stat() != null
    /** 자기 자신이거나 그 안. 대소문자를 가리지 않는 저장소(내부 저장소 · SD)가 많아 늘 가리지 않고 본다 */
    fun isIn(o: VPath) = fs.key == o.fs.key && Paths2.isIn(path, o.path)
    fun same(o: VPath) = fs.key == o.fs.key && path.equals(o.path, true)
    override fun equals(other: Any?) = other is VPath && other.key == key
    override fun hashCode() = key.hashCode()
    override fun toString() = key
}

object Paths2 {
    fun norm(p: String): String {
        val s = p.split('/').filter { it.isNotEmpty() && it != "." }
        require(".." !in s) { "..: $p" }
        return "/" + s.joinToString("/")
    }
    fun isIn(p: String, dir: String) = dir == "/" || p.equals(dir, true) || (p.length > dir.length && p[dir.length] == '/' && p.startsWith(dir, true))
    fun join(dir: String, name: String) = if (dir == "/") "/$name" else "$dir/$name"

    private val DOUBLE = listOf(".tar.gz", ".tar.xz", ".tar.bz2", ".tar.zst")
    /** 이름 / 확장자(점 포함) 나누기 */
    fun split(name: String): Pair<String, String> {
        val l = name.lowercase()
        DOUBLE.firstOrNull { l.endsWith(it) && name.length > it.length }?.let { return name.dropLast(it.length) to name.takeLast(it.length) }
        val dot = name.lastIndexOf('.')
        return if (dot <= 0) name to "" else name.substring(0, dot) to name.substring(dot)
    }
    /** 같은 이름이 있으면 "이름 (2).확장자" */
    fun unique(name: String, taken: (String) -> Boolean): String {
        if (!taken(name)) return name
        val (b, e) = split(name)
        var i = 2
        while (taken("$b ($i)$e")) i++
        return "$b ($i)$e"
    }
    fun uniqueIn(dir: VPath, name: String) = unique(name) { (dir / it).exists() }

    private const val BAD = "\\/:*?\"<>|"
    /** 폰 저장소(FAT · exFAT 호환)에서 쓸 수 없는 이름이면 이유 */
    fun badName(n: String): String? = when {
        n.isBlank() || n == "." || n == ".." -> w("이름이 비어 있습니다", "The name is empty")
        n.any { it in BAD || it < ' ' } -> w("쓸 수 없는 글자가 있습니다: ", "Characters not allowed: ") + n.filter { it in BAD || it < ' ' }.toSet().joinToString(" ") { if (it < ' ') "⏎" else it.toString() }
        n.toByteArray().size > 255 -> w("이름이 너무 깁니다", "The name is too long")
        else -> null
    }
    fun ext(name: String) = name.substringAfterLast('.', "").lowercase()
}

/** 진짜 경로 (모든 파일 접근) */
object LocalFs : Fs {
    override val key = "file"
    private val pool = Executors.newFixedThreadPool(4) { r -> Thread(r, "stat").apply { isDaemon = true } }

    private fun ent(p: java.nio.file.Path, name: String): Ent? = try {
        val a = Files.readAttributes(p, BasicFileAttributes::class.java, LinkOption.NOFOLLOW_LINKS)
        Ent(name, a.isDirectory, if (a.isDirectory) -1 else a.size(), a.lastModifiedTime().toMillis(), a.isSymbolicLink)
    } catch (e: NoSuchFileException) { null }

    override fun stat(path: String): Ent? = try { ent(Paths.get(path), path.substringAfterLast('/')) } catch (e: java.nio.file.InvalidPathException) { null }
        catch (e: IOException) { File(path).takeIf { it.exists() }?.let { Ent(it.name, it.isDirectory, if (it.isDirectory) -1 else it.length(), it.lastModified()) } }

    override fun list(path: String): List<Ent> { val out = ArrayList<Ent>(); each(path) { out += it }; return out }

    override fun each(path: String, sink: (List<Ent>) -> Unit) {
        val names = File(path).list() ?: throw IOException(w("폴더를 읽을 수 없습니다: ", "Can't read folder: ") + path)
        fun chunk(from: Int, to: Int): List<Ent> { val l = ArrayList<Ent>(to - from); for (i in from until to) runCatching { stat(Paths2.join(path, names[i])) }.getOrNull()?.let { l += it }; return l }
        if (names.size <= 600) { sink(chunk(0, names.size)); return }
        val jobs = ArrayList<Future<List<Ent>>>()
        for (i in names.indices step 400) jobs += pool.submit(Callable { chunk(i, minOf(i + 400, names.size)) })
        try { jobs.forEach { sink(it.get()) } } finally { jobs.forEach { it.cancel(false) } }
    }

    override fun read(path: String): InputStream = FileInputStream(path)
    override fun write(path: String): OutputStream = FileOutputStream(path)
    override fun append(path: String, at: Long, size: Long, time: Long): OutputStream? = if (File(path).length() == at) FileOutputStream(path, true) else null
    override fun sync(out: OutputStream) { out.flush(); (out as? FileOutputStream)?.fd?.sync() }
    override fun mkdir(path: String) {
        val f = File(path)
        if (!f.mkdir() && !f.isDirectory) throw IOException(w("폴더를 만들 수 없습니다: ", "Can't create folder: ") + f.name)
    }
    override fun delete(path: String) {
        try { Files.deleteIfExists(Paths.get(path)) }
        catch (e: java.nio.file.DirectoryNotEmptyException) { throw IOException(w("폴더가 비어 있지 않습니다: ", "Folder isn't empty: ") + path.substringAfterLast('/')) }
        catch (e: java.nio.file.AccessDeniedException) { throw IOException(w("지울 권한이 없습니다: ", "No permission to delete: ") + path.substringAfterLast('/')) }
    }
    override fun move(from: String, to: String, replace: Boolean): Boolean {
        val a = Paths.get(from); val b = Paths.get(to)
        if (from != to && from.equals(to, true)) {      // 대소문자만 바꾸기: 대소문자를 가리지 않는 저장소에서는 두 번에 나눠서
            val same = runCatching { Files.isSameFile(a, b) }.getOrDefault(false)
            if (!same && stat(to) != null && !replace) throw Exists(to)
            if (same) {
                val mid = Paths.get(from + ".zn-case")
                Files.move(a, mid, StandardCopyOption.ATOMIC_MOVE)
                try { Files.move(mid, b, StandardCopyOption.ATOMIC_MOVE) } catch (e: IOException) { Files.move(mid, a, StandardCopyOption.ATOMIC_MOVE); throw e }
                return true
            }
        }
        val old = stat(to)
        if (old != null && !replace) throw Exists(to)
        if (old != null && old.dir) throw Exists(to)     // 폴더를 통째로 갈아 끼우지 않는다
        return try { Files.move(a, b, StandardCopyOption.ATOMIC_MOVE); true }
        catch (e: AtomicMoveNotSupportedException) { false }
        catch (e: NoSuchFileException) { throw FileNotFoundException(from) }
        catch (e: java.nio.file.AccessDeniedException) { false }
        catch (e: java.nio.file.FileSystemException) { if (stat(from) != null && stat(to) == null) false else throw e }
    }
    override fun setTime(path: String, time: Long) { if (time > 0) runCatching { Files.setLastModifiedTime(Paths.get(path), FileTime.fromMillis(time)) } }
    override fun space(path: String): Space? { val f = File(path); val t = f.totalSpace; return if (t <= 0) null else Space(f.usableSpace, t) }
    override fun seek(path: String): SeekableByteChannel? = Files.newByteChannel(Paths.get(path), StandardOpenOption.READ)
}
