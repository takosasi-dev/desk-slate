# Third-party notices

DeskSlate 自身のコードは MIT です([LICENSE](LICENSE))。ビルドのときに取るライブラリと、そのライセンスは次のとおりです。ライセンスの本文は [licenses/](licenses/) にあり、Windows の zip にも入れています。

使ってよいライセンスは MIT・Apache-2.0・BSD 系・MPL-2.0 に限っています。例外は次の 3 つで、どれも作者の判断です。

- junit 4.13.2(EPL-1.0): Android の単体テストのときだけ使います。APK には入りません。
- Windows SDK の投影の DLL 2 つ(Windows SDK のライセンス): Windows の zip に入ります。[条件](#windows-の-zip-に同梱する-windows-sdk-の投影の-dll)
- LibreHardwareMonitorLib.dll の中の PawnIO のモジュール(LGPL-2.1 以降): Windows の zip に入ります。[ソースの場所](#librehardwaremonitorlibdll-の中の-pawnio-のモジュール)

In English: DeskSlate's own code is under the MIT License. The full license texts are in [licenses/](licenses/), which is also in the Windows zip. Two parts of the Windows zip are under other terms: two DLLs from the Windows SDK, and the PawnIO modules embedded in LibreHardwareMonitorLib.dll (LGPL-2.1-or-later; their source code is attached to the release page as `PawnIO.Modules-0.2.2-source.zip`).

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

本文は、NAudio が `licenses/MIT-NAudio.txt`、System.* が `licenses/MIT-dotnet.txt`、Mono.Posix.NETStandard が `licenses/mono-LICENSE.txt`、HidSharp が `licenses/HidSharp-LICENSE.txt`、MPL-2.0 の物が `licenses/MPL-2.0.txt`(BlackSharp.Core は `licenses/BlackSharp-LICENSE.txt`)です。

DiskInfoToolkit.dll には、PCI ID と USB ID の一覧が入っています。どちらも GPL-2.0 以降か 3-clause BSD を選べる物で、3-clause BSD を選びます(`licenses/BSD-3-Clause-pci-usb-ids.txt`)。

温度とファンの一部を読むのに使うドライバ PawnIO は、DeskSlate に同梱しません。使う人が自分で入れる物です。

## LibreHardwareMonitorLib.dll の中の PawnIO のモジュール

LibreHardwareMonitorLib 0.9.6 の DLL には、ドライバ PawnIO に渡すモジュールが 12 個入っています(AMDFamily0F・AMDFamily10・AMDFamily17・IntelMSR・IsaBridgeEC・LpcACPIEC・LpcCrOSEC・LpcIO・RyzenSMU・SmbusI801・SmbusNCT6793・SmbusPIIX4)。[PawnIO.Modules](https://github.com/namazso/PawnIO.Modules) の 0.2.2 と中身が同じ物で、ライセンスは LGPL-2.1 以降です(本文は `licenses/LGPL-2.1-PawnIO.Modules.txt`)。

作者が 2026-12-23 に例外として認めました。改変はしていません。DeskSlate のコードはこのモジュールを使わず、LibreHardwareMonitorLib が実行のときにドライバへ渡します。

ソースは、zip を置いている[リリースのページ](https://github.com/takosasi-dev/desk-slate/releases)に `PawnIO.Modules-0.2.2-source.zip` として付けています(公式の 0.2.2 のソースをそのまま写した物)。

## Windows の zip に同梱する .NET のランタイム

Windows の zip は self-contained で作るので、.NET 10 のランタイムのファイルをそのまま同梱しています。どちらも MIT です。本文は `licenses/MIT-dotnet.txt` です。Microsoft.NETCore.App が取り込んでいる他の物の告知は、同梱した版の物を zip の `licenses\dotnet-THIRD-PARTY-NOTICES.txt` に入れています。WPF と Windows Forms の分は、それぞれのリポジトリの THIRD-PARTY-NOTICES.TXT にあります。版は zip を作った SDK によります(v0.2.0 では、どちらも 10.0.16)。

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

**このライセンスは、上の「使ってよいライセンス」(MIT・Apache-2.0・BSD 系・MPL-2.0)に入っていません。** 2026-12-23 に本文を読み、作者が例外として認めました。2 つとも、Microsoft の[再配布してよいファイルの一覧](https://learn.microsoft.com/en-us/legal/windows-sdk/redist)の Microsoft.Windows.SDK.NET.Ref の項に載っていて、プログラムの一部として、改変せずに配ることが許されています。

zip を受け取った人にも、この 2 つの DLL には [Windows SDK のライセンス](https://aka.ms/WinSDKLicenseURL)が当たります。渡し直す時は、改変しない・Windows で動かす物に限る・プログラムの一部として配る、などの条件を守ってください。

In English: these two DLLs are not under the MIT License. They are Microsoft "Distributable Code" under the [Windows SDK license terms](https://aka.ms/WinSDKLicenseURL), which also apply to you: do not modify them, distribute them only as part of a program, and only to run on Windows.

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

Gradle で Google Maven と Maven Central から取ります。版は、2026-12-23 に `:app:dependencies --configuration releaseRuntimeClasspath` で出した解決後の物です(103 件。BOM を含む)。直接の依存は `android\app\build.gradle.kts` の Compose BOM 2024.10.00(material3)・activity-compose 1.9.3・CameraX 1.5.3(core・camera2・lifecycle・view)・ZXing core 3.5.4 と、`android\link`(外の依存なし)です。

ライセンスは、2026-12-23 に両方の置き場から 103 件全部の POM を取り、`<licenses>`(無い物は親 POM)で確かめました。本文は `licenses/Apache-2.0.txt`、camera-core に入っている libyuv の分は `licenses/libyuv-LICENSE.txt` です。

| パッケージ | 版 | ライセンス |
|---|---|---|
| androidx.camera:camera-core | 1.5.3 | Apache-2.0(POM には libyuv の BSD License も併記) |
| androidx.camera:camera-camera2 / camera-lifecycle / camera-view / camera-video | 1.5.3 | Apache-2.0 |
| androidx.camera.featurecombinationquery:featurecombinationquery | 1.5.3 | Apache-2.0 |
| com.google.zxing:core | 3.5.4 | Apache-2.0(親 POM zxing-parent) |
| androidx.activity:activity / activity-ktx / activity-compose | 1.9.3 | Apache-2.0 |
| androidx.lifecycle:lifecycle-common / -common-jvm / -common-java8 / -livedata / -livedata-core / -livedata-core-ktx / -process / -runtime / -runtime-android / -runtime-ktx / -runtime-ktx-android / -runtime-compose / -runtime-compose-android / -viewmodel / -viewmodel-android / -viewmodel-ktx / -viewmodel-savedstate | 2.8.3 | Apache-2.0 |
| androidx.appcompat:appcompat / appcompat-resources | 1.1.0 | Apache-2.0 |
| androidx.exifinterface:exifinterface | 1.4.2 | Apache-2.0 |
| androidx.fragment:fragment | 1.1.0 | Apache-2.0 |
| androidx.tracing:tracing / tracing-ktx | 1.2.0 | Apache-2.0 |
| org.jetbrains.kotlinx:kotlinx-coroutines-core / -core-jvm / -android / -bom | 1.8.1 | Apache-2.0 |
| androidx.annotation:annotation / annotation-jvm | 1.8.1 | Apache-2.0 |
| androidx.annotation:annotation-experimental | 1.4.1 | Apache-2.0 |
| androidx.arch.core:core-common / core-runtime | 2.2.0 | Apache-2.0 |
| androidx.concurrent:concurrent-futures / concurrent-futures-ktx | 1.1.0 | Apache-2.0 |
| androidx.cursoradapter:cursoradapter / customview / drawerlayout / interpolator / loader / viewpager | 1.0.0 | Apache-2.0 |
| androidx.savedstate:savedstate / savedstate-ktx | 1.2.1 | Apache-2.0 |
| androidx.startup:startup-runtime | 1.1.1 | Apache-2.0 |
| androidx.vectordrawable:vectordrawable / vectordrawable-animated | 1.1.0 | Apache-2.0 |
| androidx.versionedparcelable:versionedparcelable | 1.1.1 | Apache-2.0 |
| com.google.auto.value:auto-value-annotations | 1.6.3 | Apache-2.0(親 POM auto-parent) |
| com.google.guava:listenablefuture | 1.0 | Apache-2.0(親 POM guava-parent) |
| org.jetbrains.kotlin:kotlin-stdlib | 2.0.21 | Apache-2.0 |
| org.jetbrains:annotations | 23.0.0 | Apache-2.0 |
| org.jspecify:jspecify | 1.0.0 | Apache-2.0 |
| androidx.compose:compose-bom | 2024.10.00 | Apache-2.0 |
| androidx.compose.runtime:runtime / runtime-android / runtime-saveable / runtime-saveable-android | 1.7.4 | Apache-2.0 |
| androidx.compose.ui:ui / ui-android / ui-geometry / ui-geometry-android / ui-graphics / ui-graphics-android / ui-text / ui-text-android / ui-unit / ui-unit-android / ui-util / ui-util-android | 1.7.4 | Apache-2.0 |
| androidx.compose.foundation:foundation / foundation-android / foundation-layout / foundation-layout-android | 1.7.4 | Apache-2.0 |
| androidx.compose.animation:animation / animation-android / animation-core / animation-core-android | 1.7.4 | Apache-2.0 |
| androidx.compose.material:material-icons-core / material-icons-core-android / material-ripple / material-ripple-android | 1.7.4 | Apache-2.0 |
| androidx.compose.material3:material3 / material3-android | 1.3.0 | Apache-2.0 |
| androidx.collection:collection / collection-jvm / collection-ktx | 1.4.4 | Apache-2.0 |
| androidx.core:core / core-ktx | 1.13.1 | Apache-2.0 |
| androidx.autofill:autofill | 1.0.0 | Apache-2.0 |
| androidx.customview:customview-poolingcontainer | 1.0.0 | Apache-2.0 |
| androidx.emoji2:emoji2 | 1.3.0 | Apache-2.0 |
| androidx.graphics:graphics-path | 1.0.1 | Apache-2.0 |
| androidx.profileinstaller:profileinstaller | 1.3.1 | Apache-2.0 |
| org.jetbrains.kotlin:kotlin-stdlib-common | 2.0.21 | Apache-2.0 |

## Android 側(テストのときだけ使う物)

APK には入りません。junit 4.13.2(EPL-1.0)と hamcrest-core 1.3 は、作者の判断でテスト専用の例外として使っています。ライセンスは 2026-11-24 と 11-26 に POM で確かめました。

| パッケージ | 版 | ライセンス |
|---|---|---|
| junit:junit | 4.13.2 | EPL-1.0 |
| org.hamcrest:hamcrest-core | 1.3 | BSD-3-Clause(New BSD License、親 POM hamcrest-parent) |
| com.vaadin.external.google:android-json | 0.0.20131108.vaadin1 | Apache-2.0(AOSP の org.json を切り出した物) |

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
