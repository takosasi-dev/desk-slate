// DeskSlate.Probe の入口。Phase 0 の実測用の確認(audio / metrics / foreground / keys / pipe、追補の monitors / ocr / lock)と、音のファイルを鳴らす確かめ(sound)、窓を出さない受け口(serve)を引数で選ぶ。
// 実測の出力は仕様書 §8.1 に貼る。製品の本体(DeskSlate.App)からは参照しない。
using DeskSlate.Probe;

return args.FirstOrDefault() switch
{
    "audio" => AudioProbe.Run(args[1..]),
    "metrics" => MetricsProbe.Run(),
    "foreground" => ForegroundProbe.Run(),
    "keys" => KeysProbe.Run(),
    "pipe" => PipeProbe.Run(),
    "monitors" => MonitorsProbe.Run(args[1..]),
    "ocr" => OcrProbe.Run(args[1..]),
    "lock" => LockProbe.Run(),
    "sound" => SoundCommand.Run(args[1..]),
    "serve" => ServeCommand.Run(args[1..]),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("""
        DeskSlate.Probe  (管理者でない PowerShell から動かす)
          audio                       既定の再生デバイスと、音のセッションの一覧を出す
          audio --set <exe名> <0-100> その exe の音量を 2 秒だけ変えて戻す(確認あり)
          metrics                     CPU・メモリ・ディスク・ネットワーク・バッテリー・GPU を 5 秒分出す
          foreground                  30 秒の間、前面の切り替わりを exe 名と一緒に出す
          keys                        5 秒後に、前面のウィンドウへ 0-9 と ABC-123 を打つ(確認あり)
          pipe                        自分の SID だけに許した名前付きパイプを作れるかを試す
          monitors                    モニターの一覧と、明るさを DDC/CI で読めるか(読む前に確認あり)
          monitors --try              明るさを 10 下げる・10 上げる・元に戻す、を試す(モニターごとに確認あり)
          ocr [絵のファイル]          文字の読み取りの言語と上限。絵があれば読んで先頭の 5 行を出す
          lock                        画面をロックし、消えた画面を点ける方法を 3 つ試す(確認あり。5 分ほど。ロックは自分で解く)
          sound --list                再生デバイスの番号と名前を出す
          sound <ファイル> [--device <番号>] [--device2 <番号>] [--volume <1-100>] [--loop]
                                      音のファイルを、製品と同じ部品で本当に鳴らす。残りを 1 秒ごとに出し、Enter か Ctrl+C で止める
                                      --device: 鳴らす再生デバイス(無ければ既定。鳴っている間に既定を替えると付いていく)。--device2: 同時に鳴らすもう 1 つ
          serve [--port N] [--pair] [--foreground <exe名>] [--sample-panel] [--sample-dashboard] [--sensors] [--quake-file <ファイル>] [--wave] [--name <PC の名前>] [--weather <ok|fail>]
                                      127.0.0.1 だけで待ち、端末とのやり取りを 1 行ずつ出す(注入も実行もしない。動作は RUN の 1 行だけ)
                                      --sample-panel: パネルが空なら見本のパネル(2 ページ)と承認した sample.ps1 を入れる
                                      --sample-dashboard: ダッシュボードと監視が空なら見本のページ(10 タイル)と監視 2 つを入れる
                                      --sensors: 偽の SensorHost が 2 秒ごとに cpuTemp 52.0 を出す(無ければ「起動していません」)
                                      --weather: 作り物の天気を出す(fail は、いつも取れない)。--sample-dashboard と一緒なら、天気の 3 つの大きさのページを足す
                                      --wave: 偽の CPU・GPU・通信・温度をゆらす(折れ線を見るため)
                                      --name: 端末に出す PC の名前(絵を撮るとき、本物の名前を出さないため)
                                      見本の絵の差し替え: DESKSLATE_DATA_DIR\sample-art\ に cover.jpg(曲)と explorer.png など(アプリ)を置く
                                      --quake-file: JSON の行を P2P地震情報の報として流す(本物にはつながない。無ければ「受信できていません」)
                                      標準入力: p = 非常停止、f <機能> = 機能の切り替え、k = キーの動作、s = スクリプトの動作、
                                                w <exe|-> = 前面のアプリ、b <exe> = 入力を送らないアプリ、e = sample.ps1 を書き換える、
                                                a = 偽の音(browser.exe)を出す・止める、m <clipboard|type> = 読み取りの渡し方、
                                                r = スリープからの復帰の扱い、q = 終わる
                                      音量・クリップボード・基本の値・監視は偽(RUN の 1 行だけ)。写真は DESKSLATE_DATA_DIR\photos に保存する
        """);
    return 2;
}
