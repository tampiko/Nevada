using System.Drawing.Drawing2D;

namespace Nevada;

/// <summary>
/// Barredora que recorre TODOS los monitores por encima de la barra de tareas y se lleva la nieve.
/// Entra por la orilla más cercana al monitor con más nieve y cruza hasta salir por el otro extremo.
/// Los muñecos que estén en su camino salen corriendo.
/// </summary>
internal sealed class Plow
{
    public bool Done { get; private set; }
    public float Speed { get; }

    private float _x, _y;      // centro del vehículo y suelo bajo él (coordenadas de pantalla)
    private readonly int _dir; // 1 = hacia la derecha, -1 = hacia la izquierda
    private float _k;          // escala (cambia suave al pasar a un monitor con otro DPI)
    private readonly float _spanLeft, _spanRight;
    private float _pushed;     // nieve juntada frente a la pala
    private float _t, _sprayAcc;
    private float _bladePrev;

    /// <summary>Tamaño de la barredora respecto al dibujo base (52 unidades de largo).</summary>
    private const float Size = 1.5f;

    private const float BladeFront = 36f; // distancia del centro a la punta de la pala (en unidades k)

    public Plow(World world, MonitorInfo fullest)
    {
        _spanLeft = world.Monitors.Min(m => m.Bounds.Left);
        _spanRight = world.Monitors.Max(m => m.Bounds.Right);

        // Si el monitor más lleno está a la izquierda, entra por la izquierda y va a la derecha (y viceversa).
        float c = fullest.Bounds.Left + fullest.Bounds.Width / 2f, span = (_spanLeft + _spanRight) / 2f;
        _dir = MathF.Abs(c - span) < 2 ? (Rng.Chance(0.5f) ? 1 : -1) : (c < span ? 1 : -1);

        var entry = world.Monitors
            .OrderBy(m => _dir > 0 ? m.Bounds.Left : -m.Bounds.Right)
            .ThenBy(m => m == fullest ? 0 : 1)
            .First();
        _k = entry.Scale * Size;
        _y = entry.Ground.Top;
        Speed = Rng.Range(70f, 105f) * _k;
        _x = _dir > 0 ? _spanLeft - 45 * _k : _spanRight + 45 * _k;
        _bladePrev = Blade;
    }

    private float Blade => _x + _dir * BladeFront * _k;

    public RectangleF Bounds => new(_x - 130 * _k, _y - 62 * _k, 260 * _k, 66 * _k);

    public void Update(float dt, World world, List<Snowman> snowmen)
    {
        _t += dt;
        _x += _dir * Speed * dt;

        // Suelo y escala del monitor en el que va; cambian suave (como subir o bajar un escalón).
        var under = world.GroundAt(_x, _y);
        if (under != null)
        {
            _y += (under.Top - _y) * Math.Min(1f, dt * 8f);
            _k += (under.Scale * Size - _k) * Math.Min(1f, dt * 4f);
        }

        // Raspa la nieve entre la posición anterior de la pala y la nueva, en el monitor que toque.
        float blade = Blade;
        float a = MathF.Min(_bladePrev, blade), b = MathF.Max(_bladePrev, blade);
        foreach (var m in world.Monitors)
        {
            var g = m.Ground;
            if (MathF.Abs(g.Top - _y) > 120 * _k) continue; // monitores apilados: solo el suelo por el que va
            int i0 = Math.Max(0, (int)a - g.Left), i1 = Math.Min(g.Width - 1, (int)b - g.Left);
            for (int i = i0; i <= i1; i++)
            {
                _pushed += g.H[i];
                g.H[i] = 0;
            }
        }
        _bladePrev = blade;

        // Parte de lo juntado se derrama a los lados (si no, el montón crecería sin fin).
        _pushed -= _pushed * Math.Min(1f, 0.35f * dt);

        // Nieve que sale volando de la pala.
        if (_pushed > 150)
        {
            _sprayAcc += dt * Math.Min(30f, _pushed / 60f);
            var (w, h) = PileSize();
            while (_sprayAcc >= 1)
            {
                _sprayAcc -= 1;
                float px = blade + _dir * Rng.F() * w;
                world.AddPowder(px, _y - Rng.F() * h,
                    _dir * Rng.Range(40f, 130f) * _k, -Rng.Range(80f, 190f) * _k, _k);
            }
        }

        // Muñecos: los que pueden, corren; los que apenas eran un montoncito, se van con la nieve.
        foreach (var sm in snowmen)
        {
            if (MathF.Abs(sm.GroundY - _y) > 120 * _k) continue;
            float ahead = _dir * (sm.X - blade);
            if (sm.Fragile)
            {
                if (ahead < 4 * _k) { sm.Scoop(); _pushed += 400 * _k; }
            }
            else if (!sm.IsFleeing && ahead > -10 * _k && ahead < 420 * _k)
            {
                sm.Flee(_dir, Speed);
            }
        }

        // Terminó cuando ya salió por completo del último monitor.
        float rear = _x - _dir * 40 * _k;
        if (_dir > 0 ? rear > _spanRight + 10 : rear < _spanLeft - 10) Done = true;
    }

    private (float w, float h) PileSize()
    {
        float r = MathF.Sqrt(Math.Max(0, _pushed));
        return (8 * _k + r * 0.8f, Math.Min(20 * _k, 2 * _k + r * 0.45f));
    }

    // ---------------------------------------------------------------- dibujo
    // Estilo más realista: carrocería como una sola pieza con reflejos de pintura, vidrio que refleja el cielo,
    // pala de acero con brillo metálico, llantas con volumen y nieve acumulada encima. Sin contornos de caricatura.
    // En unidades (ScaleTransform(dir·k, k)), mirando a la derecha, piso en y = 0.

    private static readonly Color Paint = Gfx.Rgb(236, 158, 24), PaintHi = Gfx.Rgb(255, 214, 120), PaintShadow = Gfx.Rgb(150, 86, 6);
    private static readonly Color PaintRim = Gfx.Rgb(120, 70, 8, 200);
    private static readonly Color DarkMetal = Gfx.Rgb(46, 48, 54), MidMetal = Gfx.Rgb(92, 98, 108);
    private static readonly Color SteelD = Gfx.Rgb(96, 106, 118), SteelM = Gfx.Rgb(170, 180, 192), SteelL = Gfx.Rgb(226, 232, 238);
    private static readonly Color SnowW = Gfx.Rgb(250, 252, 255), SnowShade = Gfx.Rgb(196, 212, 234);

    public void Draw(Graphics g)
    {
        float k = _k;
        var saved = g.Save();
        g.TranslateTransform(_x, _y);
        g.ScaleTransform(_dir * k, k); // el dibujo está hecho mirando a la derecha

        Shade.Soft(g, 0, 0.6f, 36, 3, Gfx.Rgb(20, 26, 40, 110));     // sombra en el piso

        // humo del escape (suave)
        for (int i = 0; i < 4; i++)
        {
            float life = (_t * 1.1f + i / 4f) % 1f, r = 2.2f + life * 7f;
            Shade.Soft(g, -29 - life * 11, -41 - life * 18, r, r, Gfx.Rgb(140, 142, 150, (int)(120 * (1 - life))), 6);
        }
        // escape cromado
        Gfx.GradRect(g, new RectangleF(-30.8f, -41, 2.8f, 19), Gfx.Rgb(110, 114, 122), Gfx.Rgb(220, 224, 230), vertical: false);
        Gfx.GradRect(g, new RectangleF(-29.4f, -41, 1.4f, 19), Gfx.Rgb(220, 224, 230), Gfx.Rgb(120, 124, 132), vertical: false);
        Gfx.RoundRect(g, -31.2f, -42, 3.6f, 1.6f, 0.6f, Gfx.Rgb(70, 72, 78));

        // ---- carrocería (cabina + cofre + chasis) en una sola pieza
        using (var bodyS = new Silhouette())
        {
            bodyS.Poly(RoundedRect(-31, -23, 52, 13.5f, 2.6f));
            bodyS.Poly(RoundedRect(-25.5f, -41.5f, 22.5f, 20.5f, 3.2f));
            bodyS.Poly(new[] { new PointF(-4, -23), new PointF(3, -26.5f), new PointF(19, -26), new PointF(21, -23) }); // cofre inclinado
            Shade.Body(g, bodyS, Paint, PaintRim, 0.35f, r =>
            {
                Shade.VBand(g, r, 0, 0.35f, Color.FromArgb(150, PaintHi), Color.FromArgb(0, PaintHi));
                Shade.VBand(g, r, 0.55f, 1, Color.FromArgb(0, PaintShadow), Color.FromArgb(170, PaintShadow));
                Shade.Soft(g, 6, -22.2f, 13, 0.9f, Gfx.Rgb(255, 245, 220, 170), 6);       // reflejo largo del cofre
                Shade.Soft(g, -14, -39.6f, 9, 0.8f, Gfx.Rgb(255, 245, 220, 150), 6);      // reflejo del techo
                // salpicaduras de nieve y lodo abajo
                for (int i = 0; i < 9; i++)
                    Shade.Soft(g, -28 + i * 6 + (i % 3) * 1.3f, -10.8f - (i % 2) * 0.8f, 2.2f + (i % 3) * 0.6f, 1.1f, Gfx.Rgb(235, 240, 246, 150), 5);
            });
        }
        // costuras: puerta y separación cabina/cofre (finas, sin contorno grueso)
        Gfx.Poly(g, RoundedRect(-23, -26.5f, 18, 13.5f, 1.2f), null, Gfx.Rgb(110, 62, 6, 150), 0.35f);
        Gfx.Line(g, -3, -23.2f, 20.6f, -23.2f, Gfx.Rgb(120, 70, 8, 120), 0.3f);
        Gfx.RoundRect(g, -9.6f, -23.8f, 3, 0.9f, 0.45f, Gfx.Rgb(60, 60, 66));
        // defensa / chasis oscuro
        Gfx.GradRect(g, new RectangleF(-31, -11.5f, 52, 2.6f), Gfx.Rgb(70, 72, 80), Gfx.Rgb(30, 32, 36), vertical: true);

        // ---- ventana: refleja el cielo (claro arriba), reflejo diagonal
        var win = RoundedRect(-21.4f, -38.4f, 14.8f, 10.6f, 1.6f);
        Gfx.Poly(g, win, Gfx.Rgb(40, 48, 58));
        using (var wp = new System.Drawing.Drawing2D.GraphicsPath { FillMode = System.Drawing.Drawing2D.FillMode.Winding })
        {
            wp.AddPolygon(RoundedRect(-21, -38, 14, 9.8f, 1.4f));
            Gfx.GradPath(g, wp, new PointF(0, -38), new PointF(0, -28.2f), Gfx.Rgb(196, 226, 246), Gfx.Rgb(70, 110, 140));
            var st = g.Save();
            g.SetClip(wp, System.Drawing.Drawing2D.CombineMode.Intersect);
            Gfx.Poly(g, new[] { new PointF(-17.5f, -38), new PointF(-14.5f, -38), new PointF(-19.5f, -28), new PointF(-22.5f, -28) }, Gfx.Rgb(255, 255, 255, 110));
            Gfx.Poly(g, new[] { new PointF(-13.6f, -38), new PointF(-12.8f, -38), new PointF(-17.8f, -28), new PointF(-18.6f, -28) }, Gfx.Rgb(255, 255, 255, 70));
            g.Restore(st);
        }
        // espejo
        Gfx.RoundRect(g, -3.6f, -36.5f, 2.2f, 5, 0.7f, DarkMetal);
        Gfx.Rect(g, -3.2f, -35.8f, 0.5f, 3.6f, Gfx.Rgb(160, 190, 210, 160));

        // ---- nieve acumulada en el techo y el cofre
        SnowCap(g, -25.2f, -41.2f, 22, 2.2f);
        SnowCap(g, 4, -26.2f, 14, 1.4f);

        // ---- torreta (domo ámbar con brillo) y su luz
        bool on = (_t % 0.8f) < 0.4f;
        if (on) Shade.Soft(g, -15, -46, 9, 7, Gfx.Rgb(255, 170, 30, 120), 8);
        Gfx.RoundRect(g, -18, -43.6f, 6, 1.4f, 0.4f, DarkMetal);
        using (var dome = new System.Drawing.Drawing2D.GraphicsPath())
        {
            dome.AddPolygon(RoundedRect(-17.3f, -47.2f, 4.6f, 4, 1.6f));
            Gfx.GradPath(g, dome, new PointF(0, -47.2f), new PointF(0, -43.2f), on ? Gfx.Rgb(255, 226, 120) : Gfx.Rgb(210, 140, 50), on ? Gfx.Rgb(250, 150, 20) : Gfx.Rgb(150, 80, 20));
        }
        Shade.Soft(g, -16.2f, -45.8f, 0.9f, 0.9f, Gfx.Rgb(255, 255, 255, 200), 4);

        // ---- parrilla y faro
        Gfx.GradRect(g, new RectangleF(13.2f, -21.4f, 6, 7.6f), Gfx.Rgb(30, 32, 36), Gfx.Rgb(60, 62, 68), vertical: true);
        for (int i = 0; i < 4; i++) Gfx.Rect(g, 13.8f + i * 1.45f, -21, 0.55f, 6.8f, Gfx.Rgb(140, 146, 156, 200));
        Shade.Soft(g, 25, -18, 9, 4.5f, Gfx.Rgb(255, 238, 170, 110), 8);
        Gfx.Ell(g, 19.6f, -18, 1.9f, 1.9f, Gfx.Rgb(70, 66, 50));
        Gfx.Ell(g, 19.6f, -18, 1.5f, 1.5f, Gfx.Rgb(255, 248, 214));
        Shade.Soft(g, 19.2f, -18.4f, 0.7f, 0.7f, Color.White, 4);

        // ---- brazo hidráulico y pala de acero
        Gfx.GradRect(g, new RectangleF(20, -16.4f, 9, 3.2f), Gfx.Rgb(100, 104, 112), Gfx.Rgb(40, 42, 46), vertical: true);
        using (var blade = new System.Drawing.Drawing2D.GraphicsPath())
        {
            // pala curva (vertedera)
            var pts = new List<PointF>();
            for (int i = 0; i <= 10; i++) { float t = i / 10f; pts.Add(new PointF(27 + 5 * t + MathF.Sin(t * MathF.PI) * -1.2f, -24 - 2 * t)); }
            for (int i = 0; i <= 10; i++) { float t = i / 10f; pts.Add(new PointF(32 + 4 * t + MathF.Sin(t * MathF.PI) * 2.2f, -26 + 25 * t)); }
            pts.Add(new PointF(27, -1));
            blade.AddPolygon(pts.ToArray());
            Gfx.PathStroke(g, blade, Gfx.Rgb(60, 66, 76, 210), 0.6f);
            // acero: oscuro → brillo → medio → oscuro (de izquierda a derecha)
            Gfx.GradPath(g, blade, new PointF(27, 0), new PointF(31.5f, 0), SteelD, SteelL);
            var st = g.Save();
            g.SetClip(blade, System.Drawing.Drawing2D.CombineMode.Intersect);
            Gfx.GradRect(g, new RectangleF(31.5f, -27, 5.5f, 27), SteelL, SteelD, vertical: false);
            HazardBand(g);
            Shade.VBand(g, new RectangleF(26, -27, 12, 27), 0.6f, 1, Color.FromArgb(0, 30, 36, 44), Color.FromArgb(120, 30, 36, 44));
            g.Restore(st);
        }
        Gfx.Line(g, 32.3f, -25.8f, 36.4f, -1, Gfx.Rgb(70, 78, 90), 0.8f); // filo

        // montón de nieve que va empujando
        var (pw, ph) = PileSize();
        if (_pushed > 20)
        {
            float w = pw / k, h = ph / k, cxp = 34.5f + w / 2;
            Gfx.HalfEllipseTop(g, cxp, 0.3f, w / 2, h, SnowShade);
            Gfx.HalfEllipseTop(g, cxp - w * 0.06f, 0.3f - h * 0.08f, w * 0.44f, h * 0.9f, SnowW);
            Shade.Soft(g, cxp - w * 0.15f, -h * 0.55f, w * 0.22f, h * 0.25f, Color.White, 5);
        }

        // ---- llantas con volumen (dibujo, rin con degradado, birlos) que giran
        float spin = _x / (7 * k) * _dir;
        foreach (float wx in new[] { -18f, 10f })
        {
            const float cy = -7, r = 7;
            Shade.Soft(g, wx + 0.8f, cy + 0.8f, r + 0.6f, r + 0.6f, Gfx.Rgb(0, 0, 0, 90), 4);   // sombra de la llanta
            Gfx.Ell(g, wx, cy, r, r, Gfx.Rgb(30, 30, 34));
            for (int i = 0; i < 14; i++)
            {
                float a = spin + i * MathF.Tau / 14;
                float c = MathF.Cos(a), s = MathF.Sin(a);
                Gfx.Line(g, wx + c * r * 0.8f, cy + s * r * 0.8f, wx + c * r * 0.97f, cy + s * r * 0.97f, Gfx.Rgb(62, 62, 70), 1.3f);
            }
            Shade.Soft(g, wx - 2.4f, cy - 3, 3.6f, 2.4f, Gfx.Rgb(255, 255, 255, 40), 5);           // brillo del hule
            using (var rim = new System.Drawing.Drawing2D.GraphicsPath())
            {
                rim.AddEllipse(wx - 3.8f, cy - 3.8f, 7.6f, 7.6f);
                Gfx.GradPath(g, rim, new PointF(wx, cy - 3.8f), new PointF(wx, cy + 3.8f), Gfx.Rgb(230, 234, 240), Gfx.Rgb(120, 126, 136));
            }
            Gfx.Ell(g, wx, cy, 2.6f, 2.6f, Gfx.Rgb(150, 156, 166));
            Gfx.Ell(g, wx, cy, 1.2f, 1.2f, Gfx.Rgb(80, 84, 92));
            for (int i = 0; i < 5; i++)
            {
                float a = spin + i * 1.2566f;
                Gfx.Ell(g, wx + MathF.Cos(a) * 1.95f, cy + MathF.Sin(a) * 1.95f, 0.38f, 0.38f, Gfx.Rgb(70, 74, 82));
            }
        }
        Gfx.GradRect(g, new RectangleF(-27.2f, -9.5f, 2.8f, 6.5f), Gfx.Rgb(40, 40, 44), Gfx.Rgb(20, 20, 22), vertical: true); // lodera

        g.Restore(saved);
    }

    /// <summary>Capa de nieve irregular encima de una superficie (con sombrita azulada abajo).</summary>
    private static void SnowCap(Graphics g, float x, float top, float w, float h)
    {
        using var cap = new Silhouette();
        int n = 6;
        for (int i = 0; i < n; i++)
        {
            float t = (i + 0.5f) / n, bump = h * (0.75f + 0.35f * MathF.Sin(i * 2.3f + x));
            cap.Ellipse(x + w * t, top, w / n * 0.75f, bump);
        }
        Gfx.FillPath(g, cap.Path, SnowShade);
        var st = g.Save();
        g.TranslateTransform(0, -0.35f);
        Gfx.FillPath(g, cap.Path, SnowW);
        g.Restore(st);
    }

    private static PointF[] RoundedRect(float x, float y, float w, float h, float r)
    {
        var pts = new List<PointF>();
        void Arc(float cx, float cy, float a0)
        {
            for (int i = 0; i <= 5; i++)
            {
                float a = a0 + i * MathF.PI / 2 / 5;
                pts.Add(new PointF(cx + MathF.Cos(a) * r, cy + MathF.Sin(a) * r));
            }
        }
        Arc(x + r, y + r, MathF.PI);
        Arc(x + w - r, y + r, -MathF.PI / 2);
        Arc(x + w - r, y + h - r, 0);
        Arc(x + r, y + h - r, MathF.PI / 2);
        return pts.ToArray();
    }

    /// <summary>Franja amarilla y negra en la parte de arriba de la pala.</summary>
    private static void HazardBand(Graphics g)
    {
        PointF Top(float u) => new(Gfx.Lerp(26.5f, 32.6f, u), Gfx.Lerp(-23.6f, -26.2f, u));
        PointF Bot(float u) => new(Gfx.Lerp(26.5f, 33.4f, u), Gfx.Lerp(-20.4f, -21.8f, u));
        Gfx.Poly(g, new[] { Top(0), Top(1), Bot(1), Bot(0) }, Gfx.Rgb(244, 196, 22));
        const int n = 7;
        for (int i = 1; i < n; i += 2)
        {
            float u0 = i / (float)n, u1 = (i + 1) / (float)n, sl = -0.12f;
            Gfx.Poly(g, new[] { Top(u0), Top(u1), Bot(Math.Clamp(u1 + sl, 0, 1)), Bot(Math.Clamp(u0 + sl, 0, 1)) }, Gfx.Rgb(30, 30, 30));
        }
        Shade.VBand(g, new RectangleF(26, -26.5f, 8, 6.5f), 0, 0.5f, Gfx.Rgb(255, 255, 255, 70), Gfx.Rgb(255, 255, 255, 0));
    }
}
