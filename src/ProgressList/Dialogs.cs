using ProgressList.Core;

namespace ProgressList;

/// <summary>1行の文字を入力するダイアログ(テンプレート名など)。</summary>
internal sealed class TextInputForm : Form
{
    private readonly TextBox _box = new();
    public string Value => _box.Text.Trim();

    public TextInputForm(string title, string label, string initial, string note)
    {
        Text = title;
        Font = new Font("Yu Gothic UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(440, 190);

        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1 };
        table.Controls.Add(new Label { Text = label, AutoSize = true });
        _box.Text = initial; _box.Dock = DockStyle.Top;
        table.Controls.Add(_box);
        table.Controls.Add(new Label { Text = note, AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = Theme.Muted, Margin = new Padding(3, 8, 3, 8) });
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        var ok = new Button { Text = "保存", DialogResult = DialogResult.OK, AutoSize = true, Enabled = initial.Trim().Length > 0 };
        var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, AutoSize = true };
        _box.TextChanged += (_, _) => ok.Enabled = _box.Text.Trim().Length > 0;
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        table.Controls.Add(buttons);
        Controls.Add(table);
        AcceptButton = ok; CancelButton = cancel;
        Load += (_, _) => Theme.Apply(this);
    }
}

/// <summary>テンプレートの一覧から、追加するものを選ぶ(削除もできる)。</summary>
internal sealed class TemplatePickForm : Form
{
    private readonly AppModel _m;
    private readonly ListBox _list = new();
    public ProjectTemplate? Picked { get; private set; }

    public TemplatePickForm(AppModel m)
    {
        _m = m;
        Text = "テンプレートから追加";
        Font = new Font("Yu Gothic UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(460, 330);

        var note = new Label { Dock = DockStyle.Top, Height = 40, Padding = new Padding(16, 12, 16, 0), ForeColor = Theme.Muted, Text = "" };
        _list.Dock = DockStyle.Fill; _list.IntegralHeight = false;
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 8, 16, 8) };
        panel.Controls.Add(_list);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12) };
        var close = new Button { Text = "閉じる", DialogResult = DialogResult.Cancel, AutoSize = true };
        var add = new Button { Text = "追加", AutoSize = true };
        var del = new Button { Text = "削除", AutoSize = true };
        buttons.Controls.Add(close); buttons.Controls.Add(add); buttons.Controls.Add(del);
        add.Click += (_, _) => { if (_list.SelectedItem is ProjectTemplate t) { Picked = t; DialogResult = DialogResult.OK; } };
        del.Click += (_, _) =>
        {
            if (_list.SelectedItem is not ProjectTemplate t) return;
            _m.DeleteTemplate(t.Id);
            Fill(note);
        };
        _list.DoubleClick += (_, _) => add.PerformClick();
        Controls.Add(panel); Controls.Add(buttons); Controls.Add(note);
        CancelButton = close;
        Fill(note);
        Load += (_, _) => Theme.Apply(this);
    }

    private void Fill(Label note)
    {
        _list.Items.Clear();
        foreach (var t in _m.Data.Templates) _list.Items.Add(t);
        _list.DisplayMember = nameof(ProjectTemplate.Name);
        note.Text = _m.Data.Templates.Count == 0
            ? "テンプレートはまだありません。カテゴリ右上の「保存」ボタンから作れます。"
            : "追加するテンプレートを選んでください(ダブルクリックでも追加できます)。";
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }
}

/// <summary>プルダウンの選択肢(済・ステータス・発注書)の編集。</summary>
internal sealed class SettingsForm : Form
{
    private readonly Settings _s;
    private readonly List<string> _markers, _statuses, _orders;

    public SettingsForm(Settings s)
    {
        _s = s;
        _markers = s.Markers.ToList(); _statuses = s.Statuses.ToList(); _orders = s.OrderOptions.ToList();
        Text = "マスタ設定";
        Font = new Font("Yu Gothic UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(820, 440);

        var cols = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(12) };
        for (var i = 0; i < 3; i++) cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        cols.Controls.Add(Editor("済(行頭の記号)", _markers), 0, 0);
        cols.Controls.Add(Editor("ステータス", _statuses), 1, 0);
        cols.Controls.Add(Editor("発注書", _orders), 2, 0);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12) };
        var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, AutoSize = true };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        ok.Click += (_, _) =>
        {
            _s.Markers = _markers.Count > 0 ? _markers : new List<string> { "・" };
            _s.Statuses = _statuses; _s.OrderOptions = _orders;
        };
        buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
        Controls.Add(cols); Controls.Add(buttons);
        AcceptButton = ok; CancelButton = cancel;
        Load += (_, _) => Theme.Apply(this);
    }

    private static Control Editor(string title, List<string> items)
    {
        var box = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) };
        var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        foreach (var i in items) list.Items.Add(i);
        var input = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "追加する項目" };
        var add = new Button { Text = "追加", AutoSize = true };
        void Add()
        {
            var t = input.Text.Trim();
            if (t.Length == 0 || items.Contains(t)) return;
            items.Add(t); list.Items.Add(t); input.Clear();
        }
        add.Click += (_, _) => Add();
        input.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Add(); e.SuppressKeyPress = true; } };

        void Move(int dir)
        {
            var i = list.SelectedIndex; var j = i + dir;
            if (i < 0 || j < 0 || j >= items.Count) return;
            (items[i], items[j]) = (items[j], items[i]);
            list.Items.Clear(); foreach (var x in items) list.Items.Add(x);
            list.SelectedIndex = j;
        }
        var up = new Button { Text = "↑", AutoSize = true }; up.Click += (_, _) => Move(-1);
        var down = new Button { Text = "↓", AutoSize = true }; down.Click += (_, _) => Move(1);
        var del = new Button { Text = "削除", AutoSize = true };
        del.Click += (_, _) =>
        {
            var i = list.SelectedIndex;
            if (i < 0) return;
            items.RemoveAt(i); list.Items.RemoveAt(i);
            if (list.Items.Count > 0) list.SelectedIndex = Math.Min(i, list.Items.Count - 1);
        };

        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 38, FlowDirection = FlowDirection.LeftToRight };
        row.Controls.Add(up); row.Controls.Add(down); row.Controls.Add(del);
        var addRow = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 34, ColumnCount = 2 };
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        addRow.Controls.Add(input, 0, 0); addRow.Controls.Add(add, 1, 0);
        box.Controls.Add(list); box.Controls.Add(addRow); box.Controls.Add(row);
        return box;
    }
}

/// <summary>月次集計(月ごとの件数・完了数・平均進捗)。月を選ぶと、その月だけを表示する。</summary>
internal sealed class MonthlyForm : Form
{
    private readonly ListView _list = new();
    private readonly List<Format.MonthRow> _rows;
    public string? PickedKey { get; private set; }

    public MonthlyForm(IReadOnlyCollection<Project> projects)
    {
        Text = "月次集計";
        Font = new Font("Yu Gothic UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(560, 420);

        _rows = Format.MonthlyStats(projects);
        var total = Format.TotalStats(projects);

        _list.Dock = DockStyle.Fill; _list.View = View.Details; _list.FullRowSelect = true; _list.MultiSelect = false; _list.HideSelection = false;
        _list.Columns.Add("月", 160); _list.Columns.Add("件数", 80, HorizontalAlignment.Right);
        _list.Columns.Add("完了", 80, HorizontalAlignment.Right); _list.Columns.Add("平均進捗", 100, HorizontalAlignment.Right);
        foreach (var r in _rows)
            _list.Items.Add(new ListViewItem(new[] { Format.MonthLabel(r.Key), r.Count.ToString(), r.Done.ToString(), r.Average + "%" }) { Tag = r.Key });
        _list.DoubleClick += (_, _) => Pick();

        var footer = new Label { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(12, 6, 0, 0), Font = new Font("Yu Gothic UI", 9.5f, FontStyle.Bold), Text = $"合計　{total.Count}件　完了 {total.Done}件　平均進捗 {total.Average}%" };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12) };
        var close = new Button { Text = "閉じる", DialogResult = DialogResult.Cancel, AutoSize = true };
        var show = new Button { Text = "選んだ月を表示", AutoSize = true };
        show.Click += (_, _) => Pick();
        buttons.Controls.Add(close); buttons.Controls.Add(show);
        Controls.Add(_list); Controls.Add(footer); Controls.Add(buttons);
        CancelButton = close;
        Load += (_, _) => Theme.Apply(this);
    }

    private void Pick()
    {
        if (_list.SelectedItems.Count == 0) return;
        PickedKey = (string)_list.SelectedItems[0].Tag!;
        DialogResult = DialogResult.OK;
    }
}
