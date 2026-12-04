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
        _k = entry.Scale;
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
            _k += (under.Scale - _k) * Math.Min(1f, dt * 4f);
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

    private static readonly SolidBrush Paint = new(Color.FromArgb(255, 242, 168, 28));
    private static readonly SolidBrush PaintDark = new(Color.FromArgb(255, 200, 128, 16));
    private static readonly SolidBrush Glass = new(Color.FromArgb(255, 170, 215, 240));
    private static readonly SolidBrush Tire = new(Color.FromArgb(255, 40, 40, 45));
    private static readonly SolidBrush Hub = new(Color.FromArgb(255, 170, 175, 180));
    private static readonly SolidBrush Steel = new(Color.FromArgb(255, 150, 160, 172));
    private static readonly SolidBrush Dark = new(Color.FromArgb(255, 55, 55, 60));
    private static readonly SolidBrush SnowB = new(Color.FromArgb(250, 250, 252, 255));

    public void Draw(Graphics g)
    {
        float k = _k;
        var saved = g.Save();
        g.TranslateTransform(_x, _y);
        g.ScaleTransform(_dir, 1); // el dibujo está hecho mirando a la derecha

        // Montón de nieve frente a la pala
        var (pw, ph) = PileSize();
        if (_pushed > 20) g.FillPie(SnowB, 33 * k, -ph, pw, ph * 2, 180, 180);

        // Humo del escape
        for (int i = 0; i < 3; i++)
        {
            float life = (_t * 1.3f + i / 3f) % 1f;
            float r = (2.5f + life * 6f) * k;
            using var smoke = new SolidBrush(Color.FromArgb((int)(110 * (1 - life)), 120, 120, 125));
            g.FillEllipse(smoke, -29 * k - life * 10 * k - r, -38 * k - life * 16 * k - r, r * 2, r * 2);
        }

        // Chasis, cabina, ventana y escape
        g.FillRectangle(Dark, -30 * k, -37 * k, 2.4f * k, 15 * k);
        FillRounded(g, Paint, -31 * k, -23 * k, 52 * k, 15 * k, 3 * k);
        FillRounded(g, Paint, -25 * k, -41 * k, 22 * k, 20 * k, 3 * k);
        FillRounded(g, Glass, -21 * k, -38 * k, 14 * k, 10 * k, 2 * k);
        g.FillRectangle(PaintDark, -31 * k, -12 * k, 52 * k, 2.5f * k);

        // Torreta que parpadea
        bool on = (_t % 0.8f) < 0.4f;
        if (on)
        {
            using var glow = new SolidBrush(Color.FromArgb(90, 255, 170, 30));
            g.FillEllipse(glow, -20 * k, -51 * k, 10 * k, 10 * k);
        }
        using (var beacon = new SolidBrush(on ? Color.FromArgb(255, 255, 190, 40) : Color.FromArgb(255, 170, 100, 20)))
            g.FillRectangle(beacon, -17.5f * k, -45 * k, 5 * k, 4 * k);

        // Brazo y pala
        g.FillRectangle(Dark, 20 * k, -16 * k, 9 * k, 3 * k);
        g.FillPolygon(Steel, new[]
        {
            new PointF(27 * k, -24 * k), new PointF(32 * k, -26 * k),
            new PointF(36 * k, -1 * k), new PointF(27 * k, -1 * k),
        });
        using (var edge = new Pen(Color.FromArgb(255, 90, 95, 105), 1.2f * k))
            g.DrawLine(edge, 32 * k, -26 * k, 36 * k, -1 * k);

        // Llantas que giran
        float spin = _x / (7 * k) * _dir;
        foreach (float wx in new[] { -18f, 10f })
        {
            float cx = wx * k, cy = -7 * k, r = 7 * k;
            g.FillEllipse(Tire, cx - r, cy - r, r * 2, r * 2);
            g.FillEllipse(Hub, cx - 3 * k, cy - 3 * k, 6 * k, 6 * k);
            using var spoke = new Pen(Color.FromArgb(255, 90, 90, 95), 1.2f * k);
            g.DrawLine(spoke, cx, cy, cx + MathF.Cos(spin) * 3 * k, cy + MathF.Sin(spin) * 3 * k);
        }

        g.Restore(saved);
    }

    private static void FillRounded(Graphics g, Brush b, float x, float y, float w, float h, float r)
    {
        using var path = new GraphicsPath();
        float d = r * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        g.FillPath(b, path);
    }
}
