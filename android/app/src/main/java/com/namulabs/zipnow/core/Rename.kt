package com.namulabs.zipnow.core

import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.regex.PatternSyntaxException

/**
 * 여러 개 이름 바꾸기 (Total Commander 처럼): 틀 + 찾아 바꾸기 + 대소문자.
 *   [N] 이름 [N2-5] 이름의 2~5번째 글자 [E] 확장자 [C] 번호 [P] 폴더 이름 [YMD] 날짜 [hms] 시각 [Y] [M] [D] [h] [m] [s]
 */
class RenameRule(val name: String = "[N]", val ext: String = "[E]", val find: String = "", val replace: String = "", val regex: Boolean = false, val matchCase: Boolean = false,
                 val case: Case = Case.KEEP, val start: Int = 1, val step: Int = 1, val digits: Int = 1) {
    enum class Case { KEEP, LOWER, UPPER, TITLE }
}
class RenameRow(val old: String, val new: String, val error: String?) { val changed get() = new != old }

object MultiRename {
    private val TAG = Regex("""\[(N(\d+)?(-(\d+)?)?|E|C|P|YMD|hms|Y|M|D|h|m|s)]""")

    fun badRegex(r: RenameRule): String? = if (!r.regex || r.find.isEmpty()) null else try { Regex(r.find); null } catch (e: PatternSyntaxException) { e.description ?: "regex" }

    /** taken: 바꿀 것들 말고 그 폴더에 이미 있는 이름들 (소문자) */
    fun preview(items: List<Ent>, rule: RenameRule, parent: String, taken: Set<String>): List<RenameRow> {
        val rx = if (rule.find.isEmpty()) null else try {
            val o = if (rule.matchCase) emptySet() else setOf(RegexOption.IGNORE_CASE)
            if (rule.regex) Regex(rule.find, o) else Regex(Regex.escape(rule.find), o)
        } catch (e: PatternSyntaxException) { null }
        val names = items.mapIndexed { i, e ->
            val (b, x0) = if (e.dir) e.name to "" else Paths2.split(e.name)
            val x = x0.removePrefix(".")
            fun fill(t: String) = TAG.replace(t) { m ->
                val d = Date(e.time)
                fun f(p: String) = SimpleDateFormat(p, Locale.US).format(d)
                when (val k = m.groupValues[1]) {
                    "E" -> x; "P" -> parent; "YMD" -> f("yyyyMMdd"); "hms" -> f("HHmmss"); "Y" -> f("yyyy"); "M" -> f("MM"); "D" -> f("dd"); "h" -> f("HH"); "m" -> f("mm"); "s" -> f("ss")
                    "C" -> (rule.start + i.toLong() * rule.step).toString().let { s -> if (s.startsWith("-")) "-" + s.drop(1).padStart(rule.digits, '0') else s.padStart(rule.digits, '0') }
                    "N" -> b
                    else -> { val from = m.groupValues[2].toIntOrNull() ?: 1; val to = if ('-' !in k) from else m.groupValues[4].toIntOrNull() ?: b.length
                        if (from < 1 || from > b.length || to < from) "" else b.substring(from - 1, minOf(to, b.length)) }
                }
            }
            var n = fill(rule.name)
            if (rx != null) n = try { if (rule.regex) rx.replace(n, rule.replace) else rx.replace(n) { rule.replace } } catch (e: RuntimeException) { n }
            n = when (rule.case) { RenameRule.Case.KEEP -> n; RenameRule.Case.LOWER -> n.lowercase(); RenameRule.Case.UPPER -> n.uppercase()
                RenameRule.Case.TITLE -> Regex("""\p{L}+""").replace(n.lowercase()) { it.value.replaceFirstChar { c -> c.uppercaseChar() } } }
            val ne = if (e.dir) "" else fill(rule.ext)
            (n.trimEnd() + if (ne.isEmpty()) "" else ".$ne")
        }
        val count = names.groupingBy { it.lowercase() }.eachCount()
        return items.mapIndexed { i, e ->
            val n = names[i]
            RenameRow(e.name, n, if (n == e.name) null else Paths2.badName(n) ?: when {
                (count[n.lowercase()] ?: 0) > 1 -> w("같은 이름이 둘 이상 생깁니다", "Two items would get this name")
                n.lowercase() in taken -> w("이미 있는 이름입니다", "Already taken")
                else -> null
            })
        }
    }

    /** 서로 자리를 바꾸는 이름(a→b, b→a)도 되도록 순서를 정한다. 돌아가는 것은 임시 이름을 거친다 */
    fun order(pairs: List<Pair<String, String>>): List<Pair<String, String>> {
        val left = pairs.filter { it.first != it.second }.toMutableList()
        val out = ArrayList<Pair<String, String>>()
        val now = left.map { it.first.lowercase() }.toMutableSet()
        var tmp = 0
        while (left.isNotEmpty()) {
            val i = left.indexOfFirst { (a, b) -> b.lowercase() == a.lowercase() || b.lowercase() !in now }
            if (i >= 0) { val (a, b) = left.removeAt(i); out += a to b; now -= a.lowercase(); }
            else { val (a, b) = left.removeAt(0); val t = ".zn-tmp-${tmp++}-$a"; out += a to t; now -= a.lowercase(); left += t to b; now += t.lowercase() }
        }
        return out
    }

    /** 실제로 바꾸기. 도중에 실패하면 바꾼 것을 되돌린다. 돌려줌 = 되돌리기용 (새 이름, 옛 이름) */
    fun apply(dir: VPath, pairs: List<Pair<String, String>>): List<Pair<String, String>> {
        val did = ArrayList<Pair<String, String>>()
        try {
            for ((a, b) in order(pairs)) { if (!dir.fs.move((dir / a).path, (dir / b).path)) throw java.io.IOException(w("이름을 바꾸지 못했습니다: ", "Couldn't rename: ") + a); did += a to b }
        } catch (e: Exception) { for ((a, b) in did.asReversed()) runCatching { dir.fs.move((dir / b).path, (dir / a).path) }; throw e }
        return pairs.filter { it.first != it.second }.map { it.second to it.first }
    }
}
