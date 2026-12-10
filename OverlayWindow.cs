using System.Drawing.Imaging;

namespace Nevada;

/// <summary>
/// Ventana transparente que cubre un monitor completo, siempre encima,
/// que no recibe clics ni foco, y que se pinta píxel a píxel con alfa (UpdateLayeredWindow).
/// </summary>
internal sealed class OverlayWindow : Form
{
    public readonly Rectangle MonitorBounds;

    /// <summary>
    /// Normalmente la capa deja pasar todos los clics. Solo cuando el cursor está sobre un muñeco
    /// (o lo estás arrastrando) se vuelve "agarrable".
    /// </summary>
    public bool Interactive { get; private set; }

    private IntPtr _memDc, _dib, _oldObj, _bits;
    private Bitmap _bmp;
    private Graphics _g;

    public OverlayWindow(Rectangle bounds)
    {
        MonitorBounds = bounds;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        Bounds = bounds;
        Text = "Nevada";
        Cursor = Cursors.Hand;
        CreateSurface(bounds.Width, bounds.Height);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW
                          | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x0084, WM_DPICHANGED = 0x02E0, WM_MOUSEACTIVATE = 0x0021;
        const int HTTRANSPARENT = -1, HTCLIENT = 1, MA_NOACTIVATE = 3;
        if (m.Msg == WM_NCHITTEST) { m.Result = (IntPtr)(Interactive ? HTCLIENT : HTTRANSPARENT); return; }
        if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; } // nunca robar el foco
        if (m.Msg == WM_DPICHANGED) { m.Result = IntPtr.Zero; return; } // nosotros controlamos el tamaño
        base.WndProc(ref m);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    private void CreateSurface(int w, int h)
    {
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        _memDc = Native.CreateCompatibleDC(screen);
        var bi = new Native.BITMAPINFOHEADER
        {
            biSize = 40, biWidth = w, biHeight = -h, // negativo = de arriba hacia abajo
            biPlanes = 1, biBitCount = 32, biCompression = 0,
        };
        _dib = Native.CreateDIBSection(screen, ref bi, 0, out _bits, IntPtr.Zero, 0);
        Native.ReleaseDC(IntPtr.Zero, screen);
        if (_dib == IntPtr.Zero) throw new InvalidOperationException("No se pudo crear la superficie de dibujo.");
        _oldObj = Native.SelectObject(_memDc, _dib);

        // GDI+ dibuja directo en la memoria del DIB: sin copias extra por cuadro.
        _bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, _bits);
        _g = Graphics.FromImage(_bmp);
    }

    public Graphics BeginFrame()
    {
        _g.ResetTransform();
        _g.ResetClip();
        _g.Clear(Color.Transparent);
        _g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        _g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality; // bordes más finos y nítidos
        _g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        return _g;
    }

    public void Present()
    {
        if (!IsHandleCreated) return;
        _g.Flush();
        Native.GdiFlush();
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        var dst = new Native.POINT { X = MonitorBounds.Left, Y = MonitorBounds.Top };
        var size = new Native.SIZE { cx = MonitorBounds.Width, cy = MonitorBounds.Height };
        var src = new Native.POINT();
        var blend = new Native.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = Native.AC_SRC_ALPHA };
        Native.UpdateLayeredWindow(Handle, screen, ref dst, ref size, _memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
        Native.ReleaseDC(IntPtr.Zero, screen);
    }

    public void SetInteractive(bool on)
    {
        if (on == Interactive || !IsHandleCreated) return;
        Interactive = on;
        int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
        ex = on ? ex & ~Native.WS_EX_TRANSPARENT : ex | Native.WS_EX_TRANSPARENT;
        Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex);
    }

    public void BringToTop()
    {
        if (!IsHandleCreated) return;
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _g?.Dispose(); _g = null;
            _bmp?.Dispose(); _bmp = null;
        }
        if (_memDc != IntPtr.Zero)
        {
            Native.SelectObject(_memDc, _oldObj);
            Native.DeleteObject(_dib);
            Native.DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }
        base.Dispose(disposing);
    }
}
