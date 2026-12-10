using System.Drawing.Drawing2D;

namespace Nevada;

internal enum CatKind { Negro, Naranja }

/// <summary>
/// Gatos que se suben al borde de una ventana con mucha nieve y la tiran a manotazos (como los vasos).
/// - El negro es tranquilo: empieza en una orilla, avanza al centro y sigue hasta el otro lado.
/// - El naranja con blanco es más loco: más rápido, manotazos más fuertes, ataques de "zoomies"
///   (corre de un lado a otro pateando nieve), se agazapa moviendo la cola y salta, y brinca sobre su amigo.
/// </summary>
internal sealed class Cat
{
    private enum St { Jumping, Walking, Sitting, Looking, Swatting, Pausing, Running, Crouching, Hopping, Leaving, Vanishing, Gone }

    private sealed record Personality(float Walk, float Run, int SwatsMin, int SwatsMax, float SwatTime,
        float StepMin, float StepMax, float KnockMax, float KnockMin, float ZoomiesChance, float PounceChance,
        float LeaveChance, float FirstLook, float Look);

    // Velocidades y pasos en unidades del dibujo por segundo (1 u ≈ 1.6 px a 100 %); empujón de la nieve en px/s.
    private static readonly Personality Calm = new(28, 0, 2, 3, 0.40f, 15, 22, 170, 60, 0, 0, 0, 0.6f, 0.18f);
    private static readonly Personality Crazy = new(48, 110, 3, 5, 0.28f, 13, 26, 240, 100, 0.25f, 0.15f, 0.05f, 0.4f, 0.22f);

    /// <summary>Tamaño del gato respecto al dibujo base (~28 px sentado); 1.6 ≈ 45 px a 100 %.</summary>
    private const float Size = 1.6f;

    public readonly IntPtr Hwnd;
    public readonly CatKind Kind;
    public bool Gone => _st == St.Gone;
    public float X => _x;
    public bool Airborne => _st is St.Jumping or St.Hopping or St.Leaving or St.Vanishing;

    private readonly Personality _p;
    private St _st = St.Jumping, _afterHop = St.Walking;
    private float _t, _x, _y;
    private readonly float _k;
    private int _face;
    private readonly int _inward;
    private readonly float _a, _b;
    private readonly int _left0, _top0;

    private float _jx0, _jy0, _jx1, _jy1, _jdur, _jh;
    private float _targetX, _walkPh, _tail, _sit, _look, _lookTarget, _paw, _crouch, _earsBack, _alpha = 1f;
    private float _blinkTimer = Rng.Range(1, 4), _blinkLeft, _waitDur, _kickTimer;
    private int _swatsLeft, _stops, _zoomies;
    private float _hopCooldown;
    private bool _struck, _looked, _wild, _stepPositive, _landKnock;
    private readonly List<float> _runPath = new();

    public Cat(Ledge ledge, (int A, int B) span, float scale, CatKind kind, bool fromLeft)
    {
        Hwnd = ledge.Hwnd;
        Kind = kind;
        _p = kind == CatKind.Naranja ? Crazy : Calm;
        _left0 = ledge.Left;
        _top0 = ledge.Top;
        _k = scale * Size;
        _a = span.A;
        _b = span.B;

        _inward = fromLeft ? 1 : -1;
        _face = _inward;
        float edge = fromLeft ? _a : _b;

        // Brinca desde un lado de la ventana hasta la orilla del borde.
        _x = edge - _inward * 18 * _k;
        _y = ledge.Top + 26 * _k;
        StartJump(edge + _inward * 12 * _k, StandY(ledge, edge + _inward * 12 * _k), 0.55f, 16);
    }

    private static float StandY(Ledge l, float x) => l.Top - l.HeightAt(x) * 0.85f;

    public RectangleF Bounds => new(_x - 34 * _k, _y - 36 * _k, 68 * _k, 40 * _k);

    // ---------------------------------------------------------------- comportamiento

    public void Update(float dt, World world, IReadOnlyList<Cat> cats)
    {
        _t += dt;
        _hopCooldown -= dt;
        _tail += dt * (_st is St.Swatting or St.Crouching or St.Running ? 7f : 2.5f);
        _blinkTimer -= dt;
        if (_blinkTimer <= 0) { _blinkLeft = 0.15f; _blinkTimer = Rng.Range(2f, 6f); }
        if (_blinkLeft > 0) _blinkLeft -= dt;
        Ease(ref _look, _lookTarget, dt * 6);
        Ease(ref _crouch, _st == St.Crouching ? 1 : 0, dt * 8);
        Ease(ref _earsBack, _st is St.Running or St.Crouching ? 1 : 0, dt * 6);

        var L = world.LedgeOf(Hwnd);
        bool lost = L == null || L.Left != _left0 || L.Top != _top0 || !L.IsVisibleAt(_x);
        if (lost && !Airborne)
        {
            // ¡Movieron la ventana o la taparon! Se asusta y se va de un brinco.
            StartJump(_x - _face * 20 * _k, _y - 22 * _k, 0.4f, 16);
            Go(St.Vanishing);
        }

        switch (_st)
        {
            case St.Jumping:
            case St.Hopping:
            {
                float p = Math.Min(1f, _t / _jdur);
                Arc(p);
                if (p < 1) break;
                if (L == null) { Go(St.Gone); break; }
                _y = StandY(L, _x);
                if (_landKnock)
                {
                    // aterrizaje del salto: la nieve sale volando para los dos lados
                    _landKnock = false;
                    world.KnockSnow(L, _x - 16 * _k, _x, -1, _k / Size, _p.KnockMax);
                    world.KnockSnow(L, _x, _x + 16 * _k, 1, _k / Size, _p.KnockMax);
                }
                Go(_st == St.Jumping ? St.Sitting : _afterHop);
                break;
            }

            case St.Walking:
            case St.Running:
            {
                bool running = _st == St.Running;
                Ease(ref _sit, 0, dt * 10);
                float dx = _targetX - _x, step = (running ? _p.Run : _p.Walk) * _k * dt;
                if (dx != 0) _face = MathF.Sign(dx);

                // ¿Su amigo está en el camino? Lo brinca.
                foreach (var o in cats)
                {
                    if (o == this || o.Hwnd != Hwnd || o.Airborne) continue;
                    float ahead = (o.X - _x) * _face;
                    if (ahead > 0 && ahead < 20 * _k && MathF.Abs(dx) > ahead)
                    {
                        if (_hopCooldown > 0)
                        {
                            // ya lo brincó hace poco: mejor se detiene aquí
                            _runPath.Clear();
                            _targetX = _x;
                            break;
                        }
                        _hopCooldown = Rng.Range(4f, 8f);
                        _afterHop = _st;
                        StartJump(_x + _face * Math.Min(MathF.Abs(dx), 34 * _k), _y, 0.42f, 12);
                        Go(St.Hopping);
                        goto done;
                    }
                }

                if (MathF.Abs(dx) <= step)
                {
                    _x = _targetX;
                    if (running && _runPath.Count > 0) { _targetX = _runPath[0]; _runPath.RemoveAt(0); }
                    else { _wild = false; Go(St.Sitting); }
                }
                else _x += MathF.Sign(dx) * step;

                _walkPh += dt * (running ? 22 : 10);
                bool pos = MathF.Sin(_walkPh) > 0;
                if (pos != _stepPositive) { L?.Dig(_x + _face * 4 * _k, 1.4f * _k, 0.4f * _k); _stepPositive = pos; } // huellitas
                if (running && L != null && (_kickTimer -= dt) <= 0)
                {
                    _kickTimer = 0.08f; // va pateando nieve hacia atrás
                    world.KnockSnow(L, _x - 3 * _k, _x + 3 * _k, -_face, _k / Size, _p.KnockMin);
                }
                if (L != null) _y += (StandY(L, _x) - _y) * Math.Min(1f, dt * 12);
                done:
                break;
            }

            case St.Sitting:
                Ease(ref _sit, 1, dt * 10);
                if (L != null) _y += (StandY(L, _x) - _y) * Math.Min(1f, dt * 12);
                if (_t < 0.3f || L == null) break;
                Decide(L);
                break;

            case St.Looking:
                if (_t >= _waitDur) { _lookTarget = 0; _wild = false; Go(St.Sitting); }
                break;

            case St.Crouching:
            {
                // se agazapa moviendo las pompas... y ¡salta!
                Ease(ref _sit, 0, dt * 10);
                if (_t < _waitDur) break;
                float land = Math.Clamp(_x + _face * Rng.Range(20f, 28f) * _k, _a + 12 * _k, _b - 12 * _k);
                _landKnock = true;
                _afterHop = St.Sitting;
                StartJump(land, L != null ? StandY(L, land) : _y, 0.45f, 14);
                Go(St.Hopping);
                break;
            }

            case St.Swatting:
            {
                float T = _p.SwatTime, wind = T * 0.35f, strike = T * 0.52f;
                if (_t < wind) _paw = -_t / wind * 0.4f;
                else if (_t < strike) _paw = -0.4f + (_t - wind) / (strike - wind) * 1.4f;
                else _paw = 1f - (_t - strike) / (T - strike);

                if (!_struck && _t >= strike - 0.02f && L != null)
                {
                    _struck = true;
                    // la pata alcanza de ~8 a ~26 unidades frente al gato
                    float near = _x + _face * 8 * _k, far = _x + _face * 26 * _k;
                    world.KnockSnow(L, MathF.Min(near, far), MathF.Max(near, far), _face, _k / Size, Rng.Range(_p.KnockMin, _p.KnockMax));
                    if (Rng.Chance(0.5f)) _face = -_face; // a veces alterna de lado
                }
                if (_t >= T)
                {
                    _paw = 0;
                    if (--_swatsLeft > 0) { _struck = false; _t = 0; }
                    else { _waitDur = Rng.Range(0.2f, 0.7f); Go(St.Pausing); }
                }
                break;
            }

            case St.Pausing:
                if (_t < _waitDur || L == null) break;
                _stops++;
                float next = _x + _inward * Rng.Range(_p.StepMin, _p.StepMax) * _k;
                bool atEnd = _inward > 0 ? next > _b - 10 * _k : next < _a + 10 * _k;
                bool clean = L.Average((_a + _b) / 2f, (_b - _a) / 2f) < 1.2f * L.Scale;
                if (atEnd || clean || _stops > 45 || Rng.Chance(_p.LeaveChance))
                {
                    // terminó (o se aburrió): brinca fuera por la orilla hacia la que iba
                    float edge = _inward > 0 ? _b : _a;
                    _face = _inward;
                    StartJump(edge + _inward * 26 * _k, L.Top + 44 * _k, 0.6f, 16);
                    Go(St.Leaving);
                }
                else
                {
                    _targetX = next;
                    Go(St.Walking);
                }
                break;

            case St.Leaving:
            case St.Vanishing:
            {
                Ease(ref _sit, 0, dt * 10);
                float p = Math.Min(1f, _t / _jdur);
                Arc(p);
                _alpha = _st == St.Vanishing ? 1 - p : Math.Min(1f, (1 - p) * 2.5f);
                if (p >= 1) _st = St.Gone;
                break;
            }
        }
    }

    /// <summary>Qué hace en esta parada (semialeatorio, según su personalidad).</summary>
    private void Decide(Ledge L)
    {
        if (!_looked && Rng.Chance(_stops == 0 ? _p.FirstLook : _p.Look))
        {
            _looked = true;
            _lookTarget = 1;
            _wild = Kind == CatKind.Naranja && Rng.Chance(0.6f); // ojos de loco
            _waitDur = Rng.Range(0.8f, 2f);
            Go(St.Looking);
            return;
        }
        _looked = false;

        float r = Rng.F();
        if (r < _p.ZoomiesChance && _zoomies < 2)
        {
            // ¡zoomies! corre para allá, para acá, y regresa
            _runPath.Clear();
            float span = _b - _a, m = 12 * _k;
            for (int i = 0; i < 2 + Rng.Int(2); i++)
                _runPath.Add(Math.Clamp(_a + m + Rng.F() * (span - 2 * m), _a + m, _b - m));
            _runPath.Add(_x);
            _targetX = _runPath[0];
            _runPath.RemoveAt(0);
            _wild = true;
            _zoomies++;
            Go(St.Running);
            return;
        }
        if (r < _p.ZoomiesChance + _p.PounceChance)
        {
            _face = Rng.Chance(0.7f) ? _inward : -_inward;
            _wild = true;
            _waitDur = Rng.Range(0.5f, 1f);
            Go(St.Crouching);
            return;
        }

        // Manotazos: casi siempre hacia donde hay más nieve; a veces al azar (es un gato).
        float reach = 17 * _k;
        float ahead = L.Average(_x + _inward * reach, 9 * _k), behind = L.Average(_x - _inward * reach, 9 * _k);
        _face = ahead >= behind ? _inward : -_inward;
        if (Rng.Chance(0.25f)) _face = Rng.Chance(0.5f) ? 1 : -1;
        _swatsLeft = _p.SwatsMin + Rng.Int(_p.SwatsMax - _p.SwatsMin + 1);
        _struck = false;
        Go(St.Swatting);
    }

    private void StartJump(float x1, float y1, float dur, float height)
    {
        _jx0 = _x; _jy0 = _y; _jx1 = x1; _jy1 = y1; _jdur = dur; _jh = height;
        _lookTarget = 0;
    }

    private void Arc(float p)
    {
        _x = _jx0 + (_jx1 - _jx0) * p;
        _y = _jy0 + (_jy1 - _jy0) * p - MathF.Sin(MathF.PI * p) * _jh * _k;
    }

    private void Go(St s) { _st = s; _t = 0; }

    private static void Ease(ref float v, float target, float f) => v += (target - v) * Math.Min(1f, f);
    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    // ---------------------------------------------------------------- dibujo
    // Una sola silueta por gato (cuerpo, cabeza, patas cercanas, cola): el contorno queda solo por fuera.
    // Encima, recortado a la silueta: luz desde arriba, sombra abajo, textura de pelo y (en el naranja)
    // rayas y zonas blancas difuminadas. En unidades (ScaleTransform(face·k, k)), mirando a la derecha.

    private sealed record Coat(Color Fur, Color Light, Color FurDark, Color Rim, Color? Stripe, Color? White,
        Color Eye, Color EyeDark, Color Inner, Color Nose, Color Whisker);

    private static readonly Coat Black = new(Gfx.Rgb(32, 32, 38), Gfx.Rgb(96, 98, 116), Gfx.Rgb(20, 20, 25),
        Gfx.Rgb(100, 100, 116, 170), null, null, Gfx.Rgb(200, 214, 74), Gfx.Rgb(120, 140, 30), Gfx.Rgb(70, 52, 60),
        Gfx.Rgb(66, 50, 58), Gfx.Rgb(210, 210, 222, 150));

    private static readonly Coat Orange = new(Gfx.Rgb(222, 136, 54), Gfx.Rgb(250, 196, 128), Gfx.Rgb(178, 98, 34),
        Gfx.Rgb(110, 56, 18, 190), Gfx.Rgb(168, 80, 22, 175), Gfx.Rgb(251, 246, 238), Gfx.Rgb(222, 186, 64),
        Gfx.Rgb(150, 110, 20), Gfx.Rgb(236, 160, 150), Gfx.Rgb(214, 120, 120), Gfx.Rgb(255, 255, 255, 190));

    private readonly int _seed = Rng.Int(100000);

    public void Draw(Graphics g)
    {
        if (_alpha <= 0.01f) return;
        var C = Kind == CatKind.Naranja ? Orange : Black;
        float s = _sit, cr = _crouch;
        bool walking = _st is St.Walking or St.Running or St.Jumping or St.Hopping or St.Leaving or St.Vanishing;
        float wp = walking ? MathF.Sin(_walkPh) : 0;
        float drop = cr * 3.5f;
        float wiggle = _st == St.Crouching ? MathF.Sin(_t * 28) * 0.8f : 0; // pompas que se menean
        bool airborne = Airborne;

        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(_x, _y);
        g.ScaleTransform(_face * _k, _k);
        Gfx.Alpha = _alpha;
        try
        {
            // sombra suave en el piso
            if (!airborne) Shade.Soft(g, Lerp(0, 0, s), 0.4f, Lerp(16, 10, s), 1.6f, Gfx.Rgb(0, 0, 0, 70), 4);

            float fy = Lerp(-8, -12, s) + drop;
            float fx = Lerp(10.5f, 6.8f, s);
            float hx = Lerp(13, 4.6f, s) - cr * 1.5f, hy = Lerp(-17, -26, s) + drop * 1.2f;
            bool front = _look > 0.5f;
            float eb = _earsBack;

            // ---- patas del lado lejano (un poco más oscuras, detrás)
            using (var far = new Silhouette())
            {
                if (s < 0.95f)
                    Leg(far, -9 + wiggle, -7 + drop, -9.5f + wp * 2.4f + wiggle, Lerp(-7 + drop, 0, 1 - s), 3.1f);
                Leg(far, Lerp(8.5f, 5, s), fy, Lerp(8.5f, 5, s) - wp * 2.2f, 0, 2.9f);
                Shade.Body(g, far, C.FurDark, C.Rim, 0.5f, r => Shade.VBand(g, r, 0, 0.6f, Color.FromArgb(50, C.Light), Color.FromArgb(0, C.Light)));
            }

            // ---- silueta principal
            using var body = new Silhouette();
            float sw = MathF.Sin(_tail);
            var T = new[]
            {
                new PointF(Lerp(-11, -6, s) + wiggle, Lerp(-12, -3, s) + drop),
                new PointF(Lerp(-19, -14, s) + wiggle, Lerp(-15, -0.5f, s) + drop),
                new PointF(Lerp(-25 + sw * 2, -21, s), Lerp(-19, -2 + sw, s) + drop),
                new PointF(Lerp(-22 + sw * 4, -20 + sw * 2, s), Lerp(-27, -8 + sw * 1.5f, s) + drop),
            };
            var tail = body.Taper(T, 3.4f, 1.6f, 20);

            float rx = Lerp(-8, -3, s) + wiggle, ry = Lerp(-11, -7, s) + drop;
            float tx = Lerp(0, 0.5f, s), ty = Lerp(-11.5f, -13, s) + drop;
            float cx = Lerp(7.5f, 3.8f, s), cy = Lerp(-11.8f, -15.5f, s) + drop * 0.8f;
            body.Ellipse(rx, ry, Lerp(7, 7.6f, s), Lerp(6.3f, 6.6f, s));
            body.Ellipse(tx, ty, Lerp(11.5f, 5.6f, s), Lerp(5.4f, 9.6f, s));
            body.Ellipse(cx, cy, Lerp(5.2f, 4.6f, s), Lerp(5.6f, 5.8f, s));
            if (s > 0.05f)
            {
                body.Ellipse(-3.5f, -5.5f, 6.2f * s, 5.6f * s);   // anca sentada
                body.Ellipse(1, -1.1f, 4.6f * s, 1.7f);           // pata trasera sentada
            }
            PointF nearBackPaw = default;
            if (s < 0.95f)
                nearBackPaw = Leg(body, -6 + wiggle, -7 + drop, -5.5f - wp * 2.4f + wiggle, Lerp(-7 + drop, 0, 1 - s), 3.2f);
            PointF frontPaw;
            if (_paw != 0)
            {
                float pw = _paw;
                float px = pw < 0 ? Lerp(fx, 10, -pw / 0.4f) : Lerp(fx, 18, pw);
                float py = pw < 0 ? Lerp(0, -21, -pw / 0.4f) : Lerp(0, -3, pw);
                frontPaw = Leg(body, fx, fy - 2, px, py, 3);
            }
            else frontPaw = Leg(body, fx, fy, fx + wp * 2.2f, 0, 3);

            body.Ellipse(Lerp(10, 4, s), Lerp(-15, -21, s) + drop, 3.8f, 4.2f);              // cuello
            body.Ellipse(hx, hy, 6.4f, 5.8f);                                                  // cabeza
            body.Ellipse(hx + (front ? 0 : 0.8f), hy + 2.2f, front ? 5.2f : 5, 3.4f);         // cachetes
            if (!front) body.Ellipse(hx + 5.1f, hy + 1.2f, 2.6f, 2.2f);                       // hocico
            var ears = EarShapes(hx, hy, front, eb);
            foreach (var e in ears) body.Curved(e.Outer);

            var bb = body.Bounds;
            Shade.Body(g, body, C.Fur, C.Rim, 0.5f, r =>
            {
                // luz que viene de arriba y sombra abajo (volumen)
                Shade.VBand(g, r, 0, 0.42f, Color.FromArgb(Kind == CatKind.Negro ? 95 : 120, C.Light), Color.FromArgb(0, C.Light));
                Shade.VBand(g, r, 0.55f, 1, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(Kind == CatKind.Negro ? 80 : 70, 40, 20, 10));
                if (Kind == CatKind.Negro)
                {
                    Shade.Soft(g, Lerp(-2, -0.5f, s), Lerp(-15.8f, -20.5f, s) + drop, Lerp(10, 3, s), Lerp(2, 3.2f, s), Color.FromArgb(70, C.Light));
                    Shade.Soft(g, hx - 1, hy - 3.5f, 4, 2, Color.FromArgb(90, C.Light), 4);
                }
                if (C.Stripe is Color st)
                {
                    // rayas atigradas (se recortan solas en la orilla, como el pelo de verdad)
                    foreach (float ox in s < 0.5f ? new[] { -9f, -6f, -3f, 0f, 3f } : new[] { -3.5f, -1f, 1.5f })
                    {
                        float bx = Lerp(ox, ox * 0.6f, s), by = Lerp(-16.5f, -21, s) + drop;
                        Gfx.Taper(g, new[] { new PointF(bx - 0.6f, by), new PointF(bx + 0.8f, by + 1.6f), new PointF(bx + 0.2f, by + 3.2f), new PointF(bx - 0.4f, by + Lerp(5.4f, 4.4f, s)) }, 1.5f, 0.2f, st, null, 10);
                    }
                    for (int i = 0; i < 4; i++) // anillos de la cola
                    {
                        var p = tail[(int)((0.3f + i * 0.18f) * 20)];
                        Shade.Soft(g, p.X, p.Y, 1.9f, 1.9f, st, 3);
                    }
                    if (s > 0.5f) { Gfx.Taper(g, Gfx.Straight(-6.5f, -8.5f, -4.8f, -4.4f), 1.2f, 0.2f, st, null, 8); Gfx.Taper(g, Gfx.Straight(-3.5f, -9.8f, -2, -5.6f), 1.2f, 0.2f, st, null, 8); }
                    // frente con la "M"
                    if (front) foreach (float d in new[] { -1.6f, 0f, 1.6f }) Gfx.Taper(g, Gfx.Straight(hx + d, hy - 5.6f, hx + d * 0.75f, hy - 3.2f), 0.9f, 0.2f, st, null, 6);
                    else foreach (var (a0, b0, a1, b1) in new[] { (-2.6f, -5.2f, -1.2f, -3.2f), (-0.7f, -5.7f, 0.3f, -3.6f), (-4.8f, -2, -3, -0.6f) })
                            Gfx.Taper(g, Gfx.Straight(hx + a0, hy + b0, hx + a1, hy + b1), 0.9f, 0.2f, st, null, 6);
                }
                if (C.White is Color wh)
                {
                    // zonas blancas difuminadas: pecho, panza, hocico, patitas y punta de la cola
                    Shade.Soft(g, cx + 1.4f, cy + 1.8f, Lerp(4.4f, 4.2f, s), Lerp(5.2f, 6.6f, s), wh);
                    Shade.Soft(g, 1, Lerp(-6, -4.2f, s) + drop, Lerp(9, 4.4f, s), Lerp(2.6f, 3.4f, s), wh);
                    if (front) Shade.Soft(g, hx, hy + 3, 4.6f, 3.2f, wh);
                    else Shade.Soft(g, hx + 4.8f, hy + 2, 3.8f, 3, wh);
                    Shade.Soft(g, frontPaw.X + 0.5f, frontPaw.Y - 1, 2.8f, 2.2f, wh);
                    if (s < 0.95f) Shade.Soft(g, nearBackPaw.X + 0.5f, nearBackPaw.Y - 1, 2.8f, 2.2f, wh);
                    if (s > 0.05f) Shade.Soft(g, 1.5f, -1.2f, 3.6f, 1.9f, wh);
                    var tip = tail[^1];
                    Shade.Soft(g, tip.X, tip.Y, 3, 3, wh);
                }
                // textura de pelo (siempre igual para este gato: no "baila")
                float ang = Lerp(0.15f, 1.2f, s);
                Shade.Fur(g, r, _seed, 130, Color.FromArgb(Kind == CatKind.Negro ? 46 : 50, C.Light), 1.25f, ang, 0.2f);
                Shade.Fur(g, r, _seed + 7, 80, Color.FromArgb(36, 0, 0, 0), 1.15f, ang, 0.2f);
            });

            DrawFace(g, C, hx, hy, front, ears);
        }
        finally
        {
            Gfx.Alpha = 1f;
            g.Restore(saved);
        }
    }

    private sealed record EarShape(PointF[] Outer, PointF[] Inner);

    private static EarShape[] EarShapes(float hx, float hy, bool front, float eb)
    {
        // oreja: base ancha, punta un poco redondeada y orillas curvas
        static EarShape Make(PointF a, PointF tip, PointF b)
        {
            var mid = new PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            PointF L(PointF p, PointF q, float t) => new(Gfx.Lerp(p.X, q.X, t), Gfx.Lerp(p.Y, q.Y, t));
            var outer = new[] { a, L(L(a, tip, 0.55f), mid, -0.18f), tip, L(L(tip, b, 0.45f), mid, -0.18f), b, L(mid, tip, -0.25f) };
            var ia = L(a, tip, 0.25f);
            var ib = L(b, tip, 0.25f);
            var itip = L(tip, mid, 0.22f);
            var inner = new[] { L(ia, b, 0.12f), itip, L(ib, a, 0.12f) };
            return new EarShape(outer, inner);
        }
        if (front)
            return new[]
            {
                Make(new PointF(hx - 5.8f, hy - 1.4f), new PointF(hx - 5.2f - eb * 1.5f, hy - 9.4f + eb * 3), new PointF(hx - 1.2f, hy - 5)),
                Make(new PointF(hx + 1.2f, hy - 5), new PointF(hx + 5.2f + eb * 1.5f, hy - 9.4f + eb * 3), new PointF(hx + 5.8f, hy - 1.4f)),
            };
        return new[]
        {
            Make(new PointF(hx - 5, hy - 2.4f), new PointF(hx - 4.4f - eb * 2, hy - 9.8f + eb * 3.5f), new PointF(hx - 0.6f, hy - 5.4f)),
            Make(new PointF(hx - 0.9f, hy - 5.6f), new PointF(hx + 2.6f - eb * 2.5f, hy - 10.4f + eb * 3.5f), new PointF(hx + 4.6f, hy - 3.2f)),
        };
    }

    private void DrawFace(Graphics g, Coat C, float hx, float hy, bool front, EarShape[] ears)
    {
        // interior de las orejas (difuminado hacia la orilla)
        for (int i = 0; i < ears.Length; i++)
        {
            if (!front && i == 0) continue; // la oreja de atrás no se ve por dentro
            var e = ears[i].Inner;
            Gfx.Poly(g, e, Color.FromArgb(150, C.Inner));
            var c = new PointF((e[0].X + e[1].X + e[2].X) / 3, (e[0].Y + e[1].Y + e[2].Y) / 3);
            Shade.Soft(g, c.X, c.Y + 0.4f, 0.9f, 1.4f, Color.FromArgb(160, C.Inner), 3);
        }

        // ojos almendrados: contorno oscuro, iris con sombra del párpado, pupila de rendija (o redonda si está loco) y brillo
        if (_blinkLeft > 0)
        {
            if (front)
            {
                Gfx.QuadStroke(g, new PointF(hx - 3.6f, hy - 0.4f), new PointF(hx - 2.4f, hy + 0.3f), new PointF(hx - 1.2f, hy - 0.3f), Gfx.Rgb(10, 10, 12), 0.6f);
                Gfx.QuadStroke(g, new PointF(hx + 1.2f, hy - 0.3f), new PointF(hx + 2.4f, hy + 0.3f), new PointF(hx + 3.6f, hy - 0.4f), Gfx.Rgb(10, 10, 12), 0.6f);
            }
            else Gfx.QuadStroke(g, new PointF(hx + 2, hy - 0.6f), new PointF(hx + 3.2f, hy + 0.1f), new PointF(hx + 4.4f, hy - 0.9f), Gfx.Rgb(10, 10, 12), 0.6f);
        }
        else
        {
            var eyes = front ? new[] { (-2.4f, -0.5f, -0.12f), (2.4f, -0.5f, 0.12f) } : new[] { (3.2f, -0.8f, 0.1f) };
            float big = _wild ? 1 : 0;
            foreach (var (ex, ey, tilt) in eyes)
            {
                float w = front ? 1.5f : 1.25f, h = 1.38f + big * 0.25f;
                var outline = Almond(hx + ex, hy + ey, w + 0.2f, h + 0.18f, tilt);
                var eye = Almond(hx + ex, hy + ey, w, h, tilt);
                Gfx.Poly(g, outline, Gfx.Rgb(10, 10, 12));
                Gfx.Poly(g, eye, C.Eye);
                Shade.Soft(g, hx + ex, hy + ey - h * 0.7f, w * 0.9f, h * 0.32f, Color.FromArgb(110, C.EyeDark), 6);
                if (big > 0) Gfx.Ell(g, hx + ex + (front ? 0 : 0.25f), hy + ey, 0.95f, 0.95f, Gfx.Rgb(10, 10, 12));
                else Gfx.Poly(g, Almond(hx + ex + (front ? 0 : 0.25f), hy + ey, 1.15f, 0.36f, MathF.PI / 2), Gfx.Rgb(10, 10, 12));
                Gfx.Ell(g, hx + ex - 0.42f, hy + ey - 0.42f, 0.3f, 0.3f, Gfx.Rgb(255, 255, 255, 235));
            }
        }

        // nariz, boca y bigotes (finos y curvos)
        if (front)
        {
            Gfx.Poly(g, new[] { new PointF(hx - 0.9f, hy + 1.6f), new PointF(hx + 0.9f, hy + 1.6f), new PointF(hx + 0.25f, hy + 2.5f), new PointF(hx - 0.25f, hy + 2.5f) }, C.Nose);
            var mouth = Color.FromArgb(170, Gfx.Darken(C.Nose, 0.45f));
            Gfx.QuadStroke(g, new PointF(hx, hy + 2.5f), new PointF(hx - 0.5f, hy + 3.6f), new PointF(hx - 1.5f, hy + 3.2f), mouth, 0.35f);
            Gfx.QuadStroke(g, new PointF(hx, hy + 2.5f), new PointF(hx + 0.5f, hy + 3.6f), new PointF(hx + 1.5f, hy + 3.2f), mouth, 0.35f);
        }
        else Gfx.Ell(g, hx + 7.2f, hy + 0.5f, 0.55f, 0.45f, C.Nose);

        float wx = front ? hx : hx + 5.4f, wy = hy + 2.1f;
        foreach (int d in new[] { -1, 1 })
        {
            if (!front && d < 0) continue;
            for (int i = 0; i < 3; i++)
            {
                float y0 = wy + i * 0.5f, y1 = wy - 1.4f + i * 1.6f;
                Gfx.QuadStroke(g, new PointF(wx + d * 1.6f, y0), new PointF(wx + d * 5, y0 + (y1 - y0) * 0.3f - 0.4f), new PointF(wx + d * 8.6f, y1), C.Whisker, 0.22f);
            }
        }
    }

    /// <summary>Forma de almendra (ojo), girada.</summary>
    private static PointF[] Almond(float cx, float cy, float w, float h, float rot)
    {
        const int n = 10;
        var pts = new PointF[n * 2];
        float c = MathF.Cos(rot), s = MathF.Sin(rot);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)(n - 1), x = -w + 2 * w * t, yu = -h * MathF.Sin(MathF.PI * t), yl = h * 0.85f * MathF.Sin(MathF.PI * t);
            pts[i] = new PointF(cx + x * c - yu * s, cy + x * s + yu * c);
            float x2 = w - 2 * w * t, yl2 = h * 0.85f * MathF.Sin(MathF.PI * t);
            pts[n + i] = new PointF(cx + x2 * c - yl2 * s, cy + x2 * s + yl2 * c);
        }
        return pts;
    }

    /// <summary>Pata: más gruesa arriba, se adelgaza, con patita redonda. Regresa dónde quedó la patita.</summary>
    private static PointF Leg(Silhouette sil, float x0, float y0, float x1, float y1, float w)
    {
        sil.Ellipse(x0, y0, w * 0.66f, w * 0.66f);
        sil.Taper(Gfx.Straight(x0, y0, x1, y1), w * 1.24f, w * 0.82f, 12);
        sil.Ellipse(x1 + 0.5f, y1 - 0.8f, 1.9f, 1.05f, 0, 16);
        return new PointF(x1, y1);
    }
}
