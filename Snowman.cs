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
    // En unidades (después de ScaleTransform(k)), igual que el prototipo web (snowdraw.js).

    private static readonly Color SnShadow = Gfx.Rgb(198, 212, 232), SnMid = Gfx.Rgb(226, 235, 247), SnLight = Gfx.Rgb(243, 247, 253);
    private static readonly Color SnRim = Gfx.Rgb(150, 170, 198, 217), SnSpeck = Gfx.Rgb(190, 206, 228, 230);
    private static readonly Color CoalC = Gfx.Rgb(36, 36, 42), CoalHi = Gfx.Rgb(255, 255, 255, 140);
    private static readonly Color CarrotC = Gfx.Rgb(240, 128, 32), CarrotDark = Gfx.Rgb(194, 90, 16);
    private static readonly Color Cheek = Gfx.Rgb(255, 140, 150, 89), Stick = Gfx.Rgb(110, 70, 40), StickDark = Gfx.Rgb(78, 48, 24);
    private static readonly Color GroundShadow = Gfx.Rgb(90, 110, 150, 56), WhiteStripe = Gfx.Rgb(255, 255, 255, 217);

    private readonly int _seed = Rng.Int(1000);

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
        float bob = moving && !held ? MathF.Abs(step) * (fleeing ? 4.5f : 2.5f) : 0f;
        float tilt = fleeing ? _dir * 9f + step * 6f : moving && !held ? step * 4f : 0f; // corriendo se inclina hacia adelante

        var saved = g.Save();
        if (held)
        {
            // cuelga de la cabeza (el punto donde lo agarraste) y se columpia
            g.TranslateTransform(X, GroundY - 66 * k);
            g.RotateTransform(_swing * 22f + step * 3f);
            g.TranslateTransform(0, 66 * k);
        }
        else
        {
            g.TranslateTransform(X, GroundY);
            g.RotateTransform(tilt);
        }
        g.ScaleTransform(k, k);

        float rb = 16 * Seg(p, 0.12f, 0.45f);
        float rm = 12 * Seg(p, 0.45f, 0.68f);
        float rh = 9 * Seg(p, 0.68f, 0.85f);
        float up = lift * 4 + bob;

        // sombra en el suelo y montoncito de nieve al empezar a construir
        if (!held) Gfx.Ell(g, 0, 1, 4 + 16 * Math.Max(rb / 16, 0.3f), 3.2f, GroundShadow);
        float mound = Seg(p, 0f, 0.15f) * (1f - Seg(p, 0.3f, 0.45f));
        if (mound > 0.01f) Gfx.HalfEllipseTop(g, 0, 0.5f, 15 * mound, 7 * mound, SnLight);

        // patitas
        if (lift > 0)
        {
            float fr = 4.5f * lift;
            float s1 = moving ? step : 0, s2 = moving ? -step : 0;
            Ball(g, -6 + s1 * 4, -fr * 0.8f - Math.Max(0, s1) * 3, fr, 3);
            Ball(g, 6 + s2 * 4, -fr * 0.8f - Math.Max(0, s2) * 3, fr, 4);
        }

        float yb = -rb + 2 - up;
        float ym = yb - rb - rm + 4;
        float yh = ym - rm - rh + 3.5f;

        // brazos de rama (detrás del cuerpo), con ramita y deditos
        float arms = Seg(p, 0.93f, 0.97f);
        if (_hasArms && arms > 0 && rm > 1)
        {
            float swing = moving ? step * 5 : 0;
            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = side * rm * 0.7f, y0 = ym - 1;
                float x1 = side * (rm * 0.7f + 13 * arms), y1 = y0 - (7 - side * swing) * arms;
                if (fleeing || held) // brazos arriba, agitándolos del susto
                {
                    x1 = side * (rm * 0.6f + 7);
                    y1 = y0 - 14 + side * step * 4;
                }
                var P = new[]
                {
                    new PointF(x0, y0), new PointF(Gfx.Lerp(x0, x1, 0.35f), Gfx.Lerp(y0, y1, 0.3f) - 1),
                    new PointF(Gfx.Lerp(x0, x1, 0.7f), Gfx.Lerp(y0, y1, 0.7f) + 0.5f), new PointF(x1, y1),
                };
                var pts = Gfx.Taper(g, P, 1.9f, 1.1f, Stick, null, 14);
                var bp = pts[9];
                Gfx.Line(g, bp.X, bp.Y, bp.X + side * 2.2f * arms, bp.Y - 4 * arms, Stick, 1f);
                float ang = MathF.Atan2(y1 - y0, x1 - x0);
                foreach (float a in new[] { -0.5f, 0f, 0.5f })
                    Gfx.Line(g, x1, y1, x1 + MathF.Cos(ang + a) * 2.6f * arms, y1 + MathF.Sin(ang + a) * 2.6f * arms, StickDark, 0.7f);
            }
        }

        if (rb > 0.5f) Ball(g, 0, yb, rb, 1);
        if (rm > 0.5f) Ball(g, 0, ym, rm, 2);
        if (rh > 0.5f) Ball(g, 0, yh, rh, 3);

        if (rh > 0.5f) DrawFace(g, p, yb, ym, yh, rh);

        // "¡!" de susto
        if ((fleeing || _state == State.Dragged) && _t < 1.1f)
        {
            float top = rh > 0.5f ? yh - rh - (_hat != 0 && p >= 0.985f ? 11 : 0) : rm > 0.5f ? ym - rm : yb - rb;
            var red = Gfx.Rgb(220, 40, 40);
            Gfx.Line(g, 0, top - 17, 0, top - 9, red, 2.4f);
            Gfx.Ell(g, 0, top - 5, 1.4f, 1.4f, red);
        }

        g.Restore(saved);
    }

    /// <summary>Bola de nieve con volumen: 4 capas de luz desde arriba a la izquierda y puntitos de textura.</summary>
    private void Ball(Graphics g, float cx, float cy, float r, int n)
    {
        Gfx.Ell(g, cx, cy, r, r, SnShadow, SnRim);
        Gfx.Ell(g, cx - r * 0.06f, cy - r * 0.08f, r * 0.9f, r * 0.9f, SnMid);
        Gfx.Ell(g, cx - r * 0.16f, cy - r * 0.2f, r * 0.7f, r * 0.7f, SnLight);
        Gfx.Ell(g, cx - r * 0.3f, cy - r * 0.34f, r * 0.36f, r * 0.36f, Color.White);
        int seed = n + _seed;
        for (int i = 0; i < 6; i++)
        {
            float a = (seed * 7.3f + i * 2.1f) % 6.283f, d = r * (0.35f + ((seed * 13 + i * 5) % 10) / 16f);
            Gfx.Ell(g, cx + MathF.Cos(a) * d * 0.9f, cy + MathF.Sin(a) * d * 0.9f, r * 0.05f, r * 0.05f, SnSpeck);
        }
    }

    private void DrawFace(Graphics g, float p, float yb, float ym, float yh, float rh)
    {
        float look = _look, ex = look * 2.2f;

        // botones de carbón
        if (p >= 0.91f)
            foreach (var (bx, by, r) in new[] { (look * 1.2f, ym - 3.5f, 1.5f), (look * 1.2f, ym + 3f, 1.5f), (look * 1.5f, yb - 5f, 1.6f) })
            {
                Gfx.Ell(g, bx, by, r, r, CoalC);
                Gfx.Ell(g, bx - r * 0.35f, by - r * 0.35f, r * 0.3f, r * 0.3f, CoalHi);
            }

        // bufanda a rayas con flequito
        if (_hasScarf && p >= 0.96f)
        {
            var col = _scarfColor;
            var dark = Gfx.Darken(col, 0.3f);
            float ny = yh + rh - 2.6f, side = look >= 0 ? -1 : 1;
            float sway = MathF.Sin(_walkPhase * 0.5f) * 1.5f;
            Gfx.RoundRect(g, -rh * 0.98f, ny - 0.2f, rh * 1.96f, 4, 1.8f, col);
            Gfx.Rect(g, -rh * 0.95f, ny + 2.8f, rh * 1.9f, 0.9f, dark);
            foreach (float sx in new[] { -4f, 0f, 4f }) Gfx.Rect(g, sx - 0.5f, ny, 1, 3.8f, WhiteStripe);
            float tx = side * rh * 0.45f - 1.7f + sway;
            Gfx.RoundRect(g, tx, ny + 2, 3.4f, 8.5f, 1, col);
            Gfx.Rect(g, tx, ny + 5, 3.4f, 0.9f, WhiteStripe);
            Gfx.Rect(g, tx, ny + 7.2f, 3.4f, 0.9f, WhiteStripe);
            for (int i = 0; i < 4; i++) Gfx.Line(g, tx + 0.5f + i * 0.8f, ny + 10.5f, tx + 0.5f + i * 0.8f, ny + 12, dark, 0.5f);
        }

        // mejillas y ojos de carbón con brillo
        if (p >= 0.86f)
        {
            Gfx.Ell(g, ex - 4.6f, yh + 1.6f, 1.6f, 1, Cheek);
            Gfx.Ell(g, ex + 4.6f, yh + 1.6f, 1.6f, 1, Cheek);
            if (_blinkLeft > 0)
            {
                Gfx.Line(g, ex - 4.4f, yh - 2.2f, ex - 2, yh - 2.2f, CoalC, 0.9f);
                Gfx.Line(g, ex + 2, yh - 2.2f, ex + 4.4f, yh - 2.2f, CoalC, 0.9f);
            }
            else
                foreach (float e in new[] { -3.2f, 3.2f })
                {
                    Gfx.Ell(g, ex + e, yh - 2.2f, 1.4f, 1.5f, CoalC);
                    Gfx.Ell(g, ex + e - 0.45f, yh - 2.7f, 0.45f, 0.45f, CoalHi);
                }
        }

        // boca de carbón
        if (p >= 0.9f)
            for (int j = -2; j <= 2; j++)
                Gfx.Ell(g, ex + j * 1.7f, yh + 3.6f - (4 - j * j) * 0.25f + 1, 0.62f, 0.62f, CoalC);

        // nariz de zanahoria (apunta hacia donde mira) con rayitas
        if (p >= 0.88f)
        {
            float a = MathF.Abs(look);
            if (a < 0.2f) Gfx.Ell(g, ex, yh + 0.5f, 1.7f, 1.7f, CarrotC, CarrotDark, 0.5f);
            else
            {
                float s = MathF.Sign(look), len = 3 + 6 * a;
                Gfx.Poly(g, new[] { new PointF(ex + s * 0.5f, yh - 0.9f), new PointF(ex + s * 0.5f, yh + 1.9f), new PointF(ex + s * len, yh + 0.6f) },
                    CarrotC, CarrotDark, 0.4f);
                foreach (float t in new[] { 0.35f, 0.6f })
                    Gfx.Line(g, ex + s * len * t, yh - 0.4f + t * 0.7f, ex + s * len * t, yh + 1.4f - t * 0.5f, CarrotDark, 0.35f);
            }
        }

        if (p >= 0.985f) DrawHat(g, yh, rh);
    }

    private void DrawHat(Graphics g, float yh, float rh)
    {
        float top = yh - rh;
        var col = _hatColor;
        var dark = Gfx.Darken(col, 0.28f);
        switch (_hat)
        {
            case 1: // sombrero de copa con brillo y listón
                Gfx.Poly(g, new[] { new PointF(-rh * 0.72f, top + 1.6f), new PointF(rh * 0.72f, top + 1.6f), new PointF(rh * 0.68f, top - 9.5f), new PointF(-rh * 0.68f, top - 9.5f) }, Gfx.Rgb(29, 29, 34));
                Gfx.Rect(g, -rh * 0.55f, top - 9, 1.6f, 10, Gfx.Rgb(255, 255, 255, 31));
                Gfx.Rect(g, -rh * 0.71f, top - 1.4f, rh * 1.42f, 2.2f, col);
                Gfx.Ell(g, 0, top + 2, rh * 1.2f, 1.4f, Gfx.Rgb(17, 17, 21));
                Gfx.Ell(g, 0, top - 9.5f, rh * 0.68f, 0.9f, Gfx.Rgb(43, 43, 49));
                break;
            case 2: // gorro tejido con orilla doblada y pompón esponjado
                Gfx.HalfEllipseTop(g, 0, top + 0.6f, rh, rh * 0.98f, col);
                for (int i = -3; i <= 3; i++) Gfx.Line(g, i * 2.2f, top - rh * 0.75f + MathF.Abs(i) * 0.9f, i * 2.3f, top + 0.6f, dark, 0.45f);
                Gfx.RoundRect(g, -rh * 1.04f, top - 0.2f, rh * 2.08f, 3, 1.2f, dark);
                for (int i = -6; i <= 6; i++) Gfx.Line(g, i * 1.3f, top + 0.1f, i * 1.3f, top + 2.5f, Gfx.Rgb(0, 0, 0, 46), 0.35f);
                Gfx.Ell(g, -1, top - rh * 0.95f, 1.6f, 1.6f, Color.White, Gfx.Rgb(180, 190, 205, 230), 0.5f);
                Gfx.Ell(g, 1, top - rh * 0.95f - 0.4f, 1.7f, 1.7f, Color.White);
                Gfx.Ell(g, 0, top - rh * 0.95f - 1.2f, 1.5f, 1.5f, Gfx.Rgb(251, 253, 255));
                break;
            case 3: // cubeta de metal con brillo
                Gfx.Poly(g, new[] { new PointF(-rh * 0.9f, top + 2.5f), new PointF(rh * 0.9f, top + 2.5f), new PointF(rh * 0.62f, top - 8), new PointF(-rh * 0.62f, top - 8) },
                    Gfx.Rgb(140, 150, 162), Gfx.Rgb(100, 110, 122), 0.6f);
                Gfx.Rect(g, -rh * 0.35f, top - 7.5f, 1.4f, 9.5f, Gfx.Rgb(255, 255, 255, 89));
                Gfx.Ell(g, 0, top + 2.5f, rh * 0.9f, 1, Gfx.Rgb(120, 130, 142));
                Gfx.Ell(g, 0, top - 8, rh * 0.62f, 0.8f, Gfx.Rgb(170, 180, 190));
                break;
        }
    }
}
