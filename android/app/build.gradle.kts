import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

android {
    namespace = "com.namulabs.zipnow"
    compileSdk = 35
    defaultConfig {
        applicationId = "com.namulabs.zipnow"
        minSdk = 26
        targetSdk = 35
        versionCode = ((findProperty("verCode") as String?) ?: "11").toInt()              // -PverCode · -PverName: 업데이트 시험용 "다음 버전" 을 만들 때만
        versionName = (findProperty("verName") as String?) ?: "1.13.0"
        buildConfigField("boolean", "BETA", "false")          // 사전 릴리스로 내는 판 (정보에 '베타' 로 보임)
        buildConfigField("String", "UPDATE_BASE", "\"" + ((findProperty("updateBase") as String?) ?: "") + "\"")   // 업데이트 시험용 주소 (배포판은 빈칸)
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }
    // 배포 키: android/signing/keystore.properties + release.jks (저장소에 넣지 말 것 · 잃어버리면 업데이트 불가). 없으면 debug 키
    val ksFile = rootProject.file("signing/keystore.properties")
    val ks = Properties().apply { if (ksFile.exists()) ksFile.inputStream().use { load(it) } }
    signingConfigs {
        if (ksFile.exists()) create("release") {
            storeFile = rootProject.file("signing/" + ks.getProperty("storeFile"))
            storePassword = ks.getProperty("storePassword")
            keyAlias = ks.getProperty("keyAlias")
            keyPassword = ks.getProperty("keyPassword")
        }
    }
    buildTypes {
        // 시험용: 다른 패키지 이름으로 깔려 진짜 앱(데이터)과 겹치지 않음
        debug { applicationIdSuffix = ".test" }
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.findByName("release") ?: signingConfigs.getByName("debug")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
        freeCompilerArgs += listOf("-opt-in=androidx.compose.foundation.layout.ExperimentalLayoutApi", "-opt-in=androidx.compose.foundation.ExperimentalFoundationApi")
    }
    buildFeatures { compose = true; buildConfig = true }
    testOptions { unitTests.isReturnDefaultValues = true }
    // 클라우드 엔진(engine/build.sh, 80MB)은 64비트 ARM 에만 넣는다. 다른 기기(32비트 · 크롬북)에도 앱은 깔리고, 클라우드만 '이 기기에서는 안 됨' 이 된다. 에뮬레이터 시험: -Pabis=x86_64
    val engine = ((findProperty("abis") as String?) ?: "arm64-v8a").split(",")
    listOf("arm64-v8a", "armeabi-v7a", "x86", "x86_64").filter { it !in engine }.forEach { packaging.jniLibs.excludes += "lib/$it/librclone.so" }
    // 엔진은 실행 파일이라 설치할 때 풀려 있어야 한다
    packaging { jniLibs { useLegacyPackaging = true; keepDebugSymbols += "**/librclone.so" }; resources { excludes += setOf("META-INF/LICENSE*", "META-INF/NOTICE*", "META-INF/DEPENDENCIES", "META-INF/versions/9/module-info.class", "org/bouncycastle/pqc/crypto/picnic/*", "org/bouncycastle/x509/*.properties") } }
}

dependencies {
    val bom = platform("androidx.compose:compose-bom:2024.12.01")
    implementation(bom)
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.8.7")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
    implementation("androidx.documentfile:documentfile:1.0.1")
    // 압축 형식: ZIP(AES 암호) · 7z · tar.* · gz/xz/bz2 · RAR4
    implementation("net.lingala.zip4j:zip4j:2.11.5")
    implementation("org.apache.commons:commons-compress:1.27.1")
    implementation("org.tukaani:xz:1.10")
    implementation("com.github.junrar:junrar:7.5.5")
    // Android/data 를 보기 위한 Shizuku (폰에 깔려 있을 때만 씀)
    implementation("dev.rikka.shizuku:api:13.1.5")
    implementation("dev.rikka.shizuku:provider:13.1.5")
    // 서버: SFTP · FTP(S) · WebDAV · SMB 2/3
    implementation("com.github.mwiede:jsch:0.2.21")
    implementation("commons-net:commons-net:3.11.1")
    implementation("com.squareup.okhttp3:okhttp:4.12.0")
    implementation("com.hierynomus:smbj:0.13.0")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20240303")               // 단위 시험에서 진짜 org.json (Android 스텁 대신)
    androidTestImplementation("androidx.test:runner:1.6.2")
    androidTestImplementation("androidx.test.ext:junit:1.2.1")
}
