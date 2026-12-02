// Shared by CursorBorder.exe (see build.ps1) and CursorBorder.ps1. C# 5: Windows' built-in compiler.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using SD = System.Drawing;
using WF = System.Windows.Forms;

[StructLayout(LayoutKind.Sequential)]
public struct RECT {
    public int L, T, R, B;
    public int W { get { return R - L; } }
    public int H { get { return B - T; } }
}

public static class Native {
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
    public delegate bool MonitorProc(IntPtr m, IntPtr dc, IntPtr r, IntPtr data);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
    [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int max);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    public static bool CursorMonitor(out MONITORINFO mi) {
        mi = new MONITORINFO();
        mi.Size = Marshal.SizeOf(typeof(MONITORINFO));
        POINT p;
        return GetCursorPos(out p) && GetMonitorInfo(MonitorFromPoint(p, 2), ref mi);
    }

    public static List<RECT> Monitors() {
        List<RECT> list = new List<RECT>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr m, IntPtr dc, IntPtr r, IntPtr d) {
            list.Add((RECT)Marshal.PtrToStructure(r, typeof(RECT)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    // Finds the on-screen taskbar on the given monitor.
    public static bool Taskbar(RECT m, out RECT bar) {
        foreach (string cls in new string[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" }) {
            IntPtr h = IntPtr.Zero;
            while ((h = FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero) {
                RECT r;
                if (!IsWindowVisible(h) || !GetWindowRect(h, out r)) continue;
                r.L = Math.Max(r.L, m.L); r.T = Math.Max(r.T, m.T);
                r.R = Math.Min(r.R, m.R); r.B = Math.Min(r.B, m.B);
                if (r.W >= 20 && r.H >= 20) { bar = r; return true; } // smaller: auto-hidden or another monitor
            }
        }
        bar = m;
        return false;
    }

    // True when the window in front fills the given monitor without a title bar.
    public static bool IsFullscreen(RECT m) {
        IntPtr h = GetForegroundWindow();
        RECT r;
        if (h == IntPtr.Zero || !GetWindowRect(h, out r)) return false;
        if (r.L > m.L || r.T > m.T || r.R < m.R || r.B < m.B) return false;
        if ((GetWindowLong(h, -16) & 0xC00000) == 0xC00000) return false;
        StringBuilder s = new StringBuilder(64);
        GetClassName(h, s, 64);
        string c = s.ToString();
        return c != "Progman" && c != "WorkerW";
    }
}

public class Strip : WF.Form {
    public Strip() {
        FormBorderStyle = WF.FormBorderStyle.None;
        AutoScaleMode = WF.AutoScaleMode.None;
        ShowInTaskbar = false;
        StartPosition = WF.FormStartPosition.Manual;
        Bounds = new SD.Rectangle(-32000, -32000, 1, 1);
        Text = "CursorBorder";
        AllowTransparency = true;
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override WF.CreateParams CreateParams {
        get {
            WF.CreateParams p = base.CreateParams;
            // LAYERED | TRANSPARENT (click-through) | TOOLWINDOW | NOACTIVATE | TOPMOST
            p.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8;
            return p;
        }
    }
}

public static class App {
    public static bool Enabled = true, HideFullscreen = false;
    public static Color Color = DefaultColor;
    public static int Opacity = 95, Thickness = 4;
    public static bool TaskbarStyle = false;
    public static string Sides = "TBLR"; // any of Top, Bottom, Left, Right
    public static bool HaloOn = false;
    public static int HaloSeconds = 2, HaloIdle = 5, HaloSize = 84;
    public static Halo Halo;
    public static RECT Active;
    public static Panel Panel;
    public static WF.NotifyIcon Tray;
    public static Strip[] Strips;
    public static WF.ContextMenuStrip Menu;

    public static Color DefaultColor { get { return Color.FromRgb(0, 200, 255); } }

    static string launchTarget, launchArgs, settingsFile, iconKey;
    static SD.Icon icon;
    static bool visible, changed = true;
    static int ticks;
    static DispatcherTimer saveTimer;
    static WF.ToolStripMenuItem toggleItem;

    // xaml: the settings panel. target/args: what "Start with Windows" launches.
    public static void Run(string xaml, string target, string args, string settings) {
        bool first;
        using (EventWaitHandle showPanel = new EventWaitHandle(false, EventResetMode.AutoReset, "CursorBorderShowPanel"))
        using (Mutex mutex = new Mutex(true, "CursorBorderSingleInstance", out first)) {
            if (!first) { showPanel.Set(); return; } // already running: open its settings instead
            Native.SetThreadDpiAwarenessContext(new IntPtr(-4)); // per-monitor v2: real pixels
            launchTarget = target;
            launchArgs = args;
            settingsFile = settings;
            // An error in a timer or click is logged and the app keeps running.
            Dispatcher.CurrentDispatcher.UnhandledException += delegate(object o, DispatcherUnhandledExceptionEventArgs e) { Log(e.Exception); e.Handled = true; };
            WF.Application.ThreadException += delegate(object o, ThreadExceptionEventArgs e) { Log(e.Exception); };
            // Errors that can't be recovered from are still recorded.
            AppDomain.CurrentDomain.UnhandledException += delegate(object o, UnhandledExceptionEventArgs e) { Log(e.ExceptionObject as Exception); };
            bool firstRun = !File.Exists(settings);
            Load();

            Strips = new Strip[4];
            for (int i = 0; i < 4; i++) { Strips[i] = new Strip(); Strips[i].Show(); }
            Panel = new Panel(xaml);
            Halo = new Halo();
            BuildMenu();

            saveTimer = new DispatcherTimer();
            saveTimer.Interval = TimeSpan.FromMilliseconds(400);
            saveTimer.Tick += delegate { saveTimer.Stop(); Save(); };

            using (Tray = new WF.NotifyIcon()) {
                Tray.ContextMenuStrip = Menu;
                bool wasOpen = false;
                Tray.MouseDown += delegate { wasOpen = Panel.JustClosed; };
                Tray.MouseClick += delegate(object o, WF.MouseEventArgs e) {
                    if (e.Button == WF.MouseButtons.Left && !wasOpen) Panel.Open();
                    if (e.Button == WF.MouseButtons.Middle) { Enabled = !Enabled; Changed(); }
                };
                Apply();
                Tray.Visible = true;

                DispatcherTimer timer = new DispatcherTimer();
                timer.Interval = TimeSpan.FromMilliseconds(50);
                timer.Tick += delegate { Tick(); };
                timer.Start();
                Dispatcher ui = Dispatcher.CurrentDispatcher;
                RegisteredWaitHandle wait = ThreadPool.RegisterWaitForSingleObject(showPanel,
                    delegate { ui.BeginInvoke(new Action(Panel.Open)); }, null, -1, false);
                if (firstRun) { Save(); ui.BeginInvoke(new Action(Panel.Open)); }
                Dispatcher.Run();
                wait.Unregister(null);

                timer.Stop();
                if (saveTimer.IsEnabled) { saveTimer.Stop(); Save(); }
                Tray.Visible = false;
            }
        }
    }

    public static void Exit() { Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Normal); }

    public static void Changed() {
        Apply();
        saveTimer.Stop();
        saveTimer.Start();
    }

    public static void Reset() {
        Color = DefaultColor; Opacity = 95; Thickness = 4;
        TaskbarStyle = false; Sides = "TBLR";
        Changed();
    }

    static void Tick() {
        Native.MONITORINFO mi;
        if (!Native.CursorMonitor(out mi)) return;
        bool moved = !mi.Monitor.Equals(Active);
        Active = mi.Monitor;
        bool refresh = ++ticks >= 20; // about once a second
        if (refresh) ticks = 0;
        if (moved || refresh) Panel.DrawMap();

        Halo.Watch(Enabled && HaloOn && !(HideFullscreen && Native.IsFullscreen(Active)));

        // The taskbar is covered in full screen, so its indicator always hides there.
        bool show = Enabled && !((HideFullscreen || TaskbarStyle) && Native.IsFullscreen(Active));
        if (!show) {
            if (visible) foreach (Strip s in Strips) Native.SetWindowPos(s.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0097); // hide
            visible = false;
            return;
        }
        // Reassert topmost 4 times a second (the taskbar raises itself when used), but never over an open menu.
        bool raise = ticks % 5 == 0 && !Menu.Visible;
        if (visible && !moved && !changed && !raise) return;
        visible = true;
        changed = false;
        RECT r = Active;
        int t = Thickness;
        if (TaskbarStyle) {
            RECT line = r;
            RECT bar;
            if (!Native.Taskbar(r, out bar)) line.T = r.B - t;         // no taskbar here: bottom of the screen
            else {
                line = bar;                                            // the taskbar edge that faces the screen
                if (bar.W >= bar.H) { if (bar.T > r.T) line.B = bar.T + t; else line.T = bar.B - t; }
                else { if (bar.L > r.L) line.R = bar.L + t; else line.L = bar.R - t; }
            }
            Place(Strips[0], true, line.L, line.T, line.W, line.H);
            for (int i = 1; i < 4; i++) Place(Strips[i], false, 0, 0, 0, 0);
        } else {
            Place(Strips[0], Sides.Contains("T"), r.L, r.T, r.W, t);
            Place(Strips[1], Sides.Contains("B"), r.L, r.B - t, r.W, t);
            Place(Strips[2], Sides.Contains("L"), r.L, r.T, t, r.H);
            Place(Strips[3], Sides.Contains("R"), r.R - t, r.T, t, r.H);
        }
    }

    static void Place(Strip f, bool show, int x, int y, int w, int h) {
        if (show) Native.SetWindowPos(f.Handle, new IntPtr(-1), x, y, w, h, 0x0250); // NOACTIVATE | SHOWWINDOW | NOOWNERZORDER
        else Native.SetWindowPos(f.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0097);         // hide
    }

    public static void Apply() {
        SD.Color c = SD.Color.FromArgb(Color.R, Color.G, Color.B);
        foreach (Strip s in Strips) { s.BackColor = c; s.Opacity = Opacity / 100.0; }
        changed = true;
        Tray.Text = "Cursor Border: " + (Enabled ? "on" : "off");
        toggleItem.Text = Enabled ? "Turn off" : "Turn on";
        UpdateIcon();
        Halo.Paint();
        Panel.Sync();
    }

    public static bool LightTheme(string name) {
        object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, 0);
        return v is int && (int)v == 1;
    }

    public static void UpdateIcon() {
        bool light = LightTheme("SystemUsesLightTheme");
        string key = Color + "|" + Enabled + "|" + light;
        if (key == iconKey) return;
        iconKey = key;
        SD.Icon old = icon;
        using (SD.Bitmap b = DrawIcon(WF.SystemInformation.SmallIconSize.Width, light)) icon = SD.Icon.FromHandle(b.GetHicon());
        Tray.Icon = icon;
        if (old != null) { IntPtr h = old.Handle; old.Dispose(); Native.DestroyIcon(h); }
    }

    // A monitor outlined in the border color with a cursor inside, drawn large and scaled down.
    public static SD.Bitmap DrawIcon(int size, bool light) {
        SD.Color line = Enabled ? SD.Color.FromArgb(Color.R, Color.G, Color.B) : SD.Color.FromArgb(140, 140, 140);
        SD.Color ink = !Enabled ? line : light ? SD.Color.FromArgb(30, 30, 30) : SD.Color.White;
        SD.Bitmap result = new SD.Bitmap(size, size);
        using (SD.Bitmap big = new SD.Bitmap(256, 256)) {
            using (SD.Graphics g = SD.Graphics.FromImage(big)) {
                g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
                g.ScaleTransform(16, 16);
                using (SD.Drawing2D.GraphicsPath p = new SD.Drawing2D.GraphicsPath()) {
                    float d = 4;
                    p.AddArc(1, 1.5f, d, d, 180, 90);
                    p.AddArc(15 - d, 1.5f, d, d, 270, 90);
                    p.AddArc(15 - d, 14.5f - d, d, d, 0, 90);
                    p.AddArc(1, 14.5f - d, d, d, 90, 90);
                    p.CloseFigure();
                    using (SD.Pen pen = new SD.Pen(line, 1.8f)) g.DrawPath(pen, p);
                }
                SD.PointF[] arrow = {
                    new SD.PointF(5.5f, 3.8f), new SD.PointF(5.5f, 11.6f), new SD.PointF(7.4f, 9.9f),
                    new SD.PointF(8.7f, 12.4f), new SD.PointF(10.1f, 11.7f), new SD.PointF(8.9f, 9.3f), new SD.PointF(11.3f, 9.1f) };
                using (SD.SolidBrush brush = new SD.SolidBrush(ink)) g.FillPolygon(brush, arrow);
            }
            using (SD.Graphics g = SD.Graphics.FromImage(result)) {
                g.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(big, 0, 0, size, size);
            }
        }
        return result;
    }

    static void BuildMenu() {
        Menu = new WF.ContextMenuStrip();
        Menu.ShowImageMargin = false;
        Menu.Font = new SD.Font("Segoe UI", 9.5f);
        Menu.Padding = new WF.Padding(2, 4, 2, 4);
        toggleItem = new WF.ToolStripMenuItem("Turn off");
        toggleItem.Click += delegate { Enabled = !Enabled; Changed(); };
        WF.ToolStripMenuItem settings = new WF.ToolStripMenuItem("Settings");
        settings.Click += delegate { Panel.Open(); };
        WF.ToolStripMenuItem exit = new WF.ToolStripMenuItem("Exit");
        exit.Click += delegate { Exit(); };
        Menu.Items.AddRange(new WF.ToolStripItem[] { toggleItem, settings, new WF.ToolStripSeparator(), exit });
        foreach (WF.ToolStripItem i in Menu.Items) if (i is WF.ToolStripMenuItem) i.Padding = new WF.Padding(4, 5, 4, 5);
        Menu.Opening += delegate {
            bool light = LightTheme("AppsUseLightTheme");
            Menu.Renderer = new MenuRenderer(light);
            Menu.ForeColor = light ? SD.Color.FromArgb(27, 27, 27) : SD.Color.White;
            UpdateIcon();
            int round = 2;
            Native.DwmSetWindowAttribute(Menu.Handle, 33, ref round, 4); // rounded corners on Windows 11
        };
    }

    // "Start with Windows" is a shortcut in the user's Startup folder.
    static string Shortcut { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Cursor Border.lnk"); } }

    public static bool StartWithWindows {
        get { return File.Exists(Shortcut); }
        set {
            if (!value) { File.Delete(Shortcut); return; }
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            object link = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { Shortcut });
            Type lt = link.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { launchTarget });
            lt.InvokeMember("Arguments", BindingFlags.SetProperty, null, link, new object[] { launchArgs });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { System.IO.Path.GetDirectoryName(launchTarget) });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }
    }

    public static bool TryColor(string s, out Color c) {
        c = DefaultColor;
        s = s.Trim().TrimStart('#');
        int n;
        if (s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.AllowHexSpecifier, null, out n)) return false;
        c = Color.FromRgb((byte)(n >> 16), (byte)(n >> 8), (byte)n);
        return true;
    }

    public static string Hex { get { return "#" + Color.R.ToString("X2") + Color.G.ToString("X2") + Color.B.ToString("X2"); } }

    static void Load() {
        if (!File.Exists(settingsFile)) return;
        try {
            foreach (string line in File.ReadAllLines(settingsFile)) {
                string[] kv = line.Split('=');
                if (kv.Length != 2) continue;
                string v = kv[1].Trim();
                int n; bool b; Color c;
                switch (kv[0].Trim()) {
                    case "enabled": if (bool.TryParse(v, out b)) Enabled = b; break;
                    case "hidefullscreen": if (bool.TryParse(v, out b)) HideFullscreen = b; break;
                    case "highlight": if (bool.TryParse(v, out b)) HaloOn = b; break;
                    case "highlightseconds": if (int.TryParse(v, out n)) HaloSeconds = Math.Max(1, Math.Min(10, n)); break;
                    case "highlightsize": if (int.TryParse(v, out n)) HaloSize = Math.Max(40, Math.Min(240, n)); break;
                    case "highlightafter": if (int.TryParse(v, out n)) HaloIdle = Math.Max(1, Math.Min(60, n)); break;
                    case "style": TaskbarStyle = v == "taskbar"; break;
                    case "sides":
                        string keep = "";
                        foreach (char side in "TBLR") if (v.IndexOf(side) >= 0) keep += side;
                        if (keep != "") Sides = keep;
                        break;
                    case "opacity": if (int.TryParse(v, out n)) Opacity = Math.Max(10, Math.Min(100, n)); break;
                    case "thickness": if (int.TryParse(v, out n)) Thickness = Math.Max(1, Math.Min(20, n)); break;
                    case "color": if (TryColor(v, out c)) Color = c; break;
                }
            }
        } catch (IOException) { } catch (UnauthorizedAccessException) { } // unreadable: keep the defaults
    }

    static string lastError;

    // Appends to crash.log next to the settings. A repeating error is written once.
    public static void Log(Exception ex) {
        if (ex == null || settingsFile == null || ex.ToString() == lastError) return;
        lastError = ex.ToString();
        try {
            string log = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(settingsFile), "crash.log");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(log));
            if (File.Exists(log) && new FileInfo(log).Length > 200000) File.Delete(log);
            File.AppendAllText(log, DateTime.Now.ToString("s") + " " + lastError + Environment.NewLine + Environment.NewLine);
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static void Save() {
        try {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(settingsFile));
            // Written to a second file first, so a crash mid-save can't leave the settings empty.
            string temp = settingsFile + ".tmp";
            File.WriteAllLines(temp, new string[] {
                "enabled=" + Enabled, "color=" + Hex, "opacity=" + Opacity,
                "thickness=" + Thickness, "hidefullscreen=" + HideFullscreen,
                "style=" + (TaskbarStyle ? "taskbar" : "border"), "sides=" + Sides,
                "highlight=" + HaloOn, "highlightseconds=" + HaloSeconds, "highlightafter=" + HaloIdle, "highlightsize=" + HaloSize });
            if (File.Exists(settingsFile)) File.Replace(temp, settingsFile, null);
            else File.Move(temp, settingsFile);
        } catch (IOException) { } catch (UnauthorizedAccessException) { } // still works, just not remembered
    }
}

public class MenuColors : WF.ProfessionalColorTable {
    readonly SD.Color bg, hover, line;
    public MenuColors(bool light) {
        bg = light ? SD.Color.FromArgb(249, 249, 249) : SD.Color.FromArgb(43, 43, 43);
        hover = light ? SD.Color.FromArgb(234, 234, 234) : SD.Color.FromArgb(64, 64, 64);
        line = light ? SD.Color.FromArgb(215, 215, 215) : SD.Color.FromArgb(75, 75, 75);
        UseSystemColors = false;
    }
    public override SD.Color ToolStripDropDownBackground { get { return bg; } }
    public override SD.Color MenuBorder { get { return line; } }
    public override SD.Color MenuItemBorder { get { return hover; } }
    public override SD.Color MenuItemSelected { get { return hover; } }
    public override SD.Color MenuItemSelectedGradientBegin { get { return hover; } }
    public override SD.Color MenuItemSelectedGradientEnd { get { return hover; } }
    public override SD.Color SeparatorDark { get { return line; } }
    public override SD.Color SeparatorLight { get { return bg; } }
    public override SD.Color ImageMarginGradientBegin { get { return bg; } }
    public override SD.Color ImageMarginGradientMiddle { get { return bg; } }
    public override SD.Color ImageMarginGradientEnd { get { return bg; } }
}

public class MenuRenderer : WF.ToolStripProfessionalRenderer {
    public MenuRenderer(bool light) : base(new MenuColors(light)) { RoundedEdges = false; }
}

// A ring that follows the cursor for a few seconds when it first moves after being still.
public class Halo {
    const double Start = 2.5; // the circle starts this many times bigger, then shrinks
    public readonly Window Win = new Window();
    readonly Ellipse ring = new Ellipse();
    readonly ScaleTransform scale = new ScaleTransform(1, 1);
    readonly DispatcherTimer follow = new DispatcherTimer(DispatcherPriority.Render);
    readonly DispatcherTimer end = new DispatcherTimer();
    Native.POINT anchor;
    int stillSince = Environment.TickCount;
    bool fading;

    public Halo() {
        Win.Title = "CursorBorder highlight";
        Win.WindowStyle = WindowStyle.None;
        Win.ResizeMode = ResizeMode.NoResize;
        Win.AllowsTransparency = true;
        Win.Background = Brushes.Transparent;
        Win.ShowInTaskbar = false;
        Win.ShowActivated = false;
        Win.Topmost = true;
        Win.IsHitTestVisible = false;
        Win.WindowStartupLocation = WindowStartupLocation.Manual;
        Win.Left = Win.Top = -32000;
        Resize();
        ring.StrokeThickness = 4;
        ring.RenderTransform = scale;
        ring.RenderTransformOrigin = new Point(0.5, 0.5);
        Win.Content = ring;
        Win.SourceInitialized += delegate {
            IntPtr h = new WindowInteropHelper(Win).Handle;
            // TRANSPARENT (click-through) | TOOLWINDOW | NOACTIVATE
            Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000);
        };
        follow.Interval = TimeSpan.FromMilliseconds(15);
        follow.Tick += delegate { Follow(); };
        end.Tick += delegate { FadeOut(); };
        Native.GetCursorPos(out anchor);
    }

    void Resize() {
        ring.Width = ring.Height = App.HaloSize;
        Win.Width = Win.Height = Math.Ceiling(App.HaloSize * Start) + 16;
    }

    // Shows the circle while a setting is being adjusted, without restarting it on every step.
    public void Preview() {
        if (!App.HaloOn || !App.Enabled) return;
        if (!Win.IsVisible || fading) { Show(); return; }
        end.Stop();
        end.Start();
    }

    public void Paint() {
        Resize();
        SolidColorBrush fill = new SolidColorBrush(App.Color);
        fill.Opacity = 0.25;
        ring.Fill = fill;
        ring.Stroke = new SolidColorBrush(App.Color);
    }

    // Called 20 times a second.
    public void Watch(bool allowed) {
        if (!allowed && Win.IsVisible) Hide();
        Native.POINT p;
        if (!Native.GetCursorPos(out p)) return;
        if (Math.Abs(p.X - anchor.X) <= 3 && Math.Abs(p.Y - anchor.Y) <= 3) return; // ignore tiny jitter
        anchor = p;
        bool first = unchecked(Environment.TickCount - stillSince) >= App.HaloIdle * 1000;
        stillSince = Environment.TickCount;
        if (allowed && first) Show();
    }

    public void Show() {
        end.Stop();
        fading = false;
        Win.BeginAnimation(Window.OpacityProperty, null);
        Win.Opacity = 1;
        Win.Show();
        Follow();
        follow.Start();
        DoubleAnimation shrink = new DoubleAnimation(Start, 1, new Duration(TimeSpan.FromMilliseconds(350)));
        CubicEase ease = new CubicEase();
        ease.EasingMode = EasingMode.EaseOut;
        shrink.EasingFunction = ease;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        end.Interval = TimeSpan.FromMilliseconds(App.HaloSeconds * 1000 - 250); // the fade takes the rest
        end.Start();
    }

    void FadeOut() {
        end.Stop();
        fading = true;
        DoubleAnimation fade = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(250)));
        fade.Completed += delegate { if (fading) Hide(); };
        Win.BeginAnimation(Window.OpacityProperty, fade);
    }

    public void Hide() {
        fading = false;
        end.Stop();
        follow.Stop();
        Win.Hide();
    }

    void Follow() {
        Native.POINT p;
        RECT r;
        IntPtr h = new WindowInteropHelper(Win).Handle;
        if (!Native.GetCursorPos(out p) || !Native.GetWindowRect(h, out r)) return;
        Native.SetWindowPos(h, new IntPtr(-1), p.X - r.W / 2, p.Y - r.H / 2, 0, 0, 0x0211); // NOSIZE | NOACTIVATE | NOOWNERZORDER
    }
}

public class Panel {
    static readonly string[] Names = { "Blue", "Green", "Yellow", "Orange", "Red", "Pink", "Purple", "White" };
    static readonly string[] Codes = { "#00C8FF", "#32E645", "#FFE600", "#FF8C00", "#FF3030", "#FF4FC3", "#9B5CFF", "#FFFFFF" };

    public readonly Window Win;
    readonly CheckBox enabled, fullscreen, startup, halo;
    readonly Slider opacity, thickness, hue, haloSeconds, haloIdle;
    readonly Slider haloSize;
    readonly TextBlock haloSizeText, haloSecondsText, haloIdleText, status, opacityText, thicknessText;
    readonly TextBox hex;
    readonly Canvas map;
    readonly FrameworkElement picker, svBox, svDot;
    readonly List<ToggleButton> swatches = new List<ToggleButton>();
    readonly ToggleButton custom, styleBorder, styleTaskbar;
    readonly Dictionary<char, ToggleButton> sides = new Dictionary<char, ToggleButton>();
    bool syncing;
    double h, s, v;
    Color hsvColor;
    int closedAt = Environment.TickCount - 10000;

    T Get<T>(string name) where T : class { return (T)Win.FindName(name); }

    public Panel(string xaml) {
        Win = (Window)XamlReader.Parse(xaml);
        enabled = Get<CheckBox>("EnabledSwitch");
        fullscreen = Get<CheckBox>("FullscreenSwitch");
        startup = Get<CheckBox>("StartupSwitch");
        opacity = Get<Slider>("OpacitySlider");
        thickness = Get<Slider>("ThicknessSlider");
        hue = Get<Slider>("HueSlider");
        status = Get<TextBlock>("Status");
        opacityText = Get<TextBlock>("OpacityText");
        thicknessText = Get<TextBlock>("ThicknessText");
        hex = Get<TextBox>("HexBox");
        map = Get<Canvas>("Map");
        picker = Get<FrameworkElement>("Picker");
        svBox = Get<FrameworkElement>("SvBox");
        svDot = Get<FrameworkElement>("SvDot");

        UniformGrid grid = Get<UniformGrid>("Swatches");
        for (int i = 0; i < Names.Length; i++) {
            Color c;
            App.TryColor(Codes[i], out c);
            ToggleButton b = NewSwatch(Names[i], new SolidColorBrush(c));
            b.Tag = c;
            OnToggle(b, delegate { App.Color = c; App.Changed(); });
            swatches.Add(b);
            grid.Children.Add(b);
        }
        LinearGradientBrush rainbow = new LinearGradientBrush();
        rainbow.EndPoint = new Point(1, 1);
        Color[] stops = { Colors.Red, Colors.Orange, Colors.Yellow, Colors.LimeGreen, Colors.DeepSkyBlue, Colors.BlueViolet };
        for (int i = 0; i < stops.Length; i++) rainbow.GradientStops.Add(new GradientStop(stops[i], i / 5.0));
        custom = NewSwatch("Custom color", rainbow);
        OnToggle(custom, delegate {
            picker.Visibility = picker.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            Sync();
        });
        grid.Children.Add(custom);

        styleBorder = Get<ToggleButton>("StyleBorder");
        styleTaskbar = Get<ToggleButton>("StyleTaskbar");
        OnToggle(styleBorder, delegate { App.TaskbarStyle = false; App.Changed(); });
        OnToggle(styleTaskbar, delegate { App.TaskbarStyle = true; App.Changed(); });
        foreach (char side in "TBLR") {
            ToggleButton b = Get<ToggleButton>("Side" + side);
            sides[side] = b;
            OnToggle(b, delegate {
                string keep = "";
                foreach (char x in "TBLR") if (sides[x].IsChecked == true) keep += x;
                if (keep != "") App.Sides = keep; // the last side stays on
                App.Changed();
            });
        }

        halo = Get<CheckBox>("HaloSwitch");
        haloSize = Get<Slider>("HaloSizeSlider");
        haloSizeText = Get<TextBlock>("HaloSizeText");
        haloSize.ValueChanged += delegate { if (!syncing) { App.HaloSize = (int)Math.Round(haloSize.Value); App.Changed(); App.Halo.Preview(); } };
        haloSeconds = Get<Slider>("HaloSecondsSlider");
        haloIdle = Get<Slider>("HaloIdleSlider");
        haloSecondsText = Get<TextBlock>("HaloSecondsText");
        haloIdleText = Get<TextBlock>("HaloIdleText");
        OnToggle(halo, delegate {
            App.HaloOn = halo.IsChecked == true;
            App.Changed();
            if (App.HaloOn && App.Enabled) App.Halo.Show(); // quick preview
        });
        haloSeconds.ValueChanged += delegate { if (!syncing) { App.HaloSeconds = (int)Math.Round(haloSeconds.Value); App.Changed(); } };
        haloIdle.ValueChanged += delegate { if (!syncing) { App.HaloIdle = (int)Math.Round(haloIdle.Value); App.Changed(); } };

        OnToggle(enabled, delegate { App.Enabled = enabled.IsChecked == true; App.Changed(); });
        OnToggle(fullscreen, delegate { App.HideFullscreen = fullscreen.IsChecked == true; App.Changed(); });
        OnToggle(startup, delegate {
            try { App.StartWithWindows = startup.IsChecked == true; }
            catch (Exception ex) { status.Text = "Couldn't change startup: " + ex.Message; }
            syncing = true;
            startup.IsChecked = App.StartWithWindows;
            syncing = false;
        });
        opacity.ValueChanged += delegate { if (!syncing) { App.Opacity = (int)Math.Round(opacity.Value); App.Changed(); } };
        thickness.ValueChanged += delegate { if (!syncing) { App.Thickness = (int)Math.Round(thickness.Value); App.Changed(); } };
        hue.ValueChanged += delegate { if (!syncing) { h = hue.Value; FromPicker(); } };
        svBox.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { svBox.CaptureMouse(); PickAt(e.GetPosition(svBox)); };
        svBox.MouseMove += delegate(object o, MouseEventArgs e) { if (svBox.IsMouseCaptured) PickAt(e.GetPosition(svBox)); };
        svBox.MouseLeftButtonUp += delegate { svBox.ReleaseMouseCapture(); };
        svBox.SizeChanged += delegate { PlaceDot(); };
        hex.TextChanged += delegate {
            Color c;
            if (!syncing && App.TryColor(hex.Text, out c)) { App.Color = c; App.Changed(); }
        };
        hex.LostKeyboardFocus += delegate { Sync(); };
        Get<Button>("ResetButton").Click += delegate { App.Reset(); };
        Get<Button>("ExitButton").Click += delegate { App.Exit(); };

        Win.Deactivated += delegate { Close(); };
        Win.SizeChanged += delegate { if (Win.IsVisible) Position(); };
        Win.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e) { e.Cancel = true; Close(); }; // Alt+F4 hides
        Win.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); };
    }

    // Reacts to any change made by the user: mouse, keyboard or assistive technology.
    void OnToggle(ToggleButton b, Action action) {
        RoutedEventHandler handler = delegate { if (!syncing) action(); };
        b.Checked += handler;
        b.Unchecked += handler;
    }

    ToggleButton NewSwatch(string name, Brush fill) {
        ToggleButton b = new ToggleButton();
        b.Style = (Style)Win.FindResource("Swatch");
        b.Background = fill;
        b.ToolTip = name;
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        return b;
    }

    public bool JustClosed { get { return unchecked(Environment.TickCount - closedAt) < 300; } }

    void Close() {
        if (!Win.IsVisible) return;
        closedAt = Environment.TickCount;
        Win.Hide();
    }

    RECT work;
    public void Open() {
        Native.MONITORINFO mi;
        if (Native.CursorMonitor(out mi)) work = mi.Work;
        picker.Visibility = Visibility.Collapsed;
        App.UpdateIcon();
        Win.Opacity = 0;
        Win.Show();
        Sync();
        Win.UpdateLayout();
        Position();
        Win.Activate();

        Duration time = new Duration(TimeSpan.FromMilliseconds(170));
        CubicEase ease = new CubicEase();
        ease.EasingMode = EasingMode.EaseOut;
        DoubleAnimation fade = new DoubleAnimation(0, 1, time);
        DoubleAnimation slide = new DoubleAnimation(24, 0, time);
        slide.EasingFunction = ease;
        Win.BeginAnimation(Window.OpacityProperty, fade);
        ((TranslateTransform)Win.FindName("Slide")).BeginAnimation(TranslateTransform.YProperty, slide);
    }

    // Bottom-right of the work area, next to the tray. Uses real pixels.
    void Position() {
        PresentationSource src = PresentationSource.FromVisual(Win);
        if (src == null) return;
        double k = src.CompositionTarget.TransformToDevice.M11;
        int w = (int)Math.Ceiling(Win.ActualWidth * k), ht = (int)Math.Ceiling(Win.ActualHeight * k);
        Native.SetWindowPos(new WindowInteropHelper(Win).Handle, IntPtr.Zero, work.R - w, Math.Max(work.T, work.B - ht), 0, 0, 0x0015);
    }

    void SetBrush(string key, Color c) { Win.Resources[key] = new SolidColorBrush(c); }

    void Theme() {
        bool light = App.LightTheme("AppsUseLightTheme");
        string[] keys = { "Bg", "Card", "Fg", "Sub", "Line", "Track", "Hover" };
        string[] vals = light
            ? new string[] { "#F6F6F6", "#FFFFFF", "#1B1B1B", "#5C5C5C", "#DDDDDD", "#8A8A8A", "#EAEAEA" }
            : new string[] { "#2B2B2B", "#353535", "#FFFFFF", "#B4B4B4", "#454545", "#8A8A8A", "#454545" };
        for (int i = 0; i < keys.Length; i++) SetBrush(keys[i], (Color)ColorConverter.ConvertFromString(vals[i]));
        SetBrush("Accent", App.Color);
        double lum = 0.299 * App.Color.R + 0.587 * App.Color.G + 0.114 * App.Color.B;
        SetBrush("OnAccent", lum > 140 ? Colors.Black : Colors.White);
    }

    public void Sync() {
        syncing = true;
        try { Fill(); }
        finally { syncing = false; } // or an error here would leave every control ignoring clicks
        DrawMap();
    }

    void Fill() {
        Theme();
        enabled.IsChecked = App.Enabled;
        fullscreen.IsChecked = App.HideFullscreen;
        startup.IsChecked = App.StartWithWindows;
        status.Text = App.Enabled ? "On: follows your cursor" : "Off";
        Get<FrameworkElement>("Look").Opacity = App.Enabled ? 1 : 0.5;
        styleBorder.IsChecked = !App.TaskbarStyle;
        styleTaskbar.IsChecked = App.TaskbarStyle;
        Get<FrameworkElement>("SidesRow").Visibility = App.TaskbarStyle ? Visibility.Collapsed : Visibility.Visible;
        foreach (char side in "TBLR") sides[side].IsChecked = App.Sides.IndexOf(side) >= 0;
        halo.IsChecked = App.HaloOn;
        Get<FrameworkElement>("HaloOptions").Visibility = App.HaloOn ? Visibility.Visible : Visibility.Collapsed;
        haloSize.Value = App.HaloSize;
        haloSizeText.Text = App.HaloSize + " px";
        haloSeconds.Value = App.HaloSeconds;
        haloIdle.Value = App.HaloIdle;
        haloSecondsText.Text = App.HaloSeconds + " sec";
        haloIdleText.Text = App.HaloIdle + " sec";
        opacity.Value = App.Opacity;
        thickness.Value = App.Thickness;
        opacityText.Text = App.Opacity + "%";
        thicknessText.Text = App.Thickness + " px";
        bool preset = false;
        foreach (ToggleButton b in swatches) {
            bool on = (Color)b.Tag == App.Color;
            b.IsChecked = on;
            preset |= on;
        }
        custom.IsChecked = !preset;
        if (hsvColor != App.Color) { ToHsv(App.Color); hsvColor = App.Color; }
        hue.Value = h;
        if (!hex.IsKeyboardFocused) hex.Text = App.Hex;
        ((Border)svBox).Background = new SolidColorBrush(FromHsv(h, 1, 1));
        PlaceDot();
    }

    public void DrawMap() {
        if (!Win.IsVisible) return;
        List<RECT> all = Native.Monitors();
        if (all.Count == 0) return;
        int l = int.MaxValue, t = int.MaxValue, r = int.MinValue, b = int.MinValue;
        foreach (RECT m in all) { l = Math.Min(l, m.L); t = Math.Min(t, m.T); r = Math.Max(r, m.R); b = Math.Max(b, m.B); }
        double k = Math.Min(map.Width / (r - l), map.Height / (b - t));
        double ox = (map.Width - (r - l) * k) / 2, oy = (map.Height - (b - t) * k) / 2;
        map.Children.Clear();
        foreach (RECT m in all) {
            bool on = App.Enabled && m.Equals(App.Active);
            Border box = new Border();
            box.Width = m.W * k - 6;
            box.Height = m.H * k - 6;
            box.CornerRadius = new CornerRadius(5);
            box.Background = (Brush)Win.Resources["Bg"];
            box.BorderBrush = (Brush)Win.Resources["Line"];
            box.BorderThickness = new Thickness(1);
            TextBlock text = new TextBlock();
            text.Text = m.W + " × " + m.H;
            text.FontSize = 11;
            text.Foreground = (Brush)Win.Resources["Sub"];
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.VerticalAlignment = VerticalAlignment.Center;
            box.Child = text;
            Canvas.SetLeft(box, ox + (m.L - l) * k + 3);
            Canvas.SetTop(box, oy + (m.T - t) * k + 3);
            map.Children.Add(box);
            if (!on) continue;
            double e = 1.5 + App.Thickness * 0.3;
            Border mark = new Border();
            mark.Width = box.Width;
            SolidColorBrush ink = new SolidColorBrush(App.Color);
            ink.Opacity = App.Opacity / 100.0;
            Canvas.SetLeft(mark, Canvas.GetLeft(box));
            if (App.TaskbarStyle) {
                mark.Height = e;
                mark.Background = ink;
                Canvas.SetTop(mark, Canvas.GetTop(box) + box.Height - 12);
            } else {
                mark.Height = box.Height;
                mark.CornerRadius = box.CornerRadius;
                mark.BorderBrush = ink;
                string side = App.Sides;
                mark.BorderThickness = new Thickness(side.Contains("L") ? e : 0, side.Contains("T") ? e : 0, side.Contains("R") ? e : 0, side.Contains("B") ? e : 0);
                Canvas.SetTop(mark, Canvas.GetTop(box));
            }
            map.Children.Add(mark);
        }
    }

    void PickAt(Point p) {
        s = Math.Max(0, Math.Min(1, p.X / svBox.ActualWidth));
        v = 1 - Math.Max(0, Math.Min(1, p.Y / svBox.ActualHeight));
        FromPicker();
    }

    void FromPicker() {
        App.Color = hsvColor = FromHsv(h, s, v); // keep h and s, which black and gray would lose
        App.Changed();
    }

    void PlaceDot() {
        Canvas.SetLeft(svDot, s * svBox.ActualWidth - 7);
        Canvas.SetTop(svDot, (1 - v) * svBox.ActualHeight - 7);
    }

    void ToHsv(Color c) {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        v = max;
        s = max == 0 ? 0 : d / max;
        if (d == 0) return;
        if (max == r) h = 60 * ((g - b) / d);
        else if (max == g) h = 60 * ((b - r) / d + 2);
        else h = 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
    }

    static Color FromHsv(double h, double s, double v) {
        double[] n = { 5, 3, 1 };
        byte[] o = new byte[3];
        for (int i = 0; i < 3; i++) {
            double q = (n[i] + h / 60) % 6;
            o[i] = (byte)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(1, Math.Min(q, 4 - q)))));
        }
        return Color.FromRgb(o[0], o[1], o[2]);
    }
}
