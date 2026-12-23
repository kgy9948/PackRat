package com.namulabs.zipnow.core

/** 파일 종류 (고르기 · 거르기 · 아이콘) */
enum class Kind(val ko: String, val en: String, vararg val exts: String) {
    VIDEO("동영상", "Videos", "mp4", "mkv", "avi", "mov", "wmv", "flv", "webm", "m4v", "ts", "mts", "m2ts", "mpg", "mpeg", "3gp"),
    IMAGE("사진 · 그림", "Pictures", "jpg", "jpeg", "png", "gif", "bmp", "tif", "tiff", "webp", "heic", "heif", "avif", "dng", "raw", "cr2", "nef", "arw", "psd", "svg"),
    AUDIO("음악 · 소리", "Audio", "mp3", "wav", "flac", "aac", "m4a", "ogg", "oga", "wma", "opus", "amr", "mid"),
    ARCHIVE("압축 파일", "Archives", "zip", "7z", "rar", "tar", "gz", "tgz", "bz2", "tbz2", "tbz", "xz", "txz", "zst", "iso", "img"),
    APP("앱 설치 파일", "App packages", "apk", "xapk", "apks", "apkm", "aab", "obb"),
    DOC("문서", "Documents", "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "hwp", "hwpx", "txt", "md", "rtf", "odt", "ods", "odp", "csv", "epub"),
    OTHER("기타", "Other");

    fun label() = w(ko, en)
    companion object {
        private val map = entries.flatMap { k -> k.exts.map { it to k } }.toMap()
        fun of(name: String) = map[Paths2.ext(name)] ?: OTHER
        private val TEXT = setOf("txt", "md", "log", "json", "xml", "html", "htm", "css", "js", "ts", "kt", "java", "c", "h", "cpp", "cs", "py", "sh", "bat", "ps1", "ini", "cfg", "conf", "yml", "yaml", "toml", "csv", "tsv", "srt", "smi", "ass", "properties", "gradle", "sql", "php", "rb", "go", "rs", "lua", "nfo", "crc", "sha256", "md5", "gitignore")
        fun isText(name: String) = Paths2.ext(name) in TEXT
    }
}
