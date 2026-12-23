// 작은 QR 만들기 (바이트 모드 · 오류 정정 M · 버전 1~25). 팔레트 공유 코드를 화면에 보여 줄 때 씀. 외부 라이브러리 없음.
package com.namulabs.theme

object NowQr {
    private val ECC = intArrayOf(0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28)
    private val BLOCKS = intArrayOf(0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21)
    private fun raw(v: Int): Int { var r = (16 * v + 128) * v + 64; if (v >= 2) { val n = v / 7 + 2; r -= (25 * n - 10) * n - 55; if (v >= 7) r -= 36 }; return r / 8 }

    /** 글 → 정사각형 칸 (true = 검정). 너무 길면 null */
    fun make(text: String): Array<BooleanArray>? {
        val data = text.toByteArray(); val v = (1..25).firstOrNull { val cap = (raw(it) - ECC[it] * BLOCKS[it]) * 8; cap >= 4 + (if (it < 10) 8 else 16) + data.size * 8 } ?: return null
        val cap = raw(v) - ECC[v] * BLOCKS[v]; val bits = ArrayList<Boolean>(); fun put(x: Int, n: Int) { for (i in n - 1 downTo 0) bits += (x shr i and 1) == 1 }
        put(4, 4); put(data.size, if (v < 10) 8 else 16); data.forEach { put(it.toInt() and 255, 8) }; repeat(minOf(4, cap * 8 - bits.size)) { bits += false }; while (bits.size % 8 != 0) bits += false
        val cw = IntArray(cap); for (i in bits.indices) if (bits[i]) cw[i / 8] = cw[i / 8] or (128 shr (i % 8)); var pad = 0xEC; for (i in bits.size / 8 until cap) { cw[i] = pad; pad = pad xor 0xEC xor 0x11 }
        // 조각마다 오류 정정 부호를 붙이고 섞음
        val nb = BLOCKS[v]; val el = ECC[v]; val all = raw(v); val short = nb - all % nb; val sl = all / nb; val gen = gen(el); var k = 0
        val blocks = List(nb) { b -> val n = sl - el + if (b < short) 0 else 1; val d = cw.copyOfRange(k, k + n); k += n; d to rem(d, gen) }
        val out = ArrayList<Int>(all); for (i in 0..sl - el) for (b in blocks) if (i < b.first.size) out += b.first[i]; for (i in 0 until el) for (b in blocks) out += b.second[i]

        val n = v * 4 + 17; val m = Array(n) { BooleanArray(n) }; val fn = Array(n) { BooleanArray(n) }; fun set(x: Int, y: Int, on: Boolean) { m[y][x] = on; fn[y][x] = true }
        for (i in 0 until n) { set(6, i, i % 2 == 0); set(i, 6, i % 2 == 0) }
        for ((cx, cy) in listOf(3 to 3, n - 4 to 3, 3 to n - 4)) for (dy in -4..4) for (dx in -4..4) { val d = maxOf(kotlin.math.abs(dx), kotlin.math.abs(dy)); if (cx + dx in 0 until n && cy + dy in 0 until n) set(cx + dx, cy + dy, d != 2 && d != 4) }
        val al = if (v == 1) emptyList() else { val c = v / 7 + 2; val step = (v * 4 + c * 2 + 1) / (c * 2 - 2) * 2; listOf(6) + List(c - 1) { n - 7 - (c - 2 - it) * step } }
        for (a in al.indices) for (b in al.indices) if (!(a == 0 && b == 0 || a == 0 && b == al.lastIndex || a == al.lastIndex && b == 0)) for (dy in -2..2) for (dx in -2..2) set(al[a] + dx, al[b] + dy, maxOf(kotlin.math.abs(dx), kotlin.math.abs(dy)) != 1)
        fun format(mask: Int) {   // 오류 정정 M = 0
            var r = mask; repeat(10) { r = (r shl 1) xor ((r ushr 9) * 0x537) }; val f = (mask shl 10 or r) xor 0x5412; fun b(i: Int): Boolean { return (f shr i and 1) == 1 }
            for (i in 0..5) set(8, i, b(i)); set(8, 7, b(6)); set(8, 8, b(7)); set(7, 8, b(8)); for (i in 9..14) set(14 - i, 8, b(i)); for (i in 0..7) set(n - 1 - i, 8, b(i)); for (i in 8..14) set(8, n - 15 + i, b(i)); set(8, n - 8, true)
        }
        format(0); if (v >= 7) { var r = v; repeat(12) { r = (r shl 1) xor ((r ushr 11) * 0x1F25) }; val f = v shl 12 or r; for (i in 0..17) { val on = (f shr i and 1) == 1; val a = n - 11 + i % 3; val b = i / 3; set(a, b, on); set(b, a, on) } }
        var i = 0; var right = n - 1; while (right >= 1) { if (right == 6) right = 5; for (t in 0 until n) for (j in 0..1) { val x = right - j; val y = if ((right + 1) and 2 == 0) n - 1 - t else t; if (!fn[y][x] && i < out.size * 8) { m[y][x] = (out[i shr 3] shr (7 - (i and 7)) and 1) == 1; i++ } }; right -= 2 }
        fun mask(k2: Int) { for (y in 0 until n) for (x in 0 until n) if (!fn[y][x]) { val inv = when (k2) { 0 -> (x + y) % 2; 1 -> y % 2; 2 -> x % 3; 3 -> (x + y) % 3; 4 -> (x / 3 + y / 2) % 2; 5 -> x * y % 2 + x * y % 3; 6 -> (x * y % 2 + x * y % 3) % 2; else -> ((x + y) % 2 + x * y % 3) % 2 } == 0; if (inv) m[y][x] = !m[y][x] } }
        val best = (0..7).minByOrNull { mask(it); format(it); val s = score(m); mask(it); s }!!; mask(best); format(best); return m
    }
    private fun score(m: Array<BooleanArray>): Int {
        val n = m.size; var s = 0; var dark = 0; val pat = booleanArrayOf(true, false, true, true, true, false, true)
        for (t in 0..1) for (a in 0 until n) { fun g(b: Int): Boolean { return if (t == 0) m[a][b] else m[b][a] }; var run = 1; for (b in 1 until n) { if (g(b) == g(b - 1)) { run++; if (run == 5) s += 3 else if (run > 5) s++ } else run = 1 }
            for (b in 0..n - 7) if (pat.indices.all { g(b + it) == pat[it] }) { val l = (1..4).all { b - it < 0 || !g(b - it) }; val r = (7..10).all { b + it >= n || !g(b + it) }; if (l || r) s += 40 } }
        for (y in 0 until n) for (x in 0 until n) { if (m[y][x]) dark++; if (x > 0 && y > 0 && m[y][x] == m[y][x - 1] && m[y][x] == m[y - 1][x] && m[y][x] == m[y - 1][x - 1]) s += 3 }
        return s + kotlin.math.abs(dark * 20 - n * n * 10) / (n * n) * 10
    }
    private fun mul(a: Int, b: Int): Int { var z = 0; for (i in 7 downTo 0) { z = (z shl 1) xor ((z ushr 7) * 0x11D); z = z xor ((b ushr i and 1) * a) }; return z and 255 }
    private fun gen(d: Int): IntArray { val r = IntArray(d); r[d - 1] = 1; var root = 1; repeat(d) { for (j in 0 until d) { r[j] = mul(r[j], root); if (j + 1 < d) r[j] = r[j] xor r[j + 1] }; root = mul(root, 2) }; return r }
    private fun rem(data: IntArray, g: IntArray): IntArray { val r = IntArray(g.size); for (b in data) { val f = b xor r[0]; for (i in 0 until r.size - 1) r[i] = r[i + 1]; r[r.size - 1] = 0; for (i in r.indices) r[i] = r[i] xor mul(g[i], f) }; return r }
}
