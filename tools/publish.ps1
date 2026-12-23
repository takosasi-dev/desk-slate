# 配る一式を dist\ に作る: PC 側(.NET 同梱のフォルダと zip)と端末側の APK。版は android\app\build.gradle.kts の versionName。
# PC のフォルダは版に関係なく dist\<名前>-win-x64(ファイアウォールの許可やショートカットが exe の場所に付くため)。zip の名前と中のフォルダ名だけ版を付ける。
# Windows PowerShell 5.1 で動く書き方にする(このファイルは BOM 付き)。zip は .NET の ZipFile で作る(Compress-Archive は区切りが「\」になる)。
# PC のフォルダは App を直下、SensorHost を sensorhost\、Probe を probe\ に分ける(DLL を重ねない)。
# -Dist は出す先(既定は dist\)。dist の App が動いている間は、止めずに別の場所へ出して確かめるときに使う。
param(
    [switch]$SkipPc,
    [switch]$SkipAndroid,
    [string]$Dist = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dist')
)
$ErrorActionPreference = 'Stop'
$App = 'DeskSlate'
$root = Split-Path -Parent $PSScriptRoot
$gradle = Get-Content -Raw -Encoding UTF8 (Join-Path $root 'android\app\build.gradle.kts')
if ($gradle -notmatch 'versionName\s*=\s*"([^"]+)"') { throw 'versionName が見つかりません' }
$version = $Matches[1]
$dist = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Dist) # 相対で渡されても絶対にする
New-Item -ItemType Directory -Force $dist | Out-Null
$made = @()

if (-not $SkipPc) {
    $name = "$App-v$version-win-x64"
    $folder = Join-Path $dist "$App-win-x64"
    # 動いている exe があると消しかけで止まり、使っている一式を壊す。消す前に断る(止めるのは使っている人)
    # 管理者で動く SensorHost は、昇格していない側から Path が見えない。名前が同じで Path の見えない物も、ここにある物とみなして断る
    $running = @(Get-Process -ErrorAction SilentlyContinue | Where-Object {
        if ($_.Path) { $_.Path.StartsWith($folder + '\', [StringComparison]::OrdinalIgnoreCase) }
        else { @("$App.App", "$App.SensorHost", "$App.Probe") -contains $_.ProcessName }
    })
    if ($running.Count -gt 0) {
        throw "$folder の exe が動いています(PID $(($running | ForEach-Object { $_.Id }) -join ', '))。終了してから流すか、-Dist で別の場所に出してください"
    }
    if (Test-Path $folder) { Remove-Item -Recurse -Force $folder }
    # 重なりを作らない: App はフォルダの直下、SensorHost は sensorhost\(App の SensorTask がそこから起動する。利用者に書ける場所ではタスクを登録しない)、
    # Probe は probe\ の下。SensorHost を 1 つの exe にしない(中の DLL を利用者の一時フォルダへ展開し、管理者がそれを読むことになるため)。同じフォルダに続けて publish すると WindowsBase.dll などを中継ぎの物で上書きしうる
    $targets = @(
        @{ Proj = "$App.App"; Out = $folder; Extra = @() },
        @{ Proj = "$App.SensorHost"; Out = (Join-Path $folder 'sensorhost'); Extra = @() },
        @{ Proj = "$App.Probe"; Out = (Join-Path $folder 'probe'); Extra = @() }
    )
    foreach ($t in $targets) {
        if (Test-Path $t.Out) { Remove-Item -Recurse -Force $t.Out }
        & dotnet publish (Join-Path $root "pc\src\$($t.Proj)\$($t.Proj).csproj") -c Release -r win-x64 --self-contained true -o $t.Out -nologo -v q @($t.Extra)
        if ($LASTEXITCODE -ne 0) { throw "$($t.Proj) の publish に失敗しました" }
    }
    foreach ($doc in 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'README.md', 'README.en.md') {
        Copy-Item (Join-Path $root $doc) $folder
    }
    # ライセンスの本文。.NET のランタイムが取り込んでいる物の告知は、同梱した版のパッケージから写す(無ければ止まる)
    Copy-Item -Recurse (Join-Path $root 'licenses') $folder
    $runtime = (Get-Content -Raw (Join-Path $folder "$App.App.runtimeconfig.json") | ConvertFrom-Json).runtimeOptions.includedFrameworks | Where-Object { $_.name -eq 'Microsoft.NETCore.App' }
    $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
    Copy-Item (Join-Path $packages "microsoft.netcore.app.runtime.win-x64\$($runtime.version)\THIRD-PARTY-NOTICES.TXT") (Join-Path $folder 'licenses\dotnet-THIRD-PARTY-NOTICES.txt')
    # README から指す導入手順・安全の説明・絵も入れる(zip の中でリンクが切れないように)
    New-Item -ItemType Directory -Force (Join-Path $folder 'docs') | Out-Null
    Copy-Item (Join-Path $root 'docs\*.md'), (Join-Path $root 'docs\hero.png') (Join-Path $folder 'docs')
    Copy-Item -Recurse (Join-Path $root 'docs\images') (Join-Path $folder 'docs')
    $zip = Join-Path $dist "$name.zip"
    if (Test-Path $zip) { Remove-Item -Force $zip }
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    # 区切りを「/」にして 1 つずつ入れる(5.1 の CreateFromDirectory は「\」で書く)
    $archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in Get-ChildItem -Recurse -File $folder) {
            $entry = $name + '/' + $file.FullName.Substring($folder.Length + 1).Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally {
        $archive.Dispose()
    }
    $made += $zip
}

if (-not $SkipAndroid) {
    # いつも release を配る(debug は、古い端末では画面の動きが目に見えて重い)。鍵は build.gradle.kts が決める(当面デバッグ用の物)。
    # 正式な鍵は、gradle が環境変数を読む作りで、かつ環境変数を渡したときだけ使う
    $keyVar = $App.ToUpperInvariant() + '_KEYSTORE'
    $signed = [bool][Environment]::GetEnvironmentVariable($keyVar) -and $gradle.Contains($keyVar)
    Push-Location (Join-Path $root 'android')
    try {
        & .\gradlew.bat --no-daemon -q :app:assembleRelease
        # 前のビルドの daemon が残っていると、中間のファイルをつかんでいて上書きできない事がある
        if ($LASTEXITCODE -ne 0) { throw 'APK のビルドに失敗しました(「別のプロセスが使用中」なら、android で .\gradlew.bat --stop を実行してからやり直す)' }
    } finally {
        Pop-Location
    }
    $built = Get-ChildItem (Join-Path $root 'android\app\build\outputs\apk\release') -Filter '*.apk' | Select-Object -First 1
    if (-not $built) { throw 'APK(release)が見つかりません' }
    $apk = Join-Path $dist "$App-v$version-android.apk"
    Copy-Item $built.FullName $apk -Force
    if (-not $signed) { Write-Host 'APK は debug の鍵で署名しています(仮)' }
    $made += $apk
}

foreach ($f in $made) {
    $hash = (Get-FileHash -Algorithm SHA256 $f).Hash.ToLowerInvariant()
    Write-Host ("{0}  {1}" -f $hash, (Split-Path -Leaf $f))
}
