# DeskSlate のプロトコル

端末(Android)と PC(Windows)の間のやり取りの決まりです。プロトコルの版は 1 です。

PC 側の実装は `pc\src\DeskSlate.Core`(`FrameCodec.cs` `LinkMessages.cs` `Messages.cs` `PadEvent.cs` ほか)と `pc\src\DeskSlate.Link`、端末側の実装は `android\link` と `android\app` の `Protocol.kt` です。両側が同じバイト列を作ることは、[`docs/test-vectors/`](test-vectors/) のテストベクタで確かめています。

接続とペアリングの決まりは、同じ作者の [TabSpan](https://github.com/takosasi-dev/tab-span) と同じ形にしています(ポート・探索の合言葉・`Hello` の中身が違います)。

## 目次

1. [つなぎ方](#1-つなぎ方)
2. [枠](#2-枠)
3. [接続とペアリングのメッセージ](#3-接続とペアリングのメッセージ)
4. [機能のメッセージ](#4-機能のメッセージ)
5. [断るときの決まり](#5-断るときの決まり)
6. [バイナリのメッセージ](#6-バイナリのメッセージ)
7. [機能ごとの振る舞い](#7-機能ごとの振る舞い)
8. [実装で決めた事](#8-実装で決めた事)
9. [テストベクタ](#9-テストベクタ)

## 1. つなぎ方

| 項目 | 決まり |
|---|---|
| 待ち受け | PC が TCP で待つ。ポートの既定は 47816。LAN の接続がオフ(既定)なら `127.0.0.1` だけ、オンなら全部のアドレスで待つ |
| USB | PC が `adb reverse tcp:47816 tcp:<待ち受けのポート>` を張り、端末はいつも `127.0.0.1:47816` につなぐ(PC が待ち受けのポートを変えても、端末側の番号は変わらない) |
| 暗号 | TLS 1.2 か 1.3。PC の証明書は ECDSA P-256 の自己署名(10 年)で、PC の利用者の DPAPI で守った `identity.bin` に置く |
| PC の確かめ | 端末はペアリングのときだけ PC の証明書(DER)を受け入れて控える。その後は TLS の確立の中で DER の SHA-256(指紋)を比べ、合わなければ何も送らずに閉じる |
| LAN の探索 | 端末が UDP で `DESKSLATE-DISCOVER 1 <deviceId>` を `255.255.255.255:47816` へ 500 ms おきに 3 回送り(PC の探索の口も、いつも UDP の 47816)、最後から 1 秒待つ。PC はペアリングした端末からの問い合わせにだけ、送り元へ `DESKSLATE-HERE 1 <pcInstanceId> <tcpPort>` を返す。512 バイトを超える・形が合わない・台帳に無い問い合わせには黙る。PC からは同報しない |
| 端末が試す順 | USB(`127.0.0.1`)→ 前回つながったアドレス → 手で入れたアドレス → LAN の探索 |
| 同時の接続 | 1 台だけ。別の端末の `Hello` には `HelloAck(ok=false, reason=busy)`。同じ端末がつなぎ直してきた時は、前のセッションを閉じて入れ替わる(3 秒まで待つ) |
| 認証の失敗 | 同じアドレスから 5 回続けて失敗すると、60 秒の間 TLS の確立の直後に `Bye(blocked)` を送って閉じる |
| 認証の前の上限 | 枠の中身は 64 KiB まで、読み飛ばす知らない `type` は 8 個まで、待つのは全部で 10 秒。同じアドレスからの接続は同時に 8 本まで(USB は数えない。超えた分は TLS も始めずに閉じる)。0.2.0 から |

## 2. 枠

すべてのメッセージは、次の枠で送ります。

```
[type: u8][len: u32 ビッグエンディアン][payload: len バイト]
```

- `len` の上限は 4 MiB(4,194,304)、PC が認証の前に受ける枠は 64 KiB(65,536)。超えていたら、中身を読まずに接続を閉じる。
- payload は、断りが無ければ UTF-8 の JSON。キーは camelCase、値が null の項目は書かない。
- 知らない `type` の枠は読み飛ばす。
- 認証の前に読めない枠が来たら、接続を閉じて認証の失敗として数える。
- バイナリの中の整数は、すべてビッグエンディアン。

## 3. 接続とペアリングのメッセージ

| type | 名前 | 向き | payload |
|---|---|---|---|
| 0x01 | Hello | 端末 → PC | `{ protocolVersion, app, deviceId, token?, deviceName, appVersion, screen: { widthPx, heightPx, densityDpi } }`。`app` は `"deskslate"`。`token` はペアリングで受けた 32 バイトの Base64 |
| 0x02 | HelloAck | PC → 端末 | `{ ok, reason?, pcInstanceId, pcName, appVersion, touchEnabled, port? }`。`reason` は `version` `auth` `busy`。`touchEnabled` は DeskSlate ではいつも `false`。`port` は PC の待ち受けの番号で、通した時だけ付ける(0.2.0 から。USB の口の番号はいつも同じなので、端末は LAN でつなぐ番号をここで知る) |
| 0x03 | PairRequest | 端末 → PC | `{ protocolVersion, deviceId, deviceName, clientNonce }`(16 バイトの Base64)。`deviceId` は空白の無い ASCII で 64 字まで(端末は UUID を送る)。PC は `deviceName` から制御文字と向きを変える字を除き、64 字までで使う |
| 0x04 | PairChallenge | PC → 端末 | `{ pcInstanceId, pcName, serverNonce }`(16 バイトの Base64) |
| 0x05 | PairAccept | PC → 端末 | `{ token }`(32 バイトの Base64) |
| 0x06 | PairReject | PC → 端末 | `{ reason }`。`version` `usb_only` `not_accepting` `busy` `full` `denied` |
| 0x30 | Ping | PC → 端末 | バイナリ 8 バイト `[t1: i64]`(PC の時計、マイクロ秒) |
| 0x31 | Pong | 端末 → PC | バイナリ 16 バイト `[t1: i64][t2: i64]`(t2 は端末の時計) |
| 0x3F | Bye | 双方 | `{ reason }`(例: `shutdown` `blocked`) |
| 0x40 | Notice | PC → 端末 | `{ kind, value }`。DeskSlate が使うのは `kind: "panic"`(`value` は真偽) |

### 認証

- `protocolVersion` が 1 でない、または `app` が無い・`"deskslate"` でない `Hello` には、トークンを見る前に `HelloAck(ok=false, reason=version)` を返す(認証の失敗には数えない)。
- トークンが合わなければ `HelloAck(ok=false, reason=auth)`。PC はトークンの SHA-256 だけを台帳(`devices.json`、10 台まで)に持つ。
- 認証が済むまで、PC は `HelloAck` `Pair*` `Bye` のほかを送らず、機能のメッセージを 1 つも実行しない。
- 認証の後、PC は 1 秒ごとに `Ping` を送り、5 秒の間 `Pong` もほかのメッセージも来なければ切る。端末も、5 秒の間 PC から何も届かなければ切ってつなぎ直す。
- PC は `Bye` を送った後、端末が閉じるのを 1 秒まで待つ(その間に届いた枠は読み捨てる。読み残したまま閉じると、送った `Bye` も捨てられるため)。

### ペアリング

1. 端末が `PairRequest` を送る。PC は、送り元が `127.0.0.1`(USB)でなければ `usb_only`、PC の画面で「端末を追加」を開いていなければ `not_accepting`、ほかのペアリングの途中なら `busy`、台帳が 10 台で埋まっていれば `full` で断る。
2. PC が `PairChallenge` を返す。
3. 両側が 6 桁を計算して画面に出す: `SHA-256(PC の証明書の DER ‖ deviceId の UTF-8 ‖ clientNonce ‖ serverNonce)` の先頭 4 バイトをビッグエンディアンの u32 として 1,000,000 で割った余りを、0 埋めの 6 桁にする。
4. 利用者が見比べて PC 側で許可すると `PairAccept`、拒否すると `PairReject(denied)`。

## 4. 機能のメッセージ

| type | 名前 | 向き | payload |
|---|---|---|---|
| 0x41 | Reject | PC → 端末 | `{ forType, reason }`。`forType` は断ったメッセージの type の番号(10 進の数) |
| 0x50 | Features | PC → 端末 | `{ panel, mixer, dashboard, scan, pad, panic, typeText?, typeEnter?, clipRead? }`(すべて真偽)。後ろの 3 つは真の時だけ書く(下の「端末で打つ」) |
| 0x51 | PanelLayout | PC → 端末 | `{ pages: [ { id, name, rows, cols, folder?, buttons: [ { id, row, col, label, color, icon?, hold?, onLabel?, onColor?, onIcon?, art?, long?, dial?, turn?, mid? } ] } ] }`。`hold` は押している間だけ効くボタン(キーと、マイクを切る)、`long` は長く押した時の動作のあるボタン、`dial` は音量のつまみ、`turn` はキーのつまみ、`mid` は真ん中から上下へ振れるつまみ(いつも `dial` と一緒)、`folder` はフォルダのページで、どれも真の時だけ書く。`on*` は状態が真の間の見た目、`art` はボタンの絵の印(下の「パネル」) |
| 0x52 | ButtonPress | 端末 → PC | `{ buttonId, pressId, long? }`。`long` は長く押した時で、真の時だけ書く(下の「パネル」) |
| 0x53 | ButtonResult | PC → 端末 | `{ pressId, ok, reason?, detail? }` |
| 0x54 | ShowPage | PC → 端末 | `{ pageId, force?, back? }`。`force` が真なら「ページへ移る」のボタンからの物、`back` が真なら離れた時に戻すページ(下の「前面のアプリに合わせる」) |
| 0x55 | ButtonLive | PC → 端末 | `{ values: { "<ボタンの ID>": "<短い文字>" }, states?: { "<ボタンの ID>": 真偽 }, levels?: { "<ボタンの ID>": 数 } }`。ボタンに出す値と状態(真 = 点いている)と、量(つまみの音量 0〜100、タイマーの残り 1〜100 %。−1 = 無い)。変わったボタンだけを載せる。`values` はいつも書く(変わった値が無ければ `{}`) |
| 0x56 | ShowTab | PC → 端末 | `{ tab }`。`panel` `mixer` `dashboard` `scan` `pad` のどれか |
| 0x57 | ButtonHold | 端末 → PC | `{ buttonId, pressId, down }`。押している間だけ効くボタン(下の「パネル」) |
| 0x58 | NowPlaying | PC → 端末 | `{ title, artist, playing, positionMs?, durationMs?, artId?, canSeek? }`。`canSeek` は位置を移せる曲の時だけ `true`。再生中の曲。再生の情報が無い時は `title` が `""`(下の「再生中の曲」) |
| 0x59 | NowPlayingArt | PC → 端末 | バイナリ(下の 6)。ジャケットの絵 |
| 0x5A | MediaCommand | 端末 → PC | `{ command, positionMs? }`。`playPause` `next` `prev` `seek` のどれか。`seek` だけが `positionMs`(0 以上。移る先)を持つ |
| 0x5B | ButtonArt | PC → 端末 | バイナリ(下の 6)。ボタンの絵(exe のアイコンか、PC で選んだ画像) |
| 0x5C | TimerDone | PC → 端末 | `{ buttonId }`。そのタイマーの時間になった(下の「タイマー・つまみ・フォルダ」) |
| 0x5D | DialSet | 端末 → PC | `{ buttonId, volume }`。つまみをなぞって決めた音量(0〜100 の整数。差ではなく値そのもの) |
| 0x5E | DialTurn | 端末 → PC | `{ buttonId, steps }`。キーのつまみを、前に送ってから何段回したか(上が正の整数。0 は送らない) |
| 0x5F | AutoScreen | PC → 端末 | `{ dashPageId?, back?, restore? }`。前面のアプリに合わせて、ダッシュボードのページへ替わる・元の画面へ戻る(下の「前面のアプリに合わせる」) |
| 0x60 | MixerState | PC → 端末 | `{ master: { volume, muted }, rows: [ { key, name, volume, muted, active, art? } ], noDevice, device?, presets?: [ { id, name, device } ], currentPreset?, canUndo?, canSave?, outputs?: [ { id, name } ], output?, mic?: { muted } }` |
| 0x61 | MixerSet | 端末 → PC | `{ key, volume?, muted? }` |
| 0x62 | MixerPreset | 端末 → PC | `{ id }`。音量プリセットを当てる |
| 0x63 | MixerUndo | 端末 → PC | `{}`。直前に当てたプリセットの前へ戻す |
| 0x64 | MixerPresetSave | 端末 → PC | `{ name }`。今の音量を新しいプリセットとして保存する |
| 0x65 | MixerLevels | PC → 端末 | バイナリ(下の 6)。音の高さ |
| 0x66 | MixerOutput | 端末 → PC | `{ id }`。既定の再生デバイスを選ぶ |
| 0x67 | MixerWatch | 端末 → PC | `{ on }`(真偽)。端末がミキサーを出している |
| 0x70 | DashLayout | PC → 端末 | `{ pages: [ { id, name, tiles: [ { id, kind, title, unit?, size? } ] } ] }` |
| 0x71 | DashData | PC → 端末 | `{ at, tiles: { "<タイルの ID>": { state, value?, text?, since?, weather? } } }`。`weather` は天気のタイルだけ(下の「天気」) |
| 0x72 | DashAlert | PC → 端末 | `{ tileId, kind, text }` |
| 0x80 | ScanText | 端末 → PC | `{ scanId, format, text }` |
| 0x81 | ScanResult | PC → 端末 | `{ scanId, ok, reason? }` |
| 0x82 | PhotoBegin | 端末 → PC | `{ photoId, bytes, sha256 }` |
| 0x83 | PhotoChunk | 端末 → PC | バイナリ(下の 6) |
| 0x84 | PhotoEnd | 端末 → PC | `{ photoId }` |
| 0x85 | PhotoResult | PC → 端末 | `{ photoId, ok, reason?, fileName? }` |
| 0x86 | TextSend | 端末 → PC | `{ sendId, text, mode, enter? }`。`mode` は `type`(前面のアプリに打つ)か `clipboard`(PC のクリップボードに入れる)。`enter` は `type` の時だけ見る(無ければ偽) |
| 0x87 | TextResult | PC → 端末 | `{ sendId, ok, reason? }` |
| 0x88 | ClipboardGet | 端末 → PC | `{ requestId }`。端末のボタンを押した時だけ送る |
| 0x89 | ClipboardText | PC → 端末 | `{ requestId, ok, text?, reason? }`。文の無いクリップボード(絵など)は `ok = 真` で `text = ""` |
| 0x90 | PadInput | 端末 → PC | バイナリ(下の 6) |
| 0x91 | PadResult | PC → 端末 | `{ ok, reason }`(断ったときだけ) |

値の型:

| 項目 | 型 |
|---|---|
| `pressId` `scanId` `sendId` `requestId` | JSON の数(整数) |
| `artId` | JSON の数。セッションごとに 1 から、絵が変わるたびに 1 ずつ増やす u32 |
| `positionMs` `durationMs` | ミリ秒の整数。長さの分からない曲では書かない |
| `art` `onArt`(PanelLayout)・`art`(MixerState の行) | PNG の SHA-256 の先頭 16 桁(小文字の 16 進) |
| `outputs[].id` `output`(MixerState) | 再生デバイスの ID の SHA-256 の先頭 12 桁(小文字の 16 進)。本当の ID は送らない |
| `size`(DashLayout のタイル) | `small`(1×1 升) `wide`(2×1) `large`(2×2)。無ければ種類で決める(下の「ダッシュボード」) |
| `title` `artist`(NowPlaying) | 200 文字まで |
| `photoId` | JSON の数。1 から増やす u32(上限を超えたら 1 に戻る) |
| `detail` | 文字(例: `exit_code` の番号 `"3"`) |
| `at` `since` | ISO 8601 の文字(PC の時計) |
| `volume` | 0〜100 の整数 |
| `bytes` | 写真の全体の長さ(バイト) |
| `sha256` | 小文字の 16 進 64 文字 |
| `color` | `gray` `red` `orange` `yellow` `green` `teal` `blue` `purple` |
| `icon` `onIcon` | 記号の名前。`play` `pause` `next` `prev` `volumeUp` `volumeDown` `mute` `mic` `folder` `file` `web` `terminal` `code` `keyboard` `camera` `star` `home` `power` `micOff` `lock` `sleep` `pages` `text` `toggle` `layers` `monitor` `headphones` `chat` `mail` `calendar` `clock` `search` `copy` `paste` `save` `undo` `refresh` `trash` `settings` `game` `record` `image` `music` `bell` `bulb` `sun` `heart` `bolt` `sound` `stop` `timer` `stopwatch` `plus` `minus` `shuffle` `back` `close`。知らない名前は記号なしで出す。無ければ書かない(PC の設定の特別な値 `exe` と `img:<印>` は送らず、代わりに `art`・`onArt`) |
| `values`(ButtonLive) | 1 つ 20 文字まで。取れない値は `—`。空の文字 `""` は「このボタンの値を消す」 |
| `format` | ZXing の `BarcodeFormat` の名前(`EAN_13` `EAN_8` `UPC_A` `UPC_E` `CODE_128` `CODE_39` `ITF` `QR_CODE`) |
| `state`(DashData) | `ok` `warn` `bad` `unknown` `unavailable` |
| `kind`(DashAlert) | `monitor`(監視の状態が変わった)・`quake`(緊急地震速報(警報)を受けた) |
| `kind`(DashLayout のタイル) | `clock` `cpu` `memory` `disk` `net` `battery` `gpu` `cpuTemp` `gpuTemp` `fan` `monitor` `quakeList` `quakeBanner` `media` `ext` `weather` |

PC が受ける JSON は、必須の項目が無い物と、null を入れた物を読まずに捨てる。既にあるメッセージに足した項目(`typeText` `typeEnter` `clipRead` `on*` `art` `states` `levels` `folder` `dial` `turn` `mid` `back`)は、どれも無くてよい項目で、偽・無しの時は書かない(古い端末と同じ形のまま)。

`PanelLayout` に、ボタンの動作の種類と中身(開く対象・キー・打つ文字・スクリプトの場所・SHA-256・マルチアクションのステップ・exe の場所・音のファイル・デバイス)は入らない。端末は押されたボタンの ID を返すだけで、PC が自分の設定から動作を引く。`ButtonLive` に載るのは表示する値と状態だけで、値の出どころ(どの監視か・どのアプリか)は載らない。ラベルと値のほかに送るのは、ボタンの絵(exe のアイコンか、PC で選んだ画像の PNG)、再生中の曲(題・歌手・ジャケットの絵)、求められた時のクリップボードの文と、見せ方に要る印(`hold` `long` `dial` `turn` `mid` `folder`)と量(`levels`)。

## 5. 断るときの決まり

- 結果のメッセージを持つ操作(`ButtonPress` `ButtonHold`(最初の `down=true` だけ) `ScanText` `PhotoBegin`/`PhotoEnd` `PadInput` `TextSend` `ClipboardGet`)は、その結果のメッセージ(`ButtonResult` `ScanResult` `PhotoResult` `PadResult` `TextResult` `ClipboardText`)で `reason` を返す。
- 結果のメッセージを持たない `MixerSet`・`MixerPreset`・`MixerUndo`・`MixerPresetSave`・`MixerOutput`・`MediaCommand` は、`Reject(forType=0x61)`・`Reject(forType=0x62)`・`Reject(forType=0x63)`・`Reject(forType=0x64)`・`Reject(forType=0x66)`・`Reject(forType=0x5A)` で返す。`MixerPreset`・`MixerUndo`・`MixerPresetSave`・`MixerOutput` の門番は `MixerSet` と同じ(機能「ミキサー」・非常停止)。`MediaCommand` の門番はメディアのボタンと同じ(機能「パネル」・非常停止)。入力を送らないアプリが前面の時は、キーを送らずに再生中のアプリへ直に頼み、受けない時だけ `blocked_app` で断る(下の「再生中の曲」)。
- `TextSend` と `ClipboardGet` は機能「パッド」の操作。`TextSend(type)` は `allowKeyActions` が要り、入力を送らないアプリの対象。`TextSend(clipboard)` は読み取りのクリップボードと同じく設定なしで、入力を送らないアプリの対象にしない。`ClipboardGet` は `allowClipboardRead` が要り、入力を送らないアプリの対象にしない。
- `Reject` と `PadResult` は、同じ理由を 1 秒に 1 回までしか送らない。
- 理由が重なったときは、機能のオフ(`disabled`)→ 非常停止(`panic`)→ キー・文字を打つ・スクリプト・電源の動作のオフ(`disabled`)→ 入力を送らないアプリ(`blocked_app`)の順で、先の物を返す。
- 前面のアプリの exe 名が取れないときは、入力を送らないアプリが空でも、キー・文字を打つ・メディア・打ち込み・パッドを `blocked_app` で断る。
- 「DeskSlate の操作」のボタンは、非常停止の間も門番を通る(非常停止を入れるボタンは止める側のため)。そのうち「タブを開く」は実行器が `panic` で断る。
- 音量とマイク・電源は注入ではないので、入力を送らないアプリの対象にしない(非常停止は効く)。
- トグルは今の側の動作を、マルチアクションは各ステップの動作を、その動作の種類で門番に通し直す。

`reason` の値:

| 値 | 意味 |
|---|---|
| `disabled` | その機能、またはその種類の動作は、PC 側で切られている |
| `panic` | 非常停止の間 |
| `blocked_app` | 入力を送らないアプリが前面にある(または前面が分からない) |
| `unknown_button` | そのボタンは PC 側の設定に無い |
| `not_found` | 開く対象、スクリプトのファイル、移る先のページ、音量の対象(アプリ・マイク)が無い、PC のクリップボードを読めない、再生中のアプリが位置を移すのを受けない(`MediaCommand` の `seek`) |
| `not_approved` | スクリプトが未承認、または承認の後に中身が変わった |
| `busy` | 別のスクリプトが実行中、打ち込みの枠(マルチアクション・文字を打つ・キーの動作・読み取りの打ち込み・押している間だけ押すキー。同時に 1 本)が埋まっている、同じトグルの前の押下の後始末の途中、またはスリープから戻った直後の 5 秒(眠っている間に届いた押下を捨てる) |
| `timeout` | スクリプトを時間切れで打ち切った |
| `exit_code` | スクリプトが 0 でない番号で終わった(`detail` に番号) |
| `launch_failed` | 起動に失敗した |
| `not_typable` | 打てない文字を含む、または長すぎる(`TextSend` では空の文と、知らない `mode`) |
| `too_long` | クリップボードに入れる上限を超えた(`TextSend` では、打つ文の 1,000 文字・改行とタブの 20 個・クリップボードの 4,096 文字を超えた) |
| `not_jpeg` | 写真の先頭が JPEG の印(`FF D8 FF`)でない |
| `too_large` | 写真が 20 MiB を超える |
| `hash_mismatch` | 写真の SHA-256 か長さが合わない、またはかたまりの順か大きさが崩れた |
| `write_failed` | 写真を保存できない、またはクリップボードに書けない |
| `unknown_key` | 表に無いキーの名前、知らない `MediaCommand` の `command`、`positionMs` の無い(か負の)`seek` |
| `full` | 音量プリセットが 8 個あって、もう保存できない(`MixerPresetSave`) |
| `empty` | 保存する音量プリセットの名前が空(`MixerPresetSave`) |
| `long_press` | 長く押した時だけ動くボタンを短く押した(PC は何も実行していない) |
| `obs_offline` | OBS を操作するボタンを押したが、PC が OBS につながっていない(何も実行していない。後でつながっても、やり直さない) |

## 6. バイナリのメッセージ

### PhotoChunk(0x83)

```
[photoId: u32][offset: u32][data]
```

- `data` は 1〜262,144 バイト(256 KiB)。
- `offset` は、それまでに受けたバイト数と同じでなければならない(順に送る)。
- 知らない `photoId` と、8 バイトに満たない物は捨てる。

### PadInput(0x90)

```
[kind: u8][種類ごとの中身]
```

| kind | 意味 | 中身 |
|---|---|---|
| 1 | 移動 | `[dx: i16][dy: i16]`(端末の画素) |
| 2 | スクロール | `[dx: i16][dy: i16]`(端末の画素) |
| 3 | ボタン | `[button: u8]`(1 = 左、2 = 右)`[down: u8]`(1 = 押す、0 = 離す) |
| 4 | クリック | `[button: u8]`(1 = 左、2 = 右) |
| 5 | テンキー | `[len: u8][キーの名前の ASCII: len バイト]` |

テンキーの名前は 17 個: `Num0`〜`Num9` `NumDecimal` `NumAdd` `NumSubtract` `NumMultiply` `NumDivide` `NumEnter` `Backspace`。ほかの名前は `PadResult(unknown_key)` で断る。

知らない `kind`、長さの合わない payload、範囲の外の値は捨てて、PC のログに 1 行残す。

### NowPlayingArt(0x59)

```
[artId: u32][JPEG]
```

- JPEG は長辺 256 以下・64 KiB 以下(PC が縮める。縮められなければ送らない)。
- PC は絵が変わるたびに `artId` を 1 つ増やして、`NowPlaying` より先に送る。端末は最後に受けた絵を、`NowPlaying` の `artId` が同じ間だけ出す。

### ButtonArt(0x5B)

```
[印: 8 バイト][PNG]
```

- 印は `PanelLayout` と `MixerState` の `art`(16 桁の 16 進)をバイトにした物。PNG は 1 枚 64 KiB まで(超えたら絵なし)、一辺 256 まで。アプリのアイコンは 96×96、選んだ画像は 192×192(64 KiB を超える時は 144×144、それも超える時は 96×96)。
- PC は、印の載ったメッセージより先に送る。つないだ直後は並びにある絵を全部、その後は、そのセッションでまだ送っていない印だけ。
- 端末は印 → 絵をセッションの間だけ覚える(128 枚まで)。`art` のあるボタンは記号の場所に絵を出し、絵が届いていなければ記号なしで出す。

### MixerLevels(0x65)

```
[全体: u8][行の数: u8][行ごとの高さ: u8 × 行の数]
```

- 高さは音量を掛ける前のピーク(0 = 無音、255 = 振り切れ)。行の並びは、その接続で最後に送った `MixerState` の `rows` と同じ。
- 端末は、行の数が手元の `rows` と違う物を捨てる。

## 7. 機能ごとの振る舞い

### 共通

- PC は、認証の直後と、機能のオンとオフか非常停止が変わるたびに `Features` を送る。非常停止が変わったときは `Notice(panic)` も送る。
- 端末は、`Features` で偽の機能のタブを出さない。
- 非常停止の間も、ダッシュボードの送信は止めない。

### パネル

- PC は、認証の直後と保存のたびに `PanelLayout` を送る。
- 同じ `id` のボタンが、いくつものページに出ることがある(PC で「全部のページに出す(固定)」にしたボタン)。押下・結果・値・点くは、どのページでもその `id` で扱う。
- 端末は押すたびに新しい `pressId` を作って `ButtonPress` を送る。2 秒の間に `ButtonResult` が来なければ「応答なし」と出し、その後に届いた結果も重ねて出す。
- 設定に無い `buttonId` には `unknown_button` を返し、`PanelLayout` を送り直す。
- スクリプトの押下は受け取りの流れを止めずに動かし、終わったときに `ButtonResult` を返す。
- 前面のアプリが変わり、切り替えの決まりに当たれば、画面を切り替える(下の「前面のアプリに合わせる」)。
- 「ページへ移る」のボタンでは、PC は何も実行せず `ShowPage(force=true)` を送る。端末は「自動」がオフでも移る。
- 「端末のタブを開く」のボタンでは `ShowTab` を送る。
- 押している間だけ効くボタン(`PanelLayout` の `hold` が真。キーを押したままにする物と、マイクを切る物)は、`ButtonPress` の代わりに `ButtonHold` を送る。`pressId` は `ButtonPress` と同じ連番で、押している間の送り直しと離す時は同じ番号。

| 端末がする事 | 送る物 |
|---|---|
| hold のボタンに指が触れた | `ButtonHold(down=true)` |
| 押している間 | 400 ms ごとに同じ `ButtonHold(down=true)` |
| 指が離れた・外へ出た・取り消された(ページをなぞった、画面が消えた、タブを変えた、非常停止になった、並びが変わってそのボタンが消えた) | `ButtonHold(down=false)` を 1 回 |

| PC がする事 | 返す物 |
|---|---|
| 最初の `down=true` を受けた | 門番(機能「パネル」・非常停止・キーの動作・入力を送らないアプリ)を通れば修飾キー → キーの順に押し、`ButtonResult(ok=true)`。断れば何も押さず `ButtonResult(ok=false, reason)` |
| 同じ `pressId` の 2 回目からの `down=true` | 押したままの時刻を延ばすだけ。何も返さない |
| `down=false` を受けた | キー → 修飾キーの順に離す。何も返さない |
| そのボタンを押したまま 1 秒 `ButtonHold` が来ない | 離す |
| 端末が切れた・非常停止・入力を送らないアプリが前面に来た・キーの動作や機能「パネル」がオフになった・パネルが書き換わった | すぐ離す |

- 押したままにできるのは同時に 1 つ。別の `down=true` は `busy`。押している間は、キーを打つ他の動作(キー・文字を打つ・マルチアクション・読み取りの打ち込み)が `busy` になる。音量・開く・ページなどは動く。
- 一度離した `pressId` の `down=true` が後から届いても押し直さない(押し直すのは新しい `pressId` だけ)。
- hold のボタンに `ButtonPress` が来たら(古い端末、PC の画面の「試す」)、押して約 120 ms 後に離す 1 回の打鍵として扱う。
- hold でないボタン(と設定に無いボタン)への `down=true` は `unknown_button` を返して何もしない。`down=false` には何も返さない。
- `PanelLayout` の `long` が真のボタンは、長く押した時(端末の「長押しと判断する時間」を過ぎた時)に、離すのを待たずに `ButtonPress(long=true)` を 1 回送る。その後に離しても普段の `ButtonPress` は送らない。短く押した時は今までどおり、離した時に `ButtonPress`。`long` の無いボタンでは送らない(古い PC は `long` を書かないので、長い方は出ない)。
- `ButtonPress(long=true)` は、PC の設定の「長く押した時の動作」を、その動作の種類の門番に通して実行する。長い方の無いボタン(並びが古い)には `unknown_button` を返して `PanelLayout` を送り直す。結果の返し方と「応答なし」は普段の押下と同じ。トグルと、押している間だけ押すキーは、長く押した時の動作にできない。トグルのボタンを長く押しても、トグルの側は変わらない。
- PC の設定で「長く押した時だけ動かす」にしたボタン(押し間違いを防ぐ)も、`PanelLayout` の `long` が真になる。短く押した `ButtonPress` には、PC は何も実行せずに `long_press` を返す(`long` を送らない古い端末からは動かせない)。
- PC のログは、最初の `down=true` の結果だけを `button hold ok` か `button hold <理由>` で 1 行、見張りで離した時は `button hold released (timeout)`。
- 機能「パネル」がオンの間、PC は 1 秒ごとにボタンに出す値と状態を作り、前に送った物から変わったボタンだけを `ButtonLive` で送る(つないだ直後とパネルをオンに戻した直後は全部)。値を出すのをやめたボタンには `""` を、状態を出すのをやめたボタンには偽を 1 回送る。何も変わらなければ送らない。

#### タイマー・つまみ・フォルダ

- タイマーは PC で計る。端末は `ButtonLive` の文字(`m:ss`、1 時間からは `h:mm:ss`)を出すだけで、自分では計らない。`levels` は、走っている間と途中で止めている間だけ、残りの割合。
- 時間になると PC は `TimerDone` を送り、1 分の間 `states` を点滅させる。端末は、どのタブにいても帯で知らせる。どこかでそのボタンが押される(`ButtonPress`)か 1 分たつと終わる。鳴っている間につなぎ直したら、`TimerDone` をもう一度送る。同じ `buttonId` の 2 つ目は、同じ知らせとして扱う。
- タイマー・ストップウォッチ・カウンターの `long` は真で、`ButtonPress(long=true)` は初めに戻す。
- つまみ(`dial` が真)は、押すと消音の切り替え(`ButtonPress`)、なぞると `DialSet`。続けて送る時は、`MixerSet` と同じ間隔に間引き、最後の値は必ず送る。PC は、断る時だけ `Reject(forType = 0x5D)` を返す(同じ理由では 1 秒に 1 回まで)。うまくいった時は返さず、値は次の `ButtonLive` で届く。`states` の真は消音中、`levels` の −1 は動かせない(アプリが音を出していない・デバイスが無い)。
- キーのつまみ(`turn` が真)は、なぞると `DialTurn`、軽く押すと `ButtonPress`(PC で決めた 1 打鍵。決めていなければ、何もせずに成功を返す)。端末は指が動いている間だけ、間引いて段の数を送る(指を離した後の余りの動きは送らない)。PC は届いたその場で段の数だけ打鍵を送り、後から送ったり、くり返したりはしない。1 つのメッセージで 6 打鍵、1 秒に約 30 打鍵を超えた分は捨てる。断る時は `Reject(forType = 0x5E)`(同じ理由では 1 秒に 1 回まで)。断られた端末は、その指が離れるまで続きを送らない。
- 固定ボタン(PC の設定で「全部のページに出す(固定)」にした物)は、出るページの全部の `buttons` に、同じ `id`・`row`・`col` で入る(そのページの自分のボタンの後ろ)。だから、同じ `id` が並びの中で 2 回以上出ることがある(1 つのページの中では 1 回)。押す・結果・値・点く・絵の印は、`id` ごとに 1 つ。同じマスに 2 つは入れない(そのページの自分のボタン、無ければ、ページの並びが先の固定ボタン)。行か列の足りないページには入れない。固定かどうかは送らない。
- フォルダ(`folder` が真)のページは、端末のページの並びに出さない。「ページへ移る」のボタンと同じ `ShowPage(force=true)` で開き、端末の「戻る」で元のページへ戻る(戻る時は何も送らない)。
- `mid` が真のつまみは、真ん中(50)から上下へ振れる(声とゲームの音)。`levels` と `DialSet` の `volume` は 0〜100 のままで、上(100)が声だけ、下(0)がほかの音だけ。端末は `(値 − 50) × 2` を `+50` `0` `-50` の形で出す。押すと(`ButtonPress`)真ん中に戻る。`mid` を知らない古い端末は、ふつうのつまみとして出す。

#### 前面のアプリに合わせる

- PC の設定の決まりは 2 種類で、別々に効く。パネルのページは `ShowPage`(端末はパネルのページだけを替え、タブは替えない)、ダッシュボードのページは `AutoScreen(dashPageId)`(ダッシュボードのタブへ替える)を送る。両方に当たれば、`AutoScreen`・`ShowPage` の順に両方送る。どちらにも当たらなければ、下の「戻す」のほかは何も送らない。行き先のページが無い決まりと、行き先がフォルダのページの決まりは、当たらないのと同じ。
- 端末は「自動」がオフなら、どちらも無視する。指が画面に触れている間に届いた物は、指が全部離れてから順に行う(押した事と、つまみの最後の値を送った後)。指でめくったページは、離した後も、止まって行き先が決まるまで同じに待つ。端末のキーボードが出ている間に届いた物も、閉じてから行う(`DashAlert` は、打っているだけなら待たせない)。`DashAlert` は、待たせていたほかの切り替えの後に行う(知らせの画面が、後から隠れないように)。待たせている間に、手で別のタブかページへ動いたら、待たせていた切り替えは済んだ事にする: 手で選んだ所は替えず、端末の覚えと、選んでいない方だけを進める(`DashAlert` は待たせたままで、指が離れたら行う)。`AutoScreen` は、ダッシュボードのタブが出ていない時と、そのページが無い時も無視する(つないだ直後で並びがまだ届いていない間は、先に替えておき、届いた並びに無ければ先頭のページになる)。
- `back` が真なら、離れた時に戻す決まり。端末は替わる前の画面を覚え、PC は、そのアプリが前から外れて 1.5 秒たっても戻って来なければ `AutoScreen(restore=true)` を 1 回送る(前面が分からない間は、外れたと数えない)。端末は、覚えた切り替えで出した画面のままの時だけ元に戻し(手で別の画面へ動いていれば、そのまま。`DashAlert` で別のダッシュボードのページへ移っただけなら戻す。移った後に手で別のタブへ動き、手でそのページへ戻って来ていれば、手で選んだ所なので戻さない)、覚えを捨てる。替わったページから開いたフォルダは閉じず、「戻る」の行き先だけを、替わる前のページにする。別の決まりのアプリが前に来た時は、待たずに `restore` を送ってから、新しい切り替えを送る。
- 端末は、同じ行き先をもう覚えている間に届いた、`back` の付いた同じ切り替えを無視する(つなぎ直すたびに、手で動かした画面を奪わないため)。
- PC は、つないだ直後(並びを送った後。前面のアプリが不明なら、分かってから)に、今の前面のアプリに当たる決まりのうち、`back` の付いた物だけを送る(アプリの途中で端末をつけても替わる)。端末の覚えが今の物と同じだと分かっている時のほかは、その前に `restore` を送る。当たる決まりが無い時は `restore` だけを送る(前の画面や、PC を起動し直す前の古い覚えを消すため)。分かっているのは、前につないでいたのと同じ端末で、最後に伝えた行き先が今の物と同じで、伝えてから 10 秒以上たって切れた時だけ(切れる直前に送った物は、届いたか分からない)。`back` の付いた決まりが 1 つも無ければ、何も送らない。端末がつながっていない間は、PC は何も決めず、覚えも動かさない。
- 端末の覚えは、切れても残る。触れている間などで待たせていた `restore` と `DashAlert` は、切れた時に行う(PC は伝え終えたと見ていて、つなぎ直しても送り直さない)。ホームへ戻った時(利用者が切った・断られた)と、別の PC とつながった時は、替わる前の画面に戻してから捨てる。「自動」をオフにした時は、今の画面のまま捨てる。
- `restore` でも `dashPageId` でもない `AutoScreen` は読み飛ばす。

#### 状態で点くボタン

| Live | 値(`values`) | 状態(`states`)が真 |
|---|---|---|
| `mute:<master\|mic\|exe 名>` | `MUTE`/`ON` | ミュート中 |
| `monitor:<監視の ID>` | `OK`/`NG` | 異常 |
| `running:<exe 名>` | 出さない | その exe のプロセスがある(小文字で比べる) |
| `media` | 曲の題(20 文字まで。無ければ `—`) | 再生中 |
| (Live なし)音量プリセットを当てるボタン | 出さない | そのプリセットが今のプリセット(`MixerState` の `currentPreset` と同じ) |

- 状態が分からない時は偽を送る。
- 音量プリセットを当てるボタンに状態を持つ Live も付いている時は、Live の状態を送る。
- 状態を持つ Live の付いたトグルのボタンは、`PanelLayout` の `label` `color` `icon` に A の見た目を、`onLabel` `onColor` `onIcon` に B の見た目を入れる(B の項目が無ければ書かない)。このボタンの見た目は保存した側(On)によらない。ほかのボタンは `on*` を書かない。
- 端末は、状態が真のボタンを `on*` があればそれに差し替え、いつも枠を明るく点ける(色だけに頼らない)。
- 状態を持つ Live の付いたトグルは、次に実行する側を実際の状態で決める(状態が真なら B の側)。状態が分からなければ保存した側で決める。

#### アプリのアイコン付きボタン

- PC の設定で記号が `exe` の「開く(app)」のボタンは、PC が exe のアイコンを 96×96 の PNG にして `ButtonArt` で送り、`PanelLayout` の `art` に印を入れる(`icon` は書かない)。取れなければ絵も記号も無し。`exe` は「開く(app)」のボタンにだけ付けられる。
- PC の設定で記号が `img:<印>` のボタンは、PC が選んだ画像(PC のデータのフォルダの `icons\<印>.png`)を同じ道で送る。印は中身の SHA-256 の先頭 16 桁で、読むたびに突き合わせ、違えば送らない。ファイル名は送らない。
- トグルの B の側の画像は、状態(`ButtonLive` の `states`)で点くボタンでは `onArt` に入る。端末は、点いている間 `onArt` → `onIcon` → `art` → `icon` の順に、ある物を出す。
- 「開く(app)」の `focusIfRunning`(PC の設定だけ。端末へは送らない)が真なら、同じ exe の窓があれば起動せずにその窓を前へ出す。キーは送らない。前へ出せない時は、PC はタスクバーのボタンを光らせて成功を返す(2 重に起動しない方を取る)。

#### 動作の種類ごとの決まり

| 動作 | 決まり |
|---|---|
| 開く・キー・メディア・スクリプト | 上のとおり。キーは 4 ステップまで、ステップの間は 30 ms。スクリプトは同時に 1 本 |
| 文字を打つ | 1,000 文字まで。改行とタブは合わせて 20 個まで。改行は Enter、タブは Tab で送り、ほかは Unicode の文字として送る。打つ間隔は `scanKeyIntervalMs`。門番は 1 文字ごとに見直し、断られたら(非常停止・機能のオフ・動作のオフ・入力を送らないアプリ)そこで止める |
| トグル | 押すたびに A と B を交互に実行する。うまくいったときだけ側を移して設定に保存する(起動し直しても続く)。B の側の間は、`PanelLayout` のボタンの見た目を B の物(無い項目は A の物)にする。A・B にトグルとマルチアクションは入れられない |
| マルチアクション | 8 ステップまで。各ステップの後に 0〜5,000 ms の待ちを置ける(最後のステップの後には待たない)。入れ子とくり返しは無い。各ステップの前に門番を見直し、断られたら押したままのキーとボタンを離してそこで止める。ステップが失敗してもそこで止める。`ButtonResult` は 1 つで、全部うまくいけば成功、止めたときは止めたステップの理由 |
| どれか 1 つ | マルチアクションと同じ登録(8 つまで)から、押すたびに 1 つだけを選んで実行する。前と同じ物は選ばない。待ちは使わない |
| ページへ移る | PC では何も実行しない(上の `ShowPage(force=true)`) |
| 音量とマイク | 対象は `master`・`mic`・exe 名。`master` と exe はミュートの切り替え・上げ下げ(1〜25 の段)・決まった値(0〜100)・つまみ。`mic`(既定の録音デバイス)はミュートの切り替えと、押している間だけ切る(離すと、押す前に戻す)。ほかに、既定の再生デバイスの切り替え(2 つなら行き来する) |
| 音を鳴らす | 登録した音のファイル(`.wav` `.mp3` `.m4a` `.aac` `.flac`、PC のドライブの絶対の場所だけ)。開く前に先頭の形を確かめる。同時に 8 つまで。非常停止・機能「パネル」のオフ・端末が切れた時・そのボタンが変わるか消えた時に止める |
| タイマー・ストップウォッチ・カウンター | 時間になっても知らせるだけで、ほかの動作は実行しない(知らせの音は長くても 1 分) |
| アプリを閉じる | 登録した exe 名の窓すべてに「閉じる」(`WM_CLOSE`)を頼む。プロセスは終わらせない。窓が無ければ `not_found` |
| DeskSlate の操作 | 端末のタブを開く(`ShowTab`)か、非常停止を入れる。非常停止を解く動作は無い |
| 電源 | 画面のロックとスリープだけ。`allowPowerActions`(既定 偽)の間は `disabled`。実行の直前にも見直す |

ボタンに出す値の出どころ: `clock`(`HH:mm`)、`cpu` と `memory`(`37%` の形)、`monitor:<監視の ID>`(`OK` か `NG`)、`mute:<master|mic|exe 名>`(`MUTE` か `ON`)、`media`(曲の題)、`running:<exe 名>`(値は無し、状態だけ)。

### 再生中の曲

- PC は Windows の「今のメディアのセッション」を読む。設定 `nowPlayingEnabled`(既定 真)と機能「パネル」がオンの間だけ、1 秒ごとに読んで、変わった時だけ `NowPlaying` を送る(つないだ直後は 1 回送る)。オフの間は読まず送らない。オフにした時は、曲を送っていれば空の `NowPlaying`(`title: ""`)を 1 回送る。
- 位置だけの進みでは送らない(端末が `playing` の間、自分の時計で進める)。前に送った位置から時計で進めた見込みと 2 秒より大きくずれたら(シークなど)送り直す。
- 絵が変わったら、先に `NowPlayingArt` を送る。絵が無い曲では `artId` を書かない。
- 端末は、パネルの下の台に曲(絵・題・歌手・進みの棒・前/再生と一時停止/次)を出す。`title` が空なら「再生中の曲はありません」。曲を押すと、大きな絵と位置の棒の小窓が開く。鍵と棒は `MediaCommand` を送る。
- `playPause` `next` `prev` は、メディアのキーを送る。ただし入力を送らないアプリが前面の時(前面が分からない時も)は、キーを送らずに、再生中のアプリへ Windows のメディアの口で直に頼む(ゲーム中でも曲を止められる)。アプリが受けなければ `blocked_app` で断る。
- `seek` は、いつも再生中のアプリへ直に頼む。アプリが受けなければ `not_found` で断る。端末は移した位置を先に出し、PC は 2.5 秒後(断った時はすぐ)に、変わっていなくても `NowPlaying` を 1 回送り直す(アプリが別の所へ動いた時や、動かなかった時に、端末の位置を合わせる)。
- `canSeek` は、アプリが位置の移動を受けると言っていて、曲の長さが分かる時だけ書く。無い時、端末は棒を動かせない。
- ダッシュボードのタイル `media` は文字だけ: `text` に「題 — 歌手」、再生中は `ok`、止めている間は `unknown`、曲が無ければ `unavailable`。

### 端末で打つ

- `Features` の `typeText`(機能「パッド」がオンで `allowKeyActions`)・`typeEnter`(さらに `allowRemoteEnter`)・`clipRead`(機能「パッド」がオンで `allowClipboardRead`)は、真の時だけ書く。端末は無い項目を偽として読み、その口を隠す。PC はこれらの設定が変わったら `Features` を送り直す。
- `TextSend(type)`: 文は 1〜1,000 文字。文の中の改行(`\n`)とタブ、`enter: true` は、`allowRemoteEnter` が偽なら全体を `disabled` で断る(1 文字も打たない)。真なら改行とタブは合わせて 20 個まで。`enter: true` は文の後に Enter を 1 回。打ち方は「文字を打つ」と同じ(1 文字ずつ、間隔は `scanKeyIntervalMs`、1 文字ごとに門番を見直して断られたらそこで止める、打ち込みの枠が埋まっていれば `busy`)。PC は受け取りの流れを止めずに打ち、打ち終わったら `TextResult` を返す。
- `TextSend(clipboard)`: 1〜4,096 文字を PC のクリップボードに入れる。書けなければ `write_failed`。
- `ClipboardGet`: PC のクリップボードの文を `ClipboardText` で返す(4,096 文字で切る)。読めなければ `ok: false, reason: "not_found"`。
- PC のログは、操作の種類・結果・文字数だけ(打った文・クリップボードの文は書かない)。

### ミキサー

- PC は既定の再生デバイスのセッションを exe の名前でまとめ、16 行まで `MixerState` で送る。固定した物、5 分以内に音を出した物、ほかの順で、中は名前順(音が止まるたびに行が入れ替わると、触る直前に別のアプリのフェーダーになるため、5 分は場所を変えない)。`active` は今音を出しているか。
- PC は 500 ms(設定の `mixerPollMs`)ごとに状態を見て、前回送った物と違えば送る。
- 端末は、フェーダーを動かしている間、50 ms に 1 回までに間引いて `MixerSet` を送る。
- 行の `art` はアプリの絵(exe のアイコン)の印。PC は、その接続でまだ送っていない絵を、印の載った `MixerState` より先に `ButtonArt` で送る(パネルのボタンの絵と同じ覚え。同じ絵は 2 回送らない)。exe の場所は送らない。
- `mic` は既定の録音デバイスの消音(無ければ書かない)。切り替えは `MixerSet` の `key: "mic"` と `muted`(`volume` は見ない)。
- `outputs` は使える再生デバイス(5 秒ごとと、既定が替わった時に読み直す)、`output` は今の既定。端末が `MixerOutput` を送ると、PC は印を今の一覧と突き合わせて、合ったデバイスを 3 つの役割の既定にする。音量は動かさない。一覧に無ければ `not_found`、切り替えられなければ `write_failed`。人が Windows で切り替えたのと同じ扱い(`mixerAutoPreset` がオンなら、そのデバイスのプリセットが当たる)。
- 端末は、ミキサーの画面を前に出している間だけ `MixerWatch(on: true)` を送り、離れたら `on: false` を送る。接続のたびに偽から始まる。真の間、PC は約 80 ms ごとに音の高さを読み、前に送った物と違う時だけ `MixerLevels` を送る。行の並びは、その接続で最後に送った `MixerState` の `rows` と同じ。高さは音量を掛ける前の値なので、端末は音量を掛けて(消音なら 0 で)描く。
- 音量プリセットは PC の「ミキサー」の画面で、今の既定の再生デバイス・全体・全部の行(隠した行も)の音量とミュートを保存する(8 個まで、名前は 20 文字まで)。端末へは `MixerState` の `presets` で名前と切り替え先のデバイスの名前だけを送り、音量の中身は送らない。
- 端末が `MixerPreset` を送ると、PC はデバイスを ID で探し(無ければ同じ名前が 1 つだけの時その名前で)、既定でなければ 3 つの役割(コンソール・マルチメディア・通信)の既定を切り替えてから、全体と保存したアプリの音量・ミュートを入れる。保存に無いアプリには触らない。デバイスが見つからなければ `not_found`、切り替えられなければ `write_failed`(どちらも何も変えない)。知らない `id` も `not_found`。
- 切り替えの直後はアプリの音がまだ新しいデバイスへ移っていない事があるので、行の無かったアプリには 1.5 秒後と 4 秒後に当て直す(その間に既定が変わったらやめる)。
- 最後に当てた(端末・PC の画面・パネルのボタンのどれでも)か、PC の画面で保存・上書きしたプリセットが「今のプリセット」になる。PC は `MixerState` の `currentPreset` にその `id` を書く(既定の再生デバイスがそのプリセットの物でない間と、プリセットが無い間は書かない)。端末はその名前をプリセットの鍵に出す。
- 今のプリセットがある間、PC は全体とアプリの音量・ミュートの変化(端末のフェーダー・PC の音量ミキサーのどちらでも)をそのプリセットに書き戻す。書くのは、読み直した値が前の回と同じになってから(動かしている最中は書かない。`mixerPollMs` の 1〜2 回分の後)。今は行の無いアプリの保存は残し、保存に無かったアプリは足す。当て直しの途中と、既定の再生デバイスが別の物の間は書かない。書き戻しで PC が音量を入れる事は無い(後から起動したアプリは、現れた時の音量をそのまま保存する)。
- プリセットを当てると(端末・PC の画面・パネルのボタン)、PC は当てる前の既定の再生デバイス・全体と全部の行の音量・ミュート・今のプリセットを覚え、60 秒の間 `MixerState` に `canUndo: true` を書く。端末が `MixerUndo` を送ると(PC の画面の「元に戻す」も同じ)、デバイスを切り替え直してその音量を入れ、今のプリセットも当てる前の物に戻す(戻した音量を、当てたプリセットへ書き戻さない。当てた後に人が前のプリセットの中身を替えていた時(上書き・その取り消し・消す・設定を控えに戻す)と、当てた先のデバイスから先に離れていた時は、音量と中身が合わないので、前のプリセットを今の物にしない)。通信の既定だけ別のデバイスにしていた時は、役割ごとに戻す。戻せるのは 1 回だけで、次に当てると覚え直す。戻せる物が無い・60 秒を過ぎた・前のデバイスが無い時は `not_found`、切り替えられない時は `write_failed`。戻した後は、前に当てた分の当て直しをしない。
- PC の設定 `mixerAutoPreset`(既定 偽。PC の「ミキサー」の画面のチェック)がオンの間、PC は 1 秒ごとに(端末がつながっていなくても)既定の再生デバイスを読み、替わったデバイスが 0.8 秒以上続いたら(次の読みで)、そのデバイスのプリセットを当てる(当てるのと同じ。`canUndo` も立つ)。当て直しの途中に替わった時は、終わった後の読みで当てる。同じデバイスのプリセットが何個かあれば、この起動の間にそのデバイスで最後に今のプリセットだった物、無ければ一覧の最初の物。デバイスの ID で合う物が無ければ名前で探す(元のデバイスがまだ使える時は、同じ名前の別の機器なので当てない)。PC が起動して最初の読み・プリセットを当てた・戻した時の切り替え・今のプリセットのデバイスへ戻っただけ・非常停止の間・機能「ミキサー」がオフ・当て直しの途中では当てない。端末へ送る物は増えない。
- `MixerPresetSave` は PC の画面の「今の音量を保存」と同じ: 今の既定の再生デバイスと全部の行の音量・ミュートを、端末が付けた名前で足し、今のプリセットにする。名前は制御文字と前後の空白を除いて 20 文字で切る。空なら `empty`、8 個ある時は `full`、既定の再生デバイスが無い時は `not_found`。PC は保存できる間(保存の口があって既定の再生デバイスがある間)`MixerState` に `canSave: true` を書き、端末はその間だけ「保存」の鍵を出す。名前は PC のログにも端末のログにも書かない。

### ダッシュボード

- PC は、つないだ直後と並びが変わったときに `DashLayout`、1 秒ごとに全部のタイルの値を `DashData` で送る。`clock` のタイルは端末が自分の時計で出す。
- 監視の状態が変わったときと、緊急地震速報(警報)を受けたときに `DashAlert` を送る。つないだ時に警報の帯が出ていれば、その分も 1 回送る。PC は、先に決めた画面の切り替え(つないだ直後の分も)を送り終えてから `DashAlert` を送る(端末は、後に届いた方の画面を出すため)。端末は、設定「知らせでダッシュボードに切り替える」がオンなら、そのタイルのあるページへ移る(指が画面に触れている間は、タブに印を付けておき、離れてから移る。端末の設定の画面を開いていれば、移る時に閉じる)。
- `DashData` の `text`(値に添える文と、出せない理由)は、PC の表示の言葉(日本語か英語)で載せる。地震情報の行と緊急地震速報(警報)の帯は、いつも日本語(地名が日本語で届く。端末は行の形を読み分けて並べる)。
- タイルは升目に置く。`size` が無ければ、`quakeList` と `media` は `wide`、ほかは `small`。`quakeBanner` は升目に置かず、帯で出す。列の数の決め方と置き方(空いている所へ順に置き、余った空きは左の物を右へ、上の物を下へ伸ばす)は `docs/test-vectors/dash-packing.json` の例のとおりで、PC の画面の下見も同じ決め方をする。
- 外部タイル(自作のツールが PC のフォルダに置いたファイルから作るタイル)は `kind` が `ext`、ID は `ext:<ファイルの名前>:<タイルの id>`。`value` と `text` は両方載ることがあり、その時は `value` と `unit` を大きく、`text` を小さく出す。ファイルが無い・古い・形が合わない間も並びに残し、`unavailable` と理由の文を載せる。状態が `bad` に変わっても `DashAlert` は送らない。ファイルの形は [ext-tiles.md](ext-tiles.md)。
- 天気のタイルは `kind` が `weather`。`value` が今の気温(摂氏)、`unit` が `°C`、`text` が空のようす(PC の表示の言葉)。ほかは `weather` に入れる: `{ now, day, hi?, lo?, pop?, place?, hours?: [ { at, sky, temp, pop? } ], days?: [ { date, sky, hi, lo, pop? } ] }`。`now` と `sky` は `clear` `partly` `cloudy` `fog` `drizzle` `rain` `snow` `showers` `thunder` のどれか(端末は名前で絵を選び、知らない名前なら絵を出さない)。`day` は今が日の出から日の入りの間か。`pop` は降水確率(0〜100)。`at` はその場所の `HH:mm`、`date` は `yyyy-MM-dd`。端末は、データの出どころ(Open-Meteo)をタイルに添える。

### 読み取り

- 端末は、読めたら `ScanText` を送る。同じ内容は、最後に見えてから 2 秒の間は送らない。
- つながっていない間に読んだ物は、つなぎ直しても送らない。
- PC は打ち終わる(またはクリップボードに入れ終わる)まで、その接続の受け取りを待たせ、終わってから `ScanResult` を返す。

### 写真

1. 端末が `PhotoBegin` を送る。PC は受け付けたら何も返さず、`bytes` が 0 以下か 20 MiB を超えれば `PhotoResult(too_large)`、保存先を作れなければ `PhotoResult(write_failed)` を返す。前の写真の途中だった物は捨てる。
2. 端末が `PhotoChunk` を順に送る。
3. 端末が `PhotoEnd` を送る。PC は長さ・SHA-256・JPEG の印を確かめ、保存できたら `PhotoResult(ok=true, fileName)` を返す。

### パッド

- 端末は、左右のボタンを押している間、400 ms ごとに移動 `(0, 0)` を送る。PC は、ボタンを押したまま 1 秒 `PadInput` が来なければ離す。
- PC は断ったときだけ `PadResult` を返す。

## 8. 実装で決めた事

ここは、設計の段階の表に無く、実装のときに決めた事です。

| 事 | 決めた形 |
|---|---|
| `MixerState` の `noDevice` | 既定の再生デバイスが無いとき真。このとき `rows` は空で、端末は「再生デバイスがありません」と出す。無ければ偽として読む |
| ミキサーの `key` | 行は exe 名の小文字。全体の音量は `master`、システム音の行は `system` |
| `MixerState` の `device`・`presets`・`currentPreset` | 2026-12-05 に足した。どれも無ければ書かない(古い端末は読み飛ばす)。`device` は今の既定の再生デバイスの名前、`currentPreset` は今のプリセットの `id` |
| `MixerState` の `canUndo`・`canSave` と、`MixerUndo`(0x63)・`MixerPresetSave`(0x64) | 2026-12-07 に足した。`canUndo`・`canSave` は真の時だけ書く。古い PC は書かないので、端末は「元に戻す」「保存」の鍵を出さない(古い PC は知らない番号を読み飛ばす) |
| `MixerState` の `outputs`・`output`・`mic`、行の `art` と、`MixerLevels`(0x65)・`MixerOutput`(0x66)・`MixerWatch`(0x67) | 2026-12-22 に足した。無ければ書かない。古い PC は書かないので、端末は出力先の欄とマイクの列を出さず、音の高さを描かない |
| `outputs` の `id` | デバイスの ID は端末へ送らず、PC が ID の SHA-256 の先頭 12 桁を印として付ける。端末から来た印は、その時につながっている出力先の中から引き直し、無ければ `not_found` |
| ミキサーの行の並び | ピン留め → 今か 5 分以内に音を出したアプリ → 名前の順。曲の切れ目で行が入れ替わらない |
| 音の高さ | 画面のためだけの値なので、壊れていても接続を切らずに捨てる。端末が `MixerWatch` で見ていると伝えた間だけ、変わった時に 80 ms ごとまで送る |
| `DashLayout` のタイルの `size` と升目 | 2026-12-22 に足した。`small`・`wide`・`large`、無ければ種類で決める。置き方は PC の下見と端末で同じ(`dash-packing.json`) |
| タイル `ext`(外部タイル) | 2026-12-22 に足した。端末は `ext` を知らなくても、値・単位・文・状態をほかの種類と同じ形で出せる。題は、PC で付けていなければファイルの題。ファイルの場所や中身のほかの項目は端末へ送らない |
| 理由 `full`・`empty` | 2026-12-07 に足した(`MixerPresetSave` だけが使う) |
| 既定の再生デバイスの切り替え | Windows に公開の API が無いので、非公開の `IPolicyConfig`(Windows 7 からある)を使う。無くなったら `write_failed` |
| `HelloAck` の `touchEnabled` | TabSpan と同じ形のまま残し、いつも `false` |
| 写真のかたまり | 1 つ 256 KiB まで、`offset` は順。崩れたら(順の飛び・大きすぎ・名乗った長さを超える)その写真を壊れた扱いにして、`PhotoEnd` で `hash_mismatch` を返す。端末は画素を回してから JPEG(長辺 2,560 以下、品質 85)にする(EXIF の向きに頼らない) |
| `PadInput` のバイナリ | 整数はビッグエンディアン。テンキーの名前は 1 バイトの長さの後に ASCII |
| スクロールの画素 | 端末は指の動きを画素のまま送る。PC は 40 画素を 1 段(`WHEEL_DELTA` = 120)として比例で直す(1 画素 = 3)。既定は指と同じ向きに中身が動く(`padScrollInvert` で逆) |
| 移動の速さ | PC は移動の画素に `padSpeed`(0.5〜3.0)を掛けて、相対の移動として注入する |
| `NumEnter` | Enter と同じ仮想キーで送る(拡張キーの印を付けない) |
| 監視の知らせ | 不明から正常への変化では `DashAlert` を出さない(起動とスリープからの復帰のたびに出るため)。復帰の後の 30 秒は `DashAlert` を出さない |
| 地震の帯の文 | `緊急地震速報(警報) HH:mm <震央> 参考の情報です`。取消は `緊急地震速報(警報)は取り消されました`。取消の後は 30 秒で消す |
| マルチアクションのくり返し | 設計では、1 回の押下で送るキーを 4 ステップまでとし、くり返しの経路を持たないことにしていた。マルチアクション(8 ステップ・待ち 5 秒まで・入れ子なし)の分だけ、この決まりを緩めた。連打・一定の間隔でのくり返し・マクロの記録は、今も持たない |
| `ShowPage` の `force` | 無い・null・真偽でない値は偽として読む。PC は偽のとき書かない |
| `ButtonLive` の文字 | 言語によらず同じ文字(`HH:mm`・`37%`・`OK`/`NG`・`MUTE`/`ON`・`—`) |
| 地震の履歴 | つなぐたびに `history?codes=551&codes=556&limit=<n>` を 1 回。551(地震情報)と 556(緊急地震速報(警報))のほかは捨てる。出どころの違う同じ報も重ねない |
| `TextSend` の断り | 空の文と知らない `mode` は `not_typable`、改行とタブの 21 個以上は `too_long` |
| 再生中の曲を止めた時 | 機能「パネル」をオフにした時も、`nowPlayingEnabled` をオフにした時と同じく、曲を送っていれば空の `NowPlaying` を 1 回送る |
| `artId` | オフにしてオンに戻しても 1 に戻さず続ける(同じセッションの間) |
| タイル `media` の状態 | 止めている間は `unknown`(止まっていることを表す専用の状態が無い)。曲が無い時は `unavailable` と「再生していません」、`nowPlayingEnabled` が偽なら「無効」 |
| 再生中のアプリへ直に頼む | 2026-12-22 に足した(`seek` と、入力を送らないアプリが前面の時)。アプリの返事は 2 秒まで待つ。返事を待つ間も、ほかのメッセージを受け続ける。古い端末は `canSeek` を読まず `seek` を送らない。古い PC は `seek` を `unknown_key` で断るが、`canSeek` を書かないので端末は送らない |
| `ButtonArt` の送り直し | 設定を変えた時に並びを作り直して比べる(exe のアイコンの中身が変わっても、設定を変えるまでは送り直さない) |

## 9. テストベクタ

[`docs/test-vectors/`](test-vectors/) に、PC と端末の両方の単体テストが読む表があります。

| ファイル | 中身 |
|---|---|
| `frames.json` | メッセージごとの payload と、枠に入れた後のバイト列(16 進)。`Hello` から `PadInput` まで(目玉の 4 機能の `NowPlaying` `NowPlayingArt` `MediaCommand` `ButtonArt` `TextSend` `TextResult` `ClipboardGet` `ClipboardText` と、`Features` `PanelLayout` `ButtonLive` の新しい項目、位置を移せる曲と `seek` の例も)、知らない type も含む |
| `pairing.json` | 証明書の DER・`deviceId`・2 つのノンスから出す 6 桁 |
| `gate.json` | 入力の門番の判定の表。操作の種類 22(ボタンの動作 14 種・音量・打つ・クリップボード・写真・パッド・端末で打つ文の 3 種)× 状態 4(通常・非常停止・入力を送らないアプリが前面・前面が不明) |
| `monitors.json` | 監視の状態の移り変わり(不明・正常・異常)と、知らせとタイルの文 |
| `dash-packing.json` | ダッシュボードの升目の置き方(`place`: 列の数とタイルから、置き場所と行の数)と、列の数の決め方(`choose`: 画面の大きさとタイルから) |
| `ext-tiles.json` | 外部タイルのファイルの検査(通る例と、通らない理由)。読むのは PC の単体テストだけ |
