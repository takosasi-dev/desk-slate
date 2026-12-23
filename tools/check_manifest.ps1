# マニフェストの検査(仕様書 AC-39・AC-40)。ビルドの後に流す。違えば終了コード 1。
# - AC-39(INV-13): 端末側の merged manifest の uses-permission(uses-permission-sdk-23 も)が、INTERNET・ACCESS_NETWORK_STATE・CAMERA・VIBRATE と、
#   androidx.core が足す自分のアプリだけの DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION(2026-11-25 に決めた例外)だけであること。先に gradlew assembleRelease。
# - AC-40(INV-1): 配る dist\DeskSlate-win-x64 の DeskSlate.App.exe に埋め込んだマニフェストが asInvoker、DeskSlate.SensorHost.exe が requireAdministrator。先に tools\publish.ps1(-Dist で別の場所に出したら同じ -Dist を渡す)。
#   (bin の exe と、ソースの app.manifest は DeskSlate.Platform.Tests の InspectionTests が見る)
# Windows PowerShell 5.1 で動く書き方にする(このファイルは BOM 付き)。
param(
    [switch]$SkipAndroid,
    [switch]$SkipPc,
    [string]$Dist = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dist')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$bad = @()

if (-not $SkipAndroid) {
    $allowed = @(
        'android.permission.ACCESS_NETWORK_STATE',
        'android.permission.CAMERA',
        'android.permission.INTERNET',
        'android.permission.VIBRATE',
        'io.github.takosasidev.deskslate.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION'
    )
    # 置き場所は AGP の版で変わるので探す(merged_manifest・merged_manifests・packaged_manifests)
    $inter = Join-Path $root 'android\app\build\intermediates'
    $files = @()
    if (Test-Path $inter) {
        $files = @(Get-ChildItem -Recurse -File -Filter 'AndroidManifest.xml' $inter | Where-Object { $_.FullName -match '\\(merged_manifests?|packaged_manifests)\\' })
    }
    if ($files.Count -eq 0) {
        $bad += "merged manifest が無い($inter。先に gradlew assembleRelease)"
    }
    foreach ($f in $files) {
        [xml]$xml = Get-Content -Raw -Encoding UTF8 $f.FullName
        $names = @($xml.manifest.ChildNodes | Where-Object { $_.LocalName -like 'uses-permission*' } |
            ForEach-Object { $_.GetAttribute('name', 'http://schemas.android.com/apk/res/android') } | Sort-Object -Unique)
        $extra = @($names | Where-Object { $allowed -notcontains $_ })
        $missing = @($allowed | Where-Object { $names -notcontains $_ })
        $rel = $f.FullName.Substring($root.Length + 1)
        if ($extra.Count -gt 0) { $bad += "$rel に決めていない権限: $($extra -join ', ')" }
        if ($missing.Count -gt 0) { $bad += "$rel に権限が無い: $($missing -join ', ')" }
        if ($extra.Count -eq 0 -and $missing.Count -eq 0) { Write-Host "OK  $rel(uses-permission $($names.Count) 個)" }
    }
}

if (-not $SkipPc) {
    $folder = Join-Path $Dist 'DeskSlate-win-x64'
    foreach ($pair in @(@('DeskSlate.App.exe', 'asInvoker'), @('sensorhost\DeskSlate.SensorHost.exe', 'requireAdministrator'))) {
        $exe = Join-Path $folder $pair[0]
        if (-not (Test-Path $exe)) {
            $bad += "$exe が無い(先に tools\publish.ps1)"
            continue
        }
        # 埋め込みのマニフェストは UTF-8 の文字のまま exe に入っている。Latin1 で 1 バイト 1 文字に読む
        $text = [System.Text.Encoding]::GetEncoding(28591).GetString([System.IO.File]::ReadAllBytes($exe))
        # 同じ値が 2 回読めることがある(中の DLL のマニフェスト)。重なりを除いて 1 種類か見る
        $levels = @([regex]::Matches($text, 'requestedExecutionLevel\s+level="(\w+)"') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
        if ($levels.Count -eq 1 -and $levels[0] -eq $pair[1]) {
            Write-Host "OK  $($pair[0]) は $($pair[1])"
        } else {
            $bad += "$($pair[0]) の requestedExecutionLevel が「$($levels -join ', ')」($($pair[1]) のはず)"
        }
    }
}

if ($bad.Count -gt 0) {
    $bad | ForEach-Object { Write-Host "NG  $_" }
    exit 1
}
Write-Host 'マニフェストの検査: すべて OK'
exit 0
