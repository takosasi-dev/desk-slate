# リポジトリの検査(仕様書 AC-43 の一部)。違えば終了コード 1。直さずに並べるだけ。
# - exe と apk(aab も)が、今の木にも、これまでのどのコミット(全部の枝)にも入っていない
# - git log --format="%an <%ae>" の全行が GitHub公開ルール §0 のアドレス
# - FR-33 の 9 つのファイルがある(中身は見ない)
# Windows PowerShell 5.1 で動く書き方にする(このファイルは BOM 付き)。
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$expected = 'takosasi-dev <191810276+takosasi-dev@users.noreply.github.com>'
$binary = '\.(exe|apk|aab)$'
$bad = @()

function Invoke-Git {
    $out = & git -c safe.directory=* -c core.quotepath=false -C $root @args
    if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') に失敗しました" }
    $out
}

$files = @(Invoke-Git ls-files)
$docs = 'README.md', 'README.en.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'CHANGELOG.md', 'docs/setup.ja.md', 'docs/setup.en.md', 'docs/security.ja.md', 'docs/security.en.md'
$absent = @($docs | Where-Object { $files -cnotcontains $_ })
foreach ($f in $absent) { $bad += "FR-33 のファイルが無い: $f" }
if ($absent.Count -eq 0) { Write-Host "OK  FR-33 の $($docs.Count) 個のファイルがある" }

$tree = @($files | Where-Object { $_ -match $binary })
$history = @(Invoke-Git log --all --diff-filter=A --name-only --format= | Where-Object { $_ -match $binary } | Sort-Object -Unique)
foreach ($f in $tree) { $bad += "今の木に入っている: $f" }
foreach ($f in $history | Where-Object { $tree -notcontains $_ }) { $bad += "過去のコミットに入っている: $f" }
if ($tree.Count -eq 0 -and $history.Count -eq 0) { Write-Host 'OK  exe と apk はどのコミットにも無い' }

$authors = @(Invoke-Git log '--format=%an <%ae>')
$others = @($authors | Where-Object { $_ -ne $expected } | Group-Object | ForEach-Object { "$($_.Name)($($_.Count) 件)" })
foreach ($o in $others) { $bad += "作者が違う: $o" }
if ($others.Count -eq 0) { Write-Host "OK  作者は全 $($authors.Count) 件が $expected" }

if ($bad.Count -gt 0) {
    $bad | ForEach-Object { Write-Host "NG  $_" }
    exit 1
}
Write-Host 'リポジトリの検査: すべて OK'
