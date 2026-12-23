// ZIP 암호의 글자 방식. ZIP 은 암호를 어떤 글자 방식으로 바이트로 바꿀지 정해 두지 않아서, 한글 암호는 만든 프로그램마다 바이트가 다르다.
//   Android 의 ZipNow(1.8.0 부터) · 7-Zip · 리눅스 = UTF-8,  Windows 의 ZipNow(tar.exe) · 옛 한국어 프로그램 = CP949,  서유럽 Windows = CP1252
package com.namulabs.zipnow.core

import net.lingala.zip4j.exception.ZipException
import net.lingala.zip4j.io.inputstream.ZipInputStream
import net.lingala.zip4j.model.Zip4jConfig
import java.io.InputStream
import java.nio.CharBuffer
import java.nio.charset.Charset
import java.text.Normalizer

object ZipPass {
    private const val BUF = 4096
    private const val PROBE = 8L shl 20
    private val OTHERS = listOf(listOf("x-windows-949", "windows-949", "MS949", "CP949", "EUC-KR"), listOf("windows-1252")).mapNotNull { l -> l.firstNotNullOfOrNull { runCatching { Charset.forName(it) }.getOrNull() } }

    /** 새로 만드는 암호에 쓸 수 있는 글자만 남긴다: 영어 · 숫자 · 특수문자 (0x21-0x7E 가운데 " 와 \ 는 빼고, 빈칸 없음. PC 판과 같은 규칙). 어느 프로그램에서나 같은 바이트라 어디서든 열린다. 있는 압축 파일을 열 때는 막지 않는다 */
    fun typable(s: String) = s.filter { it in '!'..'~' && it != '"' && it != '\\' }

    /** 해 볼 바이트들, 먼저 해 볼 것부터. 영문 · 숫자뿐이면 하나 */
    fun candidates(pw: String): List<ByteArray> {
        val out = ArrayList<ByteArray>()
        fun put(b: ByteArray) { if (out.none { it.contentEquals(b) }) out += b }
        val n = Normalizer.normalize(pw, Normalizer.Form.NFC)
        put(pw.toByteArray(Charsets.UTF_8)); put(n.toByteArray(Charsets.UTF_8))
        for (c in OTHERS) runCatching { val b = c.newEncoder().encode(CharBuffer.wrap(n)); put(ByteArray(b.remaining()).also { b.get(it) }) }     // 그 방식에 없는 글자면 넘어감
        return out
    }
    /** zip4j 에 바이트를 그대로 넘기는 모양 (config 의 UTF-8 을 끄면 글자 하나가 바이트 하나) */
    fun chars(b: ByteArray) = CharArray(b.size) { (b[it].toInt() and 0xFF).toChar() }
    fun config(names: Charset) = Zip4jConfig(names, BUF, false)

    /**
     * 이 압축 파일에 맞는 암호 바이트. 맞는 것이 없으면 첫째 것(UTF-8)을 돌려주어, 읽을 때 '암호가 맞지 않음' 이 한 번만 나온다.
     * 암호 걸린 항목을 셋까지 본다: 머리의 확인 값, 작은 파일이면 끝까지(CRC · HMAC)
     */
    fun pick(pw: String, open: () -> InputStream): ByteArray {
        val l = candidates(pw)
        return if (l.size == 1) l[0] else l.firstOrNull { fits(it, open) } ?: l[0]
    }
    private fun fits(key: ByteArray, open: () -> InputStream): Boolean {
        val b = ByteArray(1 shl 16)
        try {
            open().use { raw -> ZipInputStream(raw.buffered(1 shl 16), chars(key), config(Charsets.UTF_8)).use { z ->
                var seen = 0
                while (seen < 3) {
                    val h = z.nextEntry ?: break
                    if (h.isDirectory || !h.isEncrypted) continue
                    seen++
                    // 첫 읽기에서 암호를 확인한다. 큰 파일은 거기까지만
                    var n = 0L; while (true) { val k = z.read(b); if (k < 0) break; n += k; if (n > PROBE) return true }
                }
                return seen > 0
            } }
        } catch (e: ZipException) { return false }
        catch (e: java.io.IOException) { return false }     // 틀린 열쇠로 풀면 압축이 깨져 보인다
    }
}
