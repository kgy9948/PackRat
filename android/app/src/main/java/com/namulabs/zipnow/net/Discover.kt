package com.namulabs.zipnow.net

import com.namulabs.zipnow.core.w as t
import android.os.Build
import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import java.net.SocketTimeoutException

/** 같은 네트워크의 SNCNow (PC · Android) 찾기 — UDP 7981 로 "NOWDISCOVER1" 브로드캐스트, 서버가 JSON 으로 답함 */
object Discover {
    const val PORT = 7981
    const val MAGIC = "NOWDISCOVER1"

    data class Found(
        val name: String, val host: String, val address: String, val version: String,
        val now: Int, val sftp: Int, val ftp: Int, val dav: Int, val davTls: Boolean, val os: String,
    ) {
        /** 고를 수 있는 연결 방식 (프로토콜, 포트) — 맨 앞이 추천 */
        fun options(): List<Pair<String, Int>> {
            val o = ArrayList<Pair<String, Int>>()
            if (sftp > 0) o.add("sftp" to sftp)
            if (dav > 0) o.add((if (davTls) "davs" else "dav") to dav)
            if (now > 0) o.add("now" to now)
            if (ftp > 0) o.add("ftp" to ftp)
            return o
        }
        val isAndroid get() = os.contains("android", true)
    }

    /** 응답 한 개 해석 (모르는 필드는 무시, 포트는 숫자 · 문자열 모두) */
    fun parse(json: String, address: String): Found? = try {
        val o = JSONObject(json)
        fun port(k: String) = o.opt(k).let { v -> when (v) { is Number -> v.toInt(); is String -> v.toIntOrNull() ?: 0; is Boolean -> 0; else -> 0 } }.coerceIn(0, 65535)
        val os = listOf("os", "platform", "device").firstNotNullOfOrNull { k -> o.optString(k).takeIf { it.isNotBlank() } } ?: ""
        Found(
            name = o.optString("name").ifBlank { o.optString("host").ifBlank { "?" } }, host = o.optString("host"), address = address,
            version = o.optString("ver").ifBlank { o.optString("version") }, now = port("now"), sftp = port("sftp"), ftp = port("ftp"), dav = port("dav"),
            davTls = o.optBoolean("davTls", false), os = os,
        )
    } catch (_: Exception) { null }

    fun rank(a: String): Int {
        if (a.startsWith("192.168.")) return 0
        if (a.startsWith("10.")) return 1
        val p = a.split('.')
        if (p.size == 4 && p[0] == "172" && (p[1].toIntOrNull() ?: 0) in 16..31) return 2
        if (p.size == 4 && p[0] == "100" && (p[1].toIntOrNull() ?: 0) in 64..127) return 4
        if (a.startsWith("127.")) return 5
        return 3
    }

    /** 같은 서버가 랜카드마다 답하면 하나로 (가장 그럴듯한 LAN 주소로) */
    fun merge(list: MutableList<Found>, f: Found) {
        val i = list.indexOfFirst { it.name == f.name && it.host == f.host && it.now == f.now && it.sftp == f.sftp && it.dav == f.dav }
        if (i < 0) list.add(f) else if (rank(f.address) < rank(list[i].address)) list[i] = list[i].copy(address = f.address)
    }

    private fun broadcasts(): Set<InetAddress> {
        val set = LinkedHashSet<InetAddress>()
        set.add(InetAddress.getByName("255.255.255.255"))
        try {
            for (ni in NetworkInterface.getNetworkInterfaces()) {
                if (!ni.isUp || ni.isLoopback) continue
                for (ia in ni.interfaceAddresses) if (ia.address is Inet4Address) ia.broadcast?.let { set.add(it) }
            }
        } catch (_: Exception) {}
        // 에뮬레이터: 10.0.2.2 = 개발 PC (그 PC 의 서버를 찾을 수 있게)
        if (Build.FINGERPRINT.contains("generic") || Build.HARDWARE.contains("ranchu") || Build.HARDWARE.contains("goldfish") || Build.PRODUCT.contains("sdk"))
            set.add(InetAddress.getByName("10.0.2.2"))
        return set
    }

    private fun isSelf(a: InetAddress) = try { NetworkInterface.getByInetAddress(a) != null } catch (_: Exception) { false }

    /** 막는 함수 (작업 스레드에서) */
    fun run(waitMs: Int = 1500): List<Found> {
        val res = ArrayList<Found>()
        DatagramSocket().use { u ->
            u.broadcast = true
            val msg = MAGIC.toByteArray(Charsets.US_ASCII)
            for (round in 0 until 2) {
                for (b in broadcasts()) try { u.send(DatagramPacket(msg, msg.size, b, PORT)) } catch (_: Exception) {}
                val until = System.currentTimeMillis() + waitMs / 2
                while (true) {
                    val left = (until - System.currentTimeMillis()).toInt()
                    if (left <= 0) break
                    u.soTimeout = left
                    val buf = ByteArray(4096)
                    val pk = DatagramPacket(buf, buf.size)
                    try { u.receive(pk) } catch (_: SocketTimeoutException) { break } catch (_: Exception) { break }
                    val txt = String(pk.data, 0, pk.length, Charsets.UTF_8)
                    if (txt == MAGIC || isSelf(pk.address)) continue
                    parse(txt, pk.address.hostAddress ?: continue)?.let { merge(res, it) }
                }
            }
        }
        return res.sortedBy { it.name.lowercase() }
    }
}
