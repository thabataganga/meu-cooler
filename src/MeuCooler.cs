// Meu Cooler: ventoinhas, temperaturas e turbo do Acer Predator PH315-52.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class Firmware
{
    static ManagementObject obj;

    static ManagementObject Obj
    {
        get
        {
            if (obj == null)
                using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM AcerGamingFunction"))
                    foreach (ManagementObject o in s.Get()) { obj = o; break; }
            if (obj == null) throw new InvalidOperationException("Interface AcerGamingFunction não encontrada.");
            return obj;
        }
    }

    static ulong Call(string method, object input)
    {
        lock (typeof(Firmware))
        {
            var p = Obj.GetMethodParameters(method);
            p["gmInput"] = input;
            using (var r = Obj.InvokeMethod(method, p, null))
                return Convert.ToUInt64(r["gmOutput"]);
        }
    }

    // Estado atual: 0 = auto, 1 = máximo, 2 = manual, 3 = turbo
    public static int CurrentMode()
    {
        int cpu = (int)((Call("GetGamingFanBehavior", (uint)9) >> 8) & 3);
        // Turbo só vale se o overclock e as ventoinhas no máximo continuarem ativos.
        if (cpu == 2 && ((Call("GetGamingMiscSetting", (uint)5) >> 8) & 0xFF) == 2) return 3;
        return cpu == 2 ? 1 : cpu == 3 ? 2 : 0;
    }

    static void Set(string method, ulong input)
    {
        ulong r = Call(method, input);
        if ((r & 0xFF) != 0) throw new InvalidOperationException(method + " recusado (0x" + r.ToString("X") + ")");
    }

    // Sensores: 1 = temp. CPU, 2 = RPM CPU, 6 = RPM GPU, 10 = temp. GPU
    public static int Sensor(int id)
    {
        ulong r = Call("GetGamingSysInfo", (uint)(1 | (id << 8)));
        if ((r & 0xFF) != 0) throw new InvalidOperationException("sensor " + id);
        return (int)((r >> 8) & 0xFFFF);
    }

    // Modo: 1 = auto, 2 = máximo, 3 = manual
    public static void FanMode(int mode)
    {
        Set("SetGamingFanBehavior", 9UL | ((ulong)mode << 16) | ((ulong)mode << 22));
    }

    public static void FanPercent(int cpu, int gpu)
    {
        Set("SetGamingFanSpeed", 1UL | ((ulong)cpu << 8));
        Set("SetGamingFanSpeed", 4UL | ((ulong)gpu << 8));
    }

    // Overclock do modo turbo e luz do botão. Devolve o que o firmware recusou.
    public static string Overclock(bool on)
    {
        var notes = new StringBuilder();
        ulong level = on ? 2UL : 0UL;
        foreach (ulong index in new ulong[] { 5, 7 })
        {
            try { Set("SetGamingMiscSetting", index | (level << 8)); }
            catch (Exception e) { if (index == 5) notes.Append(e.Message + "; "); }
        }
        try { Set("SetGamingLED", on ? 0x10001UL : 0x1UL); }
        catch (Exception e) { notes.Append(e.Message + "; "); }
        return notes.ToString();
    }
}

class Window : Form
{
    const int MinPercent = 30, HotTemp = 90, Auto = 0, Max = 1, Manual = 2, Turbo = 3;

    static readonly Color Back = Color.FromArgb(10, 13, 16), Card = Color.FromArgb(19, 25, 30),
        Line = Color.FromArgb(40, 52, 60), Ink = Color.FromArgb(232, 240, 242), Dim = Color.FromArgb(120, 138, 148),
        Cool = Color.FromArgb(0, 196, 204), Warm = Color.FromArgb(251, 191, 36), Hot = Color.FromArgb(248, 80, 90);
    const int Width0 = 720, Height0 = 440, FullRpm = 6150;
    static readonly string[] ModeNames = { "Auto", "Máximo", "Manual", "Turbo" };
    static readonly string[] Pages = { "Início", "Ventoinhas", "Turbo", "Monitoramento" };

    float offsetX, offsetY;
    readonly System.Windows.Forms.Timer spin = new System.Windows.Forms.Timer();
    readonly List<int[]> history = new List<int[]>();
    int page = 1;
    float cpuAngle, gpuAngle;

    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    ManagementEventWatcher watcher;
    bool exiting, learning, startHidden, startup;
    int showKey = -1, lastTurboTick, mode = Auto, drag = -1;
    int cpuTemp, gpuTemp, cpuRpm, gpuRpm;
    readonly int[] percent = { 60, 60 };
    string status = "";
    float scale = 1;

    static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MeuCooler.txt");

    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    HookProc hookProc;
    IntPtr hook;

    static Rectangle PageRect(int i) { return new Rectangle(0, 80 + i * 46, 160, 40); }
    static Rectangle ModeRect(int i) { return new Rectangle(246 + i * 104, 52, 96, 76); }
    static Rectangle SliderRect(int i) { return new Rectangle(226 + i * 264, 376, 180, 28); }
    static Rectangle TurboRect(int i) { return new Rectangle(232 + i * 232, 140, 200, 130); }
    static readonly Rectangle KeyRect = new Rectangle(12, 340, 136, 36), StartRect = new Rectangle(12, 386, 136, 36);

    void Setup()
    {
        Text = "Meu Cooler";
        float dpi;
        using (var g = CreateGraphicsSafe()) dpi = g.DpiX / 96f;
        var screen = Screen.PrimaryScreen.WorkingArea;
        float start = Math.Min(1.4f * dpi, Math.Min(screen.Width * 0.9f / Width0, screen.Height * 0.85f / Height0));
        ClientSize = new Size((int)(Width0 * start), (int)(Height0 * start));
        MinimumSize = new Size(Width0, Height0);
        ResizeRedraw = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Back;
        DoubleBuffered = true;
    }

    static Graphics CreateGraphicsSafe() { return Graphics.FromHwnd(IntPtr.Zero); }

    public Window(bool hidden)
    {
        startHidden = hidden;
        Setup();
        startup = Schtasks("/query /tn MeuCooler") == 0;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir", null, delegate { Reveal(); });
        menu.Items.Add("Ligar/desligar turbo", null, delegate { SetMode(mode == Turbo ? Auto : Turbo); });
        menu.Items.Add("Sair", null, delegate { exiting = true; Close(); });
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        tray.Icon = Icon; tray.Text = "Meu Cooler"; tray.ContextMenuStrip = menu; tray.Visible = true;
        tray.DoubleClick += delegate { Reveal(); };

        int saved;
        try { if (File.Exists(SettingsFile) && int.TryParse(File.ReadAllText(SettingsFile), out saved)) showKey = saved; }
        catch (IOException) { }

        hookProc = Hook;
        hook = SetWindowsHookEx(13, hookProc, GetModuleHandle(null), 0);

        try { mode = Firmware.CurrentMode(); }
        catch (Exception e) { status = e.Message; }
        timer.Interval = 2000;
        timer.Tick += delegate { ReadSensors(); };
        timer.Start();
        ReadSensors();
        spin.Interval = 33;
        spin.Tick += delegate
        {
            if (!Visible || WindowState == FormWindowState.Minimized || page != 1) return;
            cpuAngle = (cpuAngle + cpuRpm / 450f) % 360;
            gpuAngle = (gpuAngle + gpuRpm / 450f) % 360;
            Invalidate();
        };
        spin.Start();
        CreateHandle();
        WatchTurboButton();
    }

    // Só para gerar a imagem de prévia, sem tocar no firmware.
    Window() { Setup(); }
    public static void Preview(string file)
    {
        using (var w = new Window())
        using (var all = new Bitmap(Width0 * 2, Height0 * 2))
        using (var g = Graphics.FromImage(all))
        {
            w.cpuTemp = 65; w.gpuTemp = 54; w.cpuRpm = 6060; w.gpuRpm = 4020; w.mode = Manual; w.scale = 1;
            for (int i = 0; i < 60; i++)
                w.history.Add(new[] { 68 + (int)(8 * Math.Sin(i / 7.0)), 56 + (int)(5 * Math.Sin(i / 11.0)) });
            for (w.page = 0; w.page < 4; w.page++)
                using (var b = new Bitmap(Width0, Height0))
                {
                    using (var one = Graphics.FromImage(b)) w.Render(one);
                    g.DrawImage(b, new Rectangle((w.page % 2) * Width0, (w.page / 2) * Height0, Width0, Height0));
                }
            all.Save(file);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1;
        DwmSetWindowAttribute(Handle, 20, ref on, 4);
    }

    void Fit()
    {
        scale = Math.Max(0.1f, Math.Min(ClientSize.Width / (float)Width0, ClientSize.Height / (float)Height0));
        offsetX = (ClientSize.Width - Width0 * scale) / 2;
        offsetY = (ClientSize.Height - Height0 * scale) / 2;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Fit();
        Render(e.Graphics);
    }

    static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static void Box(Graphics g, Rectangle r, Color fill, Color border)
    {
        using (var p = Round(r, 10))
        using (var b = new SolidBrush(fill))
        using (var pen = new Pen(border)) { g.FillPath(b, p); g.DrawPath(pen, p); }
    }

    static void Write(Graphics g, string s, float size, Color color, Rectangle r, bool bold, StringAlignment align)
    {
        using (var f = new Font("Segoe UI", size < 20 ? size * 1.2f : size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(color))
        using (var sf = new StringFormat { Alignment = align, LineAlignment = StringAlignment.Center })
            g.DrawString(s, f, b, r, sf);
    }

    static void Dial(Graphics g, int cx, int cy, string name, int temp)
    {
        var arc = new Rectangle(cx - 90, cy - 90, 180, 180);
        Color c = temp >= 85 ? Hot : temp >= 70 ? Warm : Cool;
        using (var track = new Pen(Line, 9))
        using (var value = new Pen(c, 9))
        using (var ring = new Pen(Line, 1))
        {
            g.DrawArc(track, arc, 135, 270);
            g.DrawArc(value, arc, 135, Math.Max(1, Math.Min(100, temp)) * 2.7f);
            g.DrawEllipse(ring, Rectangle.Inflate(arc, -18, -18));
        }
        Write(g, temp + "°", 52, Ink, new Rectangle(cx - 90, cy - 40, 180, 66), true, StringAlignment.Center);
        Write(g, name, 15, Dim, new Rectangle(cx - 90, cy + 60, 180, 24), true, StringAlignment.Center);
    }

    // Hélice desenhada por código: pás curvas que giram, com o RPM no centro.
    static void Fan(Graphics g, int cx, int cy, float angle, int rpm, string name)
    {
        var state = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(angle);
        using (var blade = new SolidBrush(Color.FromArgb(150, Cool)))
            for (int i = 0; i < 13; i++)
            {
                using (var p = new GraphicsPath())
                {
                    p.AddBezier(48, -4, 58, -16, 70, -16, 82, -4);
                    p.AddArc(-82, -82, 164, 164, -3, 14);
                    p.AddBezier(80, 16, 68, 2, 58, 2, 47, 10);
                    p.CloseFigure();
                    g.FillPath(blade, p);
                }
                g.RotateTransform(360f / 13);
            }
        g.Restore(state);
        using (var outer = new Pen(Line, 3))
        using (var inner = new Pen(Cool, 2))
        using (var hub = new SolidBrush(Back))
        {
            g.DrawEllipse(outer, cx - 90, cy - 90, 180, 180);
            g.FillEllipse(hub, cx - 45, cy - 45, 90, 90);
            g.DrawEllipse(inner, cx - 45, cy - 45, 90, 90);
        }
        Write(g, rpm.ToString(), 26, Ink, new Rectangle(cx - 45, cy - 24, 90, 32), true, StringAlignment.Center);
        Write(g, "RPM", 11, Dim, new Rectangle(cx - 45, cy + 8, 90, 18), false, StringAlignment.Center);
        Write(g, name, 15, Ink, new Rectangle(cx - 90, cy + 96, 180, 24), true, StringAlignment.Center);
    }

    static void Icon3(Graphics g, int i, Rectangle r, Color c)
    {
        var state = g.Save();
        g.TranslateTransform(r.X + r.Width / 2, r.Y + 27);
        using (var b = new SolidBrush(c))
            for (int k = 0; k < 4; k++)
            {
                g.FillPie(b, -15, -15, 30, 30, 0, 48);
                g.RotateTransform(90);
            }
        g.Restore(state);
        if (i < 2)
            Write(g, i == 0 ? "A" : "M", 11, c, new Rectangle(r.X + r.Width / 2 + 13, r.Y + 30, 16, 14), true, StringAlignment.Center);
    }

    void Render(Graphics g)
    {
        g.Clear(Back);
        g.TranslateTransform(offsetX, offsetY);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        using (var side = new SolidBrush(Card)) g.FillRectangle(side, -offsetX / scale, -offsetY / scale, 160 + offsetX / scale, Height0 + 2 * offsetY / scale);
        using (var accent = new Pen(Cool, 2)) g.DrawLine(accent, 160, 0, 160, Height0);
        Write(g, "MEU COOLER", 17, Ink, new Rectangle(0, 20, 160, 30), true, StringAlignment.Center);
        for (int i = 0; i < Pages.Length; i++)
        {
            var r = PageRect(i);
            if (page == i)
            {
                using (var b = new SolidBrush(Cool))
                    g.FillPolygon(b, new[] { new Point(r.X, r.Y), new Point(r.Right - 4, r.Y),
                        new Point(r.Right + 10, r.Y + r.Height / 2), new Point(r.Right - 4, r.Bottom), new Point(r.X, r.Bottom) });
            }
            Write(g, Pages[i], 14, page == i ? Back : Ink, new Rectangle(18, r.Y, 140, r.Height), page == i, StringAlignment.Near);
        }
        Box(g, KeyRect, Back, learning ? Warm : Line);
        Write(g, learning ? "Aperte a tecla..." : showKey < 0 ? "Tecla de atalho" : "Trocar atalho", 12, Ink, KeyRect, false, StringAlignment.Center);
        Box(g, StartRect, Back, startup ? Cool : Line);
        Write(g, startup ? "✓ Abre no boot" : "Abrir no boot", 12, startup ? Cool : Ink, StartRect, false, StringAlignment.Center);

        Write(g, Pages[page], 18, Cool, new Rectangle(184, 14, 260, 30), true, StringAlignment.Near);
        Write(g, "CPU " + cpuTemp + "°   GPU " + gpuTemp + "°", 13, Dim, new Rectangle(460, 14, 236, 30), false, StringAlignment.Far);

        if (page == 0)
        {
            Dial(g, 310, 210, "CPU", cpuTemp);
            Dial(g, 570, 210, "GPU", gpuTemp);
            string now = mode == Turbo ? "Turbo ligado" : "Ventoinhas em " + ModeNames[mode];
            Write(g, now + "  ·  " + cpuRpm + " / " + gpuRpm + " RPM", 14, Dim, new Rectangle(160, 350, 560, 26), false, StringAlignment.Center);
        }
        else if (page == 1)
        {
            for (int i = 0; i < 4; i++)
            {
                var r = ModeRect(i);
                Color accent = i == Turbo ? Hot : Cool;
                Color c = mode == i ? accent : Dim;
                Box(g, r, mode == i ? Card : Back, mode == i ? accent : Line);
                Icon3(g, i, r, c);
                Write(g, ModeNames[i], 12, mode == i ? Ink : Dim, new Rectangle(r.X, r.Y + 46, r.Width, 20), false, StringAlignment.Center);
            }
            Fan(g, 316, 246, cpuAngle, cpuRpm, "CPU");
            Fan(g, 580, 246, gpuAngle, gpuRpm, "GPU");
            for (int i = 0; i < 2; i++)
            {
                var r = SliderRect(i);
                bool on = mode == Manual;
                // Fora do manual o firmware não informa a porcentagem: estima pela rotação.
                int shown = mode == Manual ? percent[i] : mode == Auto
                    ? Math.Min(100, (i == 0 ? cpuRpm : gpuRpm) * 100 / FullRpm) : 100;
                int x = r.X + Math.Max(0, shown - MinPercent) * r.Width / (100 - MinPercent), y = r.Y + r.Height / 2;
                using (var track = new Pen(Line, 4))
                using (var value = new Pen(on ? Cool : Dim, 4))
                using (var knob = new SolidBrush(on ? Ink : Dim))
                {
                    g.DrawLine(track, r.X, y, r.Right, y);
                    g.DrawLine(value, r.X, y, x, y);
                    g.FillEllipse(knob, x - 8, y - 8, 16, 16);
                }
                Write(g, (mode == Auto ? "≈ " : "") + shown + "%", 13, on ? Ink : Dim, new Rectangle(r.X, r.Bottom - 2, r.Width, 18), false, StringAlignment.Center);
            }
        }
        else if (page == 2)
        {
            for (int i = 0; i < 2; i++)
            {
                var r = TurboRect(i);
                bool on = (mode == Turbo) == (i == 1);
                Color accent = i == 1 ? Hot : Cool;
                Box(g, r, Card, on ? accent : Line);
                Write(g, i == 0 ? "Normal" : "Turbo", 26, on ? accent : Dim, r, true, StringAlignment.Center);
            }
            Write(g, "Turbo liga o overclock do firmware e põe as ventoinhas no máximo.", 13, Dim,
                new Rectangle(184, 300, 512, 26), false, StringAlignment.Center);
        }
        else
        {
            var area = new Rectangle(224, 80, 468, 290);
            using (var grid = new Pen(Line, 1))
                for (int t = 30; t <= 100; t += 10)
                {
                    int y = area.Bottom - (t - 30) * area.Height / 70;
                    g.DrawLine(grid, area.X, y, area.Right, y);
                    Write(g, t + "°", 11, Dim, new Rectangle(176, y - 9, 40, 18), false, StringAlignment.Far);
                }
            for (int s = 0; s < 2 && history.Count > 1; s++)
            {
                var pts = new PointF[history.Count];
                for (int i = 0; i < pts.Length; i++)
                    pts[i] = new PointF(area.X + (60 - pts.Length + i) * area.Width / 59f,
                        area.Bottom - (Math.Max(30, Math.Min(100, history[i][s])) - 30) * area.Height / 70f);
                using (var pen = new Pen(s == 0 ? Cool : Warm, 2)) g.DrawLines(pen, pts);
            }
            Write(g, "— CPU", 13, Cool, new Rectangle(330, 382, 100, 22), true, StringAlignment.Center);
            Write(g, "— GPU", 13, Warm, new Rectangle(470, 382, 100, 22), true, StringAlignment.Center);
        }
        Write(g, status, 11, Warm, new Rectangle(176, 418, 530, 20), false, StringAlignment.Center);
    }

    Point Logical(MouseEventArgs e) { return new Point((int)((e.X - offsetX) / scale), (int)((e.Y - offsetY) / scale)); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var p = Logical(e);
        for (int i = 0; i < Pages.Length; i++) if (PageRect(i).Contains(p)) page = i;
        if (page == 1)
        {
            for (int i = 0; i < 4; i++) if (ModeRect(i).Contains(p) && i != mode) SetMode(i);
            for (int i = 0; i < 2; i++)
                if (mode == Manual && Rectangle.Inflate(SliderRect(i), 10, 2).Contains(p)) { drag = i; Slide(p.X); }
        }
        else if (page == 2)
        {
            if (TurboRect(0).Contains(p) && mode == Turbo) SetMode(Auto);
            if (TurboRect(1).Contains(p) && mode != Turbo) SetMode(Turbo);
        }
        if (KeyRect.Contains(p)) learning = !learning;
        if (StartRect.Contains(p)) SetStartup(!startup);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = Logical(e);
        if (drag >= 0) Slide(p.X);
        bool hand = KeyRect.Contains(p) || StartRect.Contains(p);
        for (int i = 0; i < Pages.Length; i++) hand |= PageRect(i).Contains(p);
        for (int i = 0; i < 4; i++) hand |= page == 1 && ModeRect(i).Contains(p);
        for (int i = 0; i < 2; i++) hand |= page == 1 && mode == Manual && SliderRect(i).Contains(p);
        for (int i = 0; i < 2; i++) hand |= page == 2 && TurboRect(i).Contains(p);
        Cursor = hand ? Cursors.Hand : Cursors.Default;
    }

    // Envia ao firmware só ao soltar, para não disparar a cada pixel.
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (drag < 0) return;
        drag = -1;
        SetMode(Manual);
    }

    void Slide(int x)
    {
        var r = SliderRect(drag);
        percent[drag] = Math.Max(MinPercent, Math.Min(100, MinPercent + (x - r.X) * (100 - MinPercent) / r.Width));
        Invalidate();
    }

    void SetMode(int next)
    {
        try
        {
            string notes = "";
            if (mode == Turbo && next != Turbo) notes = Firmware.Overclock(false);
            if (next == Manual) { Firmware.FanMode(3); Firmware.FanPercent(percent[0], percent[1]); }
            else Firmware.FanMode(next == Auto ? 1 : 2);
            if (next == Turbo) notes = Firmware.Overclock(true);
            mode = next;
            status = notes;
        }
        catch (Exception e) { status = e.Message; }
        Invalidate();
    }

    void ReadSensors()
    {
        try
        {
            cpuTemp = Firmware.Sensor(1); gpuTemp = Firmware.Sensor(10);
            cpuRpm = Firmware.Sensor(2); gpuRpm = Firmware.Sensor(6);
            history.Add(new[] { cpuTemp, gpuTemp });
            if (history.Count > 60) history.RemoveAt(0);
            tray.Text = "CPU " + cpuTemp + " °C · GPU " + gpuTemp + " °C";
            // Outro programa (ex.: Quick Access) pode trocar o modo: mostra o que está valendo.
            int real = Firmware.CurrentMode();
            if (drag < 0 && real != mode)
            {
                if (mode == Turbo) Firmware.Overclock(false);
                mode = real;
                status = "O modo foi alterado por outro programa.";
            }
            if (mode == Manual && Math.Max(cpuTemp, gpuTemp) >= HotTemp)
            {
                SetMode(Max);
                status = "Passou de " + HotTemp + " °C: ventoinhas no máximo.";
            }
        }
        catch (Exception e)
        {
            status = "Erro ao ler sensores: " + e.Message;
            if (mode == Manual) SetMode(Auto);
        }
        Invalidate();
    }

    // Botão turbo: evento de firmware APGeEvent com função 7 e tecla 4.
    void WatchTurboButton()
    {
        try
        {
            watcher = new ManagementEventWatcher("root\\wmi", "SELECT * FROM APGeEvent");
            watcher.EventArrived += delegate(object s, EventArrivedEventArgs a)
            {
                byte[] data = null;
                foreach (PropertyData p in a.NewEvent.Properties)
                    if (p.Value is byte[]) data = (byte[])p.Value;
                if (data == null || data.Length < 2) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    Log("APGeEvent " + BitConverter.ToString(data));
                    if (data[0] == 7 && data[1] == 4 && Environment.TickCount - lastTurboTick > 500)
                    {
                        lastTurboTick = Environment.TickCount;
                        SetMode(mode == Turbo ? Auto : Turbo);
                    }
                });
            };
            watcher.Start();
        }
        catch (Exception e) { status = "Botão turbo indisponível: " + e.Message; }
    }

    static void Log(string line)
    {
        try { File.AppendAllText(Path.ChangeExtension(SettingsFile, ".log"), DateTime.Now.ToString("s") + " " + line + Environment.NewLine); }
        catch (IOException) { }
    }

    // Só compara com a tecla configurada; nenhuma outra tecla é guardada.
    IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0 && ((int)w == 0x100 || (int)w == 0x104))
        {
            int key = Marshal.ReadInt32(l) | (Marshal.ReadInt32(l, 4) << 8) | ((Marshal.ReadInt32(l, 8) & 1) << 24);
            if (learning)
            {
                learning = false;
                showKey = key;
                try { File.WriteAllText(SettingsFile, key.ToString()); }
                catch (IOException) { }
                Invalidate();
                return (IntPtr)1;
            }
            if (key == showKey) BeginInvoke((MethodInvoker)Reveal);
        }
        return CallNextHookEx(hook, code, w, l);
    }

    void Reveal()
    {
        startHidden = false;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void SetVisibleCore(bool value)
    {
        base.SetVisibleCore(value && !startHidden);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Program.ShowMessage) Reveal();
        base.WndProc(ref m);
    }

    static int Schtasks(string args)
    {
        var p = Process.Start(new ProcessStartInfo("schtasks.exe", args) { CreateNoWindow = true, UseShellExecute = false });
        p.WaitForExit();
        return p.ExitCode;
    }

    void SetStartup(bool on)
    {
        if (!on) { startup = Schtasks("/delete /tn MeuCooler /f") != 0; return; }
        // Pela API do Agendador, para a tarefa não parar na bateria nem expirar.
        try
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            dynamic task = service.NewTask(0);
            task.Principal.RunLevel = 1;
            task.Settings.DisallowStartIfOnBatteries = false;
            task.Settings.StopIfGoingOnBatteries = false;
            task.Settings.ExecutionTimeLimit = "PT0S";
            dynamic trigger = task.Triggers.Create(9);
            trigger.UserId = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            dynamic action = task.Actions.Create(0);
            action.Path = Application.ExecutablePath;
            action.Arguments = "--tray";
            service.GetFolder("\\").RegisterTaskDefinition("MeuCooler", task, 6, null, null, 3);
            startup = true;
        }
        catch (Exception e) { status = "Não consegui ativar o início automático: " + e.Message; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        // Ao sair, devolve o controle ao firmware.
        try
        {
            if (mode != Auto) Firmware.FanMode(1);
            if (mode == Turbo) Firmware.Overclock(false);
        }
        catch (Exception x) { Log("Ao sair: " + x.Message); }
        tray.Visible = false;
        if (watcher != null) watcher.Stop();
        UnhookWindowsHookEx(hook);
        base.OnFormClosing(e);
        Application.ExitThread();
    }
}

static class Program
{
    [DllImport("user32.dll")] static extern int RegisterWindowMessage(string s);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    public static int ShowMessage;

    // Testa cada modo e grava o resultado, depois volta para Auto.
    static void SelfTest(string file)
    {
        var log = new List<string>();
        Action<string> read = label => log.Add(label + ": CPU " + Firmware.Sensor(1) + " C " + Firmware.Sensor(2) +
            " rpm, GPU " + Firmware.Sensor(10) + " C " + Firmware.Sensor(6) + " rpm");
        try
        {
            read("antes");
            Firmware.FanMode(2); Thread.Sleep(8000); read("maximo");
            Firmware.FanMode(3); Firmware.FanPercent(40, 40); Thread.Sleep(10000); read("manual 40%");
            Firmware.FanMode(2);
            log.Add("turbo ligado, recusas: " + Firmware.Overclock(true)); Thread.Sleep(3000); read("turbo");
            log.Add("turbo desligado, recusas: " + Firmware.Overclock(false));
        }
        catch (Exception e) { log.Add("ERRO: " + e.Message); }
        finally
        {
            try { Firmware.FanMode(1); Thread.Sleep(8000); read("auto"); }
            catch (Exception e) { log.Add("ERRO ao voltar para auto: " + e.Message); }
            File.WriteAllLines(file, log);
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--preview") { Window.Preview(args[1]); return; }
        if (args.Length == 2 && args[0] == "--selftest") { SelfTest(args[1]); return; }
        ShowMessage = RegisterWindowMessage("MeuCoolerMostrar");
        bool first;
        using (var mutex = new Mutex(true, "MeuCooler", out first))
        {
            if (!first) { PostMessage((IntPtr)0xFFFF, ShowMessage, IntPtr.Zero, IntPtr.Zero); return; }
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            var w = new Window(args.Length > 0 && args[0] == "--tray");
            if (!(args.Length > 0 && args[0] == "--tray")) w.Show();
            Application.Run();
        }
    }
}
