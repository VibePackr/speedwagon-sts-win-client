using SpeedwagonSts.Client.Resources;
namespace SpeedwagonSts.Client.UI;

/// <summary>
/// One table with what every interpretation direction recognizes and translates, in time order.
/// Each direction has its own color (badge + row tint) so both sides of a conversation read as one thread.
/// </summary>
public sealed class ConversationView : UserControl
{
    const int MaxRows = 2000;

    // (badge, row tint, selected row) — distinguishable for common color-vision deficiencies (blue / orange first).
    static readonly (Color Badge, Color Tint, Color Selected)[] Palette =
    {
        (Color.FromArgb(25, 103, 210), Color.FromArgb(232, 241, 253), Color.FromArgb(200, 222, 250)),
        (Color.FromArgb(214, 105, 0),  Color.FromArgb(255, 241, 224), Color.FromArgb(253, 220, 182)),
        (Color.FromArgb(24, 128, 56),  Color.FromArgb(230, 244, 234), Color.FromArgb(196, 230, 206)),
        (Color.FromArgb(132, 48, 206), Color.FromArgb(243, 232, 253), Color.FromArgb(226, 205, 250)),
        (Color.FromArgb(0, 121, 140),  Color.FromArgb(224, 244, 246), Color.FromArgb(188, 230, 236)),
        (Color.FromArgb(197, 34, 31),  Color.FromArgb(252, 232, 230), Color.FromArgb(248, 205, 202)),
    };

    readonly List<PipelinePanel> _panels = new();
    readonly Dictionary<PipelinePanel, int> _colorOf = new();
    readonly Dictionary<PipelinePanel.Record, DataGridViewRow> _rows = new(ReferenceEqualityComparer.Instance);
    readonly FlowLayoutPanel _legend = new() { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0) };
    readonly CheckBox _follow = new() { Text = Strings.FollowNewLines, Checked = true, AutoSize = true, Margin = new Padding(12, 7, 3, 3) };
    readonly Button _export = new() { Text = Strings.SaveAllCsv, AutoSize = true };
    readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, BackgroundColor = SystemColors.Window,
        BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
        Font = new Font(UiCulture.TranscriptFontFamily, 11f),
    };

    /// <summary>The user double-clicked a row: show that direction's own tab.</summary>
    public event Action<PipelinePanel>? ShowDirection;

    public ConversationView()
    {
        Dock = DockStyle.Fill;
        static DataGridViewTextBoxColumn Col(string name, string header, int width, DataGridViewAutoSizeColumnMode mode, float fill = 100) => new()
        {
            Name = name, HeaderText = header, Width = width, AutoSizeMode = mode, SortMode = DataGridViewColumnSortMode.NotSortable, FillWeight = fill,
        };
        _grid.Columns.Add(Col("time", Strings.ColTime, 76, DataGridViewAutoSizeColumnMode.None));
        _grid.Columns.Add(Col("dir", Strings.ColDirection, 130, DataGridViewAutoSizeColumnMode.None));
        _grid.Columns.Add(Col("src", Strings.ColSource, 100, DataGridViewAutoSizeColumnMode.Fill));
        _grid.Columns.Add(Col("dst", Strings.ColTranslation, 100, DataGridViewAutoSizeColumnMode.Fill));
        _grid.Columns.Add(Col("status", Strings.ColStatus, 150, DataGridViewAutoSizeColumnMode.None));
        _grid.Columns["src"]!.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        _grid.Columns["dst"]!.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        _grid.Columns["dst"]!.DefaultCellStyle.Font = new Font(UiCulture.TranscriptFontFamily, 11f, FontStyle.Bold);
        _grid.Columns["status"]!.DefaultCellStyle.Font = new Font(UiCulture.FontFamily, 8.5f);
        _grid.Columns["status"]!.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        _grid.Columns["time"]!.DefaultCellStyle.ForeColor = SystemColors.GrayText;
        _grid.Columns["dir"]!.DefaultCellStyle.Font = new Font(UiCulture.FontFamily, 9f, FontStyle.Bold);
        _grid.Columns["dir"]!.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        _grid.DefaultCellStyle.Padding = new Padding(2, 4, 2, 4);
        _grid.ColumnHeadersDefaultCellStyle.Font = new Font(UiCulture.FontFamily, 9f);
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _grid.EnableHeadersVisualStyles = true;
        _grid.DataBindingComplete += (_, _) => _grid.ClearSelection();
        _grid.HandleCreated += (_, _) => _grid.ClearSelection();
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _grid.Rows[e.RowIndex].Tag is PipelinePanel p) ShowDirection?.Invoke(p);
        };
        _export.Click += (_, _) => ExportCsv();

        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(4, 4, 4, 2) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(_legend, 0, 0);
        top.Controls.Add(_follow, 1, 0);
        top.Controls.Add(_export, 2, 0);
        var hint = new Label
        {
            Dock = DockStyle.Bottom, AutoSize = false, Height = 22, Padding = new Padding(6, 3, 0, 0), ForeColor = SystemColors.GrayText,
            Text = Strings.ConversationHint,
        };
        Controls.Add(_grid);
        Controls.Add(top);
        Controls.Add(hint);
    }

    public void Register(PipelinePanel panel)
    {
        if (_panels.Contains(panel)) return;
        _panels.Add(panel);
        // First free color, so removing a direction doesn't repaint the others.
        int color = Enumerable.Range(0, Palette.Length).FirstOrDefault(i => !_colorOf.ContainsValue(i), _panels.Count % Palette.Length);
        _colorOf[panel] = color;
        panel.RecordChanged += OnRecordChanged;
        panel.RecordRemoved += OnRecordRemoved;
        panel.TitleChanged += () => Retitle(panel);
        foreach (var r in panel.Records) OnRecordChanged(panel, r);
        RebuildLegend();
    }

    public void Unregister(PipelinePanel panel)
    {
        if (!_panels.Remove(panel)) return;
        panel.RecordChanged -= OnRecordChanged;
        panel.RecordRemoved -= OnRecordRemoved;
        _colorOf.Remove(panel);
        // Keep what was said (the conversation history), just greyed out.
        foreach (DataGridViewRow row in _grid.Rows)
            if (row.Tag == panel)
            {
                row.Cells["dir"].Style.BackColor = Color.Gray;
                row.Cells["dir"].Style.SelectionBackColor = Color.Gray;
                row.Tag = null;
            }
        RebuildLegend();
    }

    void Retitle(PipelinePanel panel)
    {
        foreach (DataGridViewRow row in _grid.Rows)
            if (row.Tag == panel) row.Cells["dir"].Value = panel.Settings.Name;
        RebuildLegend();
    }

    void RebuildLegend()
    {
        _legend.SuspendLayout();
        _legend.Controls.Clear();
        foreach (var p in _panels)
        {
            var (badge, tint, _) = Palette[_colorOf[p]];
            _legend.Controls.Add(new Label
            {
                Text = "  " + p.Settings.Name + "  ", AutoSize = true, BackColor = badge, ForeColor = Color.White,
                Font = new Font(UiCulture.FontFamily, 9.5f, FontStyle.Bold), Padding = new Padding(4, 4, 4, 4), Margin = new Padding(3, 3, 6, 3),
            });
        }
        _legend.ResumeLayout();
    }

    void OnRecordChanged(PipelinePanel panel, PipelinePanel.Record r)
    {
        if (!_colorOf.TryGetValue(panel, out int color)) return;
        if (!_rows.TryGetValue(r, out var row) || row.DataGridView == null)
        {
            bool atBottom = IsAtBottom();
            int idx = _grid.Rows.Add(r.Time.ToString("HH:mm:ss"), panel.Settings.Name, "", "", "");
            row = _grid.Rows[idx];
            row.Tag = panel;
            var (badge, tint, selected) = Palette[color];
            row.DefaultCellStyle.BackColor = tint;
            row.DefaultCellStyle.SelectionBackColor = selected;
            row.DefaultCellStyle.SelectionForeColor = SystemColors.ControlText;
            row.Cells["dir"].Style.BackColor = badge;
            row.Cells["dir"].Style.SelectionBackColor = badge;
            row.Cells["dir"].Style.ForeColor = Color.White;
            row.Cells["dir"].Style.SelectionForeColor = Color.White;
            _rows[r] = row;
            if (_grid.SelectedRows.Count > 0 && !_grid.Focused) _grid.ClearSelection(); // no row looks "picked" by itself
            while (_grid.Rows.Count > MaxRows)
            {
                var first = _grid.Rows[0];
                foreach (var k in _rows.Where(kv => kv.Value == first).Select(kv => kv.Key).ToList()) _rows.Remove(k);
                _grid.Rows.RemoveAt(0);
            }
            if (_follow.Checked && atBottom) ScrollToEnd();
        }
        row.Cells["src"].Value = r.Src;
        row.Cells["dst"].Value = r.Dst;
        row.Cells["status"].Value = r.Status.Replace("\n", " · ");
        bool muted = r.Status.StartsWith("🚫") || r.Status.StartsWith("⚠");
        row.DefaultCellStyle.ForeColor = muted ? SystemColors.GrayText : SystemColors.ControlText;
        if (_follow.Checked && row.Index == _grid.Rows.Count - 1) ScrollToEnd(); // a growing last row stays in view
    }

    void OnRecordRemoved(PipelinePanel panel, PipelinePanel.Record r)
    {
        if (_rows.Remove(r, out var row) && row.DataGridView != null) _grid.Rows.Remove(row);
    }

    bool IsAtBottom()
    {
        if (_grid.Rows.Count == 0) return true;
        int first = _grid.FirstDisplayedScrollingRowIndex;
        if (first < 0) return true;
        return first + _grid.DisplayedRowCount(false) >= _grid.Rows.Count - 1;
    }

    void ScrollToEnd()
    {
        if (_grid.Rows.Count == 0) return;
        try { _grid.FirstDisplayedScrollingRowIndex = _grid.Rows.Count - 1; } catch { }
    }

    void ExportCsv()
    {
        var all = _panels.SelectMany(p => p.Records.Select(r => (Panel: p, Rec: r))).OrderBy(x => x.Rec.Time).ToList();
        if (all.Count == 0)
        {
            MessageBox.Show(this, Strings.NothingRecognizedYet, Strings.CsvSaveTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var dlg = new SaveFileDialog
        {
            Title = Strings.SaveConversationCsvTitle,
            Filter = Strings.CsvFilter,
            FileName = string.Format(Strings.CsvFileNameAll, all[0].Rec.Time),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(Strings.CsvHeaderAll);
        foreach (var (p, r) in all)
            sb.AppendLine(string.Join(",", r.Time.ToString("yyyy-MM-dd"), r.Time.ToString("HH:mm:ss"), PipelinePanel.Q(p.Settings.Name),
                PipelinePanel.Q(r.No), PipelinePanel.Q(r.Lang), PipelinePanel.Q(r.Src), PipelinePanel.Q(r.Dst), PipelinePanel.Q(r.Status.Replace("\n", " / "))));
        try
        {
            File.WriteAllText(dlg.FileName, sb.ToString(), new System.Text.UTF8Encoding(true));
            MessageBox.Show(this, string.Format(Strings.CsvSavedAll, all.Count, dlg.FileName), Strings.CsvSaveTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Strings.SaveFailedPrefix + ex.Message, Strings.CsvSaveTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
