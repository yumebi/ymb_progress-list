using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProgressList.Core;

// 保存形式は、Tauri 版(TypeScript の types.ts)と同じ。知らない項目は、そのまま残して書き戻す。

/// <summary>年・月・日それぞれが未定(null)を許す日付。</summary>
public sealed class PartialDate
{
    public int? Year { get; set; }
    public int? Month { get; set; }
    public int? Day { get; set; }

    public PartialDate Clone() => new() { Year = Year, Month = Month, Day = Day };
    public bool IsEmpty => Year is null && Month is null && Day is null;
}

public sealed class Project
{
    public string Id { get; set; } = "";
    public string SectionId { get; set; } = "";
    public PartialDate Date { get; set; } = new();
    public string Title { get; set; } = "";
    /// <summary>行頭記号(・ ※ ✗ など。「済」列)</summary>
    public string Marker { get; set; } = "・";
    public string Status { get; set; } = "";
    /// <summary>進捗率 0〜100</summary>
    public int Progress { get; set; }
    /// <summary>発注書(有 / 無 / 済 など。空 = 未設定)</summary>
    public string Order { get; set; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class Section
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>テンプレートに保存する案件の内容(日付・進捗率は含めない)。</summary>
public sealed class TemplateProject
{
    public string Title { get; set; } = "";
    public string Marker { get; set; } = "・";
    public string Status { get; set; } = "";
    public string Order { get; set; } = "";
}

public sealed class ProjectTemplate
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<TemplateProject> Projects { get; set; } = new();
}

public sealed class ColumnWidths
{
    public int Marker { get; set; } = 56;
    public int Date { get; set; } = 220;
    public int Title { get; set; } = 220;
    public int Status { get; set; } = 120;
    public int Progress { get; set; } = 176;
    public int Order { get; set; } = 84;
}

public sealed class Settings
{
    public List<string> Markers { get; set; } = new() { "・", "※", "✗" };
    public List<string> Statuses { get; set; } = new() { "進行中", "確認中", "作業中", "見積中", "対応中", "公開済", "納品済", "失注" };
    public List<string> OrderOptions { get; set; } = new() { "有", "無", "済" };
    public string Theme { get; set; } = "dark";
    public ColumnWidths ColumnWidths { get; set; } = new();
    /// <summary>出力プレビュー欄の幅(px)</summary>
    public int PreviewWidth { get; set; } = 420;
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class AppData
{
    public List<Section> Sections { get; set; } = new();
    public List<Project> Projects { get; set; } = new();
    public List<ProjectTemplate> Templates { get; set; } = new();
    public Settings Settings { get; set; } = new();
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
