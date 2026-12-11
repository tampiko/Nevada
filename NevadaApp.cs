using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace Nevada;

/// <summary>Arranque, ícono en la bandeja, bucle de animación y capas por monitor.</summary>
internal sealed class NevadaApp : ApplicationContext
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly World _world = new();
    private readonly Settings _settings = Settings.Load();
    private SettingsForm _settingsForm;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _last;
    private float _topmostTimer, _fullscreenTimer;
    private volatile bool _displaysChanged;
    private int _errors;

    // actualizaciones
    private readonly System.Windows.Forms.Timer _updateTimer;
    private ToolStripMenuItem _updateItem;
    private UpdateInfo _pendingUpdate;
    private bool _checking, _installing;

    // arrastrar muñecos
    private Snowman _dragging;
    private OverlayWindow _dragOverlay;

    public NevadaApp()
    {
        ApplySettings();
        BuildOverlays();
        _world.Prefill();

        _tray = new NotifyIcon
        {
            Icon = MakeIcon(),
            Text = "Nevada ❄",
            Visible = true,
            ContextMenuStrip = BuildMenu(),
        };
        _tray.DoubleClick += (_, _) => ShowSettings();

        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;

        _timer = new System.Windows.Forms.Timer { Interval = 33 }; // ~30 cuadros por segundo
        _timer.Tick += Tick;
        _timer.Start();

        // Primera revisión a los 20 s de arrancar; luego se revisa cada 10 min si ya pasaron 12 h.
        _updateTimer = new System.Windows.Forms.Timer { Interval = 20_000 };
        _updateTimer.Tick += (_, _) =>
        {
            _updateTimer.Interval = 10 * 60_000;
            if (_settings.CheckUpdates && DateTime.UtcNow - _settings.LastUpdateCheck > TimeSpan.FromHours(12))
                _ = CheckForUpdatesAsync(manual: false);
        };
        _updateTimer.Start();
        _tray.BalloonTipClicked += (_, _) => { if (_pendingUpdate != null) _ = InstallUpdateAsync(); };
    }

    private void OnDisplaysChanged(object sender, EventArgs e) => _displaysChanged = true;

    private void BuildOverlays()
    {
        EndDrag();
        foreach (var m in _world.Monitors)
        {
            m.Overlay.Close();
            m.Overlay.Dispose();
        }

        var list = new List<(Rectangle, float, OverlayWindow)>();
        foreach (var screen in Screen.AllScreens)
        {
            var b = screen.Bounds;
            var overlay = new OverlayWindow(b);
            overlay.MouseDown += OnOverlayMouseDown;
            overlay.MouseUp += (_, _) => EndDrag();
            overlay.MouseCaptureChanged += (_, _) => { if (_dragOverlay != null && !_dragOverlay.Capture) EndDrag(); };
            overlay.Show();
            list.Add((b, Native.ScaleFor(b), overlay));
        }
        _world.SetMonitors(list);
    }

    private void Tick(object sender, EventArgs e)
    {
        try
        {
            double now = _clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(0.1, now - _last);
            _last = now;

            if (_displaysChanged)
            {
                _displaysChanged = false;
                BuildOverlays();
            }

            UpdateDragAndHover();
            _world.Update(dt);

            _fullscreenTimer -= dt;
            if (_fullscreenTimer <= 0) { _fullscreenTimer = 0.5f; UpdateFullscreen(); }

            _topmostTimer -= dt;
            if (_topmostTimer <= 0)
            {
                _topmostTimer = 1f; // si alguien (p. ej. la barra de tareas) se puso encima, volvemos arriba
                foreach (var m in _world.Monitors) m.Overlay.BringToTop();
            }

            foreach (var m in _world.Monitors)
            {
                if (m.Hidden)
                {
                    if (!m.ClearedWhileHidden)
                    {
                        m.Overlay.BeginFrame();
                        m.Overlay.Present();
                        m.ClearedWhileHidden = true;
                    }
                    continue;
                }
                m.ClearedWhileHidden = false;
                var g = m.Overlay.BeginFrame();
                _world.Render(m, g);
                m.Overlay.Present();
            }
        }
        catch (Exception ex)
        {
            _errors++;
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "nevada-error.log"), $"{DateTime.Now:s} {ex}\n\n");
            }
            catch { }
            if (_errors == 30)
            {
                _timer.Stop();
                MessageBox.Show("Nevada encontró errores repetidos y se detuvo.\nRevisa %TEMP%\\nevada-error.log",
                    "Nevada", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ExitThread();
            }
        }
    }

    // ---------------------------------------------------------------- arrastrar muñecos

    private static Point CursorPos()
    {
        Native.GetCursorPos(out var p);
        return new Point(p.X, p.Y);
    }

    private void OnOverlayMouseDown(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !_settings.DragEnabled) return;
        var pt = CursorPos();
        var sm = _world.SnowmanAt(pt);
        if (sm == null) return;
        _dragging = sm;
        _dragOverlay = (OverlayWindow)sender;
        _dragOverlay.Capture = true; // sigue recibiendo el mouse aunque pases al otro monitor
        sm.Grab(pt);
    }

    private void EndDrag()
    {
        if (_dragging == null) return;
        var sm = _dragging;
        var ov = _dragOverlay;
        _dragging = null;
        _dragOverlay = null;
        sm.Release();
        if (ov != null && !ov.IsDisposed) ov.Capture = false;
    }

    /// <summary>La capa solo atrapa el mouse cuando estás encima de un muñeco o arrastrándolo.</summary>
    private void UpdateDragAndHover()
    {
        var pt = CursorPos();
        if (_dragging != null)
        {
            if ((Native.GetAsyncKeyState(Native.VK_LBUTTON) & 0x8000) == 0 || _dragging.Gone) EndDrag();
            else _dragging.DragTo(pt);
        }

        Snowman hover = _dragging == null && _settings.DragEnabled ? _world.SnowmanAt(pt) : null;
        foreach (var m in _world.Monitors)
        {
            bool on = !m.Hidden && ((_dragging != null && m.Overlay == _dragOverlay)
                                    || (hover != null && m.Bounds.Contains(pt)));
            m.Overlay.SetInteractive(on);
        }
    }

    /// <summary>Si hay un juego o video en pantalla completa, escondemos la nieve de ese monitor.</summary>
    private void UpdateFullscreen()
    {
        IntPtr fg = Native.GetForegroundWindow();
        Rectangle fr = Rectangle.Empty;
        if (fg != IntPtr.Zero)
        {
            string cls = Native.ClassName(fg);
            // Una ventana maximizada normal NO cuenta; solo las de pantalla completa (juegos, F11, videos).
            if (cls is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                && !Native.IsZoomed(fg))
            {
                Native.RECT r;
                if (Native.DwmGetWindowAttribute(fg, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out r, 16) == 0
                    || Native.GetWindowRect(fg, out r))
                    fr = r.ToRectangle();
            }
        }
        foreach (var m in _world.Monitors)
            m.Hidden = !fr.IsEmpty && fr.Contains(m.Bounds);
    }

    // ---------------------------------------------------------------- menú

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();

        _updateItem = new ToolStripMenuItem("Actualizar Nevada") { Visible = false, Font = new Font(menu.Font, FontStyle.Bold) };
        _updateItem.Click += (_, _) => _ = InstallUpdateAsync();
        menu.Items.Add(_updateItem);

        var settings = new ToolStripMenuItem("Configuración…") { Font = new Font(menu.Font, FontStyle.Bold) };
        settings.Click += (_, _) => ShowSettings();
        menu.Items.Add(settings);

        var snowing = new ToolStripMenuItem("Nevando") { Checked = _settings.Snowing, CheckOnClick = true };
        snowing.CheckedChanged += (_, _) =>
        {
            _settings.Snowing = snowing.Checked;
            _settings.Save();
            ApplySettings();
        };
        menu.Items.Add(snowing);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Hacer un muñeco de nieve ahora", null, (_, _) => _world.TrySpawnSnowman(true));
        menu.Items.Add("Pasar la barredora ahora", null, (_, _) => _world.SendPlowNow());
        menu.Items.Add("Llamar a los changos", null, (_, _) => _world.SpawnMonkeys());
        menu.Items.Add("Mandar el ovni ahora", null, (_, _) => _world.SpawnUfo());
        menu.Items.Add("Llamar a los gatos", null, (_, _) =>
        {
            if (!_world.TrySpawnCat(true))
                _tray.ShowBalloonTip(4000, "Nevada", "Los gatos solo vienen si alguna ventana tiene nieve en su borde.", ToolTipIcon.Info);
        });
        menu.Items.Add("Derretir toda la nieve", null, (_, _) => _world.MeltEverything());

        menu.Items.Add(new ToolStripSeparator());
        var startup = new ToolStripMenuItem("Iniciar con Windows") { Checked = IsStartupEnabled() };
        startup.Click += (_, _) =>
        {
            SetStartup(!startup.Checked);
            startup.Checked = IsStartupEnabled();
        };
        menu.Items.Add(startup);

        menu.Items.Add("Buscar actualizaciones", null, (_, _) => _ = CheckForUpdatesAsync(manual: true));

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir", null, (_, _) => ExitThread());
        return menu;
    }

    // ---------------------------------------------------------------- actualizaciones

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (_checking || _installing) return;
        _checking = true;
        try
        {
            var info = await Updater.CheckAsync();
            _settings.LastUpdateCheck = DateTime.UtcNow;
            _settings.Save();

            if (info == null)
            {
                if (manual)
                    _tray.ShowBalloonTip(5000, "Nevada", $"Ya tienes la versión más reciente ({Updater.Current.ToString(3)}).", ToolTipIcon.Info);
                return;
            }

            bool isNew = _pendingUpdate == null || _pendingUpdate.Version != info.Version;
            _pendingUpdate = info;
            _updateItem.Text = $"Actualizar a la versión {info.Version.ToString(3)}";
            _updateItem.Visible = true;
            _tray.Text = "Nevada ❄ (hay una actualización)";
            if (isNew || manual)
                _tray.ShowBalloonTip(10000, "Nueva versión de Nevada",
                    $"Ya está disponible la versión {info.Version.ToString(3)}. Haz clic aquí para actualizar.", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            if (manual)
                _tray.ShowBalloonTip(5000, "Nevada", "No se pudo revisar si hay actualizaciones. Revisa tu conexión.", ToolTipIcon.Warning);
            Log(ex);
        }
        finally
        {
            _checking = false;
        }
    }

    private async Task InstallUpdateAsync()
    {
        var info = _pendingUpdate;
        if (info == null || _installing) return;

        if (info.InstallerUrl == null)
        {
            // El release no trae instalador: abrimos la página para descargarlo a mano.
            Process.Start(new ProcessStartInfo(info.PageUrl) { UseShellExecute = true });
            return;
        }

        var answer = MessageBox.Show(
            $"¿Descargar e instalar Nevada {info.Version.ToString(3)}?\n\nLa nieve se cerrará un momento y volverá a abrirse sola.",
            "Actualizar Nevada", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        _installing = true;
        _updateItem.Enabled = false;
        _updateItem.Text = "Descargando actualización…";
        try
        {
            string setup = await Updater.DownloadAsync(info);

            // Soltamos el candado antes de lanzar el instalador para que no nos encuentre abiertos.
            Program.ReleaseSingleInstance();
            Process.Start(new ProcessStartInfo(setup, "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = true });
            ExitThread();
        }
        catch (Exception ex)
        {
            Log(ex);
            _installing = false;
            _updateItem.Enabled = true;
            _updateItem.Text = $"Actualizar a la versión {info.Version.ToString(3)}";
            MessageBox.Show("No se pudo descargar la actualización. Intenta más tarde.", "Nevada",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static void Log(Exception ex)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "nevada-error.log"), $"{DateTime.Now:s} {ex}\n\n");
        }
        catch { }
    }

    private void ApplySettings()
    {
        _world.BaseIntensity = _settings.Density;
        _world.NaturalVariation = _settings.NaturalVariation;
        _world.Snowing = _settings.Snowing;
        _world.PlowEnabled = _settings.PlowEnabled;
        _world.BurnEnabled = _settings.BurnEnabled;
        _world.CatEnabled = _settings.CatEnabled;
        _world.MonkeysEnabled = _settings.MonkeysEnabled;
        _world.UfoEnabled = _settings.UfoEnabled;
        _world.BurnStyle = _settings.BurnStyle;
        _world.BurnDuration = _settings.BurnDuration;
    }

    private void ShowSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            return;
        }
        _settingsForm = new SettingsForm(_settings, ApplySettings);
        _settingsForm.Show();
    }

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("Nevada") != null;
    }

    private static void SetStartup(bool enable)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
        if (enable) key.SetValue("Nevada", $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue("Nevada", false);
    }

    private static Icon MakeIcon()
    {
        // El ícono viene incrustado en varios tamaños (16 a 256 px); Windows toma el que le toca a la bandeja.
        try
        {
            using var stream = typeof(NevadaApp).Assembly.GetManifestResourceStream("Nevada.nevada.ico");
            if (stream != null) return new Icon(stream, SystemInformation.SmallIconSize);
        }
        catch { }
        return MakeFallbackIcon();
    }

    private static Icon MakeFallbackIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(255, 40, 90, 170));
            g.FillEllipse(bg, 1, 1, 30, 30);
            using var pen = new Pen(Color.White, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            for (int i = 0; i < 6; i++)
            {
                float a = i * MathF.PI / 3f;
                float cx = MathF.Cos(a), cy = MathF.Sin(a);
                g.DrawLine(pen, 16, 16, 16 + cx * 11, 16 + cy * 11);
                float bx = 16 + cx * 6.5f, by = 16 + cy * 6.5f;
                g.DrawLine(pen, bx, by, bx + MathF.Cos(a + 0.8f) * 3.5f, by + MathF.Sin(a + 0.8f) * 3.5f);
                g.DrawLine(pen, bx, by, bx + MathF.Cos(a - 0.8f) * 3.5f, by + MathF.Sin(a - 0.8f) * 3.5f);
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        _updateTimer?.Stop();
        _world.Dispose();
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        _tray.Visible = false;
        _tray.Dispose();
        foreach (var m in _world.Monitors)
        {
            m.Overlay.Close();
            m.Overlay.Dispose();
        }
        base.ExitThreadCore();
    }
}
