package com.namulabs.zipnow

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Matrix
import android.media.ExifInterface
import android.media.MediaMetadataRetriever
import android.media.ThumbnailUtils
import android.os.Build
import android.util.LruCache
import android.util.Size
import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Folder
import androidx.compose.material.icons.outlined.Link
import androidx.compose.material3.Icon
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.namulabs.zipnow.core.*
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import java.io.File

/** 사진 · 동영상 작은 그림. 메모리에만 두고, 화면에서 사라지면 그만둔다 */
object Thumbs {
    private val cache = object : LruCache<String, ImageBitmap>(24 * 1024) { override fun sizeOf(key: String, v: ImageBitmap) = v.width * v.height * 4 / 1024 }
    private val bad = java.util.Collections.newSetFromMap(java.util.concurrent.ConcurrentHashMap<String, Boolean>())
    private val io = Dispatchers.IO.limitedParallelism(3)
    fun key(p: VPath, e: Ent) = p.key + "|" + e.size + "|" + e.time
    fun hit(k: String): ImageBitmap? = cache.get(k)
    fun wants(p: VPath, e: Ent) = !e.dir && e.size in 1..(500L shl 20) && (p.fs === LocalFs || p.fs is SafFs || p.fs.remote && e.size < (12L shl 20) && Kind.of(e.name) == Kind.IMAGE && com.namulabs.zipnow.net.Net.free()) && Kind.of(e.name).let { it == Kind.IMAGE || it == Kind.VIDEO } && key(p, e) !in bad
    suspend fun load(ctx: Context, p: VPath, e: Ent, px: Int): ImageBitmap? = withContext(io) {
        val k = key(p, e)
        cache.get(k) ?: runCatching { make(ctx, p, Kind.of(e.name) == Kind.VIDEO, px) }.getOrNull()?.asImageBitmap()?.also { cache.put(k, it) } ?: run { bad += k; null }
    }
    private fun make(ctx: Context, p: VPath, video: Boolean, px: Int): Bitmap? {
        if (p.fs.remote) { val b = p.fs.read(p.path).use { it.readBytes() }; return decode(px) { b.inputStream() } }
        val f = if (p.fs === LocalFs) File(p.path) else null
        if (Build.VERSION.SDK_INT >= 29) return if (f != null) { if (video) ThumbnailUtils.createVideoThumbnail(f, Size(px, px), null) else ThumbnailUtils.createImageThumbnail(f, Size(px, px), null) } else ctx.contentResolver.loadThumbnail(Places.uriOf(p), Size(px, px), null)
        if (video) { val r = MediaMetadataRetriever(); return try { r.setDataSource(ctx, Places.uriOf(p)); r.frameAtTime?.let { ThumbnailUtils.extractThumbnail(it, px, px) } } finally { r.release() } }
        return decode(px) { p.fs.read(p.path) }
    }
    /** 줄여서 읽고, 사진에 적힌 방향대로 돌린다 */
    fun decode(px: Int, open: () -> java.io.InputStream): Bitmap? {
        val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        open().use { BitmapFactory.decodeStream(it, null, o) }; if (o.outWidth <= 0) return null
        var s = 1; while (maxOf(o.outWidth, o.outHeight) / (s * 2) >= px) s *= 2
        val b = open().use { BitmapFactory.decodeStream(it, null, BitmapFactory.Options().apply { inSampleSize = s }) } ?: return null
        val d = runCatching { open().use { ExifInterface(it).getAttributeInt(ExifInterface.TAG_ORIENTATION, 1) } }.getOrDefault(1)
        val m = Matrix(); when (d) { 2 -> m.setScale(-1f, 1f); 3 -> m.setRotate(180f); 4 -> m.setScale(1f, -1f); 5 -> { m.setRotate(90f); m.postScale(-1f, 1f) }; 6 -> m.setRotate(90f); 7 -> { m.setRotate(-90f); m.postScale(-1f, 1f) }; 8 -> m.setRotate(-90f); else -> return b }
        return Bitmap.createBitmap(b, 0, 0, b.width, b.height, m, true)
    }
}

@Composable
internal fun Thumb(p: VPath, e: Ent, dp: Int) {
    val c = LocalPal.current; val ctx = LocalContext.current
    val k = remember(p.key, e.size, e.time) { Thumbs.key(p, e) }
    var bmp by remember(k) { mutableStateOf(Thumbs.hit(k)) }
    if (bmp == null && Cmd.thumbs && Thumbs.wants(p, e)) LaunchedEffect(k) { delay(80); bmp = Thumbs.load(ctx, p, e, 160) }
    Box(Modifier.size(dp.dp), contentAlignment = Alignment.Center) {
        val b = bmp
        if (b != null) Image(b, null, Modifier.size(dp.dp).clip(RoundedCornerShape(6.dp)), contentScale = ContentScale.Crop)
        else Icon(if (e.link) Icons.Outlined.Link else if (e.dir) Icons.Filled.Folder else fileIcon(e.name), null, Modifier.size((dp * 2 / 3).coerceAtLeast(22).dp), tint = if (e.dir || isArchiveName(e.name)) c.accent else c.sub)
    }
}
