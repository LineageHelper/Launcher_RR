using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Launcher;

class MainForm : Form
{
    static readonly Color Bg = Color.FromArgb(30, 30, 40), CardBg = Color.FromArgb(38, 40, 52),
        Accent = Color.FromArgb(249, 128, 0), Blue = Color.FromArgb(40, 130, 230), Dim = Color.FromArgb(160, 162, 175);
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    readonly FlowLayoutPanel cards = new() { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20) };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 28, ForeColor = Dim, TextAlign = ContentAlignment.MiddleCenter };
    readonly ProgressBar bar = new() { Dock = DockStyle.Bottom, Height = 8, Visible = false };
    readonly Button check;
    readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "Лаунчер", Visible = true };
    bool busy, hidden;

    public MainForm(bool autostart)
    {
        Text = "Лаунчер";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(800, 560);
        BackColor = Bg;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterScreen;

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 62, Padding = new Padding(20, 10, 0, 0) };
        check = MakeButton("Проверить обновления", Accent, 240);
        check.Click += async (_, _) => await Refresh(false);
        var auto = new CheckBox { Text = "Запускать вместе с Windows", AutoSize = true, Margin = new Padding(20, 10, 0, 0) };
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) auto.Checked = k?.GetValue("MyLauncher") != null;
        auto.CheckedChanged += (_, _) =>
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (auto.Checked) k.SetValue("MyLauncher", $"\"{Environment.ProcessPath}\" --autostart");
            else k.DeleteValue("MyLauncher", false);
        };
        bottom.Controls.AddRange(new Control[] { check, auto });
        Controls.AddRange(new Control[] { cards, status, bar, bottom });

        tray.DoubleClick += (_, _) => Open();
        tray.BalloonTipClicked += (_, _) => Open();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть", null, (_, _) => Open());
        menu.Items.Add("Выход", null, (_, _) => Close());
        tray.ContextMenuStrip = menu;
        FormClosed += (_, _) => tray.Dispose();

        hidden = autostart;
        if (hidden) { WindowState = FormWindowState.Minimized; ShowInTaskbar = false; }
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        bool auto = hidden;
        if (auto) Hide();
        await Refresh(auto);
    }

    void Open()
    {
        hidden = false;
        Show();
        ShowInTaskbar = true;
        WindowState = FormWindowState.Normal;
        Activate();
    }

    static Button MakeButton(string text, Color color, int width)
    {
        var b = new Button { Text = text, Width = width, Height = 38, BackColor = color, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    IProgress<int> Progress(string what) => new Progress<int>(p =>
    {
        bar.Value = Math.Clamp(p, 0, 100);
        status.Text = $"{what}: {p}%";
    });

    async Task Refresh(bool fromAutostart)
    {
        if (busy) return;
        busy = true;
        check.Enabled = false;
        try
        {
            if (Updater.Repo == "none") { status.Text = "Соберите лаунчер через GitHub Actions: не задан репозиторий"; return; }
            status.Text = "Проверка обновлений…";

            // сначала сам лаунчер
            try
            {
                var self = await Updater.SelfUpdate();
                if (self != null)
                {
                    bar.Visible = true;
                    await Updater.ApplySelf(self, Progress("Обновление лаунчера " + self.Tag));
                    Program.Lock!.ReleaseMutex();
                    Process.Start(Environment.ProcessPath!, fromAutostart && hidden ? "--updated --autostart" : "--updated");
                    Close();
                    return;
                }
            }
            catch (Exception ex) { status.Text = "Лаунчер не обновлён: " + ex.Message; bar.Visible = false; }

            var apps = await Updater.Catalog();
            var updates = new List<string>();
            var errors = 0;
            cards.Controls.Clear();
            foreach (var app in apps)
            {
                Release? rel = null;
                string? error = null;
                try { rel = await Updater.Latest(app.Repo, app.Asset); }
                catch (Exception ex) { error = ex.Message; errors++; }
                if (rel != null && Updater.Installed(app) is { } v && v != rel.Tag) updates.Add(app.Name);
                cards.Controls.Add(Card(app, rel, error));
            }
            status.Text = errors > 0 ? $"Не удалось проверить программ: {errors}"
                : updates.Count > 0 ? "Есть обновления: " + string.Join(", ", updates) : "Всё актуально";
            if (fromAutostart && updates.Count > 0)
                tray.ShowBalloonTip(8000, "Есть обновления", string.Join(", ", updates), ToolTipIcon.Info);
        }
        catch (Exception ex) { status.Text = "Ошибка: " + ex.Message; }
        finally { busy = false; check.Enabled = true; }
    }

    Panel Card(AppInfo app, Release? rel, string? error)
    {
        var installed = Updater.Installed(app);
        bool update = installed != null && rel != null && installed != rel.Tag;
        var p = new Panel { Size = new Size(365, 160), BackColor = CardBg, Margin = new Padding(0, 0, 12, 12) };
        p.Paint += (_, e) => ControlPaint.DrawBorder(e.Graphics, p.ClientRectangle, update ? Blue : Dim, ButtonBorderStyle.Solid);
        var name = new Label { Text = app.Name, Font = new Font(Font.FontFamily, 12, FontStyle.Bold), Location = new Point(16, 12), Size = new Size(335, 26) };
        var desc = new Label { Text = app.Description, ForeColor = Dim, Location = new Point(16, 40), Size = new Size(335, 40) };
        var info = new Label
        {
            Text = error ?? (installed == null ? "Доступна " + rel!.Tag : update ? $"{installed} → {rel!.Tag}" : "Версия " + installed),
            ForeColor = error != null ? Color.Salmon : Dim, Location = new Point(16, 82), Size = new Size(335, 22), AutoEllipsis = true
        };
        p.Controls.AddRange(new Control[] { name, desc, info });

        if (installed != null)
        {
            var run = MakeButton("Запустить", Blue, 150);
            run.Location = new Point(16, 110);
            run.Click += (_, _) =>
            {
                var exe = Path.Combine(Updater.Dir(app), app.Exe);
                try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }); }
                catch (Exception ex) { status.Text = "Не запустилось: " + ex.Message; }
            };
            p.Controls.Add(run);
        }
        if (rel != null && (installed == null || update))
        {
            var get = MakeButton(update ? "Обновить" : "Скачать", Accent, 150);
            get.Location = new Point(installed == null ? 16 : 180, 110);
            get.Click += async (_, _) =>
            {
                if (busy) return;
                busy = true;
                check.Enabled = get.Enabled = false;
                bar.Value = 0;
                bar.Visible = true;
                bool ok = false;
                try { await Updater.Install(app, rel, Progress(app.Name)); ok = true; }
                catch (IOException) { status.Text = $"Закройте {app.Name} и повторите"; get.Enabled = true; }
                catch (Exception ex) { status.Text = "Ошибка: " + ex.Message; get.Enabled = true; }
                finally { busy = false; check.Enabled = true; bar.Visible = false; }
                if (ok) await Refresh(false);
            };
            p.Controls.Add(get);
        }
        return p;
    }
}
