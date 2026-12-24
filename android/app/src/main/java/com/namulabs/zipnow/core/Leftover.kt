// 앱이 갑자기 꺼지면 남는 임시 파일(.zn-part-…): 만들기 전에 이름을 적어 두고, 다음에 켤 때 지운다
package com.namulabs.zipnow.core

import java.io.File

object Leftover {
    private var f: File? = null
    private var old = emptyList<String>(); private val now = LinkedHashSet<String>()

    @Synchronized fun init(file: File) { f = file; now.clear(); old = runCatching { file.readLines().filter { it.isNotEmpty() } }.getOrDefault(emptyList()) }
    private fun save() { val x = f ?: return; runCatching { if (old.isEmpty() && now.isEmpty()) x.delete() else x.writeText((old + now).joinToString("\n")) } }
    /** 임시 파일을 만들기 직전에. 서버 · 클라우드는 켤 때 연결하지 않으려고 적지 않는다 */
    @Synchronized fun begin(p: VPath) { if (!p.fs.remote && p.name.startsWith(Guard.PART) && now.add(p.key)) save() }
    @Synchronized fun end(p: VPath) { if (now.remove(p.key)) save() }
    /** 켤 때 한 번: 지난번에 적어 둔 것 가운데 남아 있는 것을 지운다 */
    fun sweep(find: (String) -> VPath?) {
        for (k in synchronized(this) { old }) runCatching { find(k)?.let { p -> if (!p.fs.remote && p.name.startsWith(Guard.PART) && p.stat()?.dir == false) p.fs.delete(p.path) } }
        synchronized(this) { old = emptyList(); save() }
    }
}
