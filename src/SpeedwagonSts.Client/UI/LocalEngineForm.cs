using SpeedwagonSts.Client.Resources;
using SpeedwagonSts.Client.Core.Local;

namespace SpeedwagonSts.Client.UI;

/// <summary>Choose local models and download whatever is missing.</summary>
public sealed class LocalEngineForm : Form
{
    readonly LocalEngineSettings _settings;
    readonly ComboBox _stt = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 430 };
    readonly ComboBox _tts = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 430 };
    readonly TextBox _hintKo = new() { Width = 300, PlaceholderText = Strings.HintPlaceholder };
    readonly NumericUpDown _steps = new() { Minimum = 2, Maximum = 12, Width = 70 };
    readonly NumericUpDown _speedEn = new() { Minimum = 0.7m, Maximum = 1.3m, DecimalPlaces = 2, Increment = 0.05m, Width = 70 };
    readonly NumericUpDown _speedKo = new() { Minimum = 0.7m, Maximum = 1.3m, DecimalPlaces = 2, Increment = 0.05m, Width = 70 };
    readonly NumericUpDown _maxSpeed = new() { Minimum = 1.0m, Maximum = 2.0m, DecimalPlaces = 1, Increment = 0.1m, Width = 70 };
    readonly NumericUpDown _threads = new() { Minimum = 1, Maximum = Environment.ProcessorCount, Width = 70 };
    readonly CheckBox _gpu = new() { AutoSize = true, Text = Strings.GpuCheckbox };
    readonly ListView _list = new() { View = View.Details, FullRowSelect = true, Height = 200, Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Height = 18 };
    readonly Label _status = new() { AutoSize = true, Text = "" };
    readonly Button _install = new() { Text = Strings.DownloadRequired, AutoSize = true };
    readonly Button _close = new() { Text = Strings.Close, AutoSize = true, DialogResult = DialogResult.OK };
    CancellationTokenSource? _cts;

    public LocalEngineForm(LocalEngineSettings settings)
    {
        _settings = settings;
        Text = Strings.LocalEngineTitle;
        Icon = Program.AppIcon;
        Font = new Font(UiCulture.FontFamily, 9f);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(720, 560);
        MinimizeBox = MaximizeBox = false;

        foreach (var m in LocalEngineCatalog.SttProfiles) _stt.Items.Add(new ComboItem(m.Label, m.Id));
        foreach (var m in LocalEngineCatalog.TtsModels) _tts.Items.Add(new ComboItem(m.Label, m.Id));
        SelectValue(_stt, settings.SttModel);
        SelectValue(_tts, settings.TtsModel);
        _steps.Value = Math.Clamp(settings.TtsSteps, 2, 12);
        _hintKo.Text = settings.SttHintKo;
        _maxSpeed.Value = Math.Clamp((decimal)Math.Round(settings.TtsMaxSpeed, 1), 1.0m, 2.0m);
        _speedEn.Value = Math.Clamp((decimal)Math.Round(settings.TtsSpeedEn, 2), 0.7m, 1.3m);
        _speedKo.Value = Math.Clamp((decimal)Math.Round(settings.TtsSpeed, 2), 0.7m, 1.3m);
        _threads.Value = Math.Clamp(settings.Threads, 1, Environment.ProcessorCount);
        _gpu.Checked = settings.SttGpu;
        UpdateGpu();

        _list.Columns.Add(Strings.ColComponent, 470);
        _list.Columns.Add(Strings.ColSize, 90);
        _list.Columns.Add(Strings.ColStatus, 100);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(10) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string label, Control c)
        {
            int r = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 7, 8, 3) }, 0, r);
            grid.Controls.Add(c, 1, r);
        }
        void Full(Control c, SizeType type = SizeType.AutoSize, float h = 0)
        {
            int r = grid.RowCount++;
            grid.RowStyles.Add(type == SizeType.AutoSize ? new RowStyle(SizeType.AutoSize) : new RowStyle(type, h));
            grid.Controls.Add(c, 0, r);
            grid.SetColumnSpan(c, 2);
        }
        Row(Strings.SpeechRecognition, _stt);
        Row(Strings.KoreanHint, _hintKo);
        Full(new Label
        {
            Text = Strings.KoreanHintHelp,
            AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 6),
        });
        Row(Strings.SpeechSynthesis, _tts);
        Row(Strings.SynthesisSteps, _steps);
        Row(Strings.NormalSpeedEnglish, _speedEn);
        Row(Strings.NormalSpeedKorean, _speedKo);
        Row(Strings.MaxSpeedWhenBehind, _maxSpeed);
        Row(Strings.CpuThreads, _threads);
        Row(Strings.GpuAcceleration, _gpu);
        Full(new Label
        {
            AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(660, 0),
            Text = Strings.LocalEngineNoteStt +
                   Strings.LocalEngineNoteMt +
                   Strings.LocalEngineNoteStorage,
        });
        Full(_list, SizeType.Percent, 100);
        Full(_progress);
        Full(_status);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.Add(_close);
        buttons.Controls.Add(_install);
        Full(buttons);
        Controls.Add(grid);
        AcceptButton = _close;

        _stt.SelectedIndexChanged += (_, _) => { UpdateGpu(); Read(); RefreshList(); };
        _tts.SelectedIndexChanged += (_, _) => { Read(); RefreshList(); };
        _steps.ValueChanged += (_, _) => Read();
        _hintKo.TextChanged += (_, _) => Read();
        _maxSpeed.ValueChanged += (_, _) => Read();
        _speedEn.ValueChanged += (_, _) => Read();
        _speedKo.ValueChanged += (_, _) => Read();
        _threads.ValueChanged += (_, _) => Read();
        _gpu.CheckedChanged += (_, _) => { Read(); RefreshList(); };
        _install.Click += async (_, _) => await InstallAsync();
        FormClosing += (_, e) =>
        {
            if (_cts == null) return;
            if (MessageBox.Show(this, Strings.CancelDownloadConfirm, Strings.LocalEngine, MessageBoxButtons.YesNo) == DialogResult.Yes) _cts.Cancel();
            e.Cancel = true;
        };
        RefreshList();
    }

    void Read()
    {
        _settings.SttModel = (_stt.SelectedItem as ComboItem)?.Value as string ?? "ko-cohere";
        _settings.TtsModel = (_tts.SelectedItem as ComboItem)?.Value as string ?? "supertonic-2";
        _settings.TtsSteps = (int)_steps.Value;
        _settings.SttHintKo = _hintKo.Text.Trim();
        _settings.TtsMaxSpeed = (float)_maxSpeed.Value;
        _settings.TtsSpeedEn = (float)_speedEn.Value;
        _settings.TtsSpeed = (float)_speedKo.Value;
        _settings.Threads = (int)_threads.Value;
        if (_gpu.Enabled) _settings.SttGpu = _gpu.Checked;
    }

    /// <summary>GPU option per selected profile: Cohere needs only the Vulkan driver, whisper turbo a locally built Vulkan whisper-server.</summary>
    void UpdateGpu()
    {
        var id = (_stt.SelectedItem as ComboItem)?.Value as string ?? _settings.SttModel;
        var korean = LocalEngineCatalog.Stt(LocalEngineCatalog.Profile(id).KoModel);
        _gpu.Enabled = korean.Id != "small" && !korean.IsLlama && LocalEngineCatalog.GpuAvailableFor(korean);
        _gpu.Checked = _gpu.Enabled && _settings.SttGpu;
        _gpu.Text = Strings.GpuCheckbox + (_gpu.Enabled || korean.Id == "small" ? ""
            : korean.IsCohere ? Strings.NoVulkanDriver : Strings.NoVulkanBuild);
    }

    void RefreshList()
    {
        _list.Items.Clear();
        long missing = 0;
        foreach (var c in LocalEngineCatalog.Components(_settings))
        {
            var item = new ListViewItem(new[] { c.Name, $"{c.ApproxBytes / 1_000_000:N0} MB", c.Installed ? Strings.Installed : Strings.Needed });
            _list.Items.Add(item);
            if (!c.Installed) missing += c.ApproxBytes;
        }
        _install.Enabled = missing > 0 && _cts == null;
        _status.Text = missing > 0 ? string.Format(Strings.DownloadNeededMb, missing / 1_000_000) : Strings.AllComponentsInstalled;
    }

    async Task InstallAsync()
    {
        _cts = new CancellationTokenSource();
        _install.Enabled = _stt.Enabled = _tts.Enabled = false;
        var progress = new Progress<LocalEngineInstaller.Progress>(p =>
        {
            _progress.Value = p.Total > 0 ? (int)Math.Clamp(p.Done * 100 / p.Total, 0, 100) : 0;
            _status.Text = $"[{p.Index}/{p.Count}] {p.Component} — {p.Done / 1_000_000:N0} / {p.Total / 1_000_000:N0} MB";
        });
        try
        {
            await Task.Run(() => LocalEngineInstaller.InstallAsync(_settings, progress, _cts.Token));
            _progress.Value = 100;
        }
        catch (OperationCanceledException) { _status.Text = Strings.Cancelled; }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Strings.DownloadFailed, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            _stt.Enabled = _tts.Enabled = true;
            RefreshList();
        }
    }

    static void SelectValue(ComboBox c, string value)
    {
        for (int i = 0; i < c.Items.Count; i++)
            if (Equals((c.Items[i] as ComboItem)?.Value, value)) { c.SelectedIndex = i; return; }
        if (c.Items.Count > 0) c.SelectedIndex = 0;
    }
}
