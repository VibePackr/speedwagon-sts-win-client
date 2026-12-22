using SpeedwagonSts.Client.Resources;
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
        Text = Strings.ServiceTokenTitle;
        Icon = Program.AppIcon;
        Font = new Font(UiCulture.FontFamily, 9f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        bool saved = CloudflareAccess.HasSaved;
        _id.Text = CloudflareAccess.SavedClientId ?? "";
        _secret.PlaceholderText = saved ? Strings.SavedEnterToChange : "";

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
            Text = Strings.ServiceTokenHelp1 +
                   string.Format(Strings.ServiceTokenHelp2, CloudflareAccess.Host) +
                   Strings.ServiceTokenHelp3 +
                   string.Format(Strings.ServiceTokenHelp4, CloudflareAccess.Host),
            AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(3, 0, 3, 8),
        });
        Row("Client ID", _id);
        Row("Client Secret", _secret);
        var current = CloudflareAccess.LoadServiceToken();
        _state.Text = current == null ? Strings.CurrentNoToken : string.Format(Strings.CurrentToken, current.Source, Mask(current.ClientId));
        if (Uri.TryCreate(serverUrl, UriKind.Absolute, out var u) && !CloudflareAccess.AppliesTo(new Uri(u, "ws")) && !CloudflareAccess.AppliesTo(u))
            _state.Text += string.Format(Strings.WarnServerNotAccessHost, u.Host);
        Full(_state);

        var ok = new Button { Text = Strings.Save, AutoSize = true };
        var clear = new Button { Text = Strings.DeleteSavedToken, AutoSize = true, Enabled = saved };
        var cancel = new Button { Text = Strings.Cancel, AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) =>
        {
            var id = _id.Text.Trim();
            var secret = _secret.Text.Trim();
            if (id.Length == 0) { MessageBox.Show(this, Strings.EnterClientId, Text); return; }
            if (secret.Length == 0)
            {
                if (!saved || CloudflareAccess.SavedClientId != id)
                {
                    MessageBox.Show(this, Strings.EnterClientSecret, Text);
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
            if (MessageBox.Show(this, Strings.DeleteTokenConfirm, Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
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
