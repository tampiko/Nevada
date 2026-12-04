using System.Drawing.Drawing2D;

namespace Nevada;

/// <summary>
/// Un muñeco de nieve que se arma solo sobre la barra de tareas, se queda un rato
/// (tiempo aleatorio), le salen patitas y se va caminando hasta salir de la pantalla.
/// </summary>
internal sealed class Snowman
{
    private enum State { Building, Standing, Rising, Walking, Fleeing, Dragged, Falling, Gone }

    public float X;
    public float GroundY;
    public float Dpi = 1f;
    public bool Gone => _state == State.Gone;
    public bool IsFleeing => _state == State.Fleeing;

    /// <summary>Apenas un montoncito o una bola: no puede correr, la barredora se lo lleva.</summary>
    public bool Fragile => _state == State.Building && BuildProgress < 0.45f;

    private float BuildProgress => _state switch
    {
        State.Building => Math.Clamp(_t / _buildDur, 0f, 1f),
        State.Fleeing => _fleeP,
        State.Dragged or State.Falling => _fleeP,
        _ => 1f,
    };

    // arrastre con el mouse
    private float _dragX, _dragY, _vx, _vy, _swing;

    // huida de la barredora
    private float _fleeSpeed, _fleeP = 1f, _glanceBack, _glanceTimer;

    private readonly float _size;
    private State _state = State.Building;
    private float _t;
    private readonly float _buildDur;
    private float _standDur;

    // caminata
    private int _dir;
    private readonly float _speed, _cadence;
    private float _walkPhase, _pauseLeft, _nextPauseIn;
    private int _turnsLeft = 1;
    private bool _stepWasPositive;

    // gestos
    private float _look, _lookTarget, _lookTimer;
    private float _blinkTimer = Rng.Range(1, 5), _blinkLeft;

    // apariencia (al azar para que cada uno sea distinto)
    private readonly int _hat; // 0 nada, 1 sombrero de copa, 2 gorro, 3 cubeta
    private readonly Color _hatColor, _scarfColor;
    private readonly bool _hasScarf, _hasArms;

    private static readonly Color[] Palette =
    {
        Color.FromArgb(200, 40, 50), Color.FromArgb(40, 140, 70), Color.FromArgb(40, 90, 190),
        Color.FromArgb(230, 175, 40), Color.FromArgb(130, 60, 160), Color.FromArgb(230, 110, 30),
    };

    public Snowman(float x, float groundY, float dpi)
    {
        X = x;
        GroundY = groundY;
        Dpi = dpi;
        _size = Rng.Range(0.8f, 1.2f);
        _buildDur = Rng.Range(10f, 22f);
        _standDur = Math.Min(330f, 35f + Rng.Exp(100f)); // la mayoría 1-3 min, algunos mucho más
        _speed = Rng.Range(14f, 30f);
        _cadence = Rng.Range(6f, 8.5f);
        _dir = Rng.Chance(0.5f) ? 1 : -1;
        _lookTimer = Rng.Range(2, 6);

        float h = Rng.F();
        _hat = h < 0.3f ? 0 : h < 0.55f ? 1 : h < 0.9f ? 2 : 3;
        _hatColor = Palette[Rng.Int(Palette.Length)];
        _scarfColor = Palette[Rng.Int(Palette.Length)];
        _hasScarf = Rng.Chance(0.7f);
        _hasArms = Rng.Chance(0.85f);
    }

    private float K => _size * Dpi;

    public RectangleF Bounds => new(X - 45 * K, GroundY - 100 * K, 90 * K, 105 * K);

    public void Update(float dt, World world)
    {
        _t += dt;
        float k = K;
        var ground = _state is State.Dragged or State.Falling ? null : world.GroundAt(X, GroundY);
        if (ground != null)
        {
            Dpi = ground.Scale;
            GroundY = ground.Top - ground.HeightAt(X) * 0.5f;
        }

        _blinkTimer -= dt;
        if (_blinkTimer <= 0) { _blinkLeft = 0.14f; _blinkTimer = Rng.Range(2f, 7f); }
        if (_blinkLeft > 0) _blinkLeft -= dt;

        switch (_state)
        {
            case State.Building:
                // Va juntando la nieve de alrededor para hacerse.
                ground?.Dig(X, 28 * k, dt / _buildDur * 7f * k);
                if (_t >= _buildDur) Next(State.Standing);
                break;

            case State.Standing:
                _lookTimer -= dt;
                if (_lookTimer <= 0)
                {
                    _lookTarget = Rng.Chance(0.4f) ? 0 : (Rng.Chance(0.5f) ? -1 : 1);
                    _lookTimer = Rng.Range(3f, 12f);
                }
                Ease(ref _look, _lookTarget, dt * 4);
                if (_t >= _standDur)
                {
                    _dir = Rng.Chance(0.5f) ? 1 : -1;
                    Next(State.Rising);
                }
                break;

            case State.Rising: // le salen las patitas
                Ease(ref _look, _dir, dt * 5);
                if (_t >= 0.9f)
                {
                    _nextPauseIn = Rng.Range(2f, 8f);
                    Next(State.Walking);
                }
                break;

            case State.Walking:
                if (_pauseLeft > 0)
                {
                    _pauseLeft -= dt;
                    Ease(ref _look, _lookTarget, dt * 4);
                    // termina el paso suavemente
                    Ease(ref _walkPhase, MathF.Round(_walkPhase / MathF.PI) * MathF.PI, dt * 6);
                }
                else
                {
                    X += _dir * _speed * k * dt;
                    _walkPhase += _cadence * dt;
                    Ease(ref _look, _dir, dt * 6);

                    bool positive = MathF.Sin(_walkPhase) > 0;
                    if (positive != _stepWasPositive)
                    {
                        // huellita en la nieve
                        float foot = positive ? 6 * k : -6 * k;
                        ground?.Dig(X + foot, 3.5f * k, 1.6f * k);
                        _stepWasPositive = positive;
                    }

                    _nextPauseIn -= dt;
                    if (_nextPauseIn <= 0)
                    {
                        _pauseLeft = Rng.Range(0.6f, 2.8f);
                        _nextPauseIn = Rng.Range(3f, 11f);
                        if (_turnsLeft > 0 && Rng.Chance(0.2f)) { _dir = -_dir; _turnsLeft--; }
                        _lookTarget = Rng.Chance(0.3f) ? -_dir : (Rng.Chance(0.3f) ? 0 : _dir);
                    }
                }

                // ya salió completamente de todos los monitores
                if (world.GroundAt(X - _dir * 30 * k, GroundY) == null) _state = State.Gone;
                break;

            case State.Dragged:
            {
                // Lo cargas de la cabeza: el cuerpo cuelga y se balancea según cómo lo muevas.
                float nx = _dragX, ny = _dragY + 66 * k;
                if (dt > 0) { _vx = _vx * 0.6f + (nx - X) / dt * 0.4f; _vy = _vy * 0.6f + (ny - GroundY) / dt * 0.4f; }
                X = nx;
                GroundY = ny;
                Ease(ref _swing, Math.Clamp(-_vx / (600 * k), -1f, 1f), dt * 8);
                _walkPhase += dt * 9; // patalea
                Ease(ref _look, MathF.Abs(_vx) > 30 * k ? MathF.Sign(_vx) : 0, dt * 6);
                return; // no busca el suelo mientras está en el aire
            }

            case State.Falling:
            {
                _vy += 1400 * k * dt;
                _vx *= 1f - Math.Min(1f, 1.5f * dt);
                X += _vx * dt;
                Ease(ref _swing, 0, dt * 6);
                var g = world.GroundAt(X, GroundY) ?? world.NearestGround(X);
                if (g == null) { _state = State.Gone; return; }
                X = Math.Clamp(X, g.Left + 20 * k, g.Right - 20 * k); // no se sale de la pantalla
                float floor = g.Top - g.HeightAt(X) * 0.5f;
                GroundY += _vy * dt;
                if (GroundY >= floor)
                {
                    GroundY = floor;
                    for (int i = 0; i < 6; i++) world.AddPowder(X + Rng.Range(-14, 14) * k, floor - 1, Rng.Range(-70, 70) * k, -Rng.Range(40, 120) * k, Dpi);
                    _standDur = 15f + Rng.Exp(50f); // se queda otro rato (aleatorio) antes de irse
                    _lookTarget = 0;
                    Next(State.Standing);
                }
                return;
            }

            case State.Fleeing:
                float run = Seg(_t, 0f, 0.25f); // arranca en un instante
                X += _dir * _fleeSpeed * run * dt;
                _walkPhase += _cadence * 2.2f * dt;

                // de vez en cuando voltea a ver si la barredora sigue ahí
                if (_glanceBack > 0) _glanceBack -= dt;
                _glanceTimer -= dt;
                if (_glanceTimer <= 0) { _glanceBack = 0.35f; _glanceTimer = Rng.Range(1.2f, 2.5f); }
                Ease(ref _look, _glanceBack > 0 ? -_dir : _dir, dt * 10);

                bool pos = MathF.Sin(_walkPhase) > 0;
                if (pos != _stepWasPositive)
                {
                    ground?.Dig(X + (pos ? 6 * k : -6 * k), 3.5f * k, 1.6f * k);
                    _stepWasPositive = pos;
                }
                if (world.GroundAt(X - _dir * 30 * k, GroundY) == null) _state = State.Gone;
                break;
        }
    }

    private void Next(State s) { _state = s; _t = 0; }

    /// <summary>¡Viene la barredora! Sale corriendo en la misma dirección en la que va ella.</summary>
    public void Flee(int dir, float plowSpeed)
    {
        if (_state is State.Fleeing or State.Gone or State.Dragged or State.Falling || Fragile) return;
        _fleeP = BuildProgress;
        _dir = dir;
        _fleeSpeed = plowSpeed * Rng.Range(1.8f, 2.4f);
        _glanceTimer = Rng.Range(0.8f, 1.6f);
        _pauseLeft = 0;
        Next(State.Fleeing);
    }

    /// <summary>La barredora se lo llevó.</summary>
    public void Scoop() => _state = State.Gone;

    // ---------------------------------------------------------------- arrastrar con el mouse

    public bool IsHeld => _state == State.Dragged;

    /// <summary>¿El punto (coordenadas de pantalla) cae sobre el muñeco y se puede agarrar?</summary>
    public bool HitTest(Point p)
    {
        if (_state is State.Gone or State.Falling) return false;
        if (_state == State.Building && BuildProgress < 0.85f) return false; // aún no está armado
        float k = K;
        return p.X >= X - 17 * k && p.X <= X + 17 * k && p.Y >= GroundY - 74 * k && p.Y <= GroundY + 2 * k;
    }

    public void Grab(Point p)
    {
        _fleeP = _state == State.Building ? 1f : BuildProgress;
        _dragX = p.X;
        _dragY = p.Y;
        _vx = _vy = 0;
        _turnsLeft = 1;
        Next(State.Dragged);
    }

    public void DragTo(Point p)
    {
        _dragX = p.X;
        _dragY = p.Y;
    }

    public void Release()
    {
        if (_state != State.Dragged) return;
        // Si lo sueltas en movimiento sale "aventado" un poquito (nunca muy alto).
        float k = K;
        _vx = Math.Clamp(_vx * 0.4f, -600 * k, 600 * k);
        _vy = Math.Clamp(Math.Min(0, _vy) * 0.3f, -450 * k, 0);
        Next(State.Falling);
    }



    private static void Ease(ref float v, float target, float f) => v += (target - v) * Math.Min(1f, f);
    private static float Seg(float p, float a, float b) => Math.Clamp((p - a) / (b - a), 0f, 1f);

    // ---------------------------------------------------------------- dibujo

    private static readonly SolidBrush Shade = new(Color.FromArgb(255, 205, 218, 236));
    private static readonly SolidBrush Snow = new(Color.FromArgb(255, 252, 253, 255));
    private static readonly SolidBrush Coal = new(Color.FromArgb(255, 35, 35, 40));
    private static readonly SolidBrush Carrot = new(Color.FromArgb(255, 240, 128, 30));

    public void Draw(Graphics g)
    {
        float k = K;
        float p = BuildProgress;
        bool fleeing = _state == State.Fleeing;
        bool held = _state is State.Dragged or State.Falling;
        float lift = _state switch
        {
            State.Rising => Seg(_t, 0f, 0.9f),
            State.Walking => 1f,
            State.Fleeing => Seg(_t, 0f, 0.25f),
            State.Dragged or State.Falling => 1f,
            _ => 0f,
        };
        bool moving = (_state == State.Walking && _pauseLeft <= 0) || fleeing || held;
        float step = MathF.Sin(_walkPhase);
        float bob = moving ? MathF.Abs(step) * (fleeing ? 4.5f : 2.5f) * k : 0f;
        float tilt = fleeing ? _dir * 9f + step * 6f : moving ? step * 4f : 0f; // corriendo se inclina hacia adelante

        var saved = g.Save();
        if (held)
        {
            // cuelga de la cabeza (el punto donde lo agarraste) y se columpia
            g.TranslateTransform(X, GroundY - 66 * k);
            g.RotateTransform(_swing * 22f + step * 3f);
            g.TranslateTransform(0, 66 * k);
            bob = 0;
        }
        else
        {
            g.TranslateTransform(X, GroundY);
            g.RotateTransform(tilt);
        }

        using var outline = new Pen(Color.FromArgb(200, 165, 182, 205), Math.Max(1f, 0.9f * k));

        // Montoncito de nieve al empezar a construir
        float mound = Seg(p, 0f, 0.15f) * (1f - Seg(p, 0.3f, 0.45f));
        if (mound > 0.01f)
            g.FillEllipse(Snow, -15 * k * mound, -6 * k * mound, 30 * k * mound, 12 * k * mound);

        float rb = 16 * k * Seg(p, 0.12f, 0.45f);
        float rm = 12 * k * Seg(p, 0.45f, 0.68f);
        float rh = 9 * k * Seg(p, 0.68f, 0.85f);
        float up = lift * 4 * k + bob;

        // patitas
        if (lift > 0)
        {
            float fr = 4.5f * k * lift;
            float s1 = moving ? step : 0, s2 = moving ? -step : 0;
            Ball(g, outline, -6 * k + s1 * 4 * k, -fr * 0.8f - Math.Max(0, s1) * 3 * k, fr);
            Ball(g, outline, 6 * k + s2 * 4 * k, -fr * 0.8f - Math.Max(0, s2) * 3 * k, fr);
        }

        float yb = -rb + 2 * k - up;
        float ym = yb - rb - rm + 4 * k;
        float yh = ym - rm - rh + 3.5f * k;

        // brazos (detrás del cuerpo)
        float arms = Seg(p, 0.93f, 0.97f);
        if (_hasArms && arms > 0 && rm > 1)
        {
            using var stick = new Pen(Color.FromArgb(255, 110, 70, 40), 1.6f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float swing = moving ? step * 5 * k : 0;
            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = side * rm * 0.7f, y0 = ym - 1 * k;
                float x1 = side * (rm * 0.7f + 13 * k * arms), y1 = y0 - (7 * k - side * swing) * arms;
                if (fleeing || held) // brazos arriba, agitándolos del susto
                {
                    x1 = side * (rm * 0.6f + 7 * k);
                    y1 = y0 - 14 * k + side * step * 4 * k;
                }
                g.DrawLine(stick, x0, y0, x1, y1);
                float bx = x0 + (x1 - x0) * 0.7f, by = y0 + (y1 - y0) * 0.7f;
                g.DrawLine(stick, bx, by, bx + side * 2 * k * arms, by - 4 * k * arms);
            }
        }

        if (rb > 0.5f) Ball(g, outline, 0, yb, rb);
        if (rm > 0.5f) Ball(g, outline, 0, ym, rm);
        if (rh > 0.5f) Ball(g, outline, 0, yh, rh);

        if (rh > 0.5f) DrawFace(g, p, k, yb, ym, yh, rh);

        // "¡!" de susto al ver la barredora
        if ((fleeing || _state == State.Dragged) && _t < 1.1f)
        {
            float top = rh > 0.5f ? yh - rh - (_hat != 0 && p >= 0.985f ? 11 * k : 0) : rm > 0.5f ? ym - rm : yb - rb;
            using var red = new Pen(Color.FromArgb(255, 220, 40, 40), 2.4f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(red, 0, top - 17 * k, 0, top - 9 * k);
            Dot(g, red.Brush, 0, top - 5 * k, 1.4f * k);
        }

        g.Restore(saved);
    }

    private void DrawFace(Graphics g, float p, float k, float yb, float ym, float yh, float rh)
    {
        float ex = _look * 2.2f * k;

        // botones
        if (p >= 0.91f)
        {
            Dot(g, Coal, _look * 1.2f * k, ym - 3.5f * k, 1.4f * k);
            Dot(g, Coal, _look * 1.2f * k, ym + 3f * k, 1.4f * k);
            Dot(g, Coal, _look * 1.5f * k, yb - 5f * k, 1.5f * k);
        }

        // bufanda
        if (_hasScarf && p >= 0.96f)
        {
            using var b = new SolidBrush(_scarfColor);
            float ny = yh + rh - 2.6f * k;
            g.FillRectangle(b, -rh * 0.95f, ny, rh * 1.9f, 3.6f * k);
            float side = _look >= 0 ? -1 : 1;
            float sway = MathF.Sin(_walkPhase * 0.5f) * 1.5f * k;
            g.FillRectangle(b, side * rh * 0.45f - 1.6f * k + sway, ny + 2 * k, 3.2f * k, 8 * k);
        }

        // ojos
        if (p >= 0.86f)
        {
            float eyeY = yh - 2.2f * k;
            if (_blinkLeft > 0)
            {
                using var pen = new Pen(Coal.Color, Math.Max(1f, 0.9f * k));
                g.DrawLine(pen, ex - 4.4f * k, eyeY, ex - 2f * k, eyeY);
                g.DrawLine(pen, ex + 2f * k, eyeY, ex + 4.4f * k, eyeY);
            }
            else
            {
                Dot(g, Coal, ex - 3.2f * k, eyeY, 1.3f * k);
                Dot(g, Coal, ex + 3.2f * k, eyeY, 1.3f * k);
            }
        }

        // boca de carbón
        if (p >= 0.9f)
            for (int j = -2; j <= 2; j++)
                Dot(g, Coal, ex + j * 1.7f * k, yh + 3.6f * k - (4 - j * j) * 0.25f * k + 1f * k, 0.6f * k);

        // nariz de zanahoria (apunta hacia donde mira)
        if (p >= 0.88f)
        {
            float a = MathF.Abs(_look);
            if (a < 0.2f)
                Dot(g, Carrot, ex, yh + 0.5f * k, 1.6f * k);
            else
            {
                float s = MathF.Sign(_look), len = (3f + 6f * a) * k;
                g.FillPolygon(Carrot, new[]
                {
                    new PointF(ex + s * 0.5f * k, yh - 0.8f * k),
                    new PointF(ex + s * 0.5f * k, yh + 1.8f * k),
                    new PointF(ex + s * len, yh + 0.6f * k),
                });
            }
        }

        // sombrero
        if (p >= 0.985f) DrawHat(g, k, yh, rh);
    }

    private void DrawHat(Graphics g, float k, float yh, float rh)
    {
        float top = yh - rh;
        switch (_hat)
        {
            case 1: // copa
                using (var black = new SolidBrush(Color.FromArgb(255, 30, 30, 36)))
                using (var band = new SolidBrush(_hatColor))
                {
                    g.FillRectangle(black, -rh * 1.15f, top + 1.2f * k, rh * 2.3f, 2.2f * k);
                    g.FillRectangle(black, -rh * 0.7f, top - 9.5f * k, rh * 1.4f, 11f * k);
                    g.FillRectangle(band, -rh * 0.7f, top - 1.2f * k, rh * 1.4f, 2f * k);
                }
                break;
            case 2: // gorro con pompón
                using (var wool = new SolidBrush(_hatColor))
                {
                    g.FillPie(wool, -rh * 1.0f, top - rh * 0.55f, rh * 2f, rh * 1.9f, 180, 180);
                    g.FillRectangle(wool, -rh * 1.02f, top + rh * 0.3f, rh * 2.04f, 2.4f * k);
                    Dot(g, Snow, 0, top - rh * 0.55f, 2.4f * k);
                }
                break;
            case 3: // cubeta
                using (var metal = new SolidBrush(Color.FromArgb(255, 140, 150, 160)))
                {
                    g.FillPolygon(metal, new[]
                    {
                        new PointF(-rh * 0.9f, top + 2.5f * k), new PointF(rh * 0.9f, top + 2.5f * k),
                        new PointF(rh * 0.6f, top - 8f * k), new PointF(-rh * 0.6f, top - 8f * k),
                    });
                }
                break;
        }
    }

    private static void Ball(Graphics g, Pen outline, float cx, float cy, float r)
    {
        g.FillEllipse(Shade, cx - r, cy - r, r * 2, r * 2);
        float ri = r * 0.88f;
        g.FillEllipse(Snow, cx - r * 0.08f - ri, cy - r * 0.1f - ri, ri * 2, ri * 2);
        g.DrawEllipse(outline, cx - r, cy - r, r * 2, r * 2);
    }

    private static void Dot(Graphics g, Brush b, float cx, float cy, float r) =>
        g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
}
