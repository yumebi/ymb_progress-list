using ProgressList.Core;

namespace ProgressList;

internal static class Program
{
    private const string DataDirEnv = "YMB_PROGRESS_DATA_DIR";

    [STAThread]
    private static void Main()
    {
        // 二重起動を防ぐ(試験のため、データフォルダを変えた起動は、別のものとして扱う)
        var dir = Environment.GetEnvironmentVariable(DataDirEnv) is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "com.yumebi.progress-list");
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(dir)))[..16];
        using var mutex = new Mutex(true, $@"Local\YmbProgressList-{key}", out var first);
        if (!first) return;

        ApplicationConfiguration.Initialize();

        var storage = new Storage(Path.Combine(dir, "data.json"));
        var (data, recovery) = storage.Load();
        var model = new AppModel(data);

        // 起動中は、読み込み中の窓を出す(画面ができたら、MainForm が閉じる)。色の切り替えは、画面の中で行う。
        Theme.Dark = model.Data.Settings.Theme == "dark";
        Splash.Start(Theme.Dark);
        try
        {
            Application.Run(new MainForm(model, storage, recovery, dir, null, false));
        }
        finally
        {
            Splash.Stop();
        }
    }
}
