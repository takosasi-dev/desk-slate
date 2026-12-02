# Third-party notices

DeskSlate 自身のコードは MIT です([LICENSE](LICENSE))。ビルドのときに取るライブラリと、そのライセンスは次のとおりです。

使ってよいライセンスは MIT・Apache-2.0・BSD 系・MPL-2.0 に限っています。例外は、Android の単体テストのときだけ使う junit 4.13.2(EPL-1.0)で、作者の判断です(APK には入りません)。

## PC 側

NuGet から取ります。版は `pc\Directory.Packages.props` と、ビルドの後の `project.assets.json`(推移的な依存の解決後の版)で確かめました(2026-11-26)。ライセンスは、各パッケージの nuspec とライセンスの本文で 2026-11-24 に確かめた物です(版はそのときと同じです)。

| パッケージ | 版 | ライセンス | 使っている所 |
|---|---|---|---|
| NAudio.Wasapi | 3.3.0 | MIT | 本体(`DeskSlate.Platform`。アプリごとの音量)、Probe |
| NAudio.Core | 3.3.0 | MIT | NAudio.Wasapi の依存 |
| System.Numerics.Tensors | 9.0.0 | MIT | NAudio.Core の依存 |
| System.Security.Cryptography.ProtectedData | 10.0.0 | MIT | `DeskSlate.Link`。PC の鍵を DPAPI で守る(本体では .NET の Windows Desktop のランタイムに入っている物を使う) |
| System.Diagnostics.PerformanceCounter | 10.0.15 | MIT | Probe |
| System.Configuration.ConfigurationManager | 10.0.15 | MIT | PerformanceCounter の依存 |
| System.Diagnostics.EventLog | 10.0.15 | MIT | 同上 |
| System.Security.Cryptography.ProtectedData | 10.0.15 | MIT | 同上 |
| LibreHardwareMonitorLib | 0.9.6 | MPL-2.0 | SensorHost(温度とファン) |
| BlackSharp.Core | 1.0.7 | MPL-2.0 | LibreHardwareMonitorLib の依存 |
| DiskInfoToolkit | 1.1.2 | MPL-2.0 | 同上 |
| RAMSPDToolkit-NDD | 1.4.2 | MPL-2.0 | 同上 |
| HidSharp | 2.6.4 | Apache-2.0 | 同上 |
| Mono.Posix.NETStandard | 1.0.0 | MIT | 同上 |
| System.CodeDom | 10.0.2 | MIT | 同上 |
| System.IO.FileSystem.AccessControl | 5.0.0 | MIT | 同上 |
| System.IO.Ports(runtime.native.System.IO.Ports と、OS ごとの runtime.*.runtime.native.System.IO.Ports を含む) | 10.0.3 | MIT | 同上 |
| System.Management | 10.0.2 | MIT | 同上 |

MPL-2.0 のライブラリは、改変せずにそのまま参照しています。ソースは各プロジェクトのリポジトリにあります。

- LibreHardwareMonitor: https://github.com/LibreHardwareMonitor/LibreHardwareMonitor
- BlackSharp: https://github.com/Blacktempel/BlackSharp
- DiskInfoToolkit: https://github.com/Blacktempel/DiskInfoToolkit
- RAMSPDToolkit: https://github.com/Blacktempel/RAMSPDToolkit

温度とファンの一部を読むのに使うドライバ PawnIO は、DeskSlate に同梱しません。使う人が自分で入れる物です。

## Windows の zip に同梱する .NET のランタイム

Windows の zip は self-contained で作るので、.NET 10 のランタイムのファイルをそのまま同梱しています。どちらも MIT です。ランタイムが取り込んでいる他の物の告知は、それぞれのリポジトリの THIRD-PARTY-NOTICES.TXT にあります。版は zip を作った SDK によります(2026-11-26 に確かめたビルドでは、どちらも 10.0.11)。

| ランタイム | 使っている所 | ソース |
|---|---|---|
| Microsoft.NETCore.App | 全部 | https://github.com/dotnet/runtime |
| Microsoft.WindowsDesktop.App(WPF と Windows Forms) | 本体の画面とトレイ | https://github.com/dotnet/wpf 、https://github.com/dotnet/winforms |

## Windows の zip に同梱する Windows SDK の投影の DLL

PC 側の対象を Windows 10(19041)以上の指定(`net10.0-windows10.0.19041.0`)にしたので(再生中の曲を読む `Windows.Media.Control` を使うため。2026-11-29)、ビルドが次の 2 つの DLL を本体の隣に置きます。NuGet のパッケージ `Microsoft.Windows.SDK.NET.Ref`(版 10.0.19041.57)から来る物で、改変せずにそのまま同梱します。

| DLL | パッケージ | 版 | ライセンス |
|---|---|---|---|
| Microsoft.Windows.SDK.NET.dll | Microsoft.Windows.SDK.NET.Ref | 10.0.19041.57 | Windows SDK のライセンス(nuspec の `licenseUrl` は https://aka.ms/WinSDKLicenseURL 、`requireLicenseAcceptance` は真) |
| WinRT.Runtime.dll | 同上 | 同上 | 同上(元の C#/WinRT のソースは https://github.com/microsoft/CsWinRT にあり MIT) |

**このライセンスは、上の「使ってよいライセンス」(MIT・Apache-2.0・BSD 系・MPL-2.0)に入っていません。** 2026-11-29 に nuspec で確かめたのはライセンスの指す先までで、ライセンスの本文(再配布の条件)はまだ読んでいません。公開の前に本文を確かめ、作者が例外として認めるかを決めます。

## PC 側(テストのときだけ使う物)

配る物には入りません。

| パッケージ | 版 | ライセンス |
|---|---|---|
| xunit(xunit.core / xunit.assert / xunit.analyzers / xunit.extensibility.* を含む) | 2.9.3(analyzers は 1.18.0) | Apache-2.0 |
| xunit.abstractions | 2.0.3 | Apache-2.0 |
| xunit.runner.visualstudio | 3.1.4 | Apache-2.0 |
| Microsoft.NET.Test.Sdk(Microsoft.CodeCoverage / Microsoft.TestPlatform.* を含む) | 17.14.1 | MIT |
| Newtonsoft.Json | 13.0.3 | MIT |

## Android 側(本体のアプリ)

Gradle で Google Maven と Maven Central から取ります。2026-11-26 に `:app:dependencies --configuration releaseRuntimeClasspath` で解決後の版を出しました(103 件。BOM を含む)。直接の依存は `android\app\build.gradle.kts` の Compose BOM 2024.10.00(material3)・activity-compose 1.9.3・CameraX 1.5.3(core・camera2・lifecycle・view)・ZXing core 3.5.4 と、`android\link`(外の依存なし)です。

「確かめ方」の列:

- **POM**: 2026-11-26 に、手元の Gradle のキャッシュにあった POM の `<licenses>`(無い物は親 POM)で確かめた。
- **POM(前)**: 同じ版を、2026-11-24 に測定用の probe のときに POM で確かめた。
- **未**: 手元のキャッシュに POM が無く、まだ一次の文で確かめていない。AndroidX と Kotlin の物はどれも Apache-2.0 で出ているので Apache-2.0 と書いたが、公開の前に POM で確かめ直す。

| パッケージ | 版 | ライセンス | 確かめ方 |
|---|---|---|---|
| androidx.camera:camera-core | 1.5.3 | Apache-2.0(POM には libyuv の BSD License も併記) | POM |
| androidx.camera:camera-camera2 / camera-lifecycle / camera-view / camera-video | 1.5.3 | Apache-2.0 | POM |
| androidx.camera.featurecombinationquery:featurecombinationquery | 1.5.3 | Apache-2.0 | POM |
| com.google.zxing:core | 3.5.4 | Apache-2.0(親 POM zxing-parent) | POM |
| androidx.activity:activity / activity-ktx / activity-compose | 1.9.3 | Apache-2.0 | POM |
| androidx.lifecycle:lifecycle-common / -common-jvm / -common-java8 / -livedata / -livedata-core / -livedata-core-ktx / -process / -runtime / -runtime-android / -runtime-ktx / -runtime-ktx-android / -runtime-compose / -runtime-compose-android / -viewmodel / -viewmodel-android / -viewmodel-ktx / -viewmodel-savedstate | 2.8.3 | Apache-2.0 | POM |
| androidx.appcompat:appcompat / appcompat-resources | 1.1.0 | Apache-2.0 | POM |
| androidx.exifinterface:exifinterface | 1.4.2 | Apache-2.0 | POM |
| androidx.fragment:fragment | 1.1.0 | Apache-2.0 | POM |
| androidx.tracing:tracing / tracing-ktx | 1.2.0 | Apache-2.0 | POM |
| org.jetbrains.kotlinx:kotlinx-coroutines-core / -core-jvm / -android / -bom | 1.8.1 | Apache-2.0 | POM |
| androidx.annotation:annotation / annotation-jvm | 1.8.1 | Apache-2.0 | POM(前) |
| androidx.annotation:annotation-experimental | 1.4.1 | Apache-2.0 | POM(前) |
| androidx.arch.core:core-common / core-runtime | 2.2.0 | Apache-2.0 | POM(前) |
| androidx.concurrent:concurrent-futures / concurrent-futures-ktx | 1.1.0 | Apache-2.0 | POM(前) |
| androidx.cursoradapter:cursoradapter / customview / drawerlayout / interpolator / loader / viewpager | 1.0.0 | Apache-2.0 | POM(前) |
| androidx.savedstate:savedstate / savedstate-ktx | 1.2.1 | Apache-2.0 | POM(前)(ktx は未) |
| androidx.startup:startup-runtime | 1.1.1 | Apache-2.0 | POM(前) |
| androidx.vectordrawable:vectordrawable / vectordrawable-animated | 1.1.0 | Apache-2.0 | POM(前) |
| androidx.versionedparcelable:versionedparcelable | 1.1.1 | Apache-2.0 | POM(前) |
| com.google.auto.value:auto-value-annotations | 1.6.3 | Apache-2.0(親 POM auto-parent) | POM(前) |
| com.google.guava:listenablefuture | 1.0 | Apache-2.0(親 POM guava-parent) | POM(前) |
| org.jetbrains.kotlin:kotlin-stdlib | 2.0.21 | Apache-2.0 | POM(前) |
| org.jetbrains:annotations | 23.0.0 | Apache-2.0 | POM(前) |
| org.jspecify:jspecify | 1.0.0 | Apache-2.0 | POM(前) |
| androidx.compose:compose-bom | 2024.10.00 | Apache-2.0 | 未 |
| androidx.compose.runtime:runtime / runtime-android / runtime-saveable / runtime-saveable-android | 1.7.4 | Apache-2.0 | 未 |
| androidx.compose.ui:ui / ui-android / ui-geometry / ui-geometry-android / ui-graphics / ui-graphics-android / ui-text / ui-text-android / ui-unit / ui-unit-android / ui-util / ui-util-android | 1.7.4 | Apache-2.0 | 未 |
| androidx.compose.foundation:foundation / foundation-android / foundation-layout / foundation-layout-android | 1.7.4 | Apache-2.0 | 未 |
| androidx.compose.animation:animation / animation-android / animation-core / animation-core-android | 1.7.4 | Apache-2.0 | 未 |
| androidx.compose.material:material-icons-core / material-icons-core-android / material-ripple / material-ripple-android | 1.7.4 | Apache-2.0 | 未 |
| androidx.compose.material3:material3 / material3-android | 1.3.0 | Apache-2.0 | 未 |
| androidx.collection:collection / collection-jvm / collection-ktx | 1.4.4 | Apache-2.0 | 未 |
| androidx.core:core / core-ktx | 1.13.1 | Apache-2.0 | 未 |
| androidx.autofill:autofill | 1.0.0 | Apache-2.0 | 未 |
| androidx.customview:customview-poolingcontainer | 1.0.0 | Apache-2.0 | 未 |
| androidx.emoji2:emoji2 | 1.3.0 | Apache-2.0 | 未 |
| androidx.graphics:graphics-path | 1.0.1 | Apache-2.0 | 未 |
| androidx.profileinstaller:profileinstaller | 1.3.1 | Apache-2.0 | 未 |
| org.jetbrains.kotlin:kotlin-stdlib-common | 2.0.21 | Apache-2.0 | 未 |

## Android 側(テストのときだけ使う物)

APK には入りません。junit 4.13.2(EPL-1.0)と hamcrest-core 1.3 は、作者の判断でテスト専用の例外として使っています。

| パッケージ | 版 | ライセンス | 確かめ方 |
|---|---|---|---|
| junit:junit | 4.13.2 | EPL-1.0 | POM(前) |
| org.hamcrest:hamcrest-core | 1.3 | BSD-3-Clause(New BSD License、親 POM hamcrest-parent) | POM(前) |
| com.vaadin.external.google:android-json | 0.0.20131108.vaadin1 | Apache-2.0(AOSP の org.json を切り出した物) | POM |

## Android 側(測定用の probe。v0.0.1 の APK)

v0.0.1 で出した測定用の APK(`android\probe`)の依存です。2026-11-24 に `:probe:dependencies --configuration releaseRuntimeClasspath` で解決後の版を出し、各版の POM の `<licenses>`(無い物は親 POM)で確かめました。

| パッケージ | 版 | ライセンス |
|---|---|---|
| androidx.camera:camera-core | 1.5.3 | Apache-2.0(POM には BSD License も併記) |
| androidx.camera:camera-camera2 / camera-lifecycle / camera-view / camera-video | 1.5.3 | Apache-2.0 |
| androidx.camera.featurecombinationquery:featurecombinationquery | 1.5.3 | Apache-2.0 |
| androidx.activity:activity | 1.10.1 | Apache-2.0 |
| com.google.zxing:core | 3.5.4 | Apache-2.0(親 POM zxing-parent) |
| androidx.annotation:annotation / annotation-jvm | 1.8.1 | Apache-2.0 |
| androidx.annotation:annotation-experimental | 1.4.1 | Apache-2.0 |
| androidx.appcompat:appcompat / appcompat-resources | 1.1.0 | Apache-2.0 |
| androidx.arch.core:core-common / core-runtime | 2.2.0 | Apache-2.0 |
| androidx.collection:collection | 1.1.0 | Apache-2.0 |
| androidx.concurrent:concurrent-futures / concurrent-futures-ktx | 1.1.0 | Apache-2.0 |
| androidx.core:core / core-ktx | 1.13.0 | Apache-2.0 |
| androidx.core:core-viewtree | 1.0.0 | Apache-2.0 |
| androidx.cursoradapter:cursoradapter / customview / drawerlayout / interpolator / loader / viewpager | 1.0.0 | Apache-2.0 |
| androidx.exifinterface:exifinterface | 1.4.2 | Apache-2.0 |
| androidx.fragment:fragment | 1.1.0 | Apache-2.0 |
| androidx.lifecycle:lifecycle-common / -livedata / -livedata-core / -runtime / -viewmodel / -viewmodel-savedstate | 2.6.2 | Apache-2.0 |
| androidx.profileinstaller:profileinstaller | 1.4.0 | Apache-2.0 |
| androidx.savedstate:savedstate | 1.2.1 | Apache-2.0 |
| androidx.startup:startup-runtime | 1.1.1 | Apache-2.0 |
| androidx.tracing:tracing / tracing-ktx | 1.2.0 | Apache-2.0 |
| androidx.vectordrawable:vectordrawable / vectordrawable-animated | 1.1.0 | Apache-2.0 |
| androidx.versionedparcelable:versionedparcelable | 1.1.1 | Apache-2.0 |
| com.google.auto.value:auto-value-annotations | 1.6.3 | Apache-2.0(親 POM auto-parent) |
| com.google.guava:listenablefuture | 1.0 | Apache-2.0(親 POM guava-parent) |
| org.jetbrains.kotlin:kotlin-stdlib | 2.0.21 | Apache-2.0 |
| org.jetbrains.kotlinx:kotlinx-coroutines-core / -core-jvm / -android / -bom | 1.8.1 | Apache-2.0 |
| org.jetbrains:annotations | 23.0.0 | Apache-2.0 |
| org.jspecify:jspecify | 1.0.0 | Apache-2.0 |
