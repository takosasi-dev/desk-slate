# 外部タイルの書き方

自作のツールが決まったフォルダに JSON のファイルを 1 つ置くと、DeskSlate がそれを読んで、端末のダッシュボードのタイルにします。ファイルを書ければ、言語は問いません。DeskSlate が止まっている間に書いても構いません。

- 出せるのは、題・文字・数・単位・状態だけです。ファイルの中身で PC が動くことはありません(ボタンや URL は出せません)。
- 置いただけでは端末に出ません。DeskSlate の「ダッシュボード」→「ページとタイル」で、種類「外部」のタイルとして足した物だけが出ます。
- DeskSlate は読むだけです。置いたファイルを書き換えたり消したりしません。

## 置く場所

`%APPDATA%\DeskSlate\ext\<名前>.json`

- `<名前>` は、半角の英小文字・数字・ハイフンで 1〜32 文字です(例: `backup.json`、`print-queue.json`)。1 つのツールが 1 つのファイルを持ちます。
- ほかの名前のファイル、下のフォルダ、リンク(シンボリック リンクなど)は読みません。
- 読むのは名前の順で 16 個までです。
- フォルダは DeskSlate が起動した時に作ります。「ダッシュボード」→「外部タイル」の「フォルダを開く」で開けます。

## ファイルの形

UTF-8 の JSON です(BOM はあっても無くても構いません)。64 KiB までです。

```json
{
  "schema": 1,
  "title": "TaskDeck",
  "updatedAt": "2026-11-24T10:30:00+09:00",
  "ttlSec": 120,
  "tiles": [
    { "id": "today", "title": "今日のタスク", "text": "残り 3 件", "state": "ok" },
    { "id": "overdue", "title": "期限切れ", "value": 1, "unit": "件", "state": "warn" }
  ]
}
```

| 項目 | 決まり |
|---|---|
| `schema` | `1` |
| `title` | ツールの名前。1〜20 文字 |
| `updatedAt` | 書いた時刻。時差(`+09:00` か `Z`)の付いた ISO 8601 の日時。PC の時計より 5 分を超えて先の時刻は通りません |
| `ttlSec` | 値を出してよい秒数。10〜86400 の整数。`updatedAt` からこの秒数を過ぎると、タイルは「更新が止まっています」に変わります |
| `tiles` | 1〜16 個 |
| `tiles[].id` | 半角の英小文字・数字・ハイフンで 1〜32 文字。同じファイルの中で重ならないこと。ページに足したタイルはこの `id` で結び付くので、後から変えないでください |
| `tiles[].title` | タイルの題。1〜20 文字 |
| `tiles[].text` | 出す文字。80 文字まで。無くてもよい |
| `tiles[].value` | 出す数。無くてもよい。`text` と両方あれば、`value` と `unit` を大きく、`text` を小さく出します |
| `tiles[].unit` | 数の単位。8 文字まで。無くてもよい |
| `tiles[].state` | `ok`(普通)・`warn`(注意)・`bad`(異常)・`unknown`(まだ分からない)。無ければ `ok` |

- 文字の数は、見た目の 1 文字で数えます。改行やタブは空白 1 つに変わります。
- 知らない項目は無視します。
- 決まりに合わない所が 1 つでもあれば、ファイルの全体を使いません。前に読めた中身があれば、それが古くなるまで出し続けます。

## 置き方

**同じフォルダの一時ファイルに書いてから、名前を変えて置き換えてください。** 直接書くと、書いている途中を読まれることがあります。一時ファイルの名前は `.json` で終わらない物にします(下の例は `.tmp`)。

- 値が変わらなくても、`updatedAt` を新しくして書き直してください。`ttlSec` は、書く間隔の 2〜4 倍が目安です。
- 書き直すと、ふつうは 2 秒以内、遅くても 6 秒ほどで端末の値が変わります。1 秒に何度も書いても、読むのは 1 秒に 1 回までです。
- DeskSlate がちょうど読んでいる一瞬は、名前の変更が断られることがあります(「アクセスが拒否されました」)。ずっと動くツールなら、そこで止めずに次の回でまた書いてください。

## 例

どれも、このまま動かすと 2 つのタイルを持つファイルを 1 つ置きます。

### PowerShell

30 秒ごとに書き続けます。止めるには Ctrl+C を押します。

```powershell
# uptime.ps1: PC を起動してからの時間
$folder = Join-Path $env:APPDATA 'DeskSlate\ext'
New-Item $folder -ItemType Directory -Force | Out-Null
$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime
while ($true) {
    $json = @{
        schema    = 1
        title     = '稼働時間'
        updatedAt = Get-Date -Format o
        ttlSec    = 120
        tiles     = @(
            @{ id = 'hours'; title = '起動してから'; value = [math]::Round(((Get-Date) - $boot).TotalHours, 1); unit = '時間' }
            @{ id = 'since'; title = '起動した時刻'; text = $boot.ToString('M/d HH:mm') }
        )
    } | ConvertTo-Json -Depth 3
    [IO.File]::WriteAllText("$folder\uptime.tmp", $json)
    Move-Item "$folder\uptime.tmp" "$folder\uptime.json" -Force
    Start-Sleep 30
}
```

- 日本語を含むので、`uptime.ps1` は「UTF-8(BOM 付き)」で保存してください。Windows PowerShell 5.1 は、BOM の無い UTF-8 を別の文字コードとして読みます。
- 動かすのは `powershell -ExecutionPolicy Bypass -File uptime.ps1` です。
- `Out-File` と `Set-Content` は、Windows PowerShell 5.1 では何も指定しないと UTF-8 で書きません。上の `[IO.File]::WriteAllText` は UTF-8 で書きます。

### Python

1 回書いて終わります。タスク スケジューラなどで 1 時間ごとに動かします。

```python
# year.py: 今年の残りの日数
import json
import os
from datetime import date, datetime
from pathlib import Path


def put_tiles(source, title, ttl_sec, tiles):
    folder = Path(os.environ["APPDATA"], "DeskSlate", "ext")
    folder.mkdir(parents=True, exist_ok=True)
    data = {
        "schema": 1,
        "title": title,
        "updatedAt": datetime.now().astimezone().isoformat(),
        "ttlSec": ttl_sec,
        "tiles": tiles,
    }
    temp = folder / f"{source}.tmp"
    temp.write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")
    temp.replace(folder / f"{source}.json")


today = date.today()
left = (date(today.year + 1, 1, 1) - today).days
put_tiles("year", "今年", 7200, [
    {"id": "left", "title": "残り", "value": left, "unit": "日", "state": "warn" if left <= 10 else "ok"},
    {"id": "week", "title": "今週", "text": f"{today.isocalendar()[1]} 週目"},
])
```

- 動かすのは `python year.py` です。

### C#

自分のアプリから、値が変わった所で `DeskSlateTiles.Put` を呼ぶ形です。

```csharp
// build.cs: ビルドの結果
using System.Text.Json.Nodes;

DeskSlateTiles.Put("build", "ビルド", ttlSec: 3600,
    new JsonObject { ["id"] = "last", ["title"] = "最後のビルド", ["text"] = $"成功 {DateTime.Now:HH:mm}" },
    new JsonObject { ["id"] = "warnings", ["title"] = "警告", ["value"] = 2, ["unit"] = "件", ["state"] = "warn" });

static class DeskSlateTiles
{
    public static void Put(string source, string title, int ttlSec, params JsonNode[] tiles)
    {
        var folder = Path.Combine(Environment.GetEnvironmentVariable("APPDATA")!, "DeskSlate", "ext");
        Directory.CreateDirectory(folder);
        var file = new JsonObject
        {
            ["schema"] = 1,
            ["title"] = title,
            ["updatedAt"] = DateTimeOffset.Now,
            ["ttlSec"] = ttlSec,
            ["tiles"] = new JsonArray(tiles),
        };
        var temp = Path.Combine(folder, source + ".tmp");
        File.WriteAllText(temp, file.ToJsonString());
        File.Move(temp, Path.Combine(folder, source + ".json"), overwrite: true);
    }
}
```

- この 1 つのファイルだけで試すなら、.NET 10 の SDK で `dotnet run build.cs` です。

## 出ないとき

「ダッシュボード」→「外部タイル」に、ファイルごとの読んだ結果が出ます。

| 結果 | 見る所 |
|---|---|
| (行が無い) | 名前が形に合っていない(大文字・空白・`_`・33 文字以上)、下のフォルダに置いた、「外部タイルを使う」がオフ |
| 大きすぎます(64 KiB まで) | ファイルの大きさ |
| JSON として読めません | 書きかけのファイル、UTF-8 でない文字コード |
| schema が 1 ではありません | `"schema": 1` があるか |
| updatedAt が読めないか、先の時刻です | 時差(`+09:00` か `Z`)が付いているか、PC の時計より先になっていないか |
| 形が合いません(項目の名前) | 括弧の中の項目を、上の表と比べる。`tiles[1]` は 2 つ目のタイルです |
| 更新が止まっています | 書くツールが動いているか、`ttlSec` が短すぎないか |
| ファイルがありません | 前にあったファイルが消えた |
| 読めません | ほかのプログラムがファイルを開いたままにしている |
| 多すぎるため読んでいません | フォルダの中のファイルが 16 個を超えている |

端末のタイルに「ファイルにこのタイルがありません」と出たら、ページに足した後で `id` が変わっています。「ページとタイル」でそのタイルを選び、「ファイルとタイル」で選び直してください。
