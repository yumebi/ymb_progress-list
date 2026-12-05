namespace ProgressList.Core;

/// <summary>データの操作をまとめたもの(画面に依存しない)。変更があると Changed が起きる。</summary>
public sealed class AppModel
{
    public AppData Data { get; private set; }

    public event Action? Changed;

    public AppModel(AppData data) => Data = data;

    private void Notify() => Changed?.Invoke();

    private static string NewId() => Guid.NewGuid().ToString();

    // ---- カテゴリ ----
    public Section AddSection(string name = "")
    {
        var s = new Section { Id = NewId(), Name = name };
        Data.Sections.Add(s);
        Notify();
        return s;
    }

    public void RenameSection(string id, string name)
    {
        var s = Data.Sections.Find(x => x.Id == id);
        if (s is null || s.Name == name) return;
        s.Name = name;
        Notify();
    }

    /// <summary>1つ上(-1)または下(+1)へ動かす。</summary>
    public void MoveSection(string id, int dir)
    {
        var i = Data.Sections.FindIndex(x => x.Id == id);
        var j = i + dir;
        if (i < 0 || j < 0 || j >= Data.Sections.Count) return;
        (Data.Sections[i], Data.Sections[j]) = (Data.Sections[j], Data.Sections[i]);
        Notify();
    }

    public int ProjectCount(string sectionId) => Data.Projects.Count(p => p.SectionId == sectionId);

    public void DeleteSection(string id)
    {
        Data.Sections.RemoveAll(x => x.Id == id);
        Data.Projects.RemoveAll(p => p.SectionId == id);
        Notify();
    }

    // ---- 案件 ----
    public Project AddProject(string sectionId)
    {
        var p = new Project { Id = NewId(), SectionId = sectionId, Marker = Data.Settings.Markers.FirstOrDefault() ?? "・" };
        Data.Projects.Add(p);
        Notify();
        return p;
    }

    public void ChangeProject(string id, Action<Project> change)
    {
        var p = Data.Projects.Find(x => x.Id == id);
        if (p is null) return;
        change(p);
        p.Progress = Math.Clamp(p.Progress, 0, 100);
        Notify();
    }

    public void DeleteProject(string id)
    {
        if (Data.Projects.RemoveAll(p => p.Id == id) > 0) Notify();
    }

    // ---- テンプレート ----
    public ProjectTemplate SaveTemplate(string sectionId, string name)
    {
        var t = new ProjectTemplate
        {
            Id = NewId(),
            Name = name,
            Projects = Format.SortProjects(Data.Projects.Where(p => p.SectionId == sectionId))
                .Select(p => new TemplateProject { Title = p.Title, Marker = p.Marker, Status = p.Status, Order = p.Order }).ToList(),
        };
        Data.Templates.Add(t);
        Notify();
        return t;
    }

    public void AddFromTemplate(string sectionId, ProjectTemplate t)
    {
        foreach (var tp in t.Projects)
            Data.Projects.Add(new Project { Id = NewId(), SectionId = sectionId, Title = tp.Title, Marker = tp.Marker, Status = tp.Status, Order = tp.Order });
        Notify();
    }

    public void DeleteTemplate(string id)
    {
        if (Data.Templates.RemoveAll(t => t.Id == id) > 0) Notify();
    }

    // ---- 設定 ----
    public void SetTheme(string theme)
    {
        Data.Settings.Theme = theme;
        Notify();
    }

    public void SetPreviewWidth(int width)
    {
        Data.Settings.PreviewWidth = Math.Clamp(width, 240, 900);
        Notify();
    }

    public void SetColumnWidth(string key, int width)
    {
        var c = Data.Settings.ColumnWidths;
        switch (key)
        {
            case "marker": c.Marker = Math.Max(40, width); break;
            case "date": c.Date = Math.Max(180, width); break;
            case "title": c.Title = Math.Max(80, width); break;
            case "status": c.Status = Math.Max(80, width); break;
            case "progress": c.Progress = Math.Max(130, width); break;
            case "order": c.Order = Math.Max(60, width); break;
        }
        Notify();
    }

    public void NotifySettingsChanged() => Notify();
}
