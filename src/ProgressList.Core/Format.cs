using System.Globalization;
using System.Text;

namespace ProgressList.Core;

/// <summary>メール等に貼り付けるテキスト一覧の生成(Tauri 版の format.ts と同じ結果)。</summary>
public static class Format
{
    /// <summary>ソート用キー。未定の項目は 0 として扱い、すべて未定なら空(先頭)。</summary>
    public static string DateSortKey(PartialDate d)
    {
        if (d.IsEmpty) return "";
        var y = (d.Year ?? 0).ToString("0000", CultureInfo.InvariantCulture);
        var m = (d.Month ?? 0).ToString("00", CultureInfo.InvariantCulture);
        var day = (d.Day ?? 0).ToString("00", CultureInfo.InvariantCulture);
        return $"{y}-{m}-{day}";
    }

    /// <summary>日付未定はカテゴリ先頭、それ以外は年・月・日の昇順(同値は登録順)。</summary>
    public static List<Project> SortProjects(IEnumerable<Project> projects) =>
        projects.Select((p, i) => (p, i, key: DateSortKey(p.Date)))
            .OrderBy(x => x.key, StringComparer.Ordinal)
            .ThenBy(x => x.i)
            .Select(x => x.p)
            .ToList();

    /// <summary>{2026,6,8} → "26/06/08"。未定の項目は "??"。</summary>
    public static string FormatDate(PartialDate d)
    {
        var y = d.Year is { } yy ? (yy % 100).ToString("00", CultureInfo.InvariantCulture) : "??";
        var m = d.Month is { } mm ? mm.ToString("00", CultureInfo.InvariantCulture) : "??";
        var day = d.Day is { } dd ? dd.ToString("00", CultureInfo.InvariantCulture) : "??";
        return $"{y}/{m}/{day}";
    }

    /// <summary>1行分。例: ※26/06/08　サンプル案件1　月次修正－確認中（50%）、発注書：有</summary>
    public static string FormatLine(Project p)
    {
        var parts = new List<string>();
        var status = p.Status.Trim();
        // 括弧・コロンは本文の表記に合わせて全角
        var progress = p.Progress > 0 ? $"（{p.Progress}%）" : "";
        if (status.Length > 0 || progress.Length > 0) parts.Add($"{status}{progress}");
        if (p.Order.Trim().Length > 0) parts.Add($"発注書：{p.Order.Trim()}");
        var suffix = parts.Count > 0 ? $"－{string.Join("、", parts)}" : "";
        return $"{p.Marker}{FormatDate(p.Date)}　{p.Title}{suffix}";
    }

    public static string GenerateOutput(AppData data)
    {
        var lines = new List<string>();
        foreach (var section in data.Sections)
        {
            lines.Add($"■{section.Name}");
            foreach (var p in SortProjects(data.Projects.Where(p => p.SectionId == section.Id)))
                lines.Add(FormatLine(p));
        }
        return string.Join("\n", lines);
    }

    // ---- 月次 ----

    /// <summary>年と月を "YYYY-MM" にまとめる(年か月が未定なら "" = 未定)。</summary>
    public static string MonthKey(Project p) =>
        p.Date.Year is { } y && p.Date.Month is { } m ? $"{y}-{m:00}" : "";

    /// <summary>"YYYY-MM" → "2026年06月"。空は「日付未定」。</summary>
    public static string MonthLabel(string key)
    {
        if (key.Length == 0) return "日付未定";
        var parts = key.Split('-');
        return $"{parts[0]}年{parts[1]}月";
    }

    public sealed record MonthRow(string Key, int Count, int Done, int Average);

    private static bool IsDone(Project p) => p.Marker == "✗" || p.Progress >= 100;

    /// <summary>月ごとの件数・完了数・平均進捗。未定は末尾、それ以外は新しい月から。</summary>
    public static List<MonthRow> MonthlyStats(IEnumerable<Project> projects)
    {
        var rows = projects.GroupBy(MonthKey)
            .Select(g => new MonthRow(g.Key, g.Count(), g.Count(IsDone), (int)Math.Round((double)g.Sum(p => p.Progress) / Math.Max(g.Count(), 1), MidpointRounding.AwayFromZero)))
            .ToList();
        rows.Sort((a, b) => a.Key.Length == 0 ? (b.Key.Length == 0 ? 0 : 1) : b.Key.Length == 0 ? -1 : string.CompareOrdinal(b.Key, a.Key));
        return rows;
    }

    public static MonthRow TotalStats(IReadOnlyCollection<Project> projects) =>
        new("", projects.Count, projects.Count(IsDone), (int)Math.Round((double)projects.Sum(p => p.Progress) / Math.Max(projects.Count, 1), MidpointRounding.AwayFromZero));
}
