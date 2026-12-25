using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace WiiPointer;

internal sealed class Program : Application
{
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WiiPointer");
    private readonly Pointer _pointer;
    private readonly CursorLens _lens = new();
    private string _lensError = "";
    private readonly object _gate = new();
    private Settings _settings = new();
    private CancellationTokenSource? _connection;
    private bool _connectionReady;
    private bool _quitting;
    private string _status = "Looking for a remote…", _detail = "";
    private string _model = "";
    private int? _battery;
    private Forms.NotifyIcon _tray = null!;
    private Window _window = null!;
    private TextBlock _headline = null!, _diagnostics = null!;
    private bool _building;
    private bool _canRetry = true;
    private System.Windows.Threading.DispatcherTimer _refresh = null!;

    public Program()
    {
        _lens.Failed += ReportLensError;
        _pointer = new(new WindowsInput(() => Dispatcher.BeginInvoke(() =>
        {
            lock (_gate)
            {
                if (_quitting || !_connectionReady || !_settings.Enabled || _pointer!.Calibrating) return;
                ToggleLens();
            }
        })));
    }

    [STAThread]
    private static int Main(string[] args)
    {
        bool smokeMagnifier = args.Contains("--smoke-test-magnifier");
        bool smoke = smokeMagnifier || args.Contains("--smoke-test");
        using var instance = new Mutex(true, @"Local\WiiPointer.Startup", out bool owner);
        if (!owner) return smokeMagnifier ? 1 : 0;
        var app = new Program { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += (_, _) =>
        {
            app.Initialize(smoke || args.Contains("--background"), smoke);
            if (smokeMagnifier)
            {
                app.ToggleLens();
                var timer = new System.Windows.Threading.DispatcherTimer
                    { Interval = TimeSpan.FromMilliseconds(250) };
                timer.Tick += (_, _) => { timer.Stop(); app.Quit(); };
                timer.Start();
            }
            else if (smoke) app.Dispatcher.BeginInvoke(app.Quit);
        };
        int exitCode = app.Run();
        return smokeMagnifier && app._lensError.Length != 0 ? 1 : exitCode;
    }

    private string SettingsPath => Path.Combine(_folder, "settings.json");
    private void Initialize(bool background, bool smoke)
    {
        try { _settings = Settings.Load(SettingsPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Log("Settings could not be read. Defaults loaded."); }

        _tray = new Forms.NotifyIcon { Icon = CreateIcon(), Text = "WiiPointer", Visible = true };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open settings", null, (_, _) => ShowSettings());
        menu.Items.Add("Status: looking for a remote").Enabled = false;
        menu.Items.Add("Pause or resume input", null, (_, _) => Save(() => _settings.Enabled = !_settings.Enabled, true));
        menu.Items.Add("Connect or reconnect", null, (_, _) => Connect());
        menu.Items.Add("Calibrate", null, (_, _) => Calibrate());
        menu.Items.Add("Toggle magnifier", null, (_, _) => ToggleLens());
        menu.Items.Add("Close magnifier", null, (_, _) => _lens.Dispose());
        menu.Items.Add("Exit", null, (_, _) => Quit());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowSettings();
        SystemEvents.PowerModeChanged += PowerChanged;
        BuildWindow();
        if (!background) ShowSettings();
        _refresh = new() { Interval = TimeSpan.FromMilliseconds(250) };
        _refresh.Tick += (_, _) => RefreshStatus();
        _refresh.Start();
        if (!smoke) Connect();
    }

    private static System.Drawing.Icon CreateIcon()
    {
        using var bitmap = new System.Drawing.Bitmap(32, 32);
        using var graphics = System.Drawing.Graphics.FromImage(bitmap);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var background = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(20, 87, 102));
        graphics.FillEllipse(background, 1, 1, 30, 30);
        graphics.FillPolygon(System.Drawing.Brushes.White, new System.Drawing.Point[]
        {
            new(10,8), new(24,19), new(17,19), new(15,25)
        });
        IntPtr handle = bitmap.GetHicon();
        using var borrowed = System.Drawing.Icon.FromHandle(handle);
        var icon = (System.Drawing.Icon)borrowed.Clone();
        DestroyIcon(handle);
        return icon;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    private void BuildWindow()
    {
        _window = new Window { Title = "WiiPointer", Width = 550, Height = 680, MinWidth = 400, MinHeight = 400 };
        _window.SetResourceReference(Window.BackgroundProperty, SystemColors.WindowBrushKey);
        _window.SetResourceReference(Window.ForegroundProperty, SystemColors.WindowTextBrushKey);
        _window.Closing += (_, e) => { if (!_quitting) { e.Cancel = true; _window.Hide(); } };
        Populate();
    }

    private void Populate()
    {
        _building = true;
        var panel = new StackPanel { Margin = new Thickness(28, 20, 28, 24) };
        _window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        void Text(string value, int size = 14)
        {
            panel.Children.Add(new TextBlock { Text = value, FontSize = size, Margin = new Thickness(0,5,0,7), TextWrapping = TextWrapping.Wrap });
        }
        void Toggle(string label, bool value, System.Action<bool> change)
        {
            var box = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0,5,0,5) };
            box.Checked += (_, _) => change(true);
            box.Unchecked += (_, _) => change(false);
            panel.Children.Add(box);
        }
        void Command(string label, System.Action action)
        {
            var button = new System.Windows.Controls.Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(11,5,11,5), Margin = new Thickness(0,4,0,4) };
            button.Click += (_, _) => action();
            panel.Children.Add(button);
        }
        void Slider(string label, double min, double max, double value, System.Action<double> change)
        {
            Text(label);
            var slider = new Slider { Minimum=min, Maximum=max, Value=value, Margin = new Thickness(0,0,0,8) };
            AutomationProperties.SetName(slider, label);
            slider.ValueChanged += (_, e) => Save(() => change(e.NewValue));
            panel.Children.Add(slider);
        }
        void Choice<T>(string label, T value, System.Action<T> change) where T : struct, Enum
        {
            Text(label);
            var combo = new ComboBox { ItemsSource = Enum.GetValues<T>(), SelectedItem = value, Margin = new Thickness(0,0,0,6) };
            AutomationProperties.SetName(combo, label);
            combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is T item) Save(() => change(item), true); };
            panel.Children.Add(combo);
        }

        Text("WiiPointer", 30);
        _headline = new TextBlock { FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,4,0,8) };
        panel.Children.Add(_headline);
        Command("Connect or reconnect", Connect);
        Command("Calibrate gyroscope", Calibrate);
        Command("Preview magnifier", ToggleLens);
        Toggle("Enable controller input", _settings.Enabled, on => Save(() => _settings.Enabled = on, true));
        Toggle("Reconnect automatically", _settings.Reconnect, on => Save(() => _settings.Reconnect = on));
        Toggle("Start with Windows", GetStartup(), SetStartup);
        Text("Pointer", 21);
        Slider("Sensitivity", 1, 60, _settings.Sensitivity, x => _settings.Sensitivity = x);
        Slider("Smoothing", 0, 120, _settings.Smoothing, x => _settings.Smoothing = x);
        Slider("Dead zone", 0, 8, _settings.DeadZone, x => _settings.DeadZone = x);
        Toggle("Invert horizontal movement", _settings.InvertX, x => Save(() => _settings.InvertX = x, true));
        Toggle("Invert vertical movement", _settings.InvertY, x => Save(() => _settings.InvertY = x, true));
        Choice("Cursor activation", _settings.Mode, x => _settings.Mode = x);
        Choice("Activation button", _settings.Clutch, x => _settings.Clutch = x);
        Text("Buttons", 21);
        foreach (var button in Enum.GetValues<Button>())
            Choice(button.ToString(), _settings.Bindings.GetValueOrDefault(button), action => _settings.Bindings[button] = action);
        var expander = new Expander { Header = "Diagnostics", Margin = new Thickness(0,12,0,8) };
        _diagnostics = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,8) };
        expander.Content = _diagnostics;
        panel.Children.Add(expander);
        Command("Restore controller defaults", () => { Save(() => _settings = new(), true); Populate(); });
        Command("Exit WiiPointer", Quit);
        Text($"Version {typeof(Program).Assembly.GetName().Version?.ToString(3)}", 12);
        _building = false;
        RefreshStatus();
    }

    private void ShowSettings() { Populate(); _window.Show(); _window.WindowState = WindowState.Normal; _window.Activate(); }

    private void Save(System.Action change, bool reset = false)
    {
        if (_building) return;
        lock (_gate)
        {
            if (reset) Cleanup();
            change();
            try { _settings.Save(SettingsPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { _detail = "Could not save settings."; Log(_detail); }
        }
    }

    private void Connect()
    {
        lock (_gate)
        {
            _connection?.Cancel();
            _connectionReady = false;
            Cleanup();
            DisconnectPointer();
            _canRetry = true;
            _connection = new CancellationTokenSource();
            var run = _connection;
            _ = Task.Run(async () => { try { await Listen(run.Token); } finally { lock (_gate) { if (ReferenceEquals(_connection,run)) _connection=null; run.Dispose(); } } });
        }
    }

    private async Task Listen(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    SetState(token, "Looking for a remote…");
                    var devices = WindowsHid.Find();
                    lock (_gate)
                    {
                        if (token.IsCancellationRequested) return;
                        _detail = devices.Count == 0 ? "No compatible HID devices detected." : string.Join(", ",devices.Select(d => d.Model));
                    }
                    if (devices.Count == 0) SetState(token, WindowsHid.HasBluetoothRadio()
                        ? "No compatible remote detected" : "Bluetooth unavailable");
                    else
                    {
                        Exception? failure = null;
                        foreach (var device in devices)
                        {
                            try
                            {
                                var clock = Stopwatch.StartNew();
                                double previous = 0;
                                await WindowsHid.Read(device, () => SetState(token, "Initializing MotionPlus…"), (sample, battery) =>
                                {
                                    lock (_gate)
                                    {
                                        if (token.IsCancellationRequested) return;
                                        _connectionReady = true;
                                        _status = "Connected";
                                        _model = device.Model;
                                        _battery = battery;
                                        double now = clock.Elapsed.TotalSeconds;
                                        double dt = previous == 0 ? 0.01 : now - previous;
                                        previous = now;
                                        if (dt <= 0) return;
                                        _pointer.Update(sample, dt, _settings);
                                        _detail = $"MotionPlus streaming • {1 / dt:0} Hz\nButtons: {sample.Buttons}\nRaw yaw/pitch/roll: {sample.Yaw:0.00}, {sample.Pitch:0.00}, {sample.Roll:0.00}\nFiltered: {_pointer.Filtered.X:0.00}, {_pointer.Filtered.Y:0.00}\nBias: {_pointer.Bias.Yaw:0.00}, {_pointer.Bias.Pitch:0.00}, {_pointer.Bias.Roll:0.00}\nSuppressed reports: {_pointer.SuppressedReports}";
                                    }
                                }, token);
                            }
                            catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException)
                            {
                                failure = ex;
                                lock (_gate)
                                {
                                    if (token.IsCancellationRequested) return;
                                    _connectionReady = false;
                                    Cleanup();
                                    DisconnectPointer();
                                }
                            }
                        }
                        if (failure is not null)
                        {
                            SetState(token, "Disconnected or unable to connect");
                            lock (_gate) if (!token.IsCancellationRequested) { _detail = failure.Message; Log(failure.Message); }
                        }
                    }
                }
                catch (Win32Exception)
                {
                    SetState(token, "Connection error");
                    lock (_gate) if (!token.IsCancellationRequested) _detail = "Windows could not enumerate HID devices.";
                }
                lock (_gate) if (!_settings.Reconnect || !_canRetry) return;
                await Task.Delay(2200, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void SetState(CancellationToken token, string state)
    {
        lock (_gate) if (!token.IsCancellationRequested) { _status = state; _battery = null; _model = ""; }
    }

    private void Calibrate()
    {
        lock (_gate)
        {
            if (_connectionReady)
            {
                try { _lens.Dispose(); _pointer.StartCalibration(); }
                catch (Win32Exception ex) { Log(ex.Message); }
            }
            else _detail = "Connect a remote before calibrating.";
        }
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        lock (_gate)
        {
            string state = _pointer.Calibrating ? "Calibrating" : _status;
            _headline.Text = state + (_model == "" ? "" : $" · {_model}") +
                (_battery is int percent ? $" · {percent}% estimated battery" : "") +
                $"\n{_pointer.CalibrationState}" + (_settings.Enabled ? "" : " · Input paused");
            _diagnostics.Text = _lensError == "" ? _detail : _lensError + "\n" + _detail;
            _tray.Text = "WiiPointer · " + (_settings.Enabled ? state : "Input paused");
            _tray.ContextMenuStrip!.Items[1].Text = state;
        }
    }

    private void Cleanup()
    {
        CloseLens();
        try { _pointer.Reset(); }
        catch (Win32Exception ex) { Log(ex.Message); }
    }

    private void DisconnectPointer()
    {
        CloseLens();
        try { _pointer.Disconnect(); }
        catch (Win32Exception ex) { Log(ex.Message); }
    }

    private void CloseLens()
    {
        if (Dispatcher.CheckAccess()) _lens.Dispose();
        else Dispatcher.BeginInvoke(_lens.Dispose);
    }

    private void ToggleLens()
    {
        _lensError = "";
        try { _lens.Toggle(); }
        catch (Win32Exception ex) { ReportLensError(ex.Message); }
    }

    private void ReportLensError(string message)
    {
        _lensError = "Magnifier: " + message;
        Log(_lensError);
    }

    private void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            string path = Path.Combine(_folder,"diagnostics.log");
            if (File.Exists(path) && new FileInfo(path).Length > 64 * 1024) File.Move(path, path + ".old", true);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex.Message); }
    }

    private static RegistryKey? RunKey(bool writable) =>
        Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable);
    private bool GetStartup()
    {
        try { using var key = RunKey(false); return key?.GetValue("WiiPointer") is string; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        { Log("Windows startup setting could not be read."); return false; }
    }
    private void SetStartup(bool enabled)
    {
        try
        {
            using var key = RunKey(true) ?? throw new IOException("Windows startup settings are unavailable.");
            if (enabled) key.SetValue("WiiPointer", $"\"{Environment.ProcessPath}\" --background");
            else key.DeleteValue("WiiPointer", false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { lock (_gate) _detail = "Could not change Windows startup."; Log("Windows startup option failed."); }
    }

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_quitting) return;
            if (e.Mode == PowerModes.Suspend)
            {
                lock (_gate) { _canRetry = false; _connection?.Cancel(); _connectionReady = false; DisconnectPointer(); _status = "Suspended"; }
            }
            else if (e.Mode == PowerModes.Resume && _settings.Reconnect) Connect();
        });
    }

    private void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        SystemEvents.PowerModeChanged -= PowerChanged;
        _refresh.Stop();
        lock (_gate) { _canRetry = false; _connection?.Cancel(); Cleanup(); }
        _tray.Visible = false;
        _tray.Icon?.Dispose();
        _tray.ContextMenuStrip?.Dispose();
        _tray.Dispose();
        Shutdown();
    }
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e) { Quit(); base.OnSessionEnding(e); }
}
