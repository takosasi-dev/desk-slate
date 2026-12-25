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
        versionCode = 4
        versionName = "0.4.0"
    }

    // 配るのは release。debug は確かめ用(debuggable の間、端末は最適化をあきらめるので、古い端末では画面の動きが目に見えて重い)。
    // 鍵は当面デバッグ用の物のまま(正式な鍵の置き場所が決まるまで)。今入っている物に上書きで入る。
    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.getByName("debug")
        }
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

    testOptions {
        unitTests {
            isIncludeAndroidResources = true
            // 画面の絵は `-Pshots` を付けた時だけ撮る(app/build/outputs/roborazzi/)。付けなければ、描けることだけを確かめる
            all { if (project.hasProperty("shots")) it.systemProperty("roborazzi.test.record", "true") }
        }
    }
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
    // 画面を PC の上で描いて確かめる(窓も端末も使わない。テストだけで、APK には入らない)
    testImplementation(platform("androidx.compose:compose-bom:2024.10.00"))
    testImplementation("androidx.compose.ui:ui-test-junit4")
    testImplementation("org.robolectric:robolectric:4.14.1")
    testImplementation("io.github.takahirom.roborazzi:roborazzi:1.32.2")
    testImplementation("io.github.takahirom.roborazzi:roborazzi-compose:1.32.2")
}
