package com.namulabs.zipnow.core

import org.json.JSONObject
import java.io.IOException
import java.util.concurrent.atomic.AtomicInteger

/**
 * ZipNow 휴지통: 저장소마다 맨 위의 .zipnow-trash 폴더. 같은 저장소 안의 이름 바꾸기라 바로 끝나고, 도중에 꺼져도 파일이 사라지지 않는다.
 *   .zipnow-trash/<번호>/info.json   어디에 있던 것인지 (먼저 쓴다)
 *   .zipnow-trash/<번호>/<원래 이름>  내용
 */
class Trash(val root: VPath) {
    class Item(val id: String, val name: String, val from: String, val time: Long, val size: Long, val files: Int, val dir: Boolean, val why: String, val data: VPath, val known: Boolean)

    private fun ensureRoot() {
        if (!root.exists()) root.fs.mkdir(root.path)
        val nm = root / ".nomedia"
        if (!nm.exists()) runCatching { root.fs.write(nm.path).close() }
    }

    /** 넣을 자리를 만들고 어디서 왔는지 적는다 → 내용이 들어갈 경로. 그다음 옮기기는 부르는 쪽이 */
    fun slot(src: VPath, e: Ent, size: Long, files: Int, why: String): VPath {
        ensureRoot()
        var id: String
        do { id = System.currentTimeMillis().toString(36) + "-" + SEQ.incrementAndGet().toString(36) } while ((root / id).exists())
        val dir = root / id
        root.fs.mkdir(dir.path)
        val o = JSONObject().put("from", src.path).put("name", src.name).put("time", System.currentTimeMillis()).put("size", size).put("files", files).put("dir", e.dir).put("why", why)
        val out = root.fs.write((dir / INFO).path)
        out.use { it.write(o.toString().toByteArray()) }
        // 이름이 하필 info.json 이면 겹치지 않게
        return dir / (if (src.name.equals(INFO, true)) "_$INFO" else src.name)
    }
    /** 옮기지 못했을 때 빈 자리를 치운다 */
    fun drop(slot: VPath) { val d = slot.parent ?: return; if (!slot.exists()) { runCatching { root.fs.delete((d / INFO).path) }; runCatching { root.fs.delete(d.path) } } }

    fun list(): List<Item> {
        if (!root.exists()) return emptyList()
        val out = ArrayList<Item>()
        for (d in root.fs.list(root.path)) {
            if (!d.dir) continue
            val dir = root / d.name
            val kids = runCatching { root.fs.list(dir.path) }.getOrNull() ?: continue
            val data = kids.firstOrNull { it.name != INFO }
            val info = if (kids.any { it.name == INFO }) runCatching { JSONObject(root.fs.read((dir / INFO).path).use { it.readBytes() }.toString(Charsets.UTF_8)) }.getOrNull() else null
            if (data == null) {   // 내용 없이 자리만 남은 것 (옮기기 전에 꺼짐): 오래됐으면 치움
                if (System.currentTimeMillis() - d.time > 3600_000) { if (kids.isNotEmpty()) runCatching { root.fs.delete((dir / INFO).path) }; runCatching { root.fs.delete(dir.path) } }
                continue
            }
            out += Item(d.name, info?.optString("name")?.ifEmpty { null } ?: data.name, info?.optString("from") ?: "", info?.optLong("time") ?: d.time,
                info?.optLong("size") ?: data.size.coerceAtLeast(0), info?.optInt("files") ?: 1, data.dir, info?.optString("why") ?: "", dir / data.name, info != null)
        }
        return out.sortedByDescending { it.time }
    }

    /** 원래 자리로. 그 자리에 같은 이름이 있으면 "이름 (2)". 어디 있던 것인지 모르면 fallback 폴더로 */
    fun restore(it: Item, fallback: VPath): VPath {
        val want = if (it.known && it.from.isNotEmpty()) VPath(root.fs, it.from) else fallback / it.name
        val parent = want.parent ?: throw IOException(it.from)
        mkdirs(parent)
        val dst = Paths2.uniqueIn(parent, want.name).let { n -> parent / n }
        if (!root.fs.move(it.data.path, dst.path)) throw IOException(w("원래 자리로 옮기지 못했습니다: ", "Couldn't move back: ") + it.name)
        val dir = root / it.id
        runCatching { root.fs.delete((dir / INFO).path) }; runCatching { root.fs.delete(dir.path) }
        return dst
    }

    /** 완전히 지우기 */
    fun purge(it: Item, ctl: Ctl = Ctl()) {
        deleteTree(it.data, ctl)
        val dir = root / it.id
        runCatching { root.fs.delete((dir / INFO).path) }
        root.fs.delete(dir.path)
    }
    /** days 일보다 오래된 것 비우기 → (개수, 크기) */
    fun purgeOlder(days: Int, now: Long = System.currentTimeMillis()): Pair<Int, Long> {
        var n = 0; var b = 0L
        for (i in list()) if (i.time in 1 until now - days * 86400_000L) runCatching { purge(i); n++; b += i.size }
        return n to b
    }

    companion object {
        const val INFO = "info.json"
        private val SEQ = AtomicInteger((System.nanoTime() and 0xFFFF).toInt())
        fun mkdirs(p: VPath) {
            val e = p.stat()
            if (e != null) { if (!e.dir && !e.link) throw Exists(p.path); return }
            p.parent?.let { mkdirs(it) }
            p.fs.mkdir(p.path)
        }
        /** 링크는 따라가지 않고 링크만 지운다 */
        fun deleteTree(p: VPath, ctl: Ctl, onFile: (Ent) -> Unit = {}) {
            ctl.check()
            val e = p.stat() ?: return
            if (e.dir && !e.link) for (c in p.fs.list(p.path)) deleteTree(p / c.name, ctl, onFile)
            p.fs.delete(p.path)
            onFile(e)
        }
    }
}
