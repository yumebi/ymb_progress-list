using System.Text.Json;
using ProgressList.Core;

namespace ProgressList.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "progress_" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, true); } catch (Exception) { /* 後始末の失敗は無視 */ } }
}

public class FormatTests
{
    private static Project P(int? y, int? m, int? d, string title = "案件", string marker = "・", string status = "", int progress = 0, string order = "") =>
        new() { Id = Guid.NewGuid().ToString(), Date = new PartialDate { Year = y, Month = m, Day = d }, Title = title, Marker = marker, Status = status, Progress = progress, Order = order };

    [Theory]
    [InlineData(2026, 6, 8, "26/06/08")]
    [InlineData(2028, 2, null, "28/02/??")]
    [InlineData(null, null, null, "??/??/??")]
    [InlineData(2100, 12, 31, "00/12/31")]
    public void 日付の表記(int? y, int? m, int? d, string expected) =>
        Assert.Equal(expected, Format.FormatDate(new PartialDate { Year = y, Month = m, Day = d }));

    [Fact]
    public void 行の表記_進捗は1パーセント以上_発注書は設定時のみ()
    {
        Assert.Equal("※26/06/08　サンプル案件1　月次修正－確認中、発注書：有",
            Format.FormatLine(P(2026, 6, 8, "サンプル案件1　月次修正", "※", "確認中", 0, "有")));
        Assert.Equal("・26/06/18　サンプル案件2－進行中（50%）", Format.FormatLine(P(2026, 6, 18, "サンプル案件2", "・", "進行中", 50)));
        Assert.Equal("・28/02/??　サンプル案件3", Format.FormatLine(P(2028, 2, null, "サンプル案件3")));
        Assert.Equal("・26/06/18　案件－（30%）", Format.FormatLine(P(2026, 6, 18, "案件", "・", "", 30)));
    }

    [Fact]
    public void 並び順_日付未定は先頭_年だけや年月だけも指定でき_同じ日付は登録順()
    {
        var a = P(2026, 6, 18, "a");
        var b = P(null, null, null, "b");
        var c = P(2026, 6, null, "c");   // 年月だけ(日は 00 として扱う)
        var d = P(2026, null, null, "d"); // 年だけ
        var e = P(2026, 6, 18, "e");
        var order = Format.SortProjects(new[] { a, b, c, d, e }).Select(p => p.Title);
        Assert.Equal(new[] { "b", "d", "c", "a", "e" }, order);
    }

    [Fact]
    public void 出力は_カテゴリごとに_日付順()
    {
        var data = new AppData();
        data.Sections.Add(new Section { Id = "s1", Name = "カテゴリA" });
        data.Sections.Add(new Section { Id = "s2", Name = "カテゴリB" });
        var p1 = P(2026, 7, 1, "後"); p1.SectionId = "s1";
        var p2 = P(2026, 6, 1, "先"); p2.SectionId = "s1";
        var p3 = P(null, null, null, "別"); p3.SectionId = "s2";
        data.Projects.AddRange(new[] { p1, p2, p3 });
        Assert.Equal("■カテゴリA\n・26/06/01　先\n・26/07/01　後\n■カテゴリB\n・??/??/??　別", Format.GenerateOutput(data));
    }

    [Fact]
    public void 月次集計_未定は末尾_新しい月から_完了は_済記号か100パーセント()
    {
        var list = new List<Project>
        {
            P(2026, 6, 1, progress: 100), P(2026, 6, 2, progress: 50), P(2026, 6, 3, marker: "✗"),
            P(2026, 7, 1, progress: 10), P(null, 7, 1), P(2025, 12, 1, progress: 99),
        };
        var rows = Format.MonthlyStats(list);
        Assert.Equal(new[] { "2026-07", "2026-06", "2025-12", "" }, rows.Select(r => r.Key));
        var june = rows.Single(r => r.Key == "2026-06");
        Assert.Equal(3, june.Count);
        Assert.Equal(2, june.Done);
        Assert.Equal(50, june.Average); // (100+50+0)/3 = 50
        Assert.Equal("日付未定", Format.MonthLabel(""));
        Assert.Equal("2026年06月", Format.MonthLabel("2026-06"));
        var total = Format.TotalStats(list);
        Assert.Equal(6, total.Count);
    }
}

public class StorageTests
{
    private static string Envelope(string data) => "{\"data\":" + data + "}";

    [Fact]
    public void 保存して読み込める_形式は_data_の中()
    {
        using var d = new TempDir();
        var s = new Storage(d.File("data.json"));
        var data = new AppData();
        data.Sections.Add(new Section { Id = "s", Name = "カテゴリ" });
        data.Projects.Add(new Project { Id = "p", SectionId = "s", Title = "案件", Date = new PartialDate { Year = 2026, Month = 6 }, Progress = 40 });
        s.Save(data);
        var text = File.ReadAllText(d.File("data.json"));
        using (var doc = JsonDocument.Parse(text)) Assert.True(doc.RootElement.TryGetProperty("data", out _));
        var (loaded, rec) = s.Load();
        Assert.Null(rec);
        Assert.Equal("案件", loaded.Projects[0].Title);
        Assert.Equal(2026, loaded.Projects[0].Date.Year);
        Assert.Null(loaded.Projects[0].Date.Day);
        Assert.Equal(40, loaded.Projects[0].Progress);
    }

    [Fact]
    public void ファイルが無ければ空のデータ()
    {
        using var d = new TempDir();
        var (data, rec) = new Storage(d.File("data.json")).Load();
        Assert.Null(rec);
        Assert.Empty(data.Sections);
        Assert.Equal(3, data.Settings.Markers.Count);
        Assert.Equal("dark", data.Settings.Theme);
    }

    [Fact]
    public void v2_の形式を読む_足りない設定は既定値で補う()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("data.json"), Envelope("""
            {"sections":[{"id":"s","name":"A"}],
             "projects":[{"id":"p","sectionId":"s","date":{"year":2026,"month":6,"day":8},"title":"t","marker":"※","status":"確認中","progress":50,"order":"有","extra":1}],
             "templates":[{"id":"t","name":"月次","projects":[{"title":"x","marker":"・","status":"","order":""}]}],
             "settings":{"theme":"light","previewWidth":500}}
            """));
        var (data, _) = new Storage(d.File("data.json")).Load();
        Assert.Equal("light", data.Settings.Theme);
        Assert.Equal(500, data.Settings.PreviewWidth);
        Assert.Equal(8, data.Settings.Statuses.Count);   // 既定値
        Assert.Equal(220, data.Settings.ColumnWidths.Date);
        Assert.Equal("有", data.Projects[0].Order);
        Assert.Equal("月次", data.Templates[0].Name);
    }

    [Fact]
    public void 旧形式_v1_iso日付を読む()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("data.json"), Envelope("""{"sections":[],"projects":[{"id":"1","sectionId":"s","date":"2026-06-08","title":"a","marker":"・","status":"進行中","progress":20},{"id":"2","sectionId":"s","date":null,"title":"b"}]}"""));
        var (data, _) = new Storage(d.File("data.json")).Load();
        Assert.Equal(8, data.Projects[0].Date.Day);
        Assert.True(data.Projects[1].Date.IsEmpty);
        Assert.Equal("", data.Projects[1].Order);
    }

    [Fact]
    public void 旧形式_v0_日付の文字列と記号と_ステータス内の進捗を読む()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("data.json"), Envelope("""{"sections":[],"projects":[{"id":"1","sectionId":"s","dateText":"06/09","title":"a","marker":"attention","status":"進行中（50%）"},{"id":"2","sectionId":"s","dateText":"??/??","title":"b","marker":"lost","status":""}]}"""));
        var (data, _) = new Storage(d.File("data.json")).Load();
        Assert.Equal("※", data.Projects[0].Marker);
        Assert.Equal("進行中", data.Projects[0].Status);
        Assert.Equal(50, data.Projects[0].Progress);
        Assert.Equal(6, data.Projects[0].Date.Month);
        Assert.Equal(9, data.Projects[0].Date.Day);
        Assert.Equal("✗", data.Projects[1].Marker);
        Assert.True(data.Projects[1].Date.IsEmpty);
    }

    [Theory]
    [InlineData("06/??", 2026, 6, null, 2026)]   // 4月以降は、その年度
    [InlineData("08/下", 2026, 8, 25, 2026)]
    [InlineData("02/10", 2026, 2, 10, 2026)]     // 1〜3月は、翌年
    public void 旧形式の日付の文字列(string text, int nowYear, int month, int? day, int _)
    {
        var r = Storage.MigrateDateText(text, new DateTime(nowYear, 10, 1));
        Assert.Equal(month, r.Month);
        Assert.Equal(day, r.Day);
        Assert.Equal(month <= 3 ? nowYear + 1 : nowYear, r.Year);
    }

    [Fact]
    public void 年度_月の表記()
    {
        var r = Storage.MigrateDateText("27/02", new DateTime(2026, 10, 1));
        Assert.Equal(2028, r.Year);
        Assert.Equal(2, r.Month);
        Assert.Equal(2027, Storage.MigrateDateText("27/09", new DateTime(2026, 10, 1)).Year);
    }

    [Fact]
    public void 知らない項目は_書き戻しても残る()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("data.json"), Envelope("""{"sections":[{"id":"s","name":"A","note":"残す"}],"projects":[],"templates":[],"settings":{"theme":"dark","future":true}}"""));
        var s = new Storage(d.File("data.json"));
        s.Save(s.Load().Data);
        var text = File.ReadAllText(d.File("data.json"));
        Assert.Contains("\"note\": \"残す\"", text);
        Assert.Contains("\"future\": true", text);
    }

    [Fact]
    public void 保存のたびに_直前の正常なファイルが_bak_に残る()
    {
        using var d = new TempDir();
        var s = new Storage(d.File("data.json"));
        var data = new AppData();
        data.Sections.Add(new Section { Id = "1", Name = "一回目" });
        s.Save(data);
        data.Sections[0].Name = "二回目";
        s.Save(data);
        Assert.Equal("一回目", Storage.Parse(File.ReadAllText(d.File("data.json.bak")))!.Sections[0].Name);
    }

    [Fact]
    public void 壊れたファイルは退避し_bak_から復元する()
    {
        using var d = new TempDir();
        var s = new Storage(d.File("data.json"));
        var data = new AppData();
        data.Sections.Add(new Section { Id = "1", Name = "元" });
        s.Save(data);
        s.Save(data);
        File.WriteAllText(d.File("data.json"), "{ broken");
        var (loaded, rec) = s.Load();
        Assert.Equal("元", loaded.Sections[0].Name);
        Assert.Equal(Storage.RecoveryKind.RestoredBackup, rec!.Kind);
        Assert.Equal("{ broken", File.ReadAllText(rec.CorruptPath));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"sections\":[]}")]        // data の包みが無い
    [InlineData("{\"data\":{\"projects\":[]}}")] // sections が無い
    public void 形が違うものは_壊れているとみなす(string body)
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("data.json"), body);
        var (data, rec) = new Storage(d.File("data.json")).Load();
        Assert.Equal(Storage.RecoveryKind.Empty, rec!.Kind);
        Assert.Empty(data.Sections);
    }
}

public class AppModelTests
{
    [Fact]
    public void カテゴリと案件の操作()
    {
        var m = new AppModel(new AppData());
        var changes = 0;
        m.Changed += () => changes++;
        var a = m.AddSection("A");
        var b = m.AddSection("B");
        m.MoveSection(b.Id, -1);
        Assert.Equal(new[] { "B", "A" }, m.Data.Sections.Select(s => s.Name));
        m.MoveSection(b.Id, -1); // 先頭は、これ以上動かない
        Assert.Equal("B", m.Data.Sections[0].Name);

        var p = m.AddProject(a.Id);
        Assert.Equal("・", p.Marker);
        m.ChangeProject(p.Id, x => { x.Title = "案件"; x.Progress = 150; });
        Assert.Equal(100, p.Progress); // 0〜100 に収める
        Assert.Equal(1, m.ProjectCount(a.Id));

        m.RenameSection(a.Id, "改名");
        m.DeleteSection(a.Id);
        Assert.Empty(m.Data.Projects);
        Assert.Single(m.Data.Sections);
        Assert.True(changes >= 6);
    }

    [Fact]
    public void テンプレート_保存と追加_日付と進捗は引き継がない()
    {
        var m = new AppModel(new AppData());
        var s = m.AddSection("定例");
        var t2 = m.AddSection("別");
        var p = m.AddProject(s.Id);
        m.ChangeProject(p.Id, x => { x.Title = "月次"; x.Status = "進行中"; x.Order = "有"; x.Progress = 70; x.Date = new PartialDate { Year = 2026, Month = 6, Day = 1 }; });
        var tpl = m.SaveTemplate(s.Id, "毎月");
        Assert.Single(tpl.Projects);

        m.AddFromTemplate(t2.Id, tpl);
        var added = m.Data.Projects.Single(x => x.SectionId == t2.Id);
        Assert.Equal("月次", added.Title);
        Assert.Equal("有", added.Order);
        Assert.Equal(0, added.Progress);
        Assert.True(added.Date.IsEmpty);

        m.DeleteTemplate(tpl.Id);
        Assert.Empty(m.Data.Templates);
    }

    [Fact]
    public void 設定の範囲()
    {
        var m = new AppModel(new AppData());
        m.SetPreviewWidth(5000);
        Assert.Equal(900, m.Data.Settings.PreviewWidth);
        m.SetPreviewWidth(10);
        Assert.Equal(240, m.Data.Settings.PreviewWidth);
        m.SetColumnWidth("date", 10);
        Assert.Equal(180, m.Data.Settings.ColumnWidths.Date);
        m.SetTheme("light");
        Assert.Equal("light", m.Data.Settings.Theme);
    }
}

public class UpdateCheckTests
{
    [Theory]
    [InlineData("1.10.0", "1.9.0", true)]
    [InlineData("1.2", "1.2.0", false)]
    [InlineData("x", "1.0.0", false)]
    public void 新しいかどうか(string a, string b, bool expected) => Assert.Equal(expected, UpdateCheck.IsNewer(a, b));
}
