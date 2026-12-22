using SpeedwagonSts.Client.Resources;
using System.Text.Json.Nodes;
using NAudio.CoreAudioApi;
using SpeedwagonSts.Client.Core;

namespace SpeedwagonSts.Client.UI;

public interface IPipelineHost
{
    /// <summary>True when everything runs on this PC (no server).</summary>
    bool LocalMode { get; }
    /// <summary>Voice catalog of the active engine (edge-tts voices or local Supertonic styles).</summary>
    VoiceCatalog Voices { get; }
    SessionFactory CreateSession { get; }
    /// <summary>Human-readable engine / model summary (recorded in diagnostics).</summary>
    string EngineDescription { get; }
    float LocalMaxSpeed { get; }
    Task<byte[]> PreviewAsync(string lang, string voice, string text);
    void SaveSettings();
    /// <summary>Server mode: make sure Cloudflare Access credentials exist (may open the browser sign-in).</summary>
    Task<bool> EnsureServerAuthAsync();
}

sealed record ComboItem(string Text, object? Value)
{
    public override string ToString() => Text;
}

/// <summary>Settings, controls and live transcript for one interpretation direction.</summary>
public sealed class PipelinePanel : UserControl
{
    const int MaxRows = 300;

    readonly IPipelineHost _host;
    InterpreterPipeline? _pipeline;
    bool _loading, _transitioning;
    float _lastLevel;
    readonly HashSet<(int, int)> _skipped = new();
    readonly Dictionary<(int, int), int> _voicedMs = new();
    long _quietWarnTick = -60_000;
    bool _lastMuted;

    // settings controls
    readonly TextBox _name = new() { Dock = DockStyle.Fill };
    readonly ComboBox _inputKind = Combo();
    readonly ComboBox _inputSource = Combo();
    readonly Button _refreshInputs = new() { Text = "↻", Width = 32 };
    readonly ComboBox _output = Combo();
    readonly NumericUpDown _outputVol = Num(0, 200, 0, 5);
    readonly ComboBox _monitor = Combo();
    readonly NumericUpDown _monitorVol = Num(0, 200, 0, 5);
    readonly ComboBox _sourceLang = Combo();
    readonly ComboBox _enVoice = Combo();
    readonly ComboBox _koVoice = Combo();
    readonly Button _previewEn = new() { Text = "▶", Width = 32 };
    readonly Button _previewKo = new() { Text = "▶", Width = 32 };
    readonly NumericUpDown _vadThreshold = Num(0.001m, 0.2m, 3, 0.001m);
    readonly NumericUpDown _vadSilence = Num(150, 3000, 0, 50);
    readonly NumericUpDown _maxChunk = Num(1500, 15000, 0, 100);
    readonly NumericUpDown _maxLag = Num(0, 60, 0, 1);
    readonly ComboBox _ttsPlayback = Combo();
    readonly CheckBox _halfDuplex = new() { Text = Strings.MuteWhilePlaying, AutoSize = true };
    readonly CheckBox _diag = new() { Text = Strings.DiagnosticsCheckbox, AutoSize = true };
    readonly Button _diagOpen = new() { Text = Strings.DiagnosticsFolder, AutoSize = true, MinimumSize = new Size(80, 0) };
    readonly Button _export = new() { Text = Strings.SaveTranscriptCsv, AutoSize = true, MinimumSize = new Size(140, 0) };

    /// <summary>Every recognized row since the app started (the grid keeps only the last <see cref="MaxRows"/>).</summary>
    public sealed class Record
    {
        public required string No;
        public DateTime Time;
        public string Lang = "", Src = "", Dst = "", Status = "";
    }
    readonly Dictionary<(int, int), Record> _history = new();
    readonly List<(int, int)> _historyOrder = new();
    const int MaxHistory = 50_000;

    /// <summary>A row was added or one of its cells changed (UI thread).</summary>
    public event Action<PipelinePanel, Record>? RecordChanged;
    /// <summary>A row turned out to be noise and was taken away (UI thread).</summary>
    public event Action<PipelinePanel, Record>? RecordRemoved;

    /// <summary>Everything recognized in this direction since the app started (rows with text only).</summary>
    public List<Record> Records => ExportRows();
    readonly ContextMenuStrip _rowMenu = new();
    /// <summary>Rows recorded by a diagnostics run: row key → (run folder, chunk index).</summary>
    readonly Dictionary<(int, int), (string Folder, int Chunk)> _rowDiag = new();
    string? _diagFolder;

    // run controls
    readonly Button _start = new() { Text = Strings.Start, AutoSize = true, MinimumSize = new Size(70, 0) };
    readonly Button _stop = new() { Text = Strings.Stop, AutoSize = true, MinimumSize = new Size(70, 0), Enabled = false };
    readonly Button _flush = new() { Text = Strings.TranslateNow, AutoSize = true, MinimumSize = new Size(80, 0), Enabled = false };
    readonly Button _clear = new() { Text = Strings.Reset, AutoSize = true, MinimumSize = new Size(70, 0), Enabled = false };
    readonly Label _state = new() { AutoSize = true, Text = Strings.Stopped };
    readonly ProgressBar _level = new() { Dock = DockStyle.Fill, Maximum = 100, Height = 14 };
    readonly Label _hint = new() { AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(400, 0) };

    // output views
    readonly Label _latest = new()
    {
        Dock = DockStyle.Fill, AutoSize = false, Height = 64, Padding = new Padding(6),
        Font = new Font(UiCulture.FontFamily, 14f, FontStyle.Bold), BackColor = Color.FromArgb(24, 24, 28), ForeColor = Color.White,
        TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
    };
    readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, BackgroundColor = SystemColors.Window,
    };
    readonly ListBox _log = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    // chunk_index restarts at 1 for every WebSocket session, so rows are keyed by (session epoch, chunk).
    readonly Dictionary<(int Epoch, int Chunk), DataGridViewRow> _rows = new();
    // Chunks waiting for chunk_done: key → last activity tick.
    readonly Dictionary<(int Epoch, int Chunk), long> _pending = new();
    const int ChunkTimeoutMs = 20_000; // server notes: allow 15–20 s per chunk
    int _epoch;
    readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 100 };

    public PipelinePanel(IPipelineHost host, PipelineSettings settings)
    {
        _host = host;
        Settings = settings;
        Dock = DockStyle.Fill;
        BuildLayout();
        WireEvents();

        _loading = true;
        _ttsPlayback.Items.AddRange(new object[]
        {
            new ComboItem(Strings.PlaybackAlways, TtsPlayback.Always),
            new ComboItem(Strings.PlaybackSkipWhenBehind, TtsPlayback.SkipWhenBehind),
            new ComboItem(Strings.PlaybackOff, TtsPlayback.Off),
        });
        _inputKind.Items.AddRange(new object[]
        {
            new ComboItem(Strings.InputCaptureDevice, InputKind.CaptureDevice),
            new ComboItem(Strings.InputRenderLoopback, InputKind.RenderLoopback),
            new ComboItem(Strings.InputProcess, InputKind.AppAudio),
            new ComboItem(Strings.InputSystemExceptSelf, InputKind.SystemExceptSelf),
        });
        _sourceLang.Items.AddRange(new object[]
        {
            new ComboItem(Strings.LangKoToEn, "ko"),
            new ComboItem(Strings.LangEnToKo, "en"),
            new ComboItem(Strings.LangAuto, "auto"),
        });
        _loading = false;

        LoadFromSettings();
        _uiTimer.Tick += (_, _) => { UpdateLevel(); CheckStalledChunks(); };
        _uiTimer.Start();
    }

    public PipelineSettings Settings { get; }
    public bool IsRunning => _pipeline != null;
    public event Action? TitleChanged;

    #region layout

    static ComboBox Combo() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };

    static NumericUpDown Num(decimal min, decimal max, int decimals, decimal step) => new()
    {
        Minimum = min, Maximum = max, DecimalPlaces = decimals, Increment = step, Width = 90,
    };

    void BuildLayout()
    {
        var form = new TableLayoutPanel
        {
            ColumnCount = 3, Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(6),
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        void Row(string label, Control c, Control? extra = null)
        {
            int r = form.RowCount++;
            form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            form.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) }, 0, r);
            form.Controls.Add(c, 1, r);
            if (extra != null) form.Controls.Add(extra, 2, r);
        }
        void Full(Control c)
        {
            int r = form.RowCount++;
            form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            form.Controls.Add(c, 0, r);
            form.SetColumnSpan(c, 3);
        }

        Row(Strings.FieldName, _name);
        Row(Strings.FieldInputKind, _inputKind);
        Row(Strings.FieldInputSource, _inputSource, _refreshInputs);
        Row(Strings.FieldOutputDevice, _output);
        Row(Strings.FieldOutputVolume, _outputVol);
        Row(Strings.FieldMonitorDevice, _monitor);
        Row(Strings.FieldMonitorVolume, _monitorVol);
        Row(Strings.FieldLanguage, _sourceLang);
        Row(Strings.FieldEnglishVoice, _enVoice, _previewEn);
        Row(Strings.FieldKoreanVoice, _koVoice, _previewKo);
        Row(Strings.FieldVadThreshold, _vadThreshold);
        Row(Strings.FieldSilenceMs, _vadSilence);
        Row(Strings.FieldMaxChunkMs, _maxChunk);
        Row(Strings.FieldInterpretedSpeech, _ttsPlayback);
        Row(Strings.FieldMaxSpeechDelay, _maxLag);
        Full(_halfDuplex);
        Full(_diag);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        buttons.Controls.AddRange(new Control[] { _start, _stop, _flush, _clear });
        Full(buttons);
        var buttons2 = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        buttons2.Controls.AddRange(new Control[] { _export, _diagOpen });
        Full(buttons2);
        Row(Strings.FieldStatus, _state);
        Row(Strings.FieldInputLevel, _level);
        Full(_hint);
        form.RowCount++;
        form.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _grid.Columns.Add(Col("no", "#", 40, DataGridViewAutoSizeColumnMode.None));
        _grid.Columns.Add(Col("time", Strings.ColTime, 64, DataGridViewAutoSizeColumnMode.None));
        _grid.Columns.Add(Col("lang", Strings.ColLanguage, 72, DataGridViewAutoSizeColumnMode.None));
        _grid.Columns.Add(Col("src", Strings.ColSource, 100, DataGridViewAutoSizeColumnMode.Fill));
        _grid.Columns.Add(Col("dst", Strings.ColTranslation, 100, DataGridViewAutoSizeColumnMode.Fill));
        _grid.Columns.Add(Col("status", Strings.ColStatus, 140, DataGridViewAutoSizeColumnMode.None));
        _grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 75));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        right.Controls.Add(_latest, 0, 0);
        right.Controls.Add(_grid, 0, 1);
        right.Controls.Add(_log, 0, 2);

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
        split.Panel1.Controls.Add(form);
        split.Panel2.Controls.Add(right);
        Controls.Add(split);
        // Place the splitter once the panel has its real size. A direction added while the app runs is created before its
        // tab is laid out: setting 450 then gets clamped to that small default width and the settings column collapses.
        const int SettingsWidth = 450;
        bool placed = false;
        void PlaceSplitter()
        {
            if (placed || split.Width < SettingsWidth + split.SplitterWidth + split.Panel2MinSize) return;
            split.SplitterDistance = SettingsWidth;
            placed = true;
        }
        split.SizeChanged += (_, _) => PlaceSplitter();
        HandleCreated += (_, _) => PlaceSplitter();
    }

    static DataGridViewTextBoxColumn Col(string name, string header, int width, DataGridViewAutoSizeColumnMode mode) => new()
    {
        Name = name, HeaderText = header, Width = width, AutoSizeMode = mode, SortMode = DataGridViewColumnSortMode.NotSortable,
        FillWeight = 100,
    };

    void WireEvents()
    {
        _name.TextChanged += (_, _) => { OnSettingChanged(false); TitleChanged?.Invoke(); };
        _inputKind.SelectedIndexChanged += (_, _) => { if (_loading) return; PopulateInputSources(); OnSettingChanged(false); };
        _refreshInputs.Click += (_, _) => RefreshDevices();
        foreach (var c in new[] { _inputSource, _output, _monitor })
            c.SelectedIndexChanged += (_, _) => OnSettingChanged(false);
        foreach (var c in new[] { _sourceLang, _enVoice, _koVoice, _ttsPlayback })
            c.SelectedIndexChanged += (_, _) => OnSettingChanged(true);
        foreach (var n in new[] { _outputVol, _monitorVol, _vadThreshold, _vadSilence, _maxChunk, _maxLag })
            n.ValueChanged += (_, _) => OnSettingChanged(true);
        _halfDuplex.CheckedChanged += (_, _) => OnSettingChanged(true);
        _diag.CheckedChanged += (_, _) => OnSettingChanged(false);
        _diagOpen.Click += (_, _) => OpenDiagnosticsFolder(_diagFolder);
        _export.Click += (_, _) => ExportCsv();
        _grid.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex < 0 || _grid.Rows[e.RowIndex].Tag is not ValueTuple<int, int> k || !_history.TryGetValue(k, out var r)) return;
            var v = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value as string ?? "";
            switch (_grid.Columns[e.ColumnIndex].Name)
            {
                case "lang": r.Lang = v; break;
                case "src": r.Src = v; break;
                case "dst": r.Dst = v; break;
                case "status": r.Status = v; break;
                default: return;
            }
            RecordChanged?.Invoke(this, r);
        };
        SetupRowMenu();

        _previewEn.Click += async (_, _) => await PreviewAsync(_enVoice, "Hello! This is a preview of the interpreter voice.");
        _previewKo.Click += async (_, _) => await PreviewAsync(_koVoice, "안녕하세요. 통역 음성 미리듣기입니다.");
        _start.Click += async (_, _) => await StartAsync();
        _stop.Click += async (_, _) => await StopAsync(graceful: true);
        _flush.Click += (_, _) => _pipeline?.Flush();
        _clear.Click += (_, _) => { _pipeline?.ClearAll(); AppendLog(Strings.LogBuffersCleared); };
    }

    #endregion

    #region settings <-> UI

    void LoadFromSettings()
    {
        _loading = true;
        try
        {
            _name.Text = Settings.Name;
            Select(_inputKind, Settings.InputKind);
            PopulateInputSources();
            PopulateOutputs();
            Select(_sourceLang, Settings.SourceLang);
            ReloadVoices();
            _outputVol.Value = Math.Clamp(Settings.OutputVolume, 0, 200);
            _monitorVol.Value = Math.Clamp(Settings.MonitorVolume, 0, 200);
            _vadThreshold.Value = Math.Clamp((decimal)Settings.VadThreshold, _vadThreshold.Minimum, _vadThreshold.Maximum);
            _vadSilence.Value = Math.Clamp(Settings.VadSilenceMs, 150, 3000);
            _maxChunk.Value = Math.Clamp(Settings.MaxChunkMs, 1500, 15000);
            _maxLag.Value = Math.Clamp(Settings.MaxPlaybackLagSec, 0, 60);
            Select(_ttsPlayback, Settings.TtsPlayback);
            _halfDuplex.Checked = Settings.HalfDuplex;
            _diag.Checked = Settings.Diagnostics;
        }
        finally { _loading = false; }
        UpdateHint();
    }

    void ReadUi()
    {
        Settings.Name = _name.Text.Trim().Length > 0 ? _name.Text.Trim() : Strings.DefaultDirectionName;
        Settings.InputKind = (InputKind)(Selected(_inputKind) ?? InputKind.CaptureDevice);
        switch (Settings.InputKind)
        {
            case InputKind.CaptureDevice:
            case InputKind.RenderLoopback:
                Settings.InputDeviceId = Selected(_inputSource) as string;
                break;
            case InputKind.AppAudio:
                Settings.ProcessName = Selected(_inputSource) as string;
                break;
        }
        Settings.OutputDeviceId = Selected(_output) as string;
        Settings.MonitorDeviceId = Selected(_monitor) as string;
        Settings.OutputVolume = (int)_outputVol.Value;
        Settings.MonitorVolume = (int)_monitorVol.Value;
        Settings.SourceLang = Selected(_sourceLang) as string ?? "auto";
        if (Selected(_enVoice) is string en) { if (_host.LocalMode) Settings.LocalEnVoice = en; else Settings.EnVoice = en; }
        if (Selected(_koVoice) is string ko) { if (_host.LocalMode) Settings.LocalKoVoice = ko; else Settings.KoVoice = ko; }
        Settings.VadThreshold = (double)_vadThreshold.Value;
        Settings.VadSilenceMs = (int)_vadSilence.Value;
        Settings.MaxChunkMs = (int)_maxChunk.Value;
        Settings.MaxPlaybackLagSec = (int)_maxLag.Value;
        if (!GoesToOtherParty() && Selected(_ttsPlayback) is TtsPlayback tp) Settings.TtsPlayback = tp;
        Settings.HalfDuplex = _halfDuplex.Checked;
        Settings.Diagnostics = _diag.Checked;
    }

    void OnSettingChanged(bool liveApplicable)
    {
        if (_loading) return;
        ReadUi();
        UpdateHint();
        _host.SaveSettings();
        if (liveApplicable) _pipeline?.ApplyLiveSettings(Settings);
    }

    public void RefreshDevices()
    {
        _loading = true;
        try { PopulateInputSources(); PopulateOutputs(); }
        finally { _loading = false; }
        ReadUi();
    }

    void PopulateInputSources()
    {
        var kind = (InputKind)(Selected(_inputKind) ?? InputKind.CaptureDevice);
        _inputSource.Items.Clear();
        _inputSource.Enabled = !IsRunning && kind != InputKind.SystemExceptSelf;
        try
        {
            switch (kind)
            {
                case InputKind.CaptureDevice:
                    _inputSource.Items.Add(new ComboItem(Strings.SystemDefaultRecording, null));
                    foreach (var d in AudioDeviceCatalog.CaptureDevices())
                        _inputSource.Items.Add(new ComboItem(DeviceLabel(d), d.Id));
                    SelectOrAdd(_inputSource, Settings.InputDeviceId);
                    break;
                case InputKind.RenderLoopback:
                    _inputSource.Items.Add(new ComboItem(Strings.SystemDefaultPlayback, null));
                    foreach (var d in AudioDeviceCatalog.RenderDevices())
                        _inputSource.Items.Add(new ComboItem(DeviceLabel(d), d.Id));
                    SelectOrAdd(_inputSource, Settings.InputDeviceId);
                    break;
                case InputKind.AppAudio:
                    foreach (var a in AudioDeviceCatalog.AudioApps())
                        _inputSource.Items.Add(new ComboItem(
                            (a.HasAudioSession ? "🔊 " : "") + a.ProcessName + (a.Title.Length > 0 ? $" — {a.Title}" : ""), a.ProcessName));
                    if (Settings.ProcessName != null) SelectOrAdd(_inputSource, Settings.ProcessName);
                    else if (_inputSource.Items.Count > 0) _inputSource.SelectedIndex = 0;
                    break;
                case InputKind.SystemExceptSelf:
                    _inputSource.Items.Add(new ComboItem(Strings.AllSystemAudioExceptSelf, null));
                    _inputSource.SelectedIndex = 0;
                    break;
            }
        }
        catch (Exception ex) { AppendLog(string.Format(Strings.LogDeviceListError, ex.Message)); }
    }

    void PopulateOutputs()
    {
        _output.Items.Clear();
        _monitor.Items.Clear();
        _output.Items.Add(new ComboItem(Strings.NoneSubtitlesOnly, ""));
        _output.Items.Add(new ComboItem(Strings.SystemDefaultPlayback, null));
        _monitor.Items.Add(new ComboItem(Strings.None, null));
        try
        {
            foreach (var d in AudioDeviceCatalog.RenderDevices())
            {
                _output.Items.Add(new ComboItem(DeviceLabel(d), d.Id));
                _monitor.Items.Add(new ComboItem(DeviceLabel(d), d.Id));
            }
        }
        catch (Exception ex) { AppendLog(string.Format(Strings.LogDeviceListError, ex.Message)); }
        SelectOrAdd(_output, Settings.OutputDeviceId);
        SelectOrAdd(_monitor, Settings.MonitorDeviceId);
    }

    static string DeviceLabel(AudioDeviceInfo d) =>
        (d.IsVirtualCable ? "🔌 " : "") + d.Name + (d.IsDefault ? Strings.DefaultSuffix : "");

    /// <summary>Engine mode changed: voice lists and hints depend on it.</summary>
    public void OnEngineChanged()
    {
        ReloadVoices();
        UpdateHint();
    }

    public void ReloadVoices()
    {
        bool wasLoading = _loading;
        _loading = true;
        try
        {
            FillVoices(_enVoice, "en", _host.LocalMode ? Settings.LocalEnVoice : Settings.EnVoice);
            FillVoices(_koVoice, "ko", _host.LocalMode ? Settings.LocalKoVoice : Settings.KoVoice);
        }
        finally { _loading = wasLoading; }
    }

    void FillVoices(ComboBox c, string lang, string current)
    {
        c.Items.Clear();
        foreach (var v in _host.Voices.For(lang)) c.Items.Add(new ComboItem(v.ToString(), v.Id));
        if (!SelectValue(c, current))
        {
            var def = _host.Voices.Defaults.GetValueOrDefault(lang);
            if (def == null || !SelectValue(c, def))
            {
                c.Items.Add(new ComboItem(current, current));
                c.SelectedIndex = c.Items.Count - 1;
            }
        }
    }

    static object? Selected(ComboBox c) => (c.SelectedItem as ComboItem)?.Value;

    static void Select(ComboBox c, object value)
    {
        if (!SelectValue(c, value) && c.Items.Count > 0) c.SelectedIndex = 0;
    }

    static bool SelectValue(ComboBox c, object? value)
    {
        for (int i = 0; i < c.Items.Count; i++)
            if (Equals((c.Items[i] as ComboItem)?.Value, value)) { c.SelectedIndex = i; return true; }
        return false;
    }

    static void SelectOrAdd(ComboBox c, string? value)
    {
        if (SelectValue(c, value)) return;
        c.Items.Add(new ComboItem(string.Format(Strings.NotConnected, value), value));
        c.SelectedIndex = c.Items.Count - 1;
    }

    /// <summary>
    /// The selected output (or monitor) is a virtual cable, i.e. the other party listens to it.
    /// Their only channel is the voice, so skipping / muting is not offered for this direction.
    /// </summary>
    bool GoesToOtherParty()
    {
        bool Cable(ComboBox c)
        {
            if (c.SelectedItem is not ComboItem item) return false;
            if (item.Value is "") return false;
            if (item.Value is string) return AudioDeviceCatalog.IsVirtualCable(item.Text);
            if (c != _output) return false; // monitor "(없음)"
            try { using var d = AudioDeviceCatalog.Open(null, NAudio.CoreAudioApi.DataFlow.Render); return AudioDeviceCatalog.IsVirtualCable(d.FriendlyName); }
            catch { return false; }
        }
        return Cable(_output) || Cable(_monitor);
    }

    string LocalMaxSpeed => _host.LocalMaxSpeed.ToString("0.0#") + "×";

    void UpdatePlaybackUi()
    {
        bool toOther = GoesToOtherParty();
        bool wasLoading = _loading;
        _loading = true;
        try
        {
            if (toOther) Select(_ttsPlayback, TtsPlayback.Always);
            else Select(_ttsPlayback, Settings.TtsPlayback);
        }
        finally { _loading = wasLoading; }
        _ttsPlayback.Enabled = !toOther;
        _maxLag.Enabled = !toOther && Settings.TtsPlayback == TtsPlayback.SkipWhenBehind;
    }

    void UpdateHint()
    {
        UpdatePlaybackUi();
        string? outName = (_output.SelectedItem as ComboItem)?.Text;
        var sb = new List<string>();
        if (GoesToOtherParty())
            sb.Add(string.Format(Strings.HintRemoteNoSkip, LocalMaxSpeed));
        else if (Settings.TtsPlayback == TtsPlayback.Off)
            sb.Add(Strings.HintTtsOff);
        if (Settings.SourceLang == "auto")
            sb.Add(Strings.HintAutoSlower);
        if (Settings.OutputDeviceId != "" && outName != null && AudioDeviceCatalog.IsVirtualCable(outName))
            sb.Add(Strings.HintCableOutput);
        if (Settings.InputKind == InputKind.SystemExceptSelf)
            sb.Add(Strings.HintSelfExcluded);
        if (Settings.InputKind == InputKind.RenderLoopback)
            sb.Add(Strings.HintLoopbackSameDevice);
        if (Settings.InputKind is InputKind.AppAudio or InputKind.SystemExceptSelf && !ProcessLoopbackSupported)
            sb.Add(Strings.HintNeedsWin10);
        _hint.Text = string.Join(Environment.NewLine + Environment.NewLine, sb);
    }

    static bool ProcessLoopbackSupported => Environment.OSVersion.Version.Build >= 19041;

    #endregion

    #region run

    bool ConfirmRouting()
    {
        string? Resolve(string? id, DataFlow flow)
        {
            if (id == "") return null;
            try { using var d = AudioDeviceCatalog.Open(id, flow); return d.ID + "|" + d.FriendlyName; }
            catch { return null; }
        }
        var outDev = Resolve(Settings.OutputDeviceId, DataFlow.Render);
        var monDev = string.IsNullOrEmpty(Settings.MonitorDeviceId) ? null : Resolve(Settings.MonitorDeviceId, DataFlow.Render);
        string? warning = null;

        if (Settings.InputKind == InputKind.RenderLoopback && !Settings.HalfDuplex)
        {
            var inDev = Resolve(Settings.InputDeviceId, DataFlow.Render);
            if (inDev != null && (inDev == outDev || inDev == monDev))
                warning = Strings.WarnLoopbackSameAsOutput;
        }
        if (Settings.InputKind == InputKind.CaptureDevice)
        {
            var inDev = Resolve(Settings.InputDeviceId, DataFlow.Capture);
            var inKey = AudioDeviceCatalog.CableKey(inDev?.Split('|')[1]);
            if (inKey != null && (inKey == AudioDeviceCatalog.CableKey(outDev?.Split('|')[1]) ||
                                  inKey == AudioDeviceCatalog.CableKey(monDev?.Split('|')[1])))
                warning = string.Format(Strings.WarnSameCable, inKey);
        }
        if (warning == null) return true;
        return MessageBox.Show(this, warning + Strings.StartAnywayQuestion, Strings.CheckAudioRouting,
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    public async Task StartAsync()
    {
        if (IsRunning || _transitioning) return;
        ReadUi();
        if (!ConfirmRouting()) return;
        if (!await _host.EnsureServerAuthAsync()) return;
        if (IsRunning || _transitioning) return;

        _transitioning = true;
        SetRunningUi(true);
        _state.Text = Strings.Starting;
        var p = new InterpreterPipeline(Settings, _host.CreateSession);
        p.Log += t => Ui(() => AppendLog(t));
        p.StateChanged += s => Ui(() => ShowState(s));
        p.ServerEvent += m => Ui(() => HandleServerEvent(m));
        p.Level += (rms, muted) => { _lastLevel = rms; _lastMuted = muted; };
        if (Settings.Diagnostics)
        {
            try
            {
                p.Diagnostics = new DiagnosticsRecorder(Settings.Name, Settings, _host.LocalMode, _host.EngineDescription);
                _diagFolder = p.Diagnostics.Folder;
                AppendLog(Strings.LogDiagnosticsPrefix + _diagFolder + (_host.LocalMode ? "" : Strings.LogDiagnosticsServerMode));
            }
            catch (Exception ex) { AppendLog(Strings.LogDiagnosticsFailedPrefix + ex.Message); }
        }
        try
        {
            await p.StartAsync();
            _pipeline = p;
            _host.SaveSettings();
        }
        catch (Exception ex)
        {
            AppendLog(string.Format(Strings.LogStartFailed, ex.Message));
            MessageBox.Show(this, ex.Message, Strings.StartFailedTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            SetRunningUi(false);
            _state.Text = Strings.Stopped;
        }
        finally { _transitioning = false; }
    }

    public async Task StopAsync(bool graceful)
    {
        var p = _pipeline;
        if (p == null || _transitioning) return;
        _transitioning = true;
        _stop.Enabled = _flush.Enabled = _clear.Enabled = false;
        _state.Text = graceful ? Strings.Finishing : Strings.Stopping;
        try
        {
            if (graceful) await p.StopGracefullyAsync();
            else await p.DisposeAsync();
        }
        catch (Exception ex) { AppendLog(string.Format(Strings.LogStopError, ex.Message)); }
        finally
        {
            _pipeline = null;
            _transitioning = false;
            SetRunningUi(false);
            _state.Text = Strings.Stopped;
            _level.Value = 0;
        }
    }

    void SetRunningUi(bool running)
    {
        _start.Enabled = !running;
        _stop.Enabled = _flush.Enabled = _clear.Enabled = running;
        _inputKind.Enabled = _output.Enabled = _monitor.Enabled = _refreshInputs.Enabled = !running;
        _inputSource.Enabled = !running && (InputKind)(Selected(_inputKind) ?? InputKind.CaptureDevice) != InputKind.SystemExceptSelf;
        _diag.Enabled = !running; // takes effect at the next start
    }

    #region diagnostics

    void SetupRowMenu()
    {
        var mark = new ToolStripMenuItem(Strings.MarkMisrecognitionMenu);
        var play = new ToolStripMenuItem(Strings.PlayChunkAudio);
        var open = new ToolStripMenuItem(Strings.OpenDiagnosticsFolder);
        _rowMenu.Items.AddRange(new ToolStripItem[] { mark, play, open });
        _grid.CellMouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0) return;
            _grid.ClearSelection();
            _grid.Rows[e.RowIndex].Selected = true;
            _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[Math.Max(e.ColumnIndex, 0)];
        };
        _rowMenu.Opening += (_, e) =>
        {
            var d = SelectedDiag();
            if (d == null) { e.Cancel = true; return; }
            play.Enabled = File.Exists(ChunkFile(d.Value));
        };
        mark.Click += (_, _) => MarkSelected();
        play.Click += async (_, _) =>
        {
            if (SelectedDiag() is not { } d) return;
            try { await ClipPlayer.PlayOnceAsync(await File.ReadAllBytesAsync(ChunkFile(d)), string.IsNullOrEmpty(Settings.MonitorDeviceId) ? null : Settings.MonitorDeviceId); }
            catch (Exception ex) { AppendLog(Strings.PlaybackFailedPrefix + ex.Message); }
        };
        open.Click += (_, _) => OpenDiagnosticsFolder(SelectedDiag()?.Folder);
        _grid.ContextMenuStrip = _rowMenu;
    }

    static string ChunkFile((string Folder, int Chunk) d) => Path.Combine(d.Folder, $"chunk_{d.Chunk:D4}.wav");

    (string Folder, int Chunk)? SelectedDiag()
    {
        if (_grid.CurrentRow?.Tag is not ValueTuple<int, int> key) return null;
        return _rowDiag.TryGetValue(key, out var d) ? d : null;
    }

    void MarkSelected()
    {
        if (_grid.CurrentRow is not { Tag: ValueTuple<int, int> key } row || !_rowDiag.TryGetValue(key, out var d)) return;
        var src = row.Cells["src"].Value as string ?? "";
        var correct = Prompt(Strings.MarkMisrecognitionTitle, string.Format(Strings.MarkMisrecognitionPrompt, src), src);
        if (correct == null) return;
        try
        {
            DiagnosticsRecorder.Mark(d.Folder, key.Item1, d.Chunk, row.Cells["lang"].Value as string, src, row.Cells["dst"].Value as string,
                correct.Trim().Length == 0 || correct == src ? null : correct.Trim());
            row.Cells["status"].Value = Strings.MarkedMisrecognized + (row.Cells["status"].Value as string ?? "");
            AppendLog(string.Format(Strings.LogMarked, d.Chunk, Path.Combine(d.Folder, "marks.jsonl")));
        }
        catch (Exception ex) { AppendLog(Strings.MarkSaveFailedPrefix + ex.Message); }
    }

    string? Prompt(string title, string message, string initial)
    {
        using var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
                                 MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(520, 190), Font = Font };
        var label = new Label { Text = message, Left = 10, Top = 10, Width = 500, Height = 95 };
        var box = new TextBox { Text = initial, Left = 10, Top = 110, Width = 500 };
        var ok = new Button { Text = Strings.Save, DialogResult = DialogResult.OK, Left = 340, Top = 148, Width = 80 };
        var cancel = new Button { Text = Strings.Cancel, DialogResult = DialogResult.Cancel, Left = 430, Top = 148, Width = 80 };
        f.Controls.AddRange(new Control[] { label, box, ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        return f.ShowDialog(this) == DialogResult.OK ? box.Text : null;
    }

    void OpenDiagnosticsFolder(string? folder)
    {
        var path = folder != null && Directory.Exists(folder) ? folder : DiagnosticsRecorder.Root;
        Directory.CreateDirectory(path);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { AppendLog(Strings.OpenFolderFailedPrefix + ex.Message); }
    }

    #endregion

    void ShowState(ConnectionState s)
    {
        if (!IsRunning && s == ConnectionState.Stopped) return;
        if (s == ConnectionState.Reconnecting) MarkPendingLost();
        _state.Text = s switch
        {
            ConnectionState.Connecting => Strings.Connecting,
            ConnectionState.Ready => Strings.Interpreting,
            ConnectionState.Reconnecting => Strings.Reconnecting,
            _ => Strings.Stopped,
        };
        _state.ForeColor = s == ConnectionState.Ready ? Color.ForestGreen : s == ConnectionState.Reconnecting ? Color.DarkOrange : SystemColors.ControlText;
    }

    void UpdateLevel()
    {
        if (!IsRunning) return;
        float rms = _lastLevel;
        double db = rms > 0 ? 20 * Math.Log10(rms) : -90;
        _level.Value = (int)Math.Clamp((db + 60) / 60 * 100, 0, 100);
        _lastLevel *= 0.6f;
        bool speaking = _pipeline?.IsSpeaking == true;
        int backlog = _pipeline?.BacklogMs ?? 0;
        var wait = backlog >= 1000 ? string.Format(Strings.BacklogSuffix, backlog / 1000.0) : "";
        var suffix = (_lastMuted ? Strings.MutedWhilePlayingSuffix : speaking ? Strings.PlayingSuffix : "") + wait;
        var baseText = _state.Text.Split(" · ")[0];
        _state.Text = baseText + suffix;
    }

    async Task PreviewAsync(ComboBox voiceCombo, string text)
    {
        if (Selected(voiceCombo) is not string voice) return;
        var btn = voiceCombo == _enVoice ? _previewEn : _previewKo;
        btn.Enabled = false;
        try
        {
            var mp3 = await _host.PreviewAsync(voiceCombo == _enVoice ? "en" : "ko", voice, text);
            // Preview on the monitor or default speakers — never into the virtual cable (the meeting would hear it).
            var device = !string.IsNullOrEmpty(Settings.MonitorDeviceId) ? Settings.MonitorDeviceId : null;
            await Task.Run(() => ClipPlayer.PlayOnceAsync(mp3, device));
        }
        catch (Exception ex) { AppendLog(string.Format(Strings.LogPreviewFailed, ex.Message)); }
        finally { btn.Enabled = true; }
    }

    #endregion

    #region server events -> transcript grid

    void HandleServerEvent(JsonObject m)
    {
        var type = m.Str("type");
        var ci = m.Int("chunk_index");
        if (ci != null && type is not ("chunk_done" or "error" or "playback_skipped")) _pending[(_epoch, ci.Value)] = Environment.TickCount64;
        switch (type)
        {
            case "ready":
                _epoch++;
                break;
            case "chunk" when ci != null:
                SetCell(ci.Value, "status", string.Format(Strings.StatusReceived, m.Int("audio_ms"), m.Str("reason")));
                if (m.Int("voiced_ms") is int vms) _voicedMs[(_epoch, ci.Value)] = vms;
                if (m["peak_rms"]?.GetValue<double>() is double pk && pk < 0.01 && Environment.TickCount64 - _quietWarnTick > 60_000)
                {
                    _quietWarnTick = Environment.TickCount64;
                    AppendLog(string.Format(Strings.LogInputVeryQuiet, pk) +
                              Strings.LogRaiseMicVolume);
                }
                break;
            case "status" when ci != null:
                SetCell(ci.Value, "status", m.Str("stage") switch
                {
                    "transcribing" => Strings.StatusTranscribing,
                    "translating" => Strings.StatusTranslating,
                    "synthesizing" => Strings.StatusSynthesizing,
                    var s => s ?? "",
                });
                break;
            case "transcript" when ci != null:
            {
                var text = m.Str("text") ?? "";
                SetCell(ci.Value, "lang", m.Str("language") ?? "");
                SetCell(ci.Value, "src", text);
                if (text.Length == 0)
                {
                    var key = (_epoch, ci.Value);
                    _pending.Remove(key);
                    var raw = m.Str("raw_text") ?? "";
                    int voicedMs = _voicedMs.GetValueOrDefault(key);
                    if (raw.Length > 0)
                    {
                        // Whisper heard something but a filter judged it a silence hallucination: show it, don't hide it.
                        SetCell(ci.Value, "src", raw);
                        SetCell(ci.Value, "status", Strings.StatusIgnoredHallucination);
                        Row(ci.Value).DefaultCellStyle.ForeColor = SystemColors.GrayText;
                    }
                    else if (voicedMs >= 600)
                    {
                        SetCell(ci.Value, "status", string.Format(Strings.StatusNoResult, voicedMs));
                        Row(ci.Value).DefaultCellStyle.ForeColor = SystemColors.GrayText;
                    }
                    else
                    {
                        if (_history.Remove(key, out var gone)) { _historyOrder.Remove(key); RecordRemoved?.Invoke(this, gone); }
                        if (_rows.Remove(key, out var emptyRow) && emptyRow.DataGridView != null)
                            _grid.Rows.Remove(emptyRow); // noise / trailing flush: nothing to show
                    }
                }
                break;
            }
            case "same_language" when ci != null:
                // Local engine: the other side spoke the listener's language, so there is nothing to interpret.
                _pending.Remove((_epoch, ci.Value));
                SetCell(ci.Value, "status", m.Str("language") == "ko" ? Strings.StatusKoreanNotInterpreted : Strings.StatusEnglishNotInterpreted);
                break;
            case "translation_delta" when ci != null:
            {
                var row = Row(ci.Value);
                var cur = row.Cells["dst"].Value as string ?? "";
                row.Cells["dst"].Value = cur + m.Str("delta");
                ShowLatest(m.Str("target_lang"), cur + m.Str("delta"));
                break;
            }
            case "translation" when ci != null:
                SetCell(ci.Value, "dst", m.Str("text") ?? "");
                SetCell(ci.Value, "lang", $"{m.Str("source_lang")}→{m.Str("target_lang")}");
                ShowLatest(m.Str("target_lang"), m.Str("text"));
                break;
            case "chunk_done" when ci != null:
            {
                _pending.Remove((_epoch, ci.Value));
                var lat = m["latency_ms"] as JsonObject;
                var row = Row(ci.Value);
                bool skipped = _skipped.Contains((_epoch, ci.Value));
                var speed = m["max_speed"]?.GetValue<double>() ?? 0;
                var speedText = speed >= 1.15 ? string.Format(Strings.MaxSpeedSuffix, speed) : "";
                var text = lat == null ? Strings.StatusDone :
                    string.Format(Strings.StatusDoneLatency, lat.Int("ttfa"), speedText, lat.Int("stt"), lat.Int("mt"), lat.Int("tts"));
                row.Cells["status"].Value = skipped ? Strings.StatusSpeechSkipped + text : text;
                break;
            }
            case "playback_skipped" when ci != null:
            {
                var key = (_epoch, ci.Value);
                if (!_rows.TryGetValue(key, out var row) || row.DataGridView == null) break;
                _skipped.Add(key);
                var cur = row.Cells["status"].Value as string ?? "";
                if (!cur.StartsWith("⏭")) row.Cells["status"].Value = Strings.StatusSpeechSkipped + cur;
                AppendLog(string.Format(Strings.LogSpeechSkipped, Settings.MaxPlaybackLagSec, m.Str("text")));
                break;
            }
            case "error":
                if (ci != null)
                {
                    _pending.Remove((_epoch, ci.Value));
                    SetCell(ci.Value, "status", Strings.StatusErrorPrefix + m.Str("message"));
                }
                break;
        }
    }

    /// <summary>Flag chunks with no progress for 20 s (called from the UI timer).</summary>
    void CheckStalledChunks()
    {
        if (_pending.Count == 0) return;
        long now = Environment.TickCount64;
        foreach (var (key, tick) in _pending.ToList())
        {
            if (now - tick < ChunkTimeoutMs) continue;
            _pending.Remove(key);
            if (_rows.TryGetValue(key, out var row) && row.DataGridView != null)
                row.Cells["status"].Value = Strings.StatusNoResponse20s;
        }
    }

    /// <summary>The connection dropped: in-flight chunks of the old session will never complete.</summary>
    void MarkPendingLost()
    {
        foreach (var key in _pending.Keys)
            if (_rows.TryGetValue(key, out var row) && row.DataGridView != null)
                row.Cells["status"].Value = Strings.StatusDisconnectedLost;
        _pending.Clear();
    }

    void ShowLatest(string? lang, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _latest.Text = (lang != null ? $"[{lang}] " : "") + text;
    }

    /// <summary>Save everything recognized in this tab (not only the rows still on screen) as CSV for Excel.</summary>
    void ExportCsv()
    {
        var rows = ExportRows();
        if (rows.Count == 0)
        {
            MessageBox.Show(this, Strings.NothingRecognizedYet, Strings.CsvSaveTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var safeName = new string(Settings.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '→' ? '-' : c).ToArray()).Replace(" ", "");
        using var dlg = new SaveFileDialog
        {
            Title = Strings.SaveTranscriptCsvTitle,
            Filter = Strings.CsvFilter,
            FileName = string.Format(Strings.CsvFileName, safeName, rows[0].Time),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            // UTF-8 with BOM so Excel opens Korean correctly.
            File.WriteAllText(dlg.FileName, BuildCsv(rows), new System.Text.UTF8Encoding(true));
            AppendLog(string.Format(Strings.CsvSaved, rows.Count, dlg.FileName));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Strings.SaveFailedPrefix + ex.Message, Strings.CsvSaveTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    List<Record> ExportRows() => _historyOrder.Select(k => _history[k]).Where(r => r.Src.Length > 0 || r.Dst.Length > 0).ToList();

    /// <summary>One CSV field: quoted when needed, formula-looking text defused for Excel.</summary>
    internal static string Q(string v)
    {
        v = v.Replace("\r\n", "\n").Replace('\r', '\n');
        if (v.Length > 0 && v[0] is '=' or '+' or '@') v = "'" + v; // don't let Excel run it as a formula
        return v.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 || v.StartsWith(' ') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    static string BuildCsv(List<Record> rows)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(Strings.CsvHeader);
        foreach (var r in rows)
            sb.AppendLine(string.Join(",", Q(r.No), r.Time.ToString("yyyy-MM-dd"), r.Time.ToString("HH:mm:ss"),
                Q(r.Lang), Q(r.Src), Q(r.Dst), Q(r.Status.Replace("\n", " / "))));
        return sb.ToString();
    }

    void SetCell(int chunk, string column, string value) => Row(chunk).Cells[column].Value = value;

    DataGridViewRow Row(int chunk)
    {
        var key = (_epoch, chunk);
        if (_rows.TryGetValue(key, out var existing) && existing.DataGridView != null) return existing;
        // After a reconnect chunk numbers restart, so show "session-chunk" (e.g. 2-1).
        object no = _epoch <= 1 ? chunk : $"{_epoch}-{chunk}";
        int idx = _grid.Rows.Add(no, DateTime.Now.ToString("HH:mm:ss"), "", "", "", "");
        var row = _grid.Rows[idx];
        row.Tag = key;
        _rows[key] = row;
        if (!_history.ContainsKey(key))
        {
            var rec = new Record { No = no.ToString()!, Time = DateTime.Now };
            _history[key] = rec;
            _historyOrder.Add(key);
            if (_historyOrder.Count > MaxHistory) { _history.Remove(_historyOrder[0]); _historyOrder.RemoveAt(0); }
            RecordChanged?.Invoke(this, rec);
        }
        if (_pipeline?.Diagnostics is { } diag || (_transitioning && _diagFolder != null && Settings.Diagnostics))
            _rowDiag[key] = ((_pipeline?.Diagnostics?.Folder) ?? _diagFolder!, chunk);
        while (_grid.Rows.Count > MaxRows)
        {
            var first = _grid.Rows[0];
            if (first.Tag is ValueTuple<int, int> k) { _rows.Remove(k); _pending.Remove(k); _skipped.Remove(k); _rowDiag.Remove(k); _voicedMs.Remove(k); }
            _grid.Rows.RemoveAt(0);
        }
        _grid.FirstDisplayedScrollingRowIndex = _grid.Rows.Count - 1;
        return row;
    }

    #endregion

    void AppendLog(string text)
    {
        _log.Items.Add($"{DateTime.Now:HH:mm:ss}  {text}");
        while (_log.Items.Count > 500) _log.Items.RemoveAt(0);
        _log.TopIndex = _log.Items.Count - 1;
    }

    void Ui(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _uiTimer.Dispose();
        base.Dispose(disposing);
    }
}
