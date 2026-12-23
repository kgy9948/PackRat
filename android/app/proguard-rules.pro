# ZipNow — R8 rules for the archive libraries

# Apache Commons Compress: optional codecs we don't ship (zstd-jni, brotli, asm/pack200, OSGi, lzma via xz is shipped)
-dontwarn com.github.luben.zstd.**
-dontwarn org.brotli.dec.**
-dontwarn org.objectweb.asm.**
-dontwarn org.osgi.**
# commons-compress looks up some codecs / charsets reflectively; keep its archivers & compressors whole (small)
-keep class org.apache.commons.compress.archivers.** { *; }
-keep class org.apache.commons.compress.compressors.** { *; }
-keep class org.apache.commons.compress.parallel.** { *; }
-keep class org.tukaani.xz.** { *; }

# zip4j (AES uses javax.crypto via standard names only)
-keep class net.lingala.zip4j.** { *; }

# junrar: logs through slf4j (no binding shipped)
-keep class com.github.junrar.** { *; }
-dontwarn org.slf4j.**
-dontwarn com.github.junrar.**

# Shizuku: newProcess is private API, called by reflection (Priv.shizukuProcess)
-keep class rikka.shizuku.Shizuku { *; }
-keep class rikka.shizuku.ShizukuRemoteProcess { *; }
