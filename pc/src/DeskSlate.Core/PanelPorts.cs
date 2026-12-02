// 操作パネルの動作が OS を呼ぶ口(仕様書 §9.10 の IActionRunner の下側)。本物は DeskSlate.Platform、テストと serve は偽を渡す。
// IKeySender(Runners.cs)と合わせて、ここを通さずに OS を呼ばない(Core は net10.0 で OS の API を書けない)。
namespace DeskSlate.Core;

/// <summary>「開く」の口(FR-6・INV-7)。動詞は open だけ。</summary>
public interface IShellOpener
{
    /// <summary>app・file は File.Exists、folder は Directory.Exists に当たる。url は呼ばない。</summary>
    bool Exists(string kind, string target);

    /// <summary>OS の既定の関連付けで開く(動詞 open)。失敗したら偽(launch_failed)。</summary>
    bool Open(OpenAction action);
}

/// <summary>§9.5 で組み立てた起動のしかた。FileName と Args はそのまま ProcessStartInfo.ArgumentList に入れる(シェルを通さない)。</summary>
public sealed record ScriptCommand(string FileName, IReadOnlyList<string> Args, string WorkingDirectory);

/// <summary>スクリプトを起動する口(FR-9・§9.5)。窓を出さず、標準出力と標準エラーを受ける。</summary>
public interface IScriptHost
{
    /// <summary>起動できなければ null(launch_failed)。</summary>
    IScriptProcess? Start(ScriptCommand command);
}

public interface IScriptProcess : IDisposable
{
    /// <summary>終わったら終了コード。</summary>
    Task<int> Exited { get; }

    /// <summary>標準出力と標準エラーの先頭(合わせて 4,000 文字まで)。実行の記録の画面にだけ出す(INV-11)。</summary>
    string OutputHead { get; }

    /// <summary>プロセスとその子をまとめて終わらせる(ジョブ オブジェクト)。</summary>
    void Kill();
}

/// <summary>前面のアプリの見張り(D-17)。exe 名は小文字、取れないときは null。</summary>
public interface IForegroundWatcher
{
    string? Current { get; }

    event Action<string?>? Changed;
}
