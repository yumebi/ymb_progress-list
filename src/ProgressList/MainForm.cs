using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using ProgressList.Core;

namespace ProgressList;

/// <summary>進行状況リストの画面(WinForms)。データの扱いは、Core の AppModel をそのまま使う。</summary>
public sealed class MainForm : Form
{
    public const string UpdateRepo = "yumebi/ymb_progress-list";
    private const string AppTitle = "YMB進行状況リスト";

    private readonly AppModel _m;
    private readonly Storage _storage;
    private readonly string _dataDir;
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 500 };
    private readonly System.Windows.Forms.Timer _toastTimer = new() { Interval = 2000 };

    private readonly Panel _bar = new();
    private readonly Panel _filterBanner = new();
    private readonly Label _filterText = new();
    private readonly FlowLayoutPanel _editor = new QuietFlowPanel();
    private readonly TextBox _preview = new();
    private readonly Label _toast = new();
    private readonly Button _updateBadge = new();
    private Button _themeBtn = new();
    private SplitContainer _split = new();
    private string? _monthFilter;
    private string _updateUrl = "";

    public Rectangle LastBounds { get; private set; }
    public bool LastMaximized { get; private set; }

    private static string AppVersion() =>
        typeof(MainForm).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    public MainForm(AppModel model, Storage storage, Storage.Recovery? recovery, string dataDir, Rectangle? bounds, bool maximized)
    {
        _m = model;
        _storage = storage;
        _dataDir = dataDir;

        Text = AppTitle;
        Font = new Font("Yu Gothic UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1500, 900);
        MinimumSize = new Size(1100, 600);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? Icon;

        Opacity = 0; // 組み立て中の途中の姿は見せない(読み込み中の窓を出している)
        BuildLayout();
        Theme.Apply(this); // 入力欄などの色(ダークなら、暗い色)
        RestoreWindowState(bounds, maximized);

        _m.Changed += OnModelChanged;
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toast.Visible = false; };
        FormClosing += (_, _) =>
        {
            if (_saveTimer.Enabled) { _saveTimer.Stop(); SaveNow(); }
            LastMaximized = WindowState == FormWindowState.Maximized;
            LastBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            SaveWindowState();
        };

        Shown += async (_, _) =>
        {
            Theme.NativeTheme(this);
            SetSplitter();
            RebuildEditor();
            UpdatePreview();
            Opacity = 1;
            Splash.Stop();
            if (recovery is not null) ShowRecovery(recovery);
            await CheckUpdateAsync();
#if DEBUG
            if (Environment.GetEnvironmentVariable("YMB_SHOT") is { Length: > 0 } shot)
            {
                if (Environment.GetEnvironmentVariable("YMB_SHOT_COLW") is { Length: > 0 } cw && cw.Split(':') is [var ci, var cwv])
                    ApplyColumnWidth(int.Parse(ci), int.Parse(cwv)); // 見た目の確認用: 列の幅を変える
                if (Environment.GetEnvironmentVariable("YMB_SHOT_TOGGLE") == "1") { ToggleTheme(); }
                await Task.Delay(800);
                using var bmp = new Bitmap(Width, Height);
                DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                bmp.Save(shot, System.Drawing.Imaging.ImageFormat.Png);
                Close();
            }
#endif
        };
    }

    // ---- 画面全体 ----
    private void BuildLayout()
    {
        BackColor = Theme.Page; ForeColor = Theme.Ink;
        // 上の帯
        _bar.Dock = DockStyle.Top; _bar.Height = 52; _bar.Padding = new Padding(12, 8, 12, 8);
        var title = new Label { Text = AppTitle, AutoSize = true, Font = new Font("Yu Gothic UI", 13f, FontStyle.Bold), Dock = DockStyle.Left, TextAlign = ContentAlignment.MiddleLeft };
        var ver = new Label { Text = "v" + AppVersion(), AutoSize = true, Dock = DockStyle.Left, ForeColor = Theme.Muted, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(6, 0, 0, 6) };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        _updateBadge.Text = ""; _updateBadge.AutoSize = true; _updateBadge.Visible = false; Flat(_updateBadge);
        _updateBadge.Click += (_, _) => OpenUpdatePage();
        actions.Controls.Add(_updateBadge);
        _themeBtn = Btn(Theme.Dark ? "🌙 ダーク" : "☀ ライト", (_, _) => ToggleTheme());
        actions.Controls.Add(_themeBtn);
        actions.Controls.Add(Btn("マスタ設定", (_, _) => ShowSettings()));
        actions.Controls.Add(Btn("月次集計", (_, _) => ShowMonthly()));
        actions.Controls.Add(Btn("＋ カテゴリ追加", (_, _) => AddSection()));
        actions.Controls.Add(Btn("コピー", (_, _) => CopyOutput(), primary: true));
        actions.Controls.Add(Btn(".txt保存", (_, _) => SaveOutput()));
        _bar.Paint += (_, e) => { using var pen = new Pen(Line); e.Graphics.DrawLine(pen, 0, _bar.Height - 1, _bar.Width, _bar.Height - 1); };
        _bar.Controls.Add(actions);
        _bar.Controls.Add(ver);
        _bar.Controls.Add(title);

        // 月次ビューの絞り込みの案内
        _filterBanner.Dock = DockStyle.Top; _filterBanner.Height = 38; _filterBanner.Visible = false; _filterBanner.Padding = new Padding(12, 6, 12, 6);
        _filterBanner.BackColor = Color.FromArgb(0x3B, 0x5B, 0x99);
        _filterText.Dock = DockStyle.Left; _filterText.AutoSize = true; _filterText.ForeColor = Color.White; _filterText.TextAlign = ContentAlignment.MiddleLeft;
        var back = Btn("全件表示に戻る", (_, _) => { _monthFilter = null; RebuildEditor(); });
        back.Dock = DockStyle.Right;
        _filterBanner.Controls.Add(back);
        _filterBanner.Controls.Add(_filterText);

        // 左(編集)と右(出力プレビュー)。仕切りは、ドラッグで動かせる。
        _split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2, SplitterWidth = 6, BackColor = Theme.Gap };
        _editor.Dock = DockStyle.Fill; _editor.FlowDirection = FlowDirection.TopDown; _editor.WrapContents = false; _editor.AutoScroll = true; _editor.Padding = new Padding(12);
        _editor.SizeChanged += (_, _) => FitCards();
        _split.Panel1.Controls.Add(_editor);

        var previewHeader = new Label { Text = "出力プレビュー", Dock = DockStyle.Top, Height = 30, Padding = new Padding(10, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Yu Gothic UI", 9.5f, FontStyle.Bold) };
        _preview.Dock = DockStyle.Fill; _preview.Multiline = true; _preview.ReadOnly = true; _preview.ScrollBars = ScrollBars.Both; _preview.WordWrap = false;
        _preview.Font = new Font("BIZ UDGothic", 10f); _preview.BorderStyle = BorderStyle.None;
        _split.Panel2.Controls.Add(_preview);
        _split.Panel2.Controls.Add(previewHeader);
        _split.SplitterMoved += (_, _) => { if (_splitterReady) _m.SetPreviewWidth(_split.Panel2.Width); };

        _toast.AutoSize = true; _toast.Visible = false; _toast.Padding = new Padding(14, 8, 14, 8);
        _toast.BackColor = Color.FromArgb(0x33, 0x33, 0x33); _toast.ForeColor = Color.White; _toast.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;

        Controls.Add(_split);
        Controls.Add(_filterBanner);
        Controls.Add(_bar);
        Controls.Add(_toast);
        _toast.BringToFront();
    }

    private bool _splitterReady;

    private void SetSplitter()
    {
        // 最小の幅は、画面の幅が決まってからでないと、設定できない
        _split.Panel1MinSize = 500;
        _split.Panel2MinSize = 240;
        var preview = Math.Clamp(_m.Data.Settings.PreviewWidth, 240, Math.Max(240, _split.Width - _split.Panel1MinSize - _split.SplitterWidth));
        _split.SplitterDistance = _split.Width - preview - _split.SplitterWidth;
        _splitterReady = true;
    }

    private static readonly Color Accent = Theme.Accent;
    private static bool Dark => Theme.Dark;
    private static Color Line => Theme.Line;

    private static Button Flat(Button b, bool primary = false) => Theme.Style(b, primary);

    private static Button Btn(string text, EventHandler click, bool primary = false)
    {
        var b = Flat(new Button { Text = text, AutoSize = true, MinimumSize = new Size(0, 30), Padding = new Padding(8, 0, 8, 0), Margin = new Padding(4, 0, 0, 0) }, primary);
        b.Click += click;
        return b;
    }

    // ---- 変更の反映と保存 ----
    private void OnModelChanged()
    {
        UpdatePreview();
        _saveTimer.Stop();
        _saveTimer.Start(); // 変更の500ms後に、自動保存
    }

    private void UpdatePreview() => _preview.Text = Format.GenerateOutput(_m.Data).Replace("\n", "\r\n");

    private void SaveNow()
    {
        try { _storage.Save(_m.Data); }
        catch (Exception e) { MessageBox.Show(this, "保存に失敗しました。\n" + e.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void ShowToast(string text)
    {
        _toast.Text = text;
        _toast.Location = new Point(16, ClientSize.Height - _toast.PreferredSize.Height - 16);
        _toast.Visible = true;
        _toast.BringToFront();
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // ---- 編集欄 ----
    private readonly List<SectionView> _sections = new();

    private void RebuildEditor()
    {
        var scroll = new Point(-_editor.AutoScrollPosition.X, -_editor.AutoScrollPosition.Y);
        _editor.SuspendLayout();
        foreach (Control c in _editor.Controls) c.Dispose();
        _editor.Controls.Clear();
        _sections.Clear();

        if (_monthFilter is not null)
        {
            _filterText.Text = $"月次ビュー: {Format.MonthLabel(_monthFilter)} の案件を表示中";
            _filterBanner.Visible = true;
        }
        else _filterBanner.Visible = false;

        for (var i = 0; i < _m.Data.Sections.Count; i++)
        {
            var sv = new SectionView(this, _m.Data.Sections[i], i == 0, i == _m.Data.Sections.Count - 1);
            _sections.Add(sv);
            _editor.Controls.Add(sv);
        }
        FitCards();
        Theme.Apply(_editor); // 作り直した行の入力欄にも、いまの色を付ける
        _editor.ResumeLayout(true);
        _editor.AutoScrollPosition = scroll;
        BeginInvoke(() => Theme.NativeTheme(_editor)); // 部品ができてから、入力欄・スクロールバーの見た目を合わせる
    }

    /// <summary>列の幅を、全部のカテゴリに、その場で反映する(ドラッグ中)。</summary>
    private void ApplyColumnWidth(int col, int width)
    {
        var w = _m.Data.Settings.ColumnWidths; // ドラッグ中は、保存しない。手を離したときに、SetColumnWidth で保存する
        switch (col)
        {
            case 0: w.Marker = width; break;
            case 1: w.Date = width; break;
            case 2: w.Title = width; break;
            case 3: w.Status = width; break;
            case 4: w.Progress = width; break;
            case 5: w.Order = width; break;
        }
        foreach (var s in _sections) s.ApplyColumnWidth(col, width);
        FitCards();
    }

    private void FitCards()
    {
        var width = Math.Max(400, _editor.ClientSize.Width - _editor.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
        // 列を広げて、カードの幅を超えるときは、カードを広げる(横にスクロールして、右の列まで操作できる)
        var c = _m.Data.Settings.ColumnWidths;
        width = Math.Max(width, c.Marker + c.Date + c.Title + c.Status + c.Progress + c.Order + 30 + 48);
        foreach (var s in _sections) s.Width = width;
    }

    private IEnumerable<Project> VisibleProjects(Section s) =>
        Format.SortProjects(_m.Data.Projects.Where(p => p.SectionId == s.Id && (_monthFilter is null || Format.MonthKey(p) == _monthFilter)));

    private void AddSection()
    {
        _m.AddSection();
        RebuildEditor();
        _editor.ScrollControlIntoView(_sections[^1]);
        _sections[^1].FocusName();
    }

    // ---- カテゴリのカード ----
    private sealed class SectionView : Panel
    {
        private readonly MainForm _f;
        private readonly Section _s;
        private readonly FlowLayoutPanel _rows = new();
        private readonly Dictionary<string, ProjectRow> _byId = new();
        private TextBox _name = new();

        public SectionView(MainForm f, Section s, bool isFirst, bool isLast)
        {
            _f = f; _s = s;
            BorderStyle = BorderStyle.None;
            BackColor = Theme.Card;
            Padding = new Padding(10); Margin = new Padding(0, 0, 0, 12);
            // 薄い枠と、左の赤い線
            Resize += (_, _) => Invalidate();
            Paint += (_, e) =>
            {
                using var pen = new Pen(Line);
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
                using var bar = new SolidBrush(Accent);
                e.Graphics.FillRectangle(bar, 0, 0, 3, Height);
            };

            // 幅は外(編集欄)が決め、高さは中身に合わせる
            var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(14, 10) };
            col.SizeChanged += (_, _) => Height = col.Height + Padding.Vertical + 4;

            var head = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
            head.Controls.Add(new Label { Text = "■", AutoSize = true, ForeColor = Color.FromArgb(0xC3, 0x00, 0x2F), Margin = new Padding(0, 6, 4, 0) });
            _name = new TextBox { Width = 320, Text = s.Name, PlaceholderText = "カテゴリ名(例: サンプルカテゴリA)" };
            _name.TextChanged += (_, _) => _f._m.RenameSection(_s.Id, _name.Text);
            head.Controls.Add(_name);
            head.Controls.Add(SmallBtn("⤓保存", () => _f.SaveTemplate(this)));
            head.Controls.Add(SmallBtn("⤒追加", () => _f.PickTemplate(this)));
            var up = SmallBtn("↑", () => { _f._m.MoveSection(_s.Id, -1); _f.RebuildEditor(); }); up.Enabled = !isFirst;
            var down = SmallBtn("↓", () => { _f._m.MoveSection(_s.Id, 1); _f.RebuildEditor(); }); down.Enabled = !isLast;
            head.Controls.Add(up); head.Controls.Add(down);
            head.Controls.Add(SmallBtn("✕", () => _f.DeleteSection(_s)));
            col.Controls.Add(head);

            _rows.FlowDirection = FlowDirection.TopDown; _rows.WrapContents = false; _rows.AutoSize = true;
            col.Controls.Add(_rows);

            var add = SmallBtn("＋ 案件追加", () => { var p = _f._m.AddProject(_s.Id); Rebuild(); _byId[p.Id].FocusTitle(); });
            add.Margin = new Padding(0, 6, 0, 0);
            col.Controls.Add(add);
            Controls.Add(col);
            Rebuild();
            Height = col.Height + Padding.Vertical + 4;
        }

        private static Button SmallBtn(string text, Action click)
        {
            var b = Flat(new Button { Text = text, AutoSize = true, MinimumSize = new Size(0, 28), Padding = new Padding(6, 0, 6, 0), Margin = new Padding(4, 0, 0, 0) });
            b.Click += (_, _) => click();
            return b;
        }

        public Section Section => _s;

        /// <summary>見出しと全部の行の、指定した列の幅を変える。</summary>
        public void ApplyColumnWidth(int col, int width)
        {
            _rows.SuspendLayout();
            foreach (Control c in _rows.Controls)
                if (c is TableLayoutPanel t && t.ColumnStyles.Count > col) t.ColumnStyles[col].Width = width;
            _rows.ResumeLayout(true);
        }

        public void FocusName() => _name.Focus();

        public void Rebuild()
        {
            _rows.SuspendLayout();
            foreach (Control c in _rows.Controls) c.Dispose();
            _rows.Controls.Clear();
            _byId.Clear();
            var list = _f.VisibleProjects(_s).ToList();
            if (list.Count > 0) _rows.Controls.Add(new ColumnHeader(_f, _f._m.Data.Settings.ColumnWidths));
            foreach (var p in list)
            {
                var row = new ProjectRow(_f, p, this);
                _byId[p.Id] = row;
                _rows.Controls.Add(row);
            }
            _rows.ResumeLayout(true);
        }

        /// <summary>日付が変わったときに、行の並びだけを入れ替える(入力中の欄は、そのまま)。</summary>
        public void Resort()
        {
            var order = _f.VisibleProjects(_s).ToList();
            var offset = _rows.Controls.Count > 0 && _rows.Controls[0] is ColumnHeader ? 1 : 0;
            for (var i = 0; i < order.Count; i++)
                if (_byId.TryGetValue(order[i].Id, out var row)) _rows.Controls.SetChildIndex(row, i + offset);
        }

        public void RemoveRow(string id)
        {
            _f._m.DeleteProject(id);
            Rebuild();
        }
    }

    private static readonly string[] ColumnTitles = { "済", "日付", "案件名", "ステータス", "進捗率", "発注書", "" };

    private static TableLayoutPanel NewRowTable(ColumnWidths w)
    {
        var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 7, Margin = new Padding(0), Padding = new Padding(0) };
        foreach (var width in new[] { w.Marker, w.Date, w.Title, w.Status, w.Progress, w.Order, 30 })
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
        return t;
    }

    private sealed class ColumnHeader : TableLayoutPanel
    {
        private static readonly string[] Keys = { "marker", "date", "title", "status", "progress", "order" };
        private static readonly int[] MinWidths = { 40, 180, 80, 80, 130, 60 };
        private readonly MainForm _f;
        private int _dragCol = -1, _startX, _startWidth;

        public ColumnHeader(MainForm f, ColumnWidths w)
        {
            _f = f;
            AutoSize = true; ColumnCount = 7; Margin = new Padding(0, 0, 0, 2);
            foreach (var width in new[] { w.Marker, w.Date, w.Title, w.Status, w.Progress, w.Order, 30 })
                ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            for (var i = 0; i < ColumnTitles.Length; i++)
            {
                var label = new Label { Text = ColumnTitles[i], AutoSize = true, ForeColor = Theme.Muted, Font = new Font("Yu Gothic UI", 8.5f), Margin = new Padding(4, 0, 0, 0) };
                Hook(label);
                Controls.Add(label, i, 0);
            }
            Hook(this);
        }

        /// <summary>列の境目(境目の左右4px)にマウスを置くと、左右矢印になり、ドラッグで幅を変えられる。</summary>
        private void Hook(Control c)
        {
            int X(MouseEventArgs e) => c == this ? e.X : c.Left + e.X;
            c.MouseMove += (_, e) =>
            {
                var x = X(e);
                if (_dragCol >= 0)
                {
                    var width = Math.Max(MinWidths[_dragCol], _startWidth + x - _startX);
                    _f.ApplyColumnWidth(_dragCol, width);
                    return;
                }
                Cursor = BoundaryAt(x) >= 0 ? Cursors.SizeWE : Cursors.Default;
            };
            c.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                var col = BoundaryAt(X(e));
                if (col < 0) return;
                _dragCol = col; _startX = X(e); _startWidth = (int)ColumnStyles[col].Width;
                c.Capture = true;
            };
            c.MouseUp += (_, _) =>
            {
                if (_dragCol < 0) return;
                var col = _dragCol;
                _dragCol = -1;
                c.Capture = false;
                _f._m.SetColumnWidth(Keys[col], (int)ColumnStyles[col].Width); // 離したときに、保存する
            };
        }

        private int BoundaryAt(int x)
        {
            var edge = 0;
            for (var i = 0; i < Keys.Length; i++)
            {
                edge += (int)ColumnStyles[i].Width;
                if (Math.Abs(x - edge) <= 4) return i;
            }
            return -1;
        }
    }

    // ---- 案件の1行 ----
    private sealed class ProjectRow : TableLayoutPanel
    {
        private readonly MainForm _f;
        private readonly Project _p;
        private readonly TextBox _title;
        private readonly ComboBox _year = new(), _month = new(), _day = new();

        public ProjectRow(MainForm f, Project p, SectionView section)
        {
            _f = f; _p = p;
            var s = f._m.Data.Settings;
            AutoSize = true; ColumnCount = 7; Margin = new Padding(0, 1, 0, 1);
            foreach (var width in new[] { s.ColumnWidths.Marker, s.ColumnWidths.Date, s.ColumnWidths.Title, s.ColumnWidths.Status, s.ColumnWidths.Progress, s.ColumnWidths.Order, 30 })
                ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));

            void Edit(Action<Project> change, bool resort = false)
            {
                f._m.ChangeProject(p.Id, change);
                if (resort) section.Resort();
            }

            // 済(行頭記号)
            var marker = Combo(s.Markers, p.Marker, false);
            marker.SelectedIndexChanged += (_, _) => { Edit(x => x.Marker = (string)marker.SelectedItem!); Tint(); };
            Controls.Add(marker, 0, 0);

            // 日付(年・月・日それぞれ「未定」可)+ カレンダー
            var date = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            var thisYear = DateTime.Now.Year;
            FillDate(_year, Enumerable.Range(thisYear - 1, 6).ToList(), p.Date.Year);
            FillDate(_month, Enumerable.Range(1, 12).ToList(), p.Date.Month);
            FillDate(_day, Enumerable.Range(1, 31).ToList(), p.Date.Day);
            _year.Width = 66; _month.Width = 56; _day.Width = 56;
            void DateChanged()
            {
                Edit(x => x.Date = new PartialDate { Year = Sel(_year), Month = Sel(_month), Day = Sel(_day) }, resort: true);
            }
            _year.SelectedIndexChanged += (_, _) => DateChanged();
            _month.SelectedIndexChanged += (_, _) => DateChanged();
            _day.SelectedIndexChanged += (_, _) => DateChanged();
            var cal = Flat(new Button { Text = "📅", Width = 30, Height = 26, Margin = new Padding(2, 0, 0, 0) });
            cal.Click += (_, _) => ShowCalendar(cal);
            date.Controls.Add(_year); date.Controls.Add(_month); date.Controls.Add(_day); date.Controls.Add(cal);
            Controls.Add(date, 1, 0);

            // 案件名
            _title = new TextBox { Text = p.Title, PlaceholderText = "案件名", Dock = DockStyle.Fill, Margin = new Padding(2, 2, 2, 0) };
            _title.TextChanged += (_, _) => Edit(x => x.Title = _title.Text);
            Controls.Add(_title, 2, 0);

            // ステータス
            var status = Combo(new[] { "" }.Concat(s.Statuses).ToList(), p.Status, true);
            status.SelectedIndexChanged += (_, _) => Edit(x => x.Status = (string)status.SelectedItem!);
            Controls.Add(status, 3, 0);

            // 進捗率(スライダー + 数値)
            var prog = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            var bar = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 25, SmallChange = 5, LargeChange = 10, Value = Math.Clamp(p.Progress, 0, 100), Width = 100, Height = 28, TickStyle = TickStyle.None, AutoSize = false, Margin = new Padding(0) };
            var num = new NumericUpDown { Minimum = 0, Maximum = 100, Value = Math.Clamp(p.Progress, 0, 100), Width = 52, Margin = new Padding(4, 2, 0, 0) };
            var syncing = false;
            bar.ValueChanged += (_, _) => { if (syncing) return; syncing = true; var v = (int)Math.Round(bar.Value / 5.0) * 5; num.Value = v; Edit(x => x.Progress = v); syncing = false; };
            num.ValueChanged += (_, _) => { if (syncing) return; syncing = true; bar.Value = (int)num.Value; Edit(x => x.Progress = (int)num.Value); syncing = false; };
            prog.Controls.Add(bar); prog.Controls.Add(num); prog.Controls.Add(new Label { Text = "%", AutoSize = true, Margin = new Padding(2, 6, 0, 0) });
            Controls.Add(prog, 4, 0);

            // 発注書
            var order = Combo(new[] { "" }.Concat(s.OrderOptions).ToList(), p.Order, true);
            order.SelectedIndexChanged += (_, _) => Edit(x => x.Order = (string)order.SelectedItem!);
            Controls.Add(order, 5, 0);

            var del = Flat(new Button { Text = "✕", Width = 26, Height = 26, Margin = new Padding(2, 0, 0, 0) });
            del.Click += (_, _) => section.RemoveRow(p.Id);
            Controls.Add(del, 6, 0);
            Tint();
        }

        public void FocusTitle() => _title.Focus();

        private void Tint() => _title.ForeColor = _p.Marker == "✗" ? Theme.Muted : Theme.Ink;

        private static int? Sel(ComboBox c) => c.SelectedItem is int i ? i : null;

        private static void FillDate(ComboBox c, List<int> values, int? current)
        {
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.Items.Add("未定");
            // 範囲外の値(古い年など)も、そのまま選べるように加える
            if (current is { } cur && !values.Contains(cur)) values = values.Append(cur).OrderBy(v => v).ToList();
            foreach (var v in values) c.Items.Add(v);
            c.SelectedItem = current is { } x ? x : "未定";
            c.Margin = new Padding(2, 1, 0, 0);
        }

        private static ComboBox Combo(List<string> options, string current, bool allowEmpty)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(2, 1, 2, 0) };
            var items = options.ToList();
            if (current.Length > 0 && !items.Contains(current)) items.Insert(allowEmpty ? 1 : 0, current);
            foreach (var o in items) c.Items.Add(o);
            if (allowEmpty && c.Items.Count > 0 && (string)c.Items[0]! == "") { /* 先頭の空は、「（なし）」の意味 */ }
            c.SelectedItem = items.Contains(current) ? current : (allowEmpty ? "" : items.FirstOrDefault());
            if (allowEmpty)
            {
                c.FormattingEnabled = true;
                c.Format += (_, e) => { if (e.ListItem is "") e.Value = "（なし）"; };
            }
            return c;
        }

        private void ShowCalendar(Control anchor)
        {
            var cal = new MonthCalendar { MaxSelectionCount = 1 };
            if (_p.Date is { Year: { } y, Month: { } m, Day: { } d } && m is >= 1 and <= 12 && d is >= 1 and <= 31)
                try { cal.SetDate(new DateTime(y, m, Math.Min(d, DateTime.DaysInMonth(y, m)))); } catch (ArgumentException) { /* 不正な日付は、今日のまま */ }
            var host = new ToolStripControlHost(cal) { Margin = Padding.Empty, Padding = Padding.Empty };
            var drop = new ToolStripDropDown { Padding = Padding.Empty };
            drop.Items.Add(host);
            cal.DateSelected += (_, e) =>
            {
                drop.Close();
                var dt = e.Start;
                _year.SelectedItem = _year.Items.Contains(dt.Year) ? dt.Year : AddYear(dt.Year);
                _month.SelectedItem = dt.Month;
                _day.SelectedItem = dt.Day;
            };
            drop.Show(anchor, new Point(0, anchor.Height));
        }

        private object AddYear(int y)
        {
            _year.Items.Add(y);
            return y;
        }
    }

    // ---- 操作 ----
    private void DeleteSection(Section s)
    {
        var count = _m.ProjectCount(s.Id);
        if (count > 0 && MessageBox.Show(this, $"「{s.Name}」と配下の{count}件の案件を削除します。よろしいですか?", "カテゴリ削除", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _m.DeleteSection(s.Id);
        RebuildEditor();
    }

    private void SaveTemplate(SectionView sv)
    {
        var section = sv.Section;
        var count = _m.ProjectCount(section.Id);
        using var dlg = new TextInputForm("テンプレート保存", "テンプレート名(例: 毎月の定例案件)", section.Name, $"{count}件の案件を保存します。日付・進捗率は、テンプレートに含めません。");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _m.SaveTemplate(section.Id, dlg.Value);
        ShowToast("テンプレートを保存しました");
    }

    private void PickTemplate(SectionView sv)
    {
        using var dlg = new TemplatePickForm(_m);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Picked is not { } t) return;
        _m.AddFromTemplate(sv.Section.Id, t);
        sv.Rebuild();
        ShowToast($"テンプレート「{t.Name}」を追加しました");
    }

    private void ShowSettings()
    {
        using var dlg = new SettingsForm(_m.Data.Settings);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _m.NotifySettingsChanged();
        RebuildEditor();
    }

    private void ShowMonthly()
    {
        using var dlg = new MonthlyForm(_m.Data.Projects);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.PickedKey is not { } key) return;
        _monthFilter = key;
        RebuildEditor();
    }

    private void ToggleTheme()
    {
        var from = Theme.Dark;
        _m.SetTheme(from ? "light" : "dark");
        Theme.Dark = !from;
        SuspendLayout();
        Theme.Apply(this, from); // 画面を作り直さず、部品の色を、その場で付け替える
        _themeBtn.Text = Theme.Dark ? "🌙 ダーク" : "☀ ライト";
        ResumeLayout(true);
    }

    private string OutputText() => Format.GenerateOutput(_m.Data).Replace("\n", "\r\n");

    private void CopyOutput()
    {
        try { Clipboard.SetText(OutputText()); ShowToast("クリップボードにコピーしました"); }
        catch (Exception e) { MessageBox.Show(this, "コピーに失敗しました。\n" + e.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void SaveOutput()
    {
        using var dlg = new SaveFileDialog { FileName = $"進行状況_{DateTime.Now:yyyyMMdd}.txt", Filter = "テキスト (*.txt)|*.txt", DefaultExt = "txt" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(dlg.FileName, OutputText(), new UTF8Encoding(false));
        ShowToast("保存しました");
    }

    // ---- 更新確認、復元の通知 ----
    private async Task CheckUpdateAsync()
    {
        using var http = new HttpClient();
        var release = await UpdateCheck.FetchLatestAsync(UpdateRepo, http);
        if (release is null || !UpdateCheck.IsNewer(release.Version, AppVersion())) return;
        _updateUrl = release.Url.Length > 0 ? release.Url : $"https://github.com/{UpdateRepo}/releases/latest";
        _updateBadge.Text = $"🆕 v{release.Version} が公開されています";
        _updateBadge.Visible = true;
        if (MessageBox.Show(this, $"新しいバージョン v{release.Version} が公開されています(現在: v{AppVersion()})。\nダウンロードページを開きますか?", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            OpenUpdatePage();
    }

    private void OpenUpdatePage()
    {
        if (UpdateCheck.IsAllowedUrl(_updateUrl, UpdateRepo))
            Process.Start(new ProcessStartInfo(_updateUrl) { UseShellExecute = true });
    }

    private void ShowRecovery(Storage.Recovery r)
    {
        var text = r.Kind == Storage.RecoveryKind.RestoredBackup
            ? $"データファイルが壊れていたため、バックアップから復元しました。\n\n壊れたファイルは、次の場所に退避してあります。\n{r.CorruptPath}\n\n直前の保存より少し前の状態に戻っている可能性があります。"
            : $"データファイルが壊れていて、使えるバックアップも見つかりませんでした。空の状態で起動します。\n\n壊れたファイルは、次の場所に退避してあります(削除しないでください)。\n{r.CorruptPath}";
        MessageBox.Show(this, text, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // ---- ウインドウの位置・大きさ ----
    private string WindowStateFile => Path.Combine(_dataDir, "window-state.json");

    private void RestoreWindowState(Rectangle? bounds, bool maximized)
    {
        try
        {
            Rectangle b;
            var max = maximized;
            if (bounds is { } given) b = given;
            else
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(WindowStateFile));
                var r = doc.RootElement;
                int Num(string n, int d) => r.TryGetProperty(n, out var v) && v.TryGetInt32(out var x) ? x : d;
                b = new Rectangle(Num("x", int.MinValue), Num("y", int.MinValue), Num("width", Width), Num("height", Height));
                max = r.TryGetProperty("isMaximized", out var m) && m.ValueKind == JsonValueKind.True;
            }
            var area = SystemInformation.VirtualScreen;
            var width = Math.Clamp(b.Width, MinimumSize.Width, area.Width);
            var height = Math.Clamp(b.Height, MinimumSize.Height, area.Height);
            var strip = new Rectangle(b.X, b.Y, Math.Min(width, 160), 40);
            var x = b.X; var y = b.Y;
            if (x == int.MinValue || y == int.MinValue || !Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(strip)))
            {
                var wa = Screen.PrimaryScreen?.WorkingArea ?? area;
                x = wa.Left + Math.Max(0, (wa.Width - width) / 2);
                y = wa.Top + Math.Max(0, (wa.Height - height) / 2);
            }
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(x, y, width, height);
            if (max) WindowState = FormWindowState.Maximized;
        }
        catch (Exception)
        {
            // 初回、または読めない場合は、既定の位置
        }
    }

    private void SaveWindowState()
    {
        try
        {
            var b = LastBounds;
            Storage.AtomicWrite(WindowStateFile, JsonSerializer.Serialize(new { x = b.X, y = b.Y, width = b.Width, height = b.Height, isMaximized = LastMaximized }));
        }
        catch (Exception)
        {
            // 保存できなくても、終了は妨げない
        }
    }

}
