using SpeedwagonSts.Client.Resources;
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
    readonly TabPage _conversationPage = new(Strings.ConversationTab);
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
        new(id, id, id[0] == 'M' ? "male" : "female", "", $"{id} · {(id[0] == 'M' ? Strings.Male : Strings.Female)} {id[1]} (Supertonic)");

    public MainForm()
    {
        _settings = AppSettings.Load();
        Api = new ServerApi(_settings.ServerUrl, CurrentAccess);
        _engine.Settings = _settings.Local;
        _engine.Log += t => BeginInvokeSafe(() => _health.Text = Strings.LocalEngineLogPrefix + t);

        Text = Strings.AppTitle;
        Icon = Program.AppIcon;
        Font = new Font(UiCulture.FontFamily, 9f);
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
        _engineMode.Items.AddRange(new object[] { new ComboItem(Strings.EngineLocal, "local"), new ComboItem(Strings.EngineServer, "server") });
        _engineMode.SelectedIndex = LocalMode ? 0 : 1;
        _engineMode.SelectedIndexChanged += (_, _) => OnEngineModeChanged();
        _serverUrl.Text = _settings.ServerUrl;
        _serverUrl.Leave += (_, _) => ApplyServerUrl();

        var serverLabel = new Label { Text = Strings.Server, AutoSize = true, Margin = new Padding(12, 8, 3, 3) };
        var health = Btn(Strings.CheckStatus, async (_, _) => { ApplyServerUrl(); await CheckHealthAsync(); });
        var voices = Btn(Strings.RefreshVoices, async (_, _) => { ApplyServerUrl(); await LoadServerVoicesAsync(); });
        // Cloudflare Access sign-in in the default browser (AccessLogin); ▾ has log out and the service token for automation.
        _login.Click += async (_, _) =>
        {
            if (_loginCts != null) { _loginCts.Cancel(); return; }
            if (UserSignedIn) _loginMenu.Show(_login, new Point(0, _login.Height));
            else await LoginAsync();
        };
        _loginMenu.Items.Add(Strings.RegisterAgain, null, async (_, _) => await LoginAsync());
        var logout = _loginMenu.Items.Add(Strings.Unregister, null, async (_, _) =>
        {
            AccessLogin.Logout();
            _userAccess = null;
            RebuildApi();
            await CheckHealthAsync();
        });
        _loginMenu.Items.Add(new ToolStripSeparator());
        _loginMenu.Items.Add(Strings.ServiceTokenMenu, null, async (_, _) =>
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

        top.Controls.Add(new Label { Text = Strings.Engine, AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
        top.Controls.Add(_engineMode);
        top.Controls.Add(Btn(Strings.LocalEngineButton, async (_, _) => await ShowLocalEngineDialogAsync()));
        top.Controls.AddRange(_serverControls);
        top.Controls.Add(new Label { Width = 12 });
        top.Controls.Add(Btn(Strings.RefreshDevices, (_, _) => { foreach (var p in Panels) if (!p.IsRunning) p.RefreshDevices(); UpdateCableStatus(); }));
        top.Controls.Add(Btn(Strings.AddDirection, (_, _) => AddPipeline(new PipelineSettings { Name = string.Format(Strings.NewDirectionName, Panels.Count() + 1) }, select: true)));
        top.Controls.Add(Btn(Strings.RemoveSelectedDirection, (_, _) => RemoveSelected()));
        top.Controls.Add(Btn(Strings.StartAll, async (_, _) =>
        {
            _tabs.SelectedTab = _conversationPage; // follow the whole conversation while it runs
            foreach (var p in Panels.ToList()) await p.StartAsync();
        }));
        top.Controls.Add(Btn(Strings.StopAll, async (_, _) => await Task.WhenAll(Panels.Select(p => p.StopAsync(graceful: true)))));

        var status = new StatusStrip();
        status.Items.Add(_health);
        status.Items.Add(_cable);
        status.Items.Add(BuildLanguageMenu());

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
            _health.Text = Strings.LocalEngineNotInstalledStatus;
            await ShowLocalEngineDialogAsync();
            return;
        }
        await WarmUpLocalAsync();
    }

    /// <summary>Load models in the background so the first "시작" doesn't wait for them.</summary>
    async Task WarmUpLocalAsync()
    {
        if (!LocalMode || !LocalEngineCatalog.IsInstalled(_settings.Local)) return;
        _health.Text = Strings.LocalEngineLoading;
        try
        {
            await Task.Run(() => _engine.EnsureStartedAsync(Panels.Max(p => p.Settings.MaxChunkMs)));
            if (LocalMode) _health.Text = string.Format(Strings.LocalEngineReady, _engine.Description); // the user may have switched to the server meanwhile
        }
        catch (Exception ex) { if (LocalMode) _health.Text = Strings.LocalEngineStartFailedStatus + ex.Message; }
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
            MessageBox.Show(this, Strings.ModelChangeAppliesOnRestart, Strings.LocalEngine, MessageBoxButtons.OK, MessageBoxIcon.Information);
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
        _login.Text = _loginCts != null ? Strings.CancelRegistration
            : UserSignedIn ? $"✅ {_userAccess!.Email ?? Strings.SignedIn}"
            : CloudflareAccess.LoadServiceToken() != null ? Strings.RegisterUsingServiceToken
            : Strings.Register;
        var exp = _userAccess?.Expires?.ToLocalTime();
        _loginTip.SetToolTip(_login, UserSignedIn ? string.Format(System.Globalization.CultureInfo.CurrentUICulture, Strings.AccessSignedInUntil, exp) : Strings.AccessSignInTooltip);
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
            _health.Text = string.Format(Strings.LogAccessSignedIn, _userAccess.Email);
            await Task.WhenAll(CheckHealthAsync(), LoadServerVoicesAsync());
            return true;
        }
        catch (OperationCanceledException) { _health.Text = Strings.RegistrationCancelled; return false; }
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
        if (_loginCts != null) { _health.Text = Strings.FinishSignInThenStart; return false; }
        if (MessageBox.Show(this, Strings.RegisterConfirm, Strings.RegisterTitle,
                MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return false;
        return await LoginAsync();
    }

    async void OnEngineModeChanged()
    {
        var mode = (_engineMode.SelectedItem as ComboItem)?.Value as string ?? "local";
        if (mode == _settings.EngineMode) return;
        if (Panels.Any(p => p.IsRunning))
        {
            MessageBox.Show(this, Strings.StopAllBeforeEngineChange, Strings.Engine, MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            MessageBox.Show(this, Strings.SelectTabToRemove, Strings.Remove, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (panel.IsRunning)
        {
            MessageBox.Show(this, Strings.StopDirectionFirst, Strings.Remove, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (Panels.Count() <= 1) return;
        if (MessageBox.Show(this, string.Format(Strings.RemoveDirectionConfirm, panel.Settings.Name), Strings.Remove, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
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
            MessageBox.Show(this, Strings.EnterServerUrl, Strings.ServerAddress, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _serverUrl.Text = _settings.ServerUrl;
            return;
        }
        _settings.ServerUrl = url;
        RebuildApi();
        SaveSettings();
    }

    async Task CheckHealthAsync()
    {
        _health.Text = Strings.CheckingServer;
        try
        {
            var (ok, summary) = await Api.GetHealthAsync();
            _health.Text = (ok ? "✅ " : "⚠ ") + summary;
        }
        catch (Exception ex) { _health.Text = Strings.ServerConnectFailed + ex.Message; }
    }

    async Task LoadServerVoicesAsync()
    {
        try
        {
            _serverVoices = await Api.GetVoicesAsync();
            if (!LocalMode) foreach (var p in Panels) p.ReloadVoices();
        }
        catch (Exception ex) { _health.Text = Strings.VoicesLoadFailed + ex.Message; }
    }

    void UpdateCableStatus()
    {
        var cable = AudioDeviceCatalog.FindVirtualCableInput();
        _cable.Text = cable != null ? string.Format(Strings.VirtualCableFound, cable.Name) : Strings.NoVirtualCable;
    }

    void BeginInvokeSafe(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
    }

    /// <summary>🌐 on the status bar: Windows setting / English / 한국어. Applies after a restart.</summary>
    ToolStripDropDownButton BuildLanguageMenu()
    {
        var current = UiCulture.Languages.FirstOrDefault(l => l.Code == _settings.UiLanguage).Name ?? Strings.UiLanguageSystem;
        var menu = new ToolStripDropDownButton("🌐 " + current) { ToolTipText = Strings.UiLanguageTitle };
        void Add(string code, string name)
        {
            var item = new ToolStripMenuItem(name) { Checked = _settings.UiLanguage == code };
            item.Click += (_, _) =>
            {
                if (_settings.UiLanguage == code) return;
                _settings.UiLanguage = code;
                SaveSettings();
                foreach (ToolStripMenuItem i in menu.DropDownItems) i.Checked = i == item;
                if (Panels.Any(p => p.IsRunning))
                    MessageBox.Show(this, Strings.UiLanguageNextStart, Strings.UiLanguageTitle);
                else if (MessageBox.Show(this, Strings.UiLanguageRestart, Strings.UiLanguageTitle, MessageBoxButtons.YesNo) == DialogResult.Yes)
                    Application.Restart();
            };
            menu.DropDownItems.Add(item);
        }
        Add("", Strings.UiLanguageSystem);
        foreach (var (code, name) in UiCulture.Languages) Add(code, name);
        return menu;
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
