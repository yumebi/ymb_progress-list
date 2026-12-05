using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ProgressList.Core;

/// <summary>
/// data.json の読み書き。形式は Tauri 版(tauri-plugin-store)と同じ <c>{ "data": { ... } }</c>。
/// - 保存は原子的(一時ファイル + rename)で、直前の正常なファイルを .bak に残す
/// - 壊れたファイルを読んだときは、退避してから .bak で復元する(空で上書きしない)
/// - 古い形式(v0: dateText、v1: ISO 日付)は、読み込み時に変換する
/// </summary>
public sealed class Storage
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _file;
    private readonly string _backup;
    private readonly Func<DateTime> _now;

    public Storage(string file, Func<DateTime>? now = null)
    {
        _file = file;
        _backup = file + ".bak";
        _now = now ?? (() => DateTime.Now);
    }

    public string FilePath => _file;

    public enum RecoveryKind { RestoredBackup, Empty }
    public sealed record Recovery(RecoveryKind Kind, string CorruptPath, string? From);

    // ---- 読み込み ----

    private (bool Ok, bool Missing, AppData? Data) TryRead(string path)
    {
        string text;
        try { text = File.ReadAllText(path, Encoding.UTF8); }
        catch (FileNotFoundException) { return (false, true, null); }
        catch (DirectoryNotFoundException) { return (false, true, null); }
        catch (Exception) { return (false, false, null); }
        var data = Parse(text);
        return data is null ? (false, false, null) : (true, false, data);
    }

    /// <summary>{ "data": {...} } を読む。形になっていなければ null(壊れているとみなす)。</summary>
    public static AppData? Parse(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty("data", out var raw) || raw.ValueKind != JsonValueKind.Object) return null;
            if (!raw.TryGetProperty("sections", out var sections) || sections.ValueKind != JsonValueKind.Array) return null;
            return Migrate(raw);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>読み込む。ファイルが無ければ空のデータ。壊れていれば、退避してバックアップで復元する。</summary>
    public (AppData Data, Recovery? Recovery) Load()
    {
        var (ok, missing, data) = TryRead(_file);
        if (ok) return (data!, null);
        if (missing)
        {
            var (bok, _, bdata) = TryRead(_backup);
            if (bok) { TryWrite(_file, File.ReadAllText(_backup, Encoding.UTF8)); return (bdata!, null); }
            return (new AppData(), null);
        }

        var corrupt = $"{_file}.corrupt-{_now():yyyyMMdd-HHmmss}";
        try { File.Move(_file, corrupt); }
        catch (Exception) { try { File.Copy(_file, corrupt, true); } catch (Exception) { /* 残せなくても続ける */ } }
        var (b2, _, d2) = TryRead(_backup);
        if (b2)
        {
            TryWrite(_file, File.ReadAllText(_backup, Encoding.UTF8));
            return (d2!, new Recovery(RecoveryKind.RestoredBackup, corrupt, _backup));
        }
        return (new AppData(), new Recovery(RecoveryKind.Empty, corrupt, null));
    }

    // ---- 保存 ----

    public void Save(AppData data)
    {
        // 直前の正常なファイルを .bak に(壊れているものでバックアップを上書きしない)
        var (ok, _, _) = TryRead(_file);
        if (ok) TryWrite(_backup, File.ReadAllText(_file, Encoding.UTF8));

        var node = new JsonObject { ["data"] = JsonSerializer.SerializeToNode(data, Json) };
        AtomicWrite(_file, node.ToJsonString(Json));
    }

    private static void TryWrite(string file, string text)
    {
        try { AtomicWrite(file, text); } catch (Exception) { /* バックアップの失敗で、本処理は止めない */ }
    }

    public static void AtomicWrite(string file, string text)
    {
        var dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir ?? ".", $".{Path.GetFileName(file)}.{Environment.ProcessId}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var bytes = new UTF8Encoding(false).GetBytes(text);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            for (var attempt = 1; ; attempt++)
            {
                try { File.Move(tmp, file, true); return; }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 6)
                {
                    Thread.Sleep(25 * attempt); // ウイルス対策ソフト等が一瞬つかんでいる場合に、やり直す
                }
            }
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception) { /* 一時ファイルが無い */ }
            throw;
        }
    }

    // ---- 古い形式からの変換(Tauri 版の storage.ts の migrate と同じ) ----

    private static readonly Dictionary<string, string> OldMarkers = new() { ["normal"] = "・", ["attention"] = "※", ["lost"] = "✗" };

    private static string Str(JsonElement e, string name, string def = "") =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? def : def;

    private static int Int(JsonElement e, string name, int def = 0) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : def;

    /// <summary>"06/09" "08/下" "06/??" "??/??" "27/02"(年度/月) → 年・月・日(部分一致可)</summary>
    public static PartialDate MigrateDateText(string t, DateTime? now = null)
    {
        t = t.Trim();
        if (t.Length == 0 || t == "??/??") return new PartialDate();
        var m = Regex.Match(t, @"^(\d{1,2})/(\d{1,2}|上|中|下|\?\?)$");
        if (!m.Success) return new PartialDate();
        var first = int.Parse(m.Groups[1].Value);
        var second = m.Groups[2].Value;
        var n = now ?? DateTime.Now;
        var baseFy = n.Month >= 4 ? n.Year : n.Year - 1;
        if (first > 12)
        {
            // 年度/月 表記
            var fy = 2000 + first;
            if (second == "??") return new PartialDate { Year = fy + 1 };
            var mo = int.Parse(second);
            return new PartialDate { Year = mo <= 3 ? fy + 1 : fy, Month = mo };
        }
        var year = first <= 3 ? baseFy + 1 : baseFy;
        if (second == "??") return new PartialDate { Year = year, Month = first };
        var day = second switch { "上" => 5, "中" => 15, "下" => 25, _ => int.Parse(second) };
        return new PartialDate { Year = year, Month = first, Day = day };
    }

    private static PartialDate MigrateIsoDate(string? s)
    {
        if (s is null) return new PartialDate();
        var m = Regex.Match(s, @"^(\d{4})-(\d{2})-(\d{2})$");
        return m.Success ? new PartialDate { Year = int.Parse(m.Groups[1].Value), Month = int.Parse(m.Groups[2].Value), Day = int.Parse(m.Groups[3].Value) } : new PartialDate();
    }

    /// <summary>旧ステータス文字列から "（50%）" を進捗率として分離する。</summary>
    public static (string Status, int Progress) ExtractProgress(string status)
    {
        var m = Regex.Match(status, @"[(（](\d{1,3})%[)）]");
        if (!m.Success) return (status, 0);
        var rest = Regex.Replace(status.Replace(m.Value, ""), @"、\s*$", "").Trim();
        return (rest, Math.Min(100, int.Parse(m.Groups[1].Value)));
    }

    private static PartialDate ReadDate(JsonElement p)
    {
        if (!p.TryGetProperty("date", out var d) || d.ValueKind != JsonValueKind.Object) return new PartialDate();
        int? Part(string n) => d.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
        return new PartialDate { Year = Part("year"), Month = Part("month"), Day = Part("day") };
    }

    public static AppData Migrate(JsonElement raw)
    {
        var data = new AppData();
        if (raw.TryGetProperty("sections", out var sections) && sections.ValueKind == JsonValueKind.Array)
            data.Sections = sections.Deserialize<List<Section>>(Json) ?? new();

        if (raw.TryGetProperty("projects", out var projects) && projects.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in projects.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object) continue;
                var id = Str(p, "id"); var sectionId = Str(p, "sectionId");
                if (p.TryGetProperty("dateText", out var dt) && dt.ValueKind == JsonValueKind.String)
                {
                    // v0: dateText 文字列 + 記号 enum
                    var (status, progress) = ExtractProgress(Str(p, "status"));
                    var marker = Str(p, "marker", "・");
                    data.Projects.Add(new Project { Id = id, SectionId = sectionId, Date = MigrateDateText(dt.GetString() ?? ""), Title = Str(p, "title"), Marker = OldMarkers.GetValueOrDefault(marker, marker), Status = status, Progress = progress });
                }
                else if (p.TryGetProperty("date", out var d) && (d.ValueKind == JsonValueKind.String || d.ValueKind == JsonValueKind.Null))
                {
                    // v1: date(ISO 文字列 | null)
                    data.Projects.Add(new Project { Id = id, SectionId = sectionId, Date = MigrateIsoDate(d.ValueKind == JsonValueKind.String ? d.GetString() : null), Title = Str(p, "title"), Marker = Str(p, "marker", "・"), Status = Str(p, "status"), Progress = Int(p, "progress"), Order = Str(p, "order") });
                }
                else
                {
                    // v2: そのまま(余分な項目は無視)
                    data.Projects.Add(new Project { Id = id, SectionId = sectionId, Date = ReadDate(p), Title = Str(p, "title"), Marker = Str(p, "marker", "・"), Status = Str(p, "status"), Progress = Int(p, "progress"), Order = Str(p, "order") });
                }
            }
        }

        if (raw.TryGetProperty("templates", out var templates) && templates.ValueKind == JsonValueKind.Array)
            data.Templates = templates.Deserialize<List<ProjectTemplate>>(Json) ?? new();

        // 足りない設定は、既定値で補う(Settings の既定値が、そのまま使われる)
        if (raw.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Object)
            data.Settings = settings.Deserialize<Settings>(Json) ?? new Settings();
        return data;
    }
}
