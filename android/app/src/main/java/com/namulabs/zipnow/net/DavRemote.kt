package com.namulabs.zipnow.net

import com.namulabs.zipnow.BuildConfig
import com.namulabs.zipnow.core.Cancelled
import com.namulabs.zipnow.core.w as t
import okhttp3.Credentials
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import okio.BufferedSink
import org.w3c.dom.Element
import java.io.InputStream
import java.io.OutputStream
import java.net.URI
import java.net.URLDecoder
import java.net.URLEncoder
import java.text.SimpleDateFormat
import java.util.Locale
import java.util.TimeZone
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.xml.parsers.DocumentBuilderFactory

/** WebDAV (Nextcloud · Synology · SNCNow 등) — PROPFIND / GET(Range) / PUT / MKCOL / DELETE / MOVE */
class DavRemote private constructor(private val http: OkHttpClient, private val origin: String, private val base: String, private val auth: String?) : Remote {
    override val home = "/"
    override val alive = true
    override val canResumeUpload = false
    @Volatile private var call: okhttp3.Call? = null

    companion object {
        private val clients = HashMap<String, OkHttpClient>()

        fun connect(s: Site): DavRemote {
            val tls = s.proto == "davs"
            val key = "${s.proto}://${s.host}:${s.realPort}"
            val http = synchronized(clients) {
                clients.getOrPut(key) {
                    val b = OkHttpClient.Builder().connectTimeout(Remotes.CONNECT_TIMEOUT.toLong(), TimeUnit.MILLISECONDS)
                        .readTimeout(120, TimeUnit.SECONDS).writeTimeout(120, TimeUnit.SECONDS).followRedirects(false).retryOnConnectionFailure(true)
                    if (tls) {
                        val tm = Remotes.TofuTrust("https", s.host, s.realPort)
                        val ctx = SSLContext.getInstance("TLS"); ctx.init(null, arrayOf(tm), null)
                        b.sslSocketFactory(ctx.socketFactory, tm).hostnameVerifier { h, ses -> tm.verifyHost(h, ses) }
                    }
                    b.build()
                }
            }
            val hostPart = if (s.host.contains(':') && !s.host.startsWith("[")) "[${s.host}]" else s.host
            val origin = (if (tls) "https://" else "http://") + hostPart + ":" + s.realPort
            var base = "/" + s.path.trim('/')
            if (base == "/") base = ""
            val auth = if (s.user.isNotEmpty()) Credentials.basic(s.user, s.password, Charsets.UTF_8) else null
            val d = DavRemote(http, origin, base, auth)
            d.stat("/") ?: throw RemoteException(t("WebDAV 폴더를 찾을 수 없습니다 (경로를 확인하세요).", "WebDAV folder not found (check the path)."))
            return d
        }

        private val PROPFIND_BODY = "<?xml version=\"1.0\" encoding=\"utf-8\"?><D:propfind xmlns:D=\"DAV:\"><D:prop><D:resourcetype/><D:getcontentlength/><D:getlastmodified/></D:prop></D:propfind>"

        fun encodePath(p: String) = p.split('/').joinToString("/") { URLEncoder.encode(it, "UTF-8").replace("+", "%20") }

        /** PROPFIND 응답 해석 → (서버 경로(base 뺀, 정규화), 항목). 단위 시험 가능하도록 순수 함수 */
        fun parsePropfind(xml: InputStream, base: String): List<Pair<String, RItem>> {
            val f = DocumentBuilderFactory.newInstance().apply {
                isNamespaceAware = true; isExpandEntityReferences = false
                try { setFeature("http://apache.org/xml/features/disallow-doctype-decl", true) } catch (_: Exception) {}
            }
            val doc = f.newDocumentBuilder().parse(xml)
            val out = ArrayList<Pair<String, RItem>>()
            val responses = doc.getElementsByTagNameNS("DAV:", "response")
            for (i in 0 until responses.length) {
                val r = responses.item(i) as Element
                var href = child(r, "href")?.textContent?.trim() ?: continue
                if (href.startsWith("http", true)) try { href = URI(href).rawPath } catch (_: Exception) {}
                var p = try { URLDecoder.decode(href.replace("+", "%2B"), "UTF-8") } catch (_: Exception) { href }
                if (base.isNotEmpty() && p.startsWith(base, true)) p = p.substring(base.length)
                p = RPath.norm(p)
                var dir = false; var size = 0L; var mtime = 0L
                val stats = r.getElementsByTagNameNS("DAV:", "propstat")
                for (j in 0 until stats.length) {
                    val ps = stats.item(j) as Element
                    val st = child(ps, "status")?.textContent ?: "HTTP/1.1 200 OK"
                    if (!st.contains(" 200")) continue
                    val prop = child(ps, "prop") ?: continue
                    child(prop, "resourcetype")?.let { if (child(it, "collection") != null) dir = true }
                    child(prop, "getcontentlength")?.textContent?.trim()?.toLongOrNull()?.let { size = it }
                    child(prop, "getlastmodified")?.textContent?.trim()?.let { mtime = parseHttpDate(it) }
                }
                out.add(p to RItem(if (p == "/") "/" else RPath.name(p), dir, if (dir) 0 else size, mtime))
            }
            return out
        }

        private fun child(e: Element, local: String): Element? {
            var n = e.firstChild
            while (n != null) { if (n is Element && n.localName == local && n.namespaceURI == "DAV:") return n; n = n.nextSibling }
            return null
        }

        fun parseHttpDate(s: String): Long {
            for (fmt in arrayOf("EEE, dd MMM yyyy HH:mm:ss zzz", "EEEE, dd-MMM-yy HH:mm:ss zzz", "EEE MMM d HH:mm:ss yyyy", "yyyy-MM-dd'T'HH:mm:ss'Z'"))
                try { return SimpleDateFormat(fmt, Locale.US).apply { timeZone = TimeZone.getTimeZone("GMT") }.parse(s)!!.time } catch (_: Exception) {}
            return 0
        }
    }

    /** 폴더 주소의 끝 "/" 는 살림 (많은 서버가 /dir → /dir/ 로 돌려보냄) */
    private fun url(path: String): String {
        val n = RPath.norm(path)
        return origin + encodePath(base + n + if (path.endsWith("/") && n != "/") "/" else "")
    }

    private fun req(method: String, path: String, body: RequestBody? = null, vararg headers: Pair<String, String>): Request {
        val b = Request.Builder().url(url(path)).method(method, body).header("User-Agent", "PackRat-Android/" + BuildConfig.VERSION_NAME)
        auth?.let { b.header("Authorization", it) }
        headers.forEach { b.header(it.first, it.second) }
        return b.build()
    }

    private fun exec(r: Request, vararg ok: Int): Response {
        val c = http.newCall(r); call = c
        val resp = try { c.execute() } catch (e: Exception) { throw RemoteException(Remotes.friendly(e), e) }
        if (ok.isNotEmpty() && resp.code !in ok) {
            val code = resp.code; val msg = resp.message; resp.close()
            throw when (code) {
                401 -> Remotes.authFailed(); 403 -> Remotes.denied(); 404 -> Remotes.notFound()
                405 -> RemoteException(t("이미 있거나 허용되지 않는 작업입니다 (HTTP 405).", "Already exists or not allowed (HTTP 405)."))
                412 -> RemoteException(t("같은 이름이 이미 있습니다.", "The name already exists."))
                507 -> RemoteException(t("서버 저장 공간이 부족합니다.", "Not enough space on the server."))
                else -> RemoteException("HTTP $code $msg")
            }
        }
        return resp
    }

    private fun propfind(path: String, depth: String): List<Pair<String, RItem>>? {
        val r = req("PROPFIND", path, PROPFIND_BODY.toRequestBody("application/xml; charset=utf-8".toMediaType()), "Depth" to depth)
        exec(r, 207, 200, 404).use { resp ->
            if (resp.code == 404) return null
            return resp.body!!.byteStream().use { parsePropfind(it, base) }
        }
    }

    override fun list(path: String): List<RItem> {
        val self = RPath.norm(path)
        val all = propfind(self + if (self == "/") "" else "/", "1") ?: throw Remotes.notFound()
        return all.filter { it.first != self }.map { it.second }
    }

    override fun stat(path: String): RItem? = propfind(path, "0")?.firstOrNull()?.second

    override fun download(path: String, dst: OutputStream, offset: Long, p: Progress) {
        val r = if (offset > 0) req("GET", path, null, "Range" to "bytes=$offset-") else req("GET", path)
        exec(r, 200, 206).use { resp ->
            if (offset > 0 && resp.code != 206) throw RemoteException(t("서버가 이어받기를 지원하지 않습니다.", "The server does not support resume."))
            resp.body!!.byteStream().use { s ->
                val buf = ByteArray(256 * 1024)
                while (true) {
                    val n = s.read(buf); if (n < 0) break
                    dst.write(buf, 0, n)
                    if (!p.add(n.toLong())) throw Cancelled()
                }
            }
        }
    }

    override fun upload(src: InputStream, path: String, offset: Long, total: Long, mtime: Long, p: Progress) {
        if (offset > 0) throw RemoteException(t("WebDAV 는 이어 올리기를 지원하지 않습니다.", "WebDAV cannot resume uploads."))
        val body = object : RequestBody() {
            override fun contentType() = "application/octet-stream".toMediaType()
            override fun contentLength() = total
            override fun writeTo(sink: BufferedSink) {
                val buf = ByteArray(256 * 1024)
                while (true) {
                    val n = src.read(buf); if (n < 0) break
                    sink.write(buf, 0, n)
                    if (!p.add(n.toLong())) throw Cancelled()
                }
            }
        }
        val hs = if (mtime > 0) arrayOf("X-OC-Mtime" to (mtime / 1000).toString()) else emptyArray()
        exec(req("PUT", path, body, *hs), 200, 201, 204).close()
    }

    override fun mkdir(path: String) = exec(req("MKCOL", path), 201, 200).close()
    override fun delete(path: String, isDir: Boolean) = exec(req("DELETE", path), 200, 204, 202).close()
    override fun rename(from: String, to: String) = exec(req("MOVE", from, null, "Destination" to url(to), "Overwrite" to "F"), 201, 204).close()
    override fun abort() { call?.cancel() }
    override fun close() {}
}
