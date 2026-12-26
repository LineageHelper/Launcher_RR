using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Launcher;

class MainForm : Form
{
    record Item(AppInfo App, Release? Rel, string? Installed, string? Error)
    {
        public bool Update => Installed != null && Rel != null && Installed != Rel.Tag;
    }

    const int W = 800, H = 640, Top0 = 72, Bottom0 = 570;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly Color Bg = C("1F1F29"), CardBg = C("292A37"), Line = C("45475A"), Dim = C("A6A8B8"),
        Blue = C("2D8CFF"), Orange = C("F96B00"), Orange2 = C("F99D00");

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, int w, int l);

    static readonly Icon AppIcon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
    readonly List<(RectangleF R, Action A)> hits = new();
    readonly NotifyIcon tray = new() { Icon = AppIcon, Text = "Launcher RR", Visible = true };
    readonly float s;
    List<Item> items = new();
    PointF mouse;
    Func<string> status = () => "";
    string? overlay;
    int percent, scroll;
    bool busy, hidden;

    public MainForm(bool autostart)
    {
        Text = "Launcher RR";
        Icon = AppIcon;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Bg;
        s = DeviceDpi / 96f;
        ClientSize = new Size((int)(W * s), (int)(H * s));
        StartPosition = FormStartPosition.CenterScreen;

        tray.DoubleClick += (_, _) => Open();
        tray.BalloonTipClicked += (_, _) => Open();
        BuildTrayMenu();
        FormClosed += (_, _) => tray.Dispose();

        hidden = autostart;
        if (hidden) { WindowState = FormWindowState.Minimized; ShowInTaskbar = false; }
    }

    void BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(L.T("open"), null, (_, _) => Open());
        menu.Items.Add(L.T("exit"), null, (_, _) => Close());
        tray.ContextMenuStrip = menu;
    }

    void ShowLanguages()
    {
        var m = new ContextMenuStrip();
        for (int n = 0; n < L.Names.Length; n++)
        {
            int index = n;
            m.Items.Add(new ToolStripMenuItem(L.Names[n], null, (_, _) => { L.Set(index); BuildTrayMenu(); Invalidate(); })
                { Checked = L.Index == n });
        }
        m.Show(this, new Point((int)(640 * s), (int)(56 * s)));
    }

    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.Style |= 0x20000; return p; } // сворачивание из панели задач
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        bool auto = hidden;
        if (auto) Hide();
        await Check(auto);
    }

    void Open()
    {
        hidden = false;
        Show();
        ShowInTaskbar = true;
        WindowState = FormWindowState.Normal;
        Activate();
    }

    // ---------- логика ----------
    IProgress<int> Report() => new Progress<int>(p => { percent = Math.Clamp(p, 0, 100); Invalidate(); });

    async Task Check(bool fromAutostart)
    {
        if (busy) return;
        busy = true;
        status = () => L.T("checking");
        Invalidate();
        try
        {
            if (Updater.Repo == "none") { status = () => L.T("noRepo"); return; }
            try
            {
                var self = await Updater.SelfUpdate();
                if (self != null)
                {
                    overlay = L.T("selfUpdate") + " " + self.Tag;
                    percent = 0;
                    await Updater.ApplySelf(self, Report());
                    Program.Lock!.ReleaseMutex();
                    Process.Start(Environment.ProcessPath!, hidden ? "--updated --autostart" : "--updated");
                    Close();
                    return;
                }
            }
            catch { overlay = null; } // релиза лаунчера ещё нет или нет сети

            var list = new List<Item>();
            foreach (var app in await Updater.Catalog())
            {
                Release? rel = null;
                string? error = null;
                try { rel = await Updater.Latest(app.Repo, app.Asset); }
                catch (Exception ex) { error = ex.Message; }
                list.Add(new Item(app, rel, Updater.Installed(app), error));
            }
            items = list;
            var updates = string.Join(", ", list.Where(i => i.Update).Select(i => i.App.Name));
            var errors = list.Count(i => i.Error != null);
            status = () => updates != "" ? $"{L.T("updates")}: {updates}"
                : errors > 0 ? $"{L.T("failed")}: {errors}" : L.T("upToDate");
            if (fromAutostart && updates != "")
                tray.ShowBalloonTip(8000, L.T("updates"), updates, ToolTipIcon.Info);
        }
        catch (Exception ex) { status = () => $"{L.T("error")}: {ex.Message}"; }
        finally { busy = false; Invalidate(); }
    }

    async Task Install(Item i)
    {
        if (busy || i.Rel == null) { if (i.Error != null) status = () => $"{i.App.Name}: {L.T("noRelease")}"; Invalidate(); return; }
        busy = true;
        overlay = i.App.Name;
        percent = 0;
        Invalidate();
        Func<string>? fail = null;
        try { await Updater.Install(i.App, i.Rel, Report()); }
        catch (IOException) { fail = () => $"{i.App.Name}: {L.T("close")}"; }
        catch (Exception ex) { fail = () => $"{L.T("error")}: {ex.Message}"; }
        busy = false;
        overlay = null;
        await Check(false);
        if (fail != null) status = fail;
        Invalidate();
    }

    void Launch(Item i)
    {
        var exe = Path.Combine(Updater.Dir(i.App), i.App.Exe);
        try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }); }
        catch (Exception ex) { status = () => $"{L.T("noStart")}: {ex.Message}"; Invalidate(); }
    }

    void ShowMenu()
    {
        var m = new ContextMenuStrip();
        m.Items.Add(L.T("check"), null, async (_, _) => await Check(false));
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        var auto = new ToolStripMenuItem(L.T("autostart")) { Checked = key?.GetValue("MyLauncher") != null };
        auto.Click += (_, _) =>
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (auto.Checked) k.DeleteValue("MyLauncher", false);
            else k.SetValue("MyLauncher", $"\"{Environment.ProcessPath}\" --autostart");
        };
        m.Items.Add(auto);
        m.Items.Add(L.T("folder"), null, (_, _) =>
            Process.Start("explorer.exe", $"\"{Directory.CreateDirectory(Path.Combine(Updater.Root, "apps")).FullName}\""));
        m.Show(this, new Point((int)(80 * s), (int)(60 * s)));
    }

    // ---------- мышь ----------
    protected override void OnMouseMove(MouseEventArgs e)
    {
        mouse = new PointF(e.X / s, e.Y / s);
        Cursor = hits.Any(h => h.R.Contains(mouse)) ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var p = new PointF(e.X / s, e.Y / s);
        var hit = hits.LastOrDefault(h => h.R.Contains(p));
        if (hit.A != null) hit.A();
        else if (p.Y < Top0) { ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        var max = Math.Max(0, (items.Count + 1) / 2 * 126 + 40 - (Bottom0 - Top0));
        scroll = Math.Clamp(scroll - e.Delta / 2, 0, max);
        Invalidate();
    }

    // ---------- рисование ----------
    static Color C(string hex) => ColorTranslator.FromHtml("#" + hex);

    static GraphicsPath Round(RectangleF r, float d)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static void Box(Graphics g, RectangleF r, Brush? fill, Color? border, float d = 20)
    {
        using var path = Round(r, d);
        if (fill != null) g.FillPath(fill, path);
        if (border is { } c) { using var pen = new Pen(c, 1.3f); g.DrawPath(pen, path); }
    }

    static void Str(Graphics g, string text, float size, Color color, RectangleF r, bool bold = false, bool center = false)
    {
        using var font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var f = new StringFormat { Trimming = StringTrimming.EllipsisCharacter };
        if (center) f.Alignment = f.LineAlignment = StringAlignment.Center;
        g.DrawString(text, font, brush, r, f);
    }

    static void Logo(Graphics g, float x, float y, float size, Color color, string text)
    {
        var pts = Enumerable.Range(0, 6).Select(n => new PointF(
            x + size / 2 + size / 2 * MathF.Cos(MathF.PI / 3 * n - MathF.PI / 2),
            y + size / 2 + size / 2 * MathF.Sin(MathF.PI / 3 * n - MathF.PI / 2))).ToArray();
        using var pen = new Pen(color, 3) { LineJoin = LineJoin.Round };
        g.DrawPolygon(pen, pts);
        Str(g, text, size * .34f, color, new RectangleF(x, y, size, size), true, true);
    }

    bool Over(RectangleF r) => r.Contains(mouse);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.ScaleTransform(s, s);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        hits.Clear();
        using var line = new Pen(Line);
        using var white = new Pen(Color.White, 2);
        using var cardBrush = new SolidBrush(CardBg);

        // шапка
        Logo(g, 20, 16, 40, Orange, "RR");
        for (int y = 30; y <= 42; y += 6) g.DrawLine(white, 80, y, 98, y);
        Str(g, L.T("menu"), 13, Color.White, new RectangleF(108, 27, 60, 20));
        hits.Add((new RectangleF(72, 20, 100, 32), ShowMenu));
        Str(g, "LAUNCHER RR", 22, Color.White, new RectangleF(0, 0, W, Top0), false, true);
        var lang = new RectangleF(640, 22, 52, 28);
        Box(g, lang, Over(lang) ? cardBrush : null, Line, 10);
        Str(g, new[] { "RU", "UA", "EN" }[L.Index] + " ▾", 13, Color.White, lang, false, true);
        hits.Add((lang, ShowLanguages));
        g.DrawLine(white, 718, 36, 732, 36);
        hits.Add((new RectangleF(708, 20, 34, 32), () => WindowState = FormWindowState.Minimized));
        g.DrawLine(white, 759, 30, 771, 42);
        g.DrawLine(white, 771, 30, 759, 42);
        hits.Add((new RectangleF(748, 20, 34, 32), Close));
        g.DrawLine(line, 0, Top0, W, Top0);
        g.DrawLine(line, 0, Bottom0, W, Bottom0);

        if (overlay != null) DrawOverlay(g); else DrawCards(g, cardBrush);

        // низ
        var gh = new RectangleF(136, 585, 260, 40);
        Box(g, gh, Over(gh) ? cardBrush : null, Blue, 14);
        Str(g, L.T("github").ToUpper(), 13, Color.White, gh, false, true);
        hits.Add((gh, () => Process.Start(new ProcessStartInfo("https://github.com/" + Updater.Repo) { UseShellExecute = true })));
        var check = new RectangleF(404, 585, 260, 40);
        using (var grad = new LinearGradientBrush(check, Orange, Orange2, 0f)) Box(g, check, grad, Over(check) ? Color.White : null, 14);
        Str(g, L.T("check").ToUpper(), 13, Color.White, check, false, true);
        hits.Add((check, async () => await Check(false)));
    }

    void DrawCards(Graphics g, Brush cardBrush)
    {
        g.SetClip(new RectangleF(0, Top0 + 1, W, Bottom0 - Top0 - 2));
        var colors = new[] { Orange, C("2FD27A"), Blue, C("B678FF") };
        for (int n = 0; n < items.Count; n++)
        {
            var i = items[n];
            var r = new RectangleF(n % 2 == 0 ? 40 : 415, Top0 + 40 + n / 2 * 126 - scroll, 345, 100);
            bool visible = r.Bottom > Top0 && r.Y < Bottom0;
            Box(g, r, Over(r) ? cardBrush : null, Over(r) || i.Update ? Blue : Line);
            var initials = string.Concat(i.App.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => w[0]));
            Logo(g, r.X + 20, r.Y + 28, 44, colors[n % colors.Length], initials.ToUpper());
            Str(g, i.App.Name, 15, Color.White, new RectangleF(r.X + 82, r.Y + 14, 205, 22), true);
            Str(g, (L.Index == 1 ? i.App.DescriptionUk : L.Index == 2 ? i.App.DescriptionEn : null) ?? i.App.Description, 12, Dim, new RectangleF(r.X + 82, r.Y + 37, 205, 34));
            var info = i.Error != null ? L.T("noRelease") : i.Update ? $"{i.Installed} → {i.Rel!.Tag}" : i.Installed ?? i.Rel!.Tag;
            Str(g, info, 11, i.Error != null ? C("FF8A80") : i.Update ? Blue : Dim, new RectangleF(r.X + 82, r.Y + 75, 205, 18));

            bool download = i.Installed == null || i.Update;
            var b = new RectangleF(r.Right - 48, r.Y + 34, 32, 32);
            using (var bb = new SolidBrush(Over(b) ? (download ? Orange : Blue) : C("5A5C6B"))) g.FillEllipse(bb, b);
            using var pen = new Pen(Color.White, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float cx = b.X + 16, cy = b.Y + 16;
            if (download)
            {
                g.DrawLine(pen, cx, cy - 8, cx, cy + 3);
                g.DrawLines(pen, new[] { new PointF(cx - 5, cy - 2), new PointF(cx, cy + 3), new PointF(cx + 5, cy - 2) });
                g.DrawLine(pen, cx - 6, cy + 8, cx + 6, cy + 8);
            }
            else
            {
                g.DrawLine(pen, cx - 7, cy, cx + 7, cy);
                g.DrawLines(pen, new[] { new PointF(cx + 1, cy - 6), new PointF(cx + 7, cy), new PointF(cx + 1, cy + 6) });
            }
            if (!visible) continue;
            // клик по карточке запускает, по круглой кнопке скачивает или обновляет
            hits.Add((r, async () => { if (i.Installed != null) Launch(i); else await Install(i); }));
            hits.Add((b, async () => { if (download) await Install(i); else Launch(i); }));
        }
        g.ResetClip();
        Str(g, status(), 12, Dim, new RectangleF(20, Bottom0 - 26, W - 40, 22), false, true);
    }

    void DrawOverlay(Graphics g)
    {
        g.FillEllipse(Brushes.White, 360, 150, 80, 80);
        using var pen = new Pen(Bg, 7) { EndCap = LineCap.ArrowAnchor };
        g.DrawArc(pen, 378, 168, 44, 44, 190, 140);
        g.DrawArc(pen, 378, 168, 44, 44, 10, 140);
        Str(g, L.T("loading"), 22, Color.White, new RectangleF(0, 252, W, 34), true, true);
        Str(g, overlay + "\n" + L.T("wait"), 13, Dim, new RectangleF(0, 292, W, 48), false, true);
        var bar = new RectangleF(250, 362, 300, 22);
        using var back = new SolidBrush(C("34354A"));
        Box(g, bar, back, null, 8);
        if (percent > 0)
        {
            using var grad = new LinearGradientBrush(bar, Orange, Orange2, 0f);
            Box(g, new RectangleF(bar.X, bar.Y, Math.Max(8, 3f * percent), 22), grad, null, 8);
        }
        Str(g, percent + "%", 12, Color.White, bar, true, true);
    }
}
