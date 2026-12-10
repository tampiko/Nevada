using System.Drawing.Drawing2D;

namespace Nevada;

/// <summary>
/// Primitivas de dibujo compartidas (muñeco, barredora, changos). Todo se dibuja en "unidades"
/// después de ScaleTransform, igual que los prototipos web, así que los números coinciden 1 a 1.
/// Reutiliza una brocha y una pluma para no crear objetos en cada figura.
/// </summary>
internal static class Gfx
{
    private static readonly SolidBrush B = new(Color.White);
    private static readonly Pen P = new(Color.Black, 1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    /// <summary>Multiplica la opacidad de todo lo que se dibuje (para desvanecer).</summary>
    public static float Alpha = 1f;

    private static Color A(Color c) => Alpha >= 0.999f ? c : Color.FromArgb((int)(c.A * Alpha), c);

    public static Color Rgb(int r, int g, int b, int a = 255) => Color.FromArgb(a, r, g, b);

    public static Color Darken(Color c, float f) =>
        Color.FromArgb(c.A, (int)(c.R * (1 - f)), (int)(c.G * (1 - f)), (int)(c.B * (1 - f)));

    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static Brush Br(Color c) { B.Color = A(c); return B; }
    private static Pen Pn(Color c, float w) { P.Color = A(c); P.Width = w; return P; }

    public static void Ell(Graphics g, float cx, float cy, float rx, float ry, Color fill, Color? rim = null, float rimW = 0.9f)
    {
        rx = Math.Max(0.01f, rx);
        ry = Math.Max(0.01f, ry);
        if (rim is Color r) g.DrawEllipse(Pn(r, rimW), cx - rx, cy - ry, rx * 2, ry * 2);
        g.FillEllipse(Br(fill), cx - rx, cy - ry, rx * 2, ry * 2);
    }

    /// <summary>Elipse girada (ángulo en radianes).</summary>
    public static void EllR(Graphics g, float cx, float cy, float rx, float ry, float angle, Color fill, Color? rim = null, float rimW = 0.8f)
    {
        var s = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(angle * 180f / MathF.PI);
        Ell(g, 0, 0, rx, ry, fill, rim, rimW);
        g.Restore(s);
    }

    /// <summary>Rectángulo girado alrededor de (cx, cy) (ángulo en radianes); x, y relativos a ese punto.</summary>
    public static void RectR(Graphics g, float cx, float cy, float angle, float x, float y, float w, float h, Color fill)
    {
        var s = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(angle * 180f / MathF.PI);
        g.FillRectangle(Br(fill), x, y, w, h);
        g.Restore(s);
    }

    public static void Rect(Graphics g, float x, float y, float w, float h, Color fill) => g.FillRectangle(Br(fill), x, y, w, h);

    public static void Poly(Graphics g, PointF[] pts, Color? fill, Color? rim = null, float rimW = 0.8f)
    {
        if (rim is Color r) g.DrawPolygon(Pn(r, rimW), pts);
        if (fill is Color f) g.FillPolygon(Br(f), pts);
    }

    public static void Line(Graphics g, float x0, float y0, float x1, float y1, Color c, float w) =>
        g.DrawLine(Pn(c, w), x0, y0, x1, y1);

    public static void StrokeRect(Graphics g, float x, float y, float w, float h, Color c, float lw) =>
        g.DrawPolygon(Pn(c, lw), new[] { new PointF(x, y), new PointF(x + w, y), new PointF(x + w, y + h), new PointF(x, y + h) });

    public static void RoundRect(Graphics g, float x, float y, float w, float h, float r, Color fill, Color? rim = null, float rimW = 0.6f)
    {
        r = Math.Min(r, Math.Min(w, h) / 2);
        using var path = new GraphicsPath();
        float d = r * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        if (rim is Color rc) g.DrawPath(Pn(rc, rimW), path);
        g.FillPath(Br(fill), path);
    }

    /// <summary>Media elipse superior (gorros, montones).</summary>
    public static void HalfEllipseTop(Graphics g, float cx, float baseY, float rx, float ry, Color fill) =>
        g.FillPie(Br(fill), cx - rx, baseY - ry, rx * 2, ry * 2, 180, 180);

    public static void AddQuad(GraphicsPath path, PointF p0, PointF q, PointF p2)
    {
        var c1 = new PointF(p0.X + 2f / 3 * (q.X - p0.X), p0.Y + 2f / 3 * (q.Y - p0.Y));
        var c2 = new PointF(p2.X + 2f / 3 * (q.X - p2.X), p2.Y + 2f / 3 * (q.Y - p2.Y));
        path.AddBezier(p0, c1, c2, p2);
    }

    public static void QuadStroke(Graphics g, PointF p0, PointF q, PointF p2, Color c, float w)
    {
        using var path = new GraphicsPath();
        AddQuad(path, p0, q, p2);
        g.DrawPath(Pn(c, w), path);
    }

    public static void FillPath(Graphics g, GraphicsPath path, Color fill, Color? rim = null, float rimW = 0.7f)
    {
        if (rim is Color r) g.DrawPath(Pn(r, rimW), path);
        g.FillPath(Br(fill), path);
    }

    public static void PathStroke(Graphics g, GraphicsPath path, Color c, float w) => g.DrawPath(Pn(c, w), path);

    /// <summary>Rectángulo con degradado lineal (vertical u horizontal), sin repetir el patrón.</summary>
    public static void GradRect(Graphics g, RectangleF r, Color c0, Color c1, bool vertical)
    {
        if (r.Width < 0.01f || r.Height < 0.01f) return;
        var p0 = vertical ? new PointF(r.Left, r.Top - 0.6f) : new PointF(r.Left - 0.6f, r.Top);
        var p1 = vertical ? new PointF(r.Left, r.Bottom + 0.6f) : new PointF(r.Right + 0.6f, r.Top);
        using var lg = new LinearGradientBrush(p0, p1, A(c0), A(c1));
        g.FillRectangle(lg, r.X, r.Y, r.Width, r.Height);
    }

    /// <summary>Rellena una figura con degradado entre dos puntos.</summary>
    public static void GradPath(Graphics g, GraphicsPath path, PointF p0, PointF p1, Color c0, Color c1)
    {
        using var lg = new LinearGradientBrush(p0, p1, A(c0), A(c1));
        g.FillPath(lg, path);
    }

    public static PointF Bez(PointF[] P, float t)
    {
        float u = 1 - t;
        return new PointF(
            u * u * u * P[0].X + 3 * u * u * t * P[1].X + 3 * u * t * t * P[2].X + t * t * t * P[3].X,
            u * u * u * P[0].Y + 3 * u * u * t * P[1].Y + 3 * u * t * t * P[2].Y + t * t * t * P[3].Y);
    }

    /// <summary>Trazo que se adelgaza a lo largo de una Bézier (brazos, piernas, colas, ramitas). Regresa los puntos centrales.</summary>
    public static PointF[] Taper(Graphics g, PointF[] P, float w0, float w1, Color fill, Color? rim = null, int n = 16)
    {
        var pts = new PointF[n + 1];
        for (int i = 0; i <= n; i++) pts[i] = Bez(P, i / (float)n);
        var poly = new PointF[(n + 1) * 2];
        for (int i = 0; i <= n; i++)
        {
            var a = pts[Math.Max(0, i - 1)];
            var b = pts[Math.Min(n, i + 1)];
            float dx = b.X - a.X, dy = b.Y - a.Y, d = MathF.Sqrt(dx * dx + dy * dy);
            if (d < 1e-4f) d = 1;
            dx /= d; dy /= d;
            float w = Lerp(w0, w1, i / (float)n) / 2;
            poly[i] = new PointF(pts[i].X - dy * w, pts[i].Y + dx * w);
            poly[poly.Length - 1 - i] = new PointF(pts[i].X + dy * w, pts[i].Y - dx * w);
        }
        Poly(g, poly, fill, rim);
        Ell(g, pts[0].X, pts[0].Y, w0 / 2, w0 / 2, fill);
        Ell(g, pts[n].X, pts[n].Y, w1 / 2, w1 / 2, fill);
        return pts;
    }

    public static PointF[] Straight(float x0, float y0, float x1, float y1, float bend = 0)
    {
        // Bézier recta (o un poco curva hacia un lado con "bend")
        float dx = x1 - x0, dy = y1 - y0, d = MathF.Sqrt(dx * dx + dy * dy);
        if (d < 1e-4f) d = 1;
        float nx = -dy / d * bend, ny = dx / d * bend;
        return new[]
        {
            new PointF(x0, y0),
            new PointF(Lerp(x0, x1, 0.33f) + nx, Lerp(y0, y1, 0.33f) + ny),
            new PointF(Lerp(x0, x1, 0.66f) + nx, Lerp(y0, y1, 0.66f) + ny),
            new PointF(x1, y1),
        };
    }
}

/// <summary>
/// Silueta unificada: todas las partes (cuerpo, cabeza, patas, cola) se juntan en UNA sola figura,
/// así el contorno solo aparece por fuera y no se notan las uniones entre piezas.
/// Todas las figuras se agregan con la misma orientación para que se sumen (relleno "Winding").
/// </summary>
internal sealed class Silhouette : IDisposable
{
    public readonly GraphicsPath Path = new() { FillMode = FillMode.Winding };

    public void Ellipse(float cx, float cy, float rx, float ry, float rot = 0, int n = 30)
    {
        if (rx <= 0.02f || ry <= 0.02f) return;
        var pts = new PointF[n];
        float c = MathF.Cos(rot), s = MathF.Sin(rot);
        for (int i = 0; i < n; i++)
        {
            float a = i * MathF.Tau / n, x = rx * MathF.Cos(a), y = ry * MathF.Sin(a);
            pts[i] = new PointF(cx + x * c - y * s, cy + x * s + y * c);
        }
        Add(pts);
    }

    /// <summary>Trazo que se adelgaza (pata, cola, brazo), con extremos redondos. Regresa la línea central.</summary>
    public PointF[] Taper(PointF[] P, float w0, float w1, int n = 16)
    {
        var pts = new PointF[n + 1];
        for (int i = 0; i <= n; i++) pts[i] = Gfx.Bez(P, i / (float)n);
        var poly = new PointF[(n + 1) * 2];
        for (int i = 0; i <= n; i++)
        {
            var a = pts[Math.Max(0, i - 1)];
            var b = pts[Math.Min(n, i + 1)];
            float dx = b.X - a.X, dy = b.Y - a.Y, d = MathF.Sqrt(dx * dx + dy * dy);
            if (d < 1e-4f) d = 1;
            dx /= d; dy /= d;
            float w = Gfx.Lerp(w0, w1, i / (float)n) / 2;
            poly[i] = new PointF(pts[i].X - dy * w, pts[i].Y + dx * w);
            poly[poly.Length - 1 - i] = new PointF(pts[i].X + dy * w, pts[i].Y - dx * w);
        }
        Add(poly);
        Ellipse(pts[0].X, pts[0].Y, w0 / 2, w0 / 2, 0, 16);
        Ellipse(pts[n].X, pts[n].Y, w1 / 2, w1 / 2, 0, 16);
        return pts;
    }

    /// <summary>Figura con orillas curvas: lista de curvas cuadráticas (p0, control, p1) encadenadas.</summary>
    public void Curved(params PointF[] pts)
    {
        // pts: p0, c0, p1, c1, p2, ... (cerrada al final)
        var outp = new List<PointF>();
        for (int i = 0; i + 2 < pts.Length + 1; i += 2)
        {
            var p0 = pts[i];
            var c = pts[(i + 1) % pts.Length];
            var p1 = pts[(i + 2) % pts.Length];
            for (int k = 0; k < 8; k++)
            {
                float t = k / 8f, u = 1 - t;
                outp.Add(new PointF(u * u * p0.X + 2 * u * t * c.X + t * t * p1.X, u * u * p0.Y + 2 * u * t * c.Y + t * t * p1.Y));
            }
        }
        Add(outp.ToArray());
    }

    public void Poly(PointF[] pts) => Add((PointF[])pts.Clone());

    private void Add(PointF[] pts)
    {
        if (pts.Length < 3) return;
        float area = 0;
        for (int i = 0; i < pts.Length; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Length];
            area += a.X * b.Y - b.X * a.Y;
        }
        if (area < 0) Array.Reverse(pts);
        Path.AddPolygon(pts);
    }

    public RectangleF Bounds => Path.GetBounds();

    public void Dispose() => Path.Dispose();
}

internal static class Shade
{
    /// <summary>Rellena la silueta con contorno solo por fuera y aplica el sombreado (recortado a la silueta).</summary>
    public static void Body(Graphics g, Silhouette s, Color fill, Color rim, float rimW, Action<RectangleF> shading = null)
    {
        Gfx.PathStroke(g, s.Path, rim, rimW * 2);
        Gfx.FillPath(g, s.Path, fill);
        if (shading == null) return;
        var st = g.Save();
        g.SetClip(s.Path, CombineMode.Intersect);
        shading(s.Bounds);
        g.Restore(st);
    }

    /// <summary>Degradado vertical en una franja del rectángulo (from/to: 0 = arriba, 1 = abajo).</summary>
    public static void VBand(Graphics g, RectangleF r, float from, float to, Color top, Color bottom)
    {
        float y0 = r.Top + r.Height * from, y1 = r.Top + r.Height * to;
        if (y1 - y0 < 0.05f) return;
        Gfx.GradRect(g, new RectangleF(r.Left - 1, y0, r.Width + 2, y1 - y0), top, bottom, vertical: true);
    }

    /// <summary>Mancha difuminada (sin orilla dura): varias elipses translúcidas que se van cerrando.</summary>
    public static void Soft(Graphics g, float cx, float cy, float rx, float ry, Color c, int layers = 9, float rot = 0)
    {
        // capas cada vez más chicas; la orilla queda casi transparente y el centro con el color completo
        layers = Math.Max(layers, 6);
        float a = Math.Min(0.9f, c.A / 255f);
        float per = 1 - MathF.Pow(1 - a, 1f / layers);
        var lc = Color.FromArgb((int)(per * 255), c);
        for (int i = 0; i < layers; i++)
        {
            float f = 1f - i * (0.68f / layers);
            if (rot == 0) Gfx.Ell(g, cx, cy, rx * f, ry * f, lc);
            else Gfx.EllR(g, cx, cy, rx * f, ry * f, rot, lc);
        }
    }

    /// <summary>Textura de pelo: muchos trazos cortos y finos, en posiciones fijas (no "bailan" entre cuadros).</summary>
    public static void Fur(Graphics g, RectangleF r, int seed, int count, Color c, float len, float angle, float w)
    {
        uint h = (uint)(seed * 2654435761u + 12345);
        float Next() { h ^= h << 13; h ^= h >> 17; h ^= h << 5; return (h & 0xFFFFFF) / (float)0x1000000; }
        for (int i = 0; i < count; i++)
        {
            float x = r.Left + Next() * r.Width, y = r.Top + Next() * r.Height;
            float a = angle + (Next() - 0.5f) * 0.6f, l = len * (0.6f + Next() * 0.8f);
            Gfx.Line(g, x, y, x + MathF.Cos(a) * l, y + MathF.Sin(a) * l, c, w);
        }
    }
}
