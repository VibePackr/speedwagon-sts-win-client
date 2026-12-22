using SpeedwagonSts.Client.Core;

namespace SpeedwagonSts.Client.UI;

/// <summary>
/// Cloudflare Access service token for the server. The saved secret is never shown again: leaving the secret box
/// empty keeps it. Stored in Windows Credential Manager (see <see cref="CloudflareAccess"/>).
/// </summary>
sealed class ServerAuthForm : Form
{
    readonly TextBox _id = new() { Width = 380 };
    readonly TextBox _secret = new() { Width = 380, UseSystemPasswordChar = true };
    readonly Label _state = new() { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(3, 6, 3, 6) };

    public ServerAuthForm(string serverUrl)
    {
        Text = "서비스 토큰 (Cloudflare Access, 자동화용)";
        Icon = Program.AppIcon;
        Font = new Font("Malgun Gothic", 9f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        bool saved = CloudflareAccess.HasSaved;
        _id.Text = CloudflareAccess.SavedClientId ?? "";
        _secret.PlaceholderText = saved ? "저장됨 — 바꿀 때만 입력" : "";

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Padding = new Padding(12) };
        void Row(string label, Control c)
        {
            int r = grid.RowCount++;
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 7, 8, 3) }, 0, r);
            grid.Controls.Add(c, 1, r);
        }
        void Full(Control c)
        {
            int r = grid.RowCount++;
            grid.Controls.Add(c, 0, r);
            grid.SetColumnSpan(c, 2);
        }
        Full(new Label
        {
            Text = $"자동화·무인 실행용입니다. 사람이 쓸 때는 \"🔑 등록\"(브라우저 로그인)을 쓰세요. 등록되어 있으면 그쪽이 우선합니다.\n" +
                   $"서버({CloudflareAccess.Host})의 관리자에게 받은 서비스 토큰을 입력하세요.\n" +
                   "토큰은 이 PC의 Windows 자격 증명 관리자에 저장되며, 설정 파일·진단 기록에는 남지 않습니다.\n" +
                   $"인증 헤더는 {CloudflareAccess.Host}에만 보냅니다. 입력이 없으면 환경 변수 CF_ACCESS_CLIENT_ID / CF_ACCESS_CLIENT_SECRET을 씁니다.",
            AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(3, 0, 3, 8),
        });
        Row("Client ID", _id);
        Row("Client Secret", _secret);
        var current = CloudflareAccess.LoadServiceToken();
        _state.Text = current == null ? "현재: 토큰 없음" : $"현재: {current.Source} (Client ID {Mask(current.ClientId)})";
        if (Uri.TryCreate(serverUrl, UriKind.Absolute, out var u) && !CloudflareAccess.AppliesTo(new Uri(u, "ws")) && !CloudflareAccess.AppliesTo(u))
            _state.Text += $"\n⚠ 현재 서버 주소({u.Host})에는 인증 헤더를 보내지 않습니다.";
        Full(_state);

        var ok = new Button { Text = "저장", AutoSize = true };
        var clear = new Button { Text = "저장된 토큰 삭제", AutoSize = true, Enabled = saved };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) =>
        {
            var id = _id.Text.Trim();
            var secret = _secret.Text.Trim();
            if (id.Length == 0) { MessageBox.Show(this, "Client ID를 입력하세요.", Text); return; }
            if (secret.Length == 0)
            {
                if (!saved || CloudflareAccess.SavedClientId != id)
                {
                    MessageBox.Show(this, "Client Secret을 입력하세요.", Text);
                    return;
                }
                DialogResult = DialogResult.OK; // unchanged
                return;
            }
            try { CloudflareAccess.Save(id, secret); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            _secret.Clear();
            DialogResult = DialogResult.OK;
        };
        clear.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "저장된 서비스 토큰을 삭제할까요?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            CloudflareAccess.Delete();
            DialogResult = DialogResult.OK;
        };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        buttons.Controls.AddRange(new Control[] { cancel, ok, clear });
        Full(buttons);
        Controls.Add(grid);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    /// <summary>"abcd…wxyz": enough to tell tokens apart, the ID is not secret but needn't be shown whole.</summary>
    static string Mask(string id) => id.Length <= 10 ? id : $"{id[..6]}…{id[^4..]}";
}
