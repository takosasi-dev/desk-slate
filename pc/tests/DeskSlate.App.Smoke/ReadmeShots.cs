// README に載せる PC 側の写真(--shots <フォルダ> readme <settings.json>): 端末の写真と同じ見本の設定を読み、パネルの編集を 1 枚写す。
// 同じ見本なので、PC で作ったボタンが端末にそのまま出る事が、2 枚を並べて分かる。窓は出さない(Shots.cs と同じ)。
using System.IO;
using DeskSlate.Core;
using DeskSlate.Link;
using DeskSlate.Platform;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static void ReadmeShot(string outDir, string sample)
    {
        var app = new App();
        app.InitializeComponent();
        Pump();
        var (settings, _) = new SettingsStore(sample, SystemClock.Instance).Load();
        Strings.UseLanguage(settings.Language);
        File.WriteAllText(DataPaths.Resolve().Settings, SettingsStore.Serialize(settings with { Port = FreePort() }));
        var host = NewHost(new Fakes(), adb: new FakeAdb { Working = true });
        try
        {
            WaitFor(() => !host.AdbMissing);
            var main = new MainWindow(host);
            var view = main.View;
            var stage = Stage(main);
            view.Refresh();
            view.ShowStatus(TrayState.Connected, "Tablet", usb: true);
            view.ShowSection(MainView.PanelSection);
            view.PanelPage.OpenPage("work");
            view.PanelPage.SelectButton("w2");
            Pump();
            Shot(stage, 1280, 800, Path.Combine(outDir, $"pc-panel.{settings.Language}.png"));
        }
        finally
        {
            Strings.UseLanguage("ja");
            host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30));
        }
    }
}
