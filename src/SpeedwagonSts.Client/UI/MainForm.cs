using SpeedwagonSts.Client.Core;
using SpeedwagonSts.Client.Core.Local;

namespace SpeedwagonSts.Client.UI;

public sealed class MainForm : Form, IPipelineHost
{
    readonly AppSettings _settings;
    readonly LocalEngineHost _engine = new();
    readonly ComboBox _engineMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    readonly TextBox _serverUrl = new() { Width = 300 };
    readonly Control[] _serverControls;
    readonly Button _login = new() { AutoSize = true };
    readonly ContextMenuStrip _loginMenu = new();
    readonly ToolTip _loginTip = new();
    /// <summary>Signed-in user's Access token (browser sign-in, AccessLogin); preferred over a service token.</summary>
    CloudflareAccess? _userAccess;
    CancellationTokenSource? _loginCts;
    readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    readonly ConversationView _conversation = new();
    readonly TabPage _conversationPage = new("전체 대화");
    readonly ToolStripStatusLabel _health = new() { Text = "", Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel _cable = new();
    VoiceCatalog _serverVoices = VoiceCatalog.Fallback;
    bool _closingHandled, _initializing;

    static readonly VoiceCatalog LocalVoices = new()
    {
        Voices = new()
        {
            ["en"] = SupertonicTts.VoiceStyles.Select(LocalVoice).ToList(),
            ["ko"] = SupertonicTts.VoiceStyles.Select(LocalVoice).ToList(),
        },
        Defaults = new() { ["en"] = "F1", ["ko"] = "F1" },
    };

    static VoiceInfo LocalVoice(string id) =>
        new(id, id, id[0] == 'M' ? "male" : "female", "", $"{id} · {(id[0] == 'M' ? "남성" : "여성")} {id[1]} (Supertonic)");

    public MainForm()
    {
        _settings = AppSettings.Load();
        Api = new ServerApi(_settings.ServerUrl, CurrentAccess);
        _engine.Settings = _settings.Local;
        _engine.Log += t => BeginInvokeSafe(() => _health.Text = "로컬 엔진: " + t);

        Text = "Speedwagon STS — 실시간 영↔한 동시통역";
        Icon = Program.AppIcon;
        Font = new Font("Malgun Gothic", 9f);
        Size = new Size(1280, 820);
        MinimumSize = new Size(1000, 640);
        StartPosition = FormStartPosition.CenterScreen;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 6, 6, 2), WrapContents = true };
        Button Btn(string text, EventHandler onClick)
        {
            var b = new Button { Text = text, AutoSize = true };
            b.Click += onClick;
            return b;
        }
        _engineMode.Items.AddRange(new object[] { new ComboItem("로컬 (이 PC)", "local"), new ComboItem("서버", "server") });
        _engineMode.SelectedIndex = LocalMode ? 0 : 1;
        _engineMode.SelectedIndexChanged += (_, _) => OnEngineModeChanged();
        _serverUrl.Text = _settings.ServerUrl;
        _serverUrl.Leave += (_, _) => ApplyServerUrl();

        var serverLabel = new Label { Text = "서버", AutoSize = true, Margin = new Padding(12, 8, 3, 3) };
        var health = Btn("상태 확인", async (_, _) => { ApplyServerUrl(); await CheckHealthAsync(); });
        var voices = Btn("음성 목록 새로고침", async (_, _) => { ApplyServerUrl(); await LoadServerVoicesAsync(); });
        // Cloudflare Access sign-in in the default browser (AccessLogin); ▾ has log out and the service token for automation.
        _login.Click += async (_, _) =>
        {
            if (_loginCts != null) { _loginCts.Cancel(); return; }
            if (UserSignedIn) _loginMenu.Show(_login, new Point(0, _login.Height));
            else await LoginAsync();
        };
        _loginMenu.Items.Add("다시 등록 (브라우저 로그인)", null, async (_, _) => await LoginAsync());
        var logout = _loginMenu.Items.Add("등록 해제", null, async (_, _) =>
        {
            AccessLogin.Logout();
            _userAccess = null;
            RebuildApi();
            await CheckHealthAsync();
        });
        _loginMenu.Items.Add(new ToolStripSeparator());
        _loginMenu.Items.Add("서비스 토큰 (자동화용)…", null, async (_, _) =>
        {
            ApplyServerUrl();
            using var dlg = new ServerAuthForm(_settings.ServerUrl);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            RebuildApi();
            await CheckHealthAsync();
        });
        _loginMenu.Opening += (_, _) => logout.Enabled = UserSignedIn;
        var loginMore = new Button { Text = "▾", AutoSize = false, Width = 26, Height = _login.PreferredSize.Height, Margin = new Padding(0, 3, 3, 3) };
        _login.SizeChanged += (_, _) => loginMore.Height = _login.Height;
        loginMore.Click += (_, _) => _loginMenu.Show(loginMore, new Point(0, loginMore.Height));
        _login.Margin = new Padding(3, 3, 0, 3);
        UpdateLoginButton();
        _serverControls = new Control[] { serverLabel, _serverUrl, _login, loginMore, health, voices };

        top.Controls.Add(new Label { Text = "엔진", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
        top.Controls.Add(_engineMode);
        top.Controls.Add(Btn("로컬 엔진…", async (_, _) => await ShowLocalEngineDialogAsync()));
        top.Controls.AddRange(_serverControls);
        top.Controls.Add(new Label { Width = 12 });
        top.Controls.Add(Btn("장치 새로고침", (_, _) => { foreach (var p in Panels) if (!p.IsRunning) p.RefreshDevices(); UpdateCableStatus(); }));
        top.Controls.Add(Btn("＋ 통역 방향 추가", (_, _) => AddPipeline(new PipelineSettings { Name = $"통역 {Panels.Count() + 1}" }, select: true)));
        top.Controls.Add(Btn("선택 방향 삭제", (_, _) => RemoveSelected()));
        top.Controls.Add(Btn("▶ 모두 시작", async (_, _) =>
        {
            _tabs.SelectedTab = _conversationPage; // follow the whole conversation while it runs
            foreach (var p in Panels.ToList()) await p.StartAsync();
        }));
        top.Controls.Add(Btn("■ 모두 중지", async (_, _) => await Task.WhenAll(Panels.Select(p => p.StopAsync(graceful: true)))));

        var status = new StatusStrip();
        status.Items.Add(_health);
        status.Items.Add(_cable);

        Controls.Add(_tabs);
        Controls.Add(top);
        Controls.Add(status);

        // Don't save while tabs are still being created: a partial list would overwrite the file.
        _initializing = true;
        _conversationPage.Controls.Add(_conversation);
        _tabs.TabPages.Add(_conversationPage);
        _conversation.ShowDirection += panel =>
        {
            var page = _tabs.TabPages.Cast<TabPage>().FirstOrDefault(t => t.Controls.Count > 0 && t.Controls[0] == panel);
            if (page != null) _tabs.SelectedTab = page;
        };
        foreach (var p in _settings.Pipelines.ToList()) AddPipeline(p, select: false);
        _initializing = false;
        UpdateCableStatus();
        UpdateServerControls();

        Shown += async (_, _) => { RefreshTaskbarIcon(); await OnShownAsync(); };
        FormClosing += OnFormClosing;
        FormClosed += (_, _) => _engine.DisposeAsync().AsTask().Wait(3000);
    }

    public ServerApi Api { get; private set; }
    public bool LocalMode => _settings.EngineMode != "server";
    public VoiceCatalog Voices => LocalMode ? LocalVoices : _serverVoices;

    public float LocalMaxSpeed => _settings.Local.TtsMaxSpeed;
    public string EngineDescription => LocalMode ? _engine.Description : "server " + _settings.ServerUrl;

    public SessionFactory CreateSession => current => LocalMode
        ? new LocalSession(_engine, current)
        : new StsSession(Api.WebSocketUri, () => current().ToConfigMessage(), Api.Access);

    public async Task<byte[]> PreviewAsync(string lang, string voice, string text)
    {
        if (!LocalMode) return await Api.GetPreviewAsync(voice, text);
        await _engine.EnsureStartedAsync(Panels.Max(p => p.Settings.MaxChunkMs));
        return await Task.Run(() => _engine.Synthesize(text, lang, voice).Wav);
    }

    IEnumerable<PipelinePanel> Panels => _tabs.TabPages.Cast<TabPage>().Where(t => t.Controls.Count > 0).Select(t => t.Controls[0]).OfType<PipelinePanel>();

    /// <summary>
    /// The taskbar asks the window for its icon as the window appears. The first layout keeps this window busy then, so the
    /// taskbar settles for the default icon and asks again only when the icon changes: set a new copy once startup has settled.
    /// </summary>
    async void RefreshTaskbarIcon()
    {
        await Task.Delay(1500);
        if (!IsDisposed && Program.AppIcon is { } icon) Icon = new Icon(icon, icon.Size);
    }

    async Task OnShownAsync()
    {
        if (!LocalMode)
        {
            await RestoreLoginAsync();
            await Task.WhenAll(CheckHealthAsync(), LoadServerVoicesAsync());
            return;
        }
        if (!LocalEngineCatalog.IsInstalled(_settings.Local))
        {
            _health.Text = "⚠ 로컬 엔진이 설치되지 않았습니다 — \"로컬 엔진…\"에서 설치하세요.";
            await ShowLocalEngineDialogAsync();
            return;
        }
        await WarmUpLocalAsync();
    }

    /// <summary>Load models in the background so the first "시작" doesn't wait for them.</summary>
    async Task WarmUpLocalAsync()
    {
        if (!LocalMode || !LocalEngineCatalog.IsInstalled(_settings.Local)) return;
        _health.Text = "로컬 엔진 로딩 중…";
        try
        {
            await Task.Run(() => _engine.EnsureStartedAsync(Panels.Max(p => p.Settings.MaxChunkMs)));
            if (LocalMode) _health.Text = $"✅ 로컬 엔진 준비됨 — {_engine.Description}"; // the user may have switched to the server meanwhile
        }
        catch (Exception ex) { if (LocalMode) _health.Text = "❌ 로컬 엔진 시작 실패: " + ex.Message; }
    }

    async Task ShowLocalEngineDialogAsync()
    {
        var edited = _settings.Local.Clone();
        using (var dlg = new LocalEngineForm(edited)) dlg.ShowDialog(this);
        bool changed = edited.Signature != _settings.Local.Signature || edited.TtsSteps != _settings.Local.TtsSteps;
        _settings.Local = edited;
        _engine.Settings = edited;
        SaveSettings();
        if (changed && Panels.Any(p => p.IsRunning))
            MessageBox.Show(this, "모델 변경은 통역을 다시 시작하면 적용됩니다.", "로컬 엔진", MessageBoxButtons.OK, MessageBoxIcon.Information);
        else if (LocalMode) await WarmUpLocalAsync();
    }

    bool UserSignedIn => _userAccess is { Expires: { } e } && e > DateTimeOffset.UtcNow.AddMinutes(1);

    /// <summary>The signed-in user's token while valid, else a saved / environment service token, else none.</summary>
    CloudflareAccess? CurrentAccess => UserSignedIn ? _userAccess : CloudflareAccess.LoadServiceToken();

    void RebuildApi()
    {
        Api = new ServerApi(_settings.ServerUrl, CurrentAccess);
        UpdateLoginButton();
    }

    void UpdateLoginButton()
    {
        _login.Text = _loginCts != null ? "⏳ 등록 취소"
            : UserSignedIn ? $"✅ {_userAccess!.Email ?? "로그인됨"}"
            : CloudflareAccess.LoadServiceToken() != null ? "🔑 등록 (서비스 토큰 사용 중)"
            : "🔑 등록";
        var exp = _userAccess?.Expires?.ToLocalTime();
        _loginTip.SetToolTip(_login, UserSignedIn ? $"Cloudflare Access 로그인 · {exp:M월 d일 HH:mm}까지" : "브라우저에서 Cloudflare Access에 로그인합니다");
    }

    /// <summary>Pick up a saved, unexpired sign-in (no browser), e.g. from an earlier run today.</summary>
    Task RestoreLoginAsync()
    {
        if (UserSignedIn || !CloudflareAccess.AppliesTo(Api.BaseUri)) return Task.CompletedTask;
        if (AccessLogin.SavedToken() is { } token)
        {
            _userAccess = CloudflareAccess.FromUserToken(token);
            RebuildApi();
        }
        return Task.CompletedTask;
    }

    async Task<bool> LoginAsync()
    {
        if (_loginCts != null) return false;
        _loginCts = new CancellationTokenSource();
        UpdateLoginButton();
        try
        {
            var cts = _loginCts;
            var token = await Task.Run(() => AccessLogin.LoginAsync(t => BeginInvokeSafe(() => _health.Text = t), cts.Token));
            _userAccess = CloudflareAccess.FromUserToken(token);
            RebuildApi();
            _health.Text = $"✅ Cloudflare Access 로그인됨: {_userAccess.Email}";
            await Task.WhenAll(CheckHealthAsync(), LoadServerVoicesAsync());
            return true;
        }
        catch (OperationCanceledException) { _health.Text = "등록을 취소했습니다."; return false; }
        catch (Exception ex) { _health.Text = "❌ " + ex.Message; return false; }
        finally
        {
            _loginCts?.Dispose();
            _loginCts = null;
            UpdateLoginButton();
        }
    }

    /// <summary>
    /// Before a server-mode start: true when credentials are in place. Without any, offers the browser sign-in;
    /// declining keeps the direction stopped (the server would refuse it anyway).
    /// </summary>
    public async Task<bool> EnsureServerAuthAsync()
    {
        if (LocalMode || !CloudflareAccess.AppliesTo(Api.BaseUri)) return true;
        if (UserSignedIn || (_userAccess == null && Api.Access != null)) return true;
        await RestoreLoginAsync();
        if (UserSignedIn) return true;
        if (CloudflareAccess.LoadServiceToken() != null) { RebuildApi(); return true; }
        if (_loginCts != null) { _health.Text = "브라우저에서 로그인을 마친 뒤 다시 시작하세요."; return false; }
        if (MessageBox.Show(this, "서버를 쓰려면 등록(Cloudflare Access 로그인)이 필요합니다.\n브라우저를 열어 로그인할까요?", "등록",
                MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return false;
        return await LoginAsync();
    }

    async void OnEngineModeChanged()
    {
        var mode = (_engineMode.SelectedItem as ComboItem)?.Value as string ?? "local";
        if (mode == _settings.EngineMode) return;
        if (Panels.Any(p => p.IsRunning))
        {
            MessageBox.Show(this, "엔진을 바꾸려면 먼저 모든 통역을 중지하세요.", "엔진", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _engineMode.SelectedIndex = LocalMode ? 0 : 1;
            return;
        }
        _settings.EngineMode = mode;
        SaveSettings();
        UpdateServerControls();
        foreach (var p in Panels) p.OnEngineChanged();
        if (LocalMode) await OnShownAsync();
        else
        {
            await RestoreLoginAsync();
            await Task.WhenAll(CheckHealthAsync(), LoadServerVoicesAsync());
        }
    }

    void UpdateServerControls()
    {
        foreach (var c in _serverControls) c.Visible = !LocalMode;
    }

    public void SaveSettings()
    {
        if (_initializing) return;
        _settings.Pipelines = Panels.Select(p => p.Settings).ToList();
        try { _settings.Save(); } catch { /* non-fatal */ }
    }

    void AddPipeline(PipelineSettings s, bool select)
    {
        var page = new TabPage(s.Name);
        var panel = new PipelinePanel(this, s);
        panel.TitleChanged += () => page.Text = panel.Settings.Name;
        page.Controls.Add(panel);
        _tabs.TabPages.Add(page);
        _conversation.Register(panel);
        if (select) _tabs.SelectedTab = page;
        SaveSettings();
    }

    void RemoveSelected()
    {
        if (_tabs.SelectedTab is not { } page || page.Controls.Count == 0 || page.Controls[0] is not PipelinePanel panel)
        {
            MessageBox.Show(this, "삭제할 통역 방향의 탭을 먼저 선택하세요.", "삭제", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (panel.IsRunning)
        {
            MessageBox.Show(this, "실행 중인 통역 방향은 먼저 중지하세요.", "삭제", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (Panels.Count() <= 1) return;
        if (MessageBox.Show(this, $"'{panel.Settings.Name}'을(를) 삭제할까요?", "삭제", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        _conversation.Unregister(panel);
        _tabs.TabPages.Remove(page);
        page.Dispose();
        SaveSettings();
    }

    void ApplyServerUrl()
    {
        var url = _serverUrl.Text.Trim().TrimEnd('/');
        if (url == _settings.ServerUrl.TrimEnd('/')) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http"))
        {
            MessageBox.Show(this, "http(s):// 로 시작하는 서버 주소를 입력하세요.", "서버 주소", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _serverUrl.Text = _settings.ServerUrl;
            return;
        }
        _settings.ServerUrl = url;
        RebuildApi();
        SaveSettings();
    }

    async Task CheckHealthAsync()
    {
        _health.Text = "서버 상태 확인 중…";
        try
        {
            var (ok, summary) = await Api.GetHealthAsync();
            _health.Text = (ok ? "✅ " : "⚠ ") + summary;
        }
        catch (Exception ex) { _health.Text = "❌ 서버 연결 실패: " + ex.Message; }
    }

    async Task LoadServerVoicesAsync()
    {
        try
        {
            _serverVoices = await Api.GetVoicesAsync();
            if (!LocalMode) foreach (var p in Panels) p.ReloadVoices();
        }
        catch (Exception ex) { _health.Text = "음성 목록을 불러오지 못했습니다 (기본 목록 사용): " + ex.Message; }
    }

    void UpdateCableStatus()
    {
        var cable = AudioDeviceCatalog.FindVirtualCableInput();
        _cable.Text = cable != null ? $"🔌 가상 케이블: {cable.Name}" : "가상 케이블 없음 (VB-Audio Virtual Cable 설치 시 회의 앱으로 통역 음성 송출 가능)";
    }

    void BeginInvokeSafe(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
    }

    async void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        SaveSettings();
        if (_closingHandled || !Panels.Any(p => p.IsRunning)) return;
        e.Cancel = true;
        _closingHandled = true;
        Enabled = false;
        await Task.WhenAll(Panels.Select(p => p.StopAsync(graceful: false)));
        Close();
    }
}
