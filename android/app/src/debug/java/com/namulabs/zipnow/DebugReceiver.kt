package com.namulabs.zipnow

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import com.namulabs.zipnow.core.*
import java.io.File
import kotlin.concurrent.thread

/** 시험용: am broadcast -n com.namulabs.zipnow.test/com.namulabs.zipnow.DebugReceiver --es do open --es a /sdcard/… */
class DebugReceiver : BroadcastReceiver() {
    private fun at(s: String?) = VPath(LocalFs, (s ?: "/").replace("/sdcard", "/storage/emulated/0"))
    override fun onReceive(ctx: Context, i: Intent) {
        val a = i.getStringExtra("a"); val b = i.getStringExtra("b"); val say = { s: String -> android.util.Log.i("ZNTEST", s); Unit }
        when (i.getStringExtra("do")) {
            "home" -> { Cmd.dlg = null; Clean.cat = null; Ui.home() }
            "setup" -> Setup.start(); "step" -> Setup.step = a!!.toInt()
            "scr" -> { Ui.home(); if (a == "FILES") Cmd.ensure(); Ui.go(Scr.valueOf(a!!)) }
            "open" -> Cmd.open(at(a), pane = b?.toInt() ?: 0)
            // 서버 · 클라우드: a = JSON (site 는 Site.toJson 모양, 비밀번호는 "pw")
            "site" -> { val o = org.json.JSONObject(a!!); com.namulabs.zipnow.net.Sites.save(com.namulabs.zipnow.net.Site.fromJson(o).copy(passEnc = com.namulabs.zipnow.net.Crypto.encrypt(o.optString("pw")))); com.namulabs.zipnow.net.Net.roots() }
            "cloud" -> thread { runCatching { val o = org.json.JSONObject(a!!); com.namulabs.zipnow.net.Cloud.create(b!!, o.optString("name"), o.keys().asSequence().filter { it != "name" }.associateWith { o.getString(it) }, false, null) { f, e -> say("ask ${f.name} $e"); f.def } }.fold({ say("cloud ok " + it.id) }, { say("cloud fail $it") }) }
            "net" -> { val l = com.namulabs.zipnow.net.NetUi.places(); val n = l.firstOrNull { it.title == a }; if (n != null) { Cmd.active = b?.toInt() ?: 0; com.namulabs.zipnow.net.NetUi.open(n.key) } else say("places " + l.joinToString { it.title }) }
            "sheet" -> com.namulabs.zipnow.net.NetUi.sheet = when (a) { "add" -> com.namulabs.zipnow.net.NetUi.S.Add; "more" -> com.namulabs.zipnow.net.NetUi.S.More; "server" -> com.namulabs.zipnow.net.NetUi.S.Server(com.namulabs.zipnow.net.Site(proto = b!!), true); "cloud" -> com.namulabs.zipnow.net.NetUi.S.CloudForm(b!!, null); "manage" -> com.namulabs.zipnow.net.NetUi.places().firstOrNull { it.title == b }?.let { com.namulabs.zipnow.net.NetUi.S.Manage(it.key) }; else -> null }
            "trust" -> com.namulabs.zipnow.net.Trust.pending?.answer(a == "1")
            "into" -> Cmd.transfer(Cmd.pane.chosen().map { Cmd.pane.path(it) }, Cmd.other.at!!, b == "move", Policy.OVERWRITE, false)
            "active" -> Cmd.active = a!!.toInt()
            "sel" -> { val p = Cmd.pane; val m = NameMatch(a!!); p.sel = p.rows.orEmpty().filter { m.ok(it.ent.name) }.mapTo(HashSet()) { it.key }; say("sel ${p.sel.size}") }
            "act" -> when (a) { "copy" -> Do.copy(false); "move" -> Do.copy(true); "delete" -> Do.delete(); "multi" -> Do.multi(); "props" -> Do.props(); "places" -> Cmd.dlg = Dlg.Places; "queue" -> Cmd.dlg = Dlg.Queue; "sync" -> SyncState.start(Cmd.panes[0].at!!, Cmd.panes[1].at!!); "select" -> Cmd.dlg = Dlg.Select(true); "sums" -> Cmd.dlg = Dlg.Sums(Do.paths()[0]); "drop" -> Cmd.dlg = Dlg.Drop(Do.paths(), Cmd.other.at!!) }
            "search" -> { Search.start(at(a)); Search.name = b ?: ""; Search.go() }
            "view" -> View.open(ctx, at(a), edit = b == "edit"); "hex" -> View.mode = View.Mode.HEX
            "arc" -> Cmd.enterArchive(ctx, Cmd.pane, at(a), b)
            "job" -> { val k = JobKind.valueOf(i.getStringExtra("k")!!); val s = at(a); Queue.add(k, listOf(JobItem(s, b?.let { at(it) / s.name })), "test ${s.name}", Policy.valueOf(i.getStringExtra("p") ?: "ASK"), i.getBooleanExtra("v", false)) { r -> say("job ${k} files=${r.files} skipped=${r.skipped} err=${r.errors}") } }
            "addzip" -> { val t = Cmd.pane.at!!; val x = at(a); Queue.add(JobKind.MOVE, listOf(JobItem(x, t / x.name)), "addzip", Policy.OVERWRITE) { r -> say("addzip files=${r.files} err=${r.errors}") } }
            "file" -> openArchive(ctx, android.net.Uri.fromFile(File(at(a).path)), b)
            "stash" -> { val f = File(at(a).path); StashUi.split = StashUi.Job(android.net.Uri.fromFile(f), f.name, f.length(), at(a).parent) }
            "guess" -> startGuess(ctx, listOf(pickOf(ctx, android.net.Uri.fromFile(File(at(a).path)), File(at(a).path).isDirectory)), Presets.of(Preset.AUTO))
            "pack" -> { Ui.newCompress(listOf(pickOf(ctx, android.net.Uri.fromFile(File(at(a).path)), File(at(a).path).isDirectory)), at(a).parent) }
            "check" -> Checks.startPaths(ctx, a!!.split("|").map { at(it) })
            "bench" -> { BenchUi.open = true; if (a == "demo") BenchUi.demo() }
            "resume" -> Queue.jobs.filter { it.st == QJob.St.BROKEN }.forEach { Queue.resume(it) }
            "jobs" -> say("jobs " + Queue.jobs.joinToString { "${it.spec.kind}:${it.st}:${it.result?.files}:${it.result?.errors}" })
            "scan" -> { Ui.home(); Ui.go(Scr.CLEAN); val t0 = System.currentTimeMillis(); Clean.scan(at(a)); thread { while (Clean.scanning) Thread.sleep(50); say("scan ${Clean.tree?.count} files ${System.currentTimeMillis() - t0} ms err=${Clean.error}") } }
            "cat" -> { Clean.cat = a?.let { Cat.valueOf(it) }; if (a == "DUPES") Clean.findDupes(); if (a == "SIMILAR") Clean.findSimilar() }
            "clean" -> { val l = Clean.junk!!.filter { it.auto }.flatMap { it.items }; Clean.remove("junk", l) }
            "lab" -> Labs.set(a!!, b != "0")
            "theme" -> com.namulabs.theme.NowThemes.choose(a!!); "lang" -> Prefs.saveLang(a!!); "layout" -> { Cmd.layout = a!!; Cmd.save() }
            "setupdone" -> { Prefs.markSetupDone(); NowBoot.setWanted(ctx, false) }
            "many" -> thread { val d = File(at(a).path); val n = b!!.toInt(); val t0 = System.currentTimeMillis(); for (k in 0 until n) { val s = File(d, "d${k / 500}"); if (k % 500 == 0) s.mkdirs(); File(s, "file $k.txt").writeText("file number $k") }; say("many $n ${System.currentTimeMillis() - t0} ms") }
            "flat" -> thread { val d = File(at(a).path).apply { mkdirs() }; for (k in 0 until b!!.toInt()) File(d, "item $k.txt").createNewFile(); say("flat done") }
            "photo" -> thread { // 시험용 그림 (크기 · 압축만 다른 것 포함)
                val d = File(at(a).path).apply { mkdirs() }
                fun pic(n: String, w: Int, h: Int, c1: Int, c2: Int, q: Int) { val bm = android.graphics.Bitmap.createBitmap(w, h, android.graphics.Bitmap.Config.ARGB_8888); val cv = android.graphics.Canvas(bm); cv.drawPaint(android.graphics.Paint().apply { shader = android.graphics.LinearGradient(0f, 0f, w.toFloat(), h.toFloat(), c1, c2, android.graphics.Shader.TileMode.CLAMP) }); cv.drawCircle(w * .7f, h * .35f, h * .22f, android.graphics.Paint(1).apply { color = 0xFFFFE9A8.toInt() }); cv.drawRect(0f, h * .72f, w * .55f, h.toFloat(), android.graphics.Paint().apply { color = 0xFF27443C.toInt() }); File(d, n).outputStream().use { bm.compress(android.graphics.Bitmap.CompressFormat.JPEG, q, it) } }
                pic("sunset.jpg", 1600, 1200, 0xFF274690.toInt(), 0xFFF28F3B.toInt(), 92); pic("sunset small.jpg", 800, 600, 0xFF274690.toInt(), 0xFFF28F3B.toInt(), 70); pic("sea.jpg", 1600, 900, 0xFF9AD1D4.toInt(), 0xFF003249.toInt(), 90); pic("field.jpg", 1200, 1600, 0xFFDCEDC1.toInt(), 0xFF3A5A40.toInt(), 90); say("photo done") }
        }
    }
}
