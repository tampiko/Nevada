using System.Drawing.Imaging;

namespace Nevada;

/// <summary>
/// Guarda una "foto" reciente de las ventanas, en un hilo aparte, para poder quemarlas cuando se cierran
/// (cuando Windows avisa que una ventana se cerró, ya no hay nada que capturar).
/// Usa PrintWindow, que pinta la ventana aunque esté tapada y sin incluir la nieve de encima.
/// Las capturas solo viven en memoria; nunca se guardan en disco.
/// </summary>
internal sealed class WindowSnapshots : IDisposable
{
    private sealed class Snap
    {
        public Bitmap Bmp;
        public long Ticks;
    }

    private const int MaxSnaps = 8;          // ventanas recordadas a la vez
    private const int MaxSide = 4096;        // ignora ventanas gigantes
    private const int IntervalMs = 300;      // foto de la ventana activa cada 0.3 s
    private const int OthersEvery = 5;       // y de otra ventana visible cada ~1.5 s

    private readonly object _lock = new();
    private readonly Dictionary<IntPtr, Snap> _snaps = new();
    private readonly Thread _thread;
    private volatile bool _running = true;
    private volatile IntPtr[] _candidates = Array.Empty<IntPtr>();

    public volatile bool Enabled = true;
    public volatile bool Paused;             // p. ej. mientras hay un juego en pantalla completa

    public WindowSnapshots()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Nevada.Snapshots", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>Ventanas normales visibles ahora mismo (lo actualiza el hilo de la interfaz).</summary>
    public void SetCandidates(IntPtr[] hwnds) => _candidates = hwnds;

    /// <summary>Entrega (y olvida) la última foto de esa ventana, o null si no hay.</summary>
    public Bitmap Take(IntPtr hwnd)
    {
        lock (_lock)
        {
            if (!_snaps.Remove(hwnd, out var s)) return null;
            return s.Bmp;
        }
    }

    private void Loop()
    {
        int tick = 0, rr = 0;
        while (_running)
        {
            Thread.Sleep(IntervalMs);
            try
            {
                if (!Enabled) { ClearAll(); continue; }
                if (Paused) continue;

                var cands = _candidates;
                IntPtr fg = Native.GetForegroundWindow();
                if (Array.IndexOf(cands, fg) >= 0) Capture(fg);

                if (++tick % OthersEvery == 0 && cands.Length > 0)
                {
                    rr = (rr + 1) % cands.Length;
                    if (cands[rr] != fg) Capture(cands[rr]);
                }
                Evict(cands, fg);
            }
            catch
            {
                // Una ventana que se cierra a media captura no es un problema.
            }
        }
        ClearAll();
    }

    private void Capture(IntPtr h)
    {
        if (!Native.IsWindow(h) || Native.IsIconic(h) || !Native.IsWindowVisible(h)) return;
        if (!Native.GetWindowRect(h, out var wr)) return;
        var full = wr.ToRectangle();
        if (full.Width < 50 || full.Height < 50 || full.Width > MaxSide || full.Height > MaxSide) return;

        // Rectángulo visible real (sin los bordes invisibles de Windows 10/11).
        var vis = full;
        if (Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out Native.RECT er, 16) == 0)
            vis = Rectangle.Intersect(full, er.ToRectangle());
        if (vis.Width < 50 || vis.Height < 50) return;

        var bmp = new Bitmap(full.Width, full.Height, PixelFormat.Format32bppRgb);
        bool ok;
        using (var g = Graphics.FromImage(bmp))
        {
            IntPtr hdc = g.GetHdc();
            try { ok = Native.PrintWindow(h, hdc, Native.PW_RENDERFULLCONTENT); }
            finally { g.ReleaseHdc(hdc); }
        }
        if (!ok) { bmp.Dispose(); return; }

        if (vis != full)
        {
            var crop = new Rectangle(vis.Left - full.Left, vis.Top - full.Top, vis.Width, vis.Height);
            var cropped = bmp.Clone(crop, PixelFormat.Format32bppRgb);
            bmp.Dispose();
            bmp = cropped;
        }

        Snap old;
        lock (_lock)
        {
            _snaps.TryGetValue(h, out old);
            _snaps[h] = new Snap { Bmp = bmp, Ticks = Environment.TickCount64 };
        }
        old?.Bmp.Dispose();
    }

    private void Evict(IntPtr[] cands, IntPtr fg)
    {
        var drop = new List<Bitmap>();
        lock (_lock)
        {
            long now = Environment.TickCount64;
            // Fotos de ventanas que ya no existen y que nadie reclamó en 3 s.
            foreach (var kv in _snaps.ToList())
                if (Array.IndexOf(cands, kv.Key) < 0 && now - kv.Value.Ticks > 3000)
                {
                    _snaps.Remove(kv.Key);
                    drop.Add(kv.Value.Bmp);
                }
            // Límite de memoria: se olvidan las más viejas (nunca la ventana activa).
            while (_snaps.Count > MaxSnaps)
            {
                var oldest = _snaps.Where(kv => kv.Key != fg).OrderBy(kv => kv.Value.Ticks).FirstOrDefault();
                if (oldest.Value == null) break;
                _snaps.Remove(oldest.Key);
                drop.Add(oldest.Value.Bmp);
            }
        }
        foreach (var b in drop) b.Dispose();
    }

    private void ClearAll()
    {
        List<Snap> all;
        lock (_lock)
        {
            all = _snaps.Values.ToList();
            _snaps.Clear();
        }
        foreach (var s in all) s.Bmp.Dispose();
    }

    public void Dispose() => _running = false;
}
