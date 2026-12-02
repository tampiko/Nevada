namespace Nevada;

internal sealed class TrackedWindow
{
    public IntPtr Hwnd;
    public Rectangle Rect;
    /// <summary>¿Puede acumular nieve encima? (ventanas "normales" con título).</summary>
    public bool Candidate;
}

/// <summary>Enumera las ventanas de arriba hacia abajo (orden Z) con su rectángulo real.</summary>
internal sealed class WindowTracker
{
    private readonly Dictionary<IntPtr, string> _classCache = new();
    private readonly HashSet<IntPtr> _ignore = new();
    private readonly List<TrackedWindow> _result = new();
    private readonly Native.EnumWindowsProc _callback;

    private static readonly HashSet<string> ShellClasses = new()
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
        "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
        "XamlExplorerHostIslandWindow", "Xaml_WindowedPopupClass",
    };

    public WindowTracker() => _callback = OnWindow;

    public void Ignore(IntPtr hwnd) => _ignore.Add(hwnd);
    public void ClearIgnore() => _ignore.Clear();

    public List<TrackedWindow> Scan()
    {
        _result.Clear();
        Native.EnumWindows(_callback, IntPtr.Zero);
        if (_classCache.Count > 4000) _classCache.Clear();
        return _result;
    }

    private string ClassOf(IntPtr h)
    {
        if (!_classCache.TryGetValue(h, out var cls))
            _classCache[h] = cls = Native.ClassName(h);
        return cls;
    }

    private bool OnWindow(IntPtr h, IntPtr _)
    {
        if (_ignore.Contains(h)) return true;
        if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;

        // Ventanas "ocultas" por DWM (otros escritorios virtuales, apps UWP suspendidas).
        if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0)
            return true;

        int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
        int st = Native.GetWindowLong(h, Native.GWL_STYLE);

        // Otras capas transparentes que dejan pasar el mouse (overlays de GPU, etc.) no tapan nada.
        if ((ex & Native.WS_EX_LAYERED) != 0 && (ex & Native.WS_EX_TRANSPARENT) != 0) return true;

        string cls = ClassOf(h);
        if (cls is "Progman" or "WorkerW") return true; // el escritorio

        Native.RECT r;
        if (Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out r, 16) != 0)
            if (!Native.GetWindowRect(h, out r)) return true;

        var rect = r.ToRectangle();
        if (rect.Width < 4 || rect.Height < 4) return true;

        bool tool = (ex & Native.WS_EX_TOOLWINDOW) != 0;
        bool framed = (st & Native.WS_CAPTION) == Native.WS_CAPTION || (st & Native.WS_THICKFRAME) != 0;
        bool candidate = !tool
                         && !ShellClasses.Contains(cls)
                         && (st & Native.WS_CHILD) == 0
                         && framed
                         && rect.Width >= 150 && rect.Height >= 80
                         && Native.GetWindowTextLength(h) > 0;

        _result.Add(new TrackedWindow { Hwnd = h, Rect = rect, Candidate = candidate });
        return true;
    }

    /// <summary>Rectángulos de todas las barras de tareas (una por monitor en Windows 11).</summary>
    public static List<Rectangle> Taskbars()
    {
        var list = new List<Rectangle>();
        foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            IntPtr h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero)
                if (Native.IsWindowVisible(h) && Native.GetWindowRect(h, out var r))
                    list.Add(r.ToRectangle());
        }
        return list;
    }
}
