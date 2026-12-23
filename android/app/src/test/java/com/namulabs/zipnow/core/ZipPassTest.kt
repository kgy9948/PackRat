package com.namulabs.zipnow.core

import net.lingala.zip4j.io.inputstream.ZipInputStream
import net.lingala.zip4j.io.outputstream.ZipOutputStream
import net.lingala.zip4j.model.Zip4jConfig
import net.lingala.zip4j.model.ZipModel
import net.lingala.zip4j.model.ZipParameters
import net.lingala.zip4j.model.enums.EncryptionMethod
import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayOutputStream
import java.nio.charset.Charset

class ZipPassTest {
    private val body = ByteArray(5000) { (it % 251).toByte() }
    private fun fill(z: ZipOutputStream, m: EncryptionMethod) = z.use { for (n in listOf("a.txt", "나.bin")) { it.putNextEntry(ZipParameters().apply { fileNameInZip = n; isEncryptFiles = true; encryptionMethod = m }); it.write(body); it.closeEntry() } }
    /** 그 바이트를 암호로 써서 만든 ZIP */
    private fun zip(key: ByteArray, m: EncryptionMethod): ByteArray { val o = ByteArrayOutputStream(); fill(ZipOutputStream(o, ZipPass.chars(key), ZipPass.config(Charsets.UTF_8), ZipModel()), m); return o.toByteArray() }
    private fun opens(b: ByteArray, key: ByteArray) = runCatching { ZipInputStream(b.inputStream(), ZipPass.chars(key), ZipPass.config(Charsets.UTF_8)).use { z -> var n = 0; while (z.nextEntry != null) { assertArrayEquals(body, z.readBytes()); n++ }; n } }.getOrDefault(-1)

    @Test fun findsTheEncoding() {
        for (m in listOf(EncryptionMethod.AES, EncryptionMethod.ZIP_STANDARD)) for (pw in listOf("비밀번호12", "naïve é", "plain-1")) for (cs in listOf("UTF-8", "MS949", "windows-1252")) {
            val c = Charset.forName(cs); if (!c.newEncoder().canEncode(pw)) continue
            val z = zip(pw.toByteArray(c), m); val k = ZipPass.pick(pw) { z.inputStream() }
            assertEquals("$m $pw $cs", 2, opens(z, k))
        }
    }
    @Test fun wrongStaysWrong() { for (m in listOf(EncryptionMethod.AES, EncryptionMethod.ZIP_STANDARD)) { val z = zip("맞는암호".toByteArray(), m); val k = ZipPass.pick("틀린암호") { z.inputStream() }; assertArrayEquals("틀린암호".toByteArray(), k); assertEquals(-1, opens(z, k)) } }
    /** 1.8.0 은 zip4j 의 기본값(글자를 그대로 넘김)으로 만들었다 = UTF-8. 지금 만드는 것도 같다 */
    @Test fun madeWithUtf8() { val o = ByteArrayOutputStream(); fill(ZipOutputStream(o, "비밀번호".toCharArray()), EncryptionMethod.AES); assertEquals(2, opens(o.toByteArray(), "비밀번호".toByteArray(Charsets.UTF_8))) }
    @Test fun newPasswordsAreAscii() { assertEquals("aZ9!~", ZipPass.typable("a가Z 9é!~\n\"\\")); assertEquals((0x21..0x7E).filter { it != 0x22 && it != 0x5C }.map { it.toChar() }.joinToString(""), ZipPass.typable((0..0x2FF).map { it.toChar() }.joinToString(""))) }
    @Test fun order() { assertEquals(1, ZipPass.candidates("abc123!").size); assertArrayEquals("가".toByteArray(), ZipPass.candidates("가")[0]); assertArrayEquals("가".toByteArray(Charset.forName("MS949")), ZipPass.candidates("가")[1]) }
}
