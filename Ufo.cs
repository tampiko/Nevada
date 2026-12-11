using System.Drawing.Drawing2D;

namespace Nevada;

/// <summary>
/// Ovni que cruza volando todos los monitores en las horas dobles (00:00, 01:01 … 11:11, 12:12 … 23:23).
/// Entra por un lado, atraviesa de un extremo al otro en unos 2 segundos meciéndose un poco, y sale por el otro.
/// Trae un marcianito verde en la cúpula y luces que giran alrededor del platillo.
/// </summary>
internal sealed class Ufo
{
    /// <summary>Segundos que tarda en cruzar de un extremo de los monitores al otro.</summary>
    public const float CrossSeconds = 2f;

    /// <summary>Tamaño respecto al dibujo base (~100 unidades de ancho).</summary>
    private const float Size = 1.1f;

    public bool Done => _t >= _duration;

    private readonly int _dir;
    private readonly float _x0, _x1, _duration;
    private readonly float _hFrac;          // a qué altura del monitor vuela (0 = arriba, 1 = abajo)
    private readonly float _arc;            // cuánto sube a medio camino (fracción de la altura del monitor)
    private float _t, _x, _y, _k, _tilt;

    public Ufo(World world)
    {
        _dir = Rng.Chance(0.5f) ? 1 : -1;
        float left = world.Monitors.Min(m => m.Bounds.Left), right = world.Monitors.Max(m => m.Bounds.Right);
        float margin = 80 * Size * world.Monitors.Max(m => m.Scale);  // empieza y termina fuera de la pantalla

        // los 2 segundos son lo que tarda en cruzar lo que se ve; la entrada y la salida se agregan aparte
        float span = right - left;
        _duration = CrossSeconds * (span + 2 * margin) / Math.Max(1f, span);
        _x0 = _dir > 0 ? left - margin : right + margin;
        _x1 = _dir > 0 ? right + margin : left - margin;
        _hFrac = Rng.Range(0.16f, 0.32f);
        _arc = Rng.Range(-0.05f, 0.07f);
        Update(0, world);
    }

    public RectangleF Bounds => new(_x - 170 * _k, _y - 45 * _k, 340 * _k, 90 * _k);

    public void Update(float dt, World world)
    {
        _t += dt;
        float u = Math.Clamp(_t / _duration, 0f, 1f);
        _x = Gfx.Lerp(_x0, _x1, u);

        // la altura y la escala salen del monitor por donde va pasando (cambian suave entre monitores)
        var m = MonitorUnder(world, _x);
        float h = m.Bounds.Height;
        float targetY = m.Bounds.Top + h * (_hFrac - _arc * MathF.Sin(MathF.PI * u))
                        + MathF.Sin(_t * 9f) * 5f * m.Scale;                   // se mece un poquito
        float targetK = m.Scale * Size;
        if (dt == 0) { _y = targetY; _k = targetK; }
        else
        {
            _y += (targetY - _y) * Math.Min(1f, dt * 10f);
            _k += (targetK - _k) * Math.Min(1f, dt * 4f);
        }

        // se inclina hacia donde va, y cabecea con el meneo
        _tilt = _dir * (0.13f + MathF.Cos(_t * 9f) * 0.05f);
    }

    private static MonitorInfo MonitorUnder(World world, float x)
    {
        foreach (var mi in world.Monitors)
            if (x >= mi.Bounds.Left && x < mi.Bounds.Right) return mi;
        return world.Monitors.OrderBy(mi => x < mi.Bounds.Left ? mi.Bounds.Left - x : x - mi.Bounds.Right).First();
    }

    // ---------------------------------------------------------------- dibujo (unidades; origen = centro del platillo)

    private static readonly Color MetalTop = Gfx.Rgb(232, 236, 244), MetalBottom = Gfx.Rgb(96, 104, 120),
        MetalRim = Gfx.Rgb(38, 42, 52, 230), Band = Gfx.Rgb(70, 76, 90), Belly = Gfx.Rgb(60, 64, 76),
        Glass = Gfx.Rgb(150, 215, 255, 120), GlassRim = Gfx.Rgb(70, 120, 150, 210), Shine = Gfx.Rgb(255, 255, 255, 200),
        Alien = Gfx.Rgb(120, 210, 90), AlienDark = Gfx.Rgb(70, 150, 55), Eye = Gfx.Rgb(15, 15, 20),
        LightOn = Gfx.Rgb(255, 236, 120), LightOff = Gfx.Rgb(150, 110, 50), Glow = Gfx.Rgb(140, 230, 255, 70),
        Trail = Gfx.Rgb(220, 245, 255, 60);

    public void Draw(Graphics g)
    {
        var saved = g.Save();
        g.TranslateTransform(_x, _y);
        g.ScaleTransform(_k, _k);

        // estela: unas elipses que se desvanecen detrás (va rápido)
        for (int i = 1; i <= 5; i++)
        {
            float f = i / 5f;
            Gfx.Ell(g, -_dir * (22 + i * 20), 2 + i * 0.6f, 46 * (1 - f * 0.55f), 8 * (1 - f * 0.5f),
                Color.FromArgb((int)(Trail.A * (1 - f)), Trail));
        }

        g.RotateTransform(_tilt * 180f / MathF.PI);

        // brillo suave por debajo
        Shade.Soft(g, 0, 14, 34, 12, Glow);

        // marcianito dentro de la cúpula (se dibuja antes del vidrio para que el vidrio lo pinte encima)
        Gfx.Ell(g, 0, -4, 7, 9, AlienDark);                                    // cuello / hombros
        Gfx.Ell(g, 0, -14, 9, 8.5f, Alien, AlienDark, 0.8f);                    // cabeza
        Gfx.EllR(g, -3.6f, -14, 2.6f, 4, 0.5f, Eye);                            // ojos grandes y rasgados
        Gfx.EllR(g, 3.6f, -14, 2.6f, 4, -0.5f, Eye);
        Gfx.Ell(g, -3.0f, -15.5f, 0.8f, 0.9f, Shine);
        Gfx.Ell(g, 4.2f, -15.5f, 0.8f, 0.9f, Shine);
        Gfx.Line(g, -3, -22, -6, -28, AlienDark, 1f);                           // antenitas
        Gfx.Line(g, 3, -22, 6, -28, AlienDark, 1f);
        Gfx.Ell(g, -6, -28, 1.4f, 1.4f, LightOn);
        Gfx.Ell(g, 6, -28, 1.4f, 1.4f, LightOn);

        // cúpula de vidrio
        Gfx.Ell(g, 0, -6, 21, 24, Glass, GlassRim, 1f);
        Gfx.EllR(g, -9, -18, 4, 7, 0.5f, Shine);

        // platillo con degradado de metal
        using (var disc = new GraphicsPath())
        {
            disc.AddEllipse(-52, -11, 104, 24);
            Gfx.PathStroke(g, disc, MetalRim, 2f);
            Gfx.GradPath(g, disc, new PointF(0, -12), new PointF(0, 14), MetalTop, MetalBottom);
        }
        Gfx.Ell(g, 0, -4, 30, 4, Gfx.Rgb(255, 255, 255, 80));                  // reflejo de arriba
        using (var band = new GraphicsPath())
        {
            band.AddArc(-50, -6, 100, 16, 10, 160);                             // franja del borde
            Gfx.PathStroke(g, band, Band, 1.6f);
        }
        Gfx.Ell(g, 0, 11, 20, 5, Belly, MetalRim, 1f);                          // panza
        Gfx.Ell(g, 0, 11.5f, 9, 2.4f, Gfx.Rgb(170, 240, 255, 220));             // luz de la panza

        // luces que giran alrededor (solo las de enfrente) y parpadean en secuencia
        const int n = 10;
        float spin = _t * 5f;
        for (int i = 0; i < n; i++)
        {
            float a = spin + i * MathF.Tau / n;
            float depth = MathF.Sin(a);                                         // > 0: lado de enfrente
            if (depth < -0.15f) continue;
            float lx = MathF.Cos(a) * 46, ly = 2 + depth * 7;
            bool on = ((i + (int)(_t * 10)) % 3) == 0;
            float r = 2.2f + depth * 0.8f;
            if (on) Shade.Soft(g, lx, ly, r * 3, r * 3, Gfx.Rgb(255, 230, 120, 140), 6);
            Gfx.Ell(g, lx, ly, r, r, on ? LightOn : LightOff, MetalRim, 0.6f);
        }

        g.Restore(saved);
    }
}
