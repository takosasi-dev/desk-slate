// 端末側の本体アプリ(ホーム・ペアリング・タブ・設定の画面)。Compose + Material 3、固定の暗い配色(仕様書 D-19)。
// 依存の向きは app → link。版は TabSpan の android/app と同じ(INTERFACES.md)。
plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

android {
    namespace = "io.github.takosasidev.deskslate"
    compileSdk = 35

    defaultConfig {
        applicationId = "io.github.takosasidev.deskslate"
        minSdk = 24
        targetSdk = 35
        versionCode = 1
        versionName = "0.1.0"
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
}

dependencies {
    implementation(project(":link"))
    implementation(platform("androidx.compose:compose-bom:2024.10.00"))
    implementation("androidx.compose.material3:material3")
    implementation("androidx.activity:activity-compose:1.9.3")
    // 読み取りのタブ(Phase 5): probe と同じ CameraX 1.5.3・ZXing core 3.5.4(どちらも Apache-2.0。§8.6・§8.7)
    val camerax = "1.5.3"
    implementation("androidx.camera:camera-core:$camerax")
    implementation("androidx.camera:camera-camera2:$camerax")
    implementation("androidx.camera:camera-lifecycle:$camerax")
    implementation("androidx.camera:camera-view:$camerax")
    implementation("com.google.zxing:core:3.5.4")
    testImplementation("junit:junit:4.13.2")
    // JVM の単体テストでは android.jar の org.json がスタブなので、AOSP の org.json を切り出した物を使う(Apache-2.0、テストだけ)
    testImplementation("com.vaadin.external.google:android-json:0.0.20131108.vaadin1")
}
