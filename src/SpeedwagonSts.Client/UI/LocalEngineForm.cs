using SpeedwagonSts.Client.Core.Local;

namespace SpeedwagonSts.Client.UI;

/// <summary>Choose local models and download whatever is missing.</summary>
public sealed class LocalEngineForm : Form
{
    readonly LocalEngineSettings _settings;
    readonly ComboBox _stt = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 430 };
    readonly ComboBox _tts = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 430 };
    readonly TextBox _hintKo = new() { Width = 300, PlaceholderText = "예: 캐츠워즈리서치, 고남현, Whisper" };
    readonly NumericUpDown _steps = new() { Minimum = 2, Maximum = 12, Width = 70 };
    readonly NumericUpDown _speedEn = new() { Minimum = 0.7m, Maximum = 1.3m, DecimalPlaces = 2, Increment = 0.05m, Width = 70 };
    readonly NumericUpDown _speedKo = new() { Minimum = 0.7m, Maximum = 1.3m, DecimalPlaces = 2, Increment = 0.05m, Width = 70 };
    readonly NumericUpDown _maxSpeed = new() { Minimum = 1.0m, Maximum = 2.0m, DecimalPlaces = 1, Increment = 0.1m, Width = 70 };
    readonly NumericUpDown _threads = new() { Minimum = 1, Maximum = Environment.ProcessorCount, Width = 70 };
    readonly CheckBox _gpu = new() { AutoSize = true, Text = "한국어 음성 인식을 GPU(Vulkan)로 실행 — CPU는 번역·합성에 사용" };
    readonly ListView _list = new() { View = View.Details, FullRowSelect = true, Height = 200, Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Height = 18 };
    readonly Label _status = new() { AutoSize = true, Text = "" };
    readonly Button _install = new() { Text = "필요한 항목 다운로드", AutoSize = true };
    readonly Button _close = new() { Text = "닫기", AutoSize = true, DialogResult = DialogResult.OK };
    CancellationTokenSource? _cts;

    public LocalEngineForm(LocalEngineSettings settings)
    {
        _settings = settings;
        Text = "로컬 엔진 (이 PC에서 모든 처리)";
        Icon = Program.AppIcon;
        Font = new Font("Malgun Gothic", 9f);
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

        _list.Columns.Add("구성 요소", 470);
        _list.Columns.Add("크기", 90);
        _list.Columns.Add("상태", 100);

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
        Row("음성 인식", _stt);
        Row("한국어 인식 힌트", _hintKo);
        Full(new Label
        {
            Text = "자주 나오는 이름·회사명·용어를 쉼표로 적으면 한국어 인식이 그 표기를 따릅니다. 한글 용어(3글자 이상)는 비슷하게 잘못 들린 표기를 바로잡습니다 (예: 캐처즈 리서치 → 캐츠워즈리서치).",
            AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 6),
        });
        Row("음성 합성", _tts);
        Row("합성 단계", _steps);
        Row("평소 말 빠르기 · 영어 ×", _speedEn);
        Row("평소 말 빠르기 · 한국어 ×", _speedKo);
        Row("밀릴 때 최대 말 빠르기 ×", _maxSpeed);
        Row("CPU 스레드", _threads);
        Row("GPU 가속", _gpu);
        Full(new Label
        {
            AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(660, 0),
            Text = "음성 인식: large-v3-turbo q8_0은 한국어 외래어·숫자가 정확하지만 이 PC에서 청크당 약 3.4초 걸립니다(small 0.5초). " +
                   "번역: Hy-MT3 1.8B Q4_K_M (llama.cpp). 합성 단계를 낮추면 빨라지고, 높이면 음질이 좋아집니다(기본 5). " +
                   "모델은 %LOCALAPPDATA%\\SpeedwagonSts 에 저장되며, 설치 후에는 인터넷 없이 동작합니다.",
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
            if (MessageBox.Show(this, "다운로드를 취소할까요?", "로컬 엔진", MessageBoxButtons.YesNo) == DialogResult.Yes) _cts.Cancel();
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
        _gpu.Text = "한국어 음성 인식을 GPU(Vulkan)로 실행 — CPU는 번역·합성에 사용" + (_gpu.Enabled || korean.Id == "small" ? ""
            : korean.IsCohere ? " (Vulkan 드라이버 없음)" : " (Vulkan 빌드 없음: tools\\build-whisper-vulkan.cmd)");
    }

    void RefreshList()
    {
        _list.Items.Clear();
        long missing = 0;
        foreach (var c in LocalEngineCatalog.Components(_settings))
        {
            var item = new ListViewItem(new[] { c.Name, $"{c.ApproxBytes / 1_000_000:N0} MB", c.Installed ? "✅ 설치됨" : "필요" });
            _list.Items.Add(item);
            if (!c.Installed) missing += c.ApproxBytes;
        }
        _install.Enabled = missing > 0 && _cts == null;
        _status.Text = missing > 0 ? $"다운로드 필요: 약 {missing / 1_000_000:N0} MB" : "✅ 모든 구성 요소가 설치되어 있습니다.";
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
        catch (OperationCanceledException) { _status.Text = "취소되었습니다."; }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "다운로드 실패", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
