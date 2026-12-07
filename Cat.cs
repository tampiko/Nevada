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
    // En "unidades" (escala k), mirando a la derecha, origen entre las patas a nivel del piso.
    // Es exactamente el mismo dibujo que el prototipo web (catdraw.js).

    private sealed record Coat(Color Fur, Color Fur2, Color FurDark, Color Rim, Color? Stripe, Color? White,
        Color Eye, Color? Inner, Color Nose, Color Mouth, Color Whisker);

    private static readonly Coat Black = new(Color.FromArgb(27, 27, 33), Color.FromArgb(44, 44, 54), Color.FromArgb(18, 18, 22),
        Color.FromArgb(217, 120, 120, 138), null, null, Color.FromArgb(196, 226, 74), Color.FromArgb(58, 42, 50),
        Color.FromArgb(58, 42, 50), Color.FromArgb(204, 150, 150, 165), Color.FromArgb(166, 200, 200, 215));

    private static readonly Coat Orange = new(Color.FromArgb(236, 154, 58), Color.FromArgb(244, 180, 94), Color.FromArgb(208, 136, 51),
        Color.FromArgb(230, 140, 72, 18), Color.FromArgb(196, 102, 28), Color.FromArgb(251, 244, 234), Color.FromArgb(233, 194, 58),
        Color.FromArgb(240, 168, 160), Color.FromArgb(232, 134, 138), Color.FromArgb(204, 120, 60, 30), Color.FromArgb(230, 255, 255, 255));

    private float _A; // alfa del cuadro actual

    private Color Al(Color c) => Color.FromArgb((int)(c.A * _A), c);

    public void Draw(Graphics g)
    {
        if (_alpha <= 0.01f) return;
        _A = _alpha;
        var C = Kind == CatKind.Naranja ? Orange : Black;
        float s = _sit, cr = _crouch;
        bool walking = _st is St.Walking or St.Running or St.Jumping or St.Hopping or St.Leaving or St.Vanishing;
        float wp = walking ? MathF.Sin(_walkPh) : 0;
        float drop = cr * 3.5f;
        // pompas que se menean cuando se agazapa
        float wiggle = _st == St.Crouching ? MathF.Sin(_t * 28) * 0.8f : 0;

        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(_x, _y);
        g.ScaleTransform(_face * _k, _k);

        using var fur = new SolidBrush(Al(C.Fur));
        using var furDark = new SolidBrush(Al(C.FurDark));
        using var rim = new Pen(Al(C.Rim), 0.9f);
        Brush white = C.White is Color w ? new SolidBrush(Al(w)) : null;

        try
        {
            // ---- cola
            float sw = MathF.Sin(_tail);
            var T = new[]
            {
                new PointF(Lerp(-11, -6, s) + wiggle, Lerp(-12, -3, s) + drop),
                new PointF(Lerp(-19, -14, s) + wiggle, Lerp(-15, -0.5f, s) + drop),
                new PointF(Lerp(-25 + sw * 2, -21, s), Lerp(-19, -2 + sw, s) + drop),
                new PointF(Lerp(-22 + sw * 4, -20 + sw * 2, s), Lerp(-27, -8 + sw * 1.5f, s) + drop),
            };
            Tail(g, T, 3.2f, 1.5f, fur, rim, C.Stripe, white ?? fur);

            // ---- patas lejanas (más oscuras)
            if (s < 0.95f)
            {
                float v = 1 - s;
                Leg(g, -9 + wiggle, -7 + drop, -9.5f + wp * 2.4f + wiggle, Lerp(-7 + drop, 0, v), 3.1f, furDark, rim, white);
            }
            float fy = Lerp(-8, -12, s) + drop;
            Leg(g, Lerp(8.5f, 5, s), fy, Lerp(8.5f, 5, s) - wp * 2.2f, 0, 2.9f, furDark, rim, white);

            // ---- cuerpo: anca + torso + pecho
            float rx = Lerp(-8, -3, s) + wiggle, ry = Lerp(-11, -7, s) + drop;
            float tx = Lerp(0, 0.5f, s), ty = Lerp(-11.5f, -13, s) + drop;
            float cx = Lerp(7.5f, 3.8f, s), cy = Lerp(-11.8f, -15.5f, s) + drop * 0.8f;
            Ell(g, rx, ry, Lerp(7, 7.6f, s), Lerp(6.3f, 6.6f, s), fur, rim);
            Ell(g, tx, ty, Lerp(11.5f, 5.6f, s), Lerp(5.4f, 9.6f, s), fur, rim);
            Ell(g, cx, cy, Lerp(5.2f, 4.6f, s), Lerp(5.6f, 5.8f, s), fur, rim);
            Ell(g, rx, ry, Lerp(6.5f, 7.1f, s), Lerp(5.8f, 6.1f, s), fur, null);
            Ell(g, tx, ty, Lerp(11, 5.1f, s), Lerp(4.9f, 9.1f, s), fur, null);
            Ell(g, cx, cy, Lerp(4.7f, 4.1f, s), Lerp(5.1f, 5.3f, s), fur, null);
            using (var hi = new SolidBrush(Color.FromArgb((int)(C.Fur2.A * _A * 0.55f), C.Fur2)))
                Ell(g, Lerp(-1, 0, s), Lerp(-15, -19.5f, s) + drop, Lerp(8, 3, s), Lerp(1.6f, 3.5f, s), hi, null); // brillo del lomo
            if (white != null)
            {
                Ell(g, Lerp(8.6f, 4.6f, s), Lerp(-10, -14, s) + drop * 0.8f, Lerp(3.2f, 3, s), Lerp(4, 5.2f, s), white, null);
                Ell(g, 1, Lerp(-7.2f, -5, s) + drop, Lerp(7, 3.4f, s), Lerp(1.6f, 2.6f, s), white, null);
            }
            if (C.Stripe is Color stc)
            {
                using var st = new Pen(Al(stc), 1.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                foreach (float ox in s < 0.5f ? new[] { -8f, -4.5f, -1f, 2.5f } : new[] { -3f, -0.5f, 2f })
                {
                    float bx = Lerp(ox, ox * 0.6f, s), by = Lerp(-15.6f, -20, s) + drop;
                    Quad(g, st, bx - 0.8f, by, bx + 0.4f, by + 2.2f, bx - 0.2f, by + Lerp(4.4f, 3.6f, s));
                }
            }

            // ---- anca sentada y pata de atrás cercana
            if (s > 0.05f)
            {
                Ell(g, -3.5f, -5.5f, 6.2f * s, 5.6f * s, fur, null);
                if (C.Stripe is Color st2 && s > 0.5f)
                {
                    using var sp = new Pen(Al(st2), 1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawLine(sp, -6, -8, -4.5f, -4.6f);
                    g.DrawLine(sp, -3, -9.4f, -1.8f, -5.6f);
                }
                Ell(g, 1, -1.1f, 4.6f * s, 1.7f, white ?? fur, rim);
            }
            if (s < 0.95f)
            {
                float v = 1 - s;
                Leg(g, -6 + wiggle, -7 + drop, -5.5f - wp * 2.4f + wiggle, Lerp(-7 + drop, 0, v), 3.2f, fur, rim, white);
            }

            // ---- pata delantera cercana (la del manotazo)
            float fx = Lerp(10.5f, 6.8f, s);
            if (_paw != 0)
            {
                float pw = _paw;
                float px = pw < 0 ? Lerp(fx, 10, -pw / 0.4f) : Lerp(fx, 18, pw);
                float py = pw < 0 ? Lerp(0, -21, -pw / 0.4f) : Lerp(0, -3, pw);
                Leg(g, fx, fy - 2, px, py, 3, fur, rim, white);
            }
            else Leg(g, fx, fy, fx + wp * 2.2f, 0, 3, fur, rim, white);

            DrawHead(g, C, s, cr, drop, fur, rim, white);
        }
        finally
        {
            white?.Dispose();
            g.Restore(saved);
        }
    }

    private void DrawHead(Graphics g, Coat C, float s, float cr, float drop, Brush fur, Pen rim, Brush white)
    {
        float hx = Lerp(13, 4.6f, s) - cr * 1.5f, hy = Lerp(-17, -26, s) + drop * 1.2f;
        bool front = _look > 0.5f;
        float eb = _earsBack;
        Ell(g, Lerp(10, 4, s), Lerp(-15, -21, s) + drop, 3.6f, 4, fur, null); // cuello

        using var inner = C.Inner is Color ic ? new SolidBrush(Al(ic)) : null;
        using var earBack = new SolidBrush(Al(Kind == CatKind.Negro ? C.FurDark : Darken(C.Fur, 0.15f)));
        if (front)
        {
            Ear(g, new PointF(hx - 5.6f, hy - 1.6f), new PointF(hx - 5.2f - eb * 1.5f, hy - 9 + eb * 3), new PointF(hx - 1.4f, hy - 4.8f), fur, rim, inner);
            Ear(g, new PointF(hx + 1.4f, hy - 4.8f), new PointF(hx + 5.2f + eb * 1.5f, hy - 9 + eb * 3), new PointF(hx + 5.6f, hy - 1.6f), fur, rim, inner);
        }
        else
        {
            Ear(g, new PointF(hx - 4.8f, hy - 2.6f), new PointF(hx - 4.2f - eb * 2, hy - 9.4f + eb * 3.5f), new PointF(hx - 0.6f, hy - 5.2f), earBack, rim, null);
            Ear(g, new PointF(hx - 0.8f, hy - 5.4f), new PointF(hx + 2.6f - eb * 2.5f, hy - 10 + eb * 3.5f), new PointF(hx + 4.4f, hy - 3.4f), fur, rim, inner);
        }
        Ell(g, hx, hy, 6.4f, 5.8f, fur, rim);
        Ell(g, hx + (front ? 0 : 0.8f), hy + 2.2f, front ? 5.2f : 5, 3.4f, fur, null); // cachetes
        if (!front)
        {
            Ell(g, hx + 5.3f, hy + 1.2f, 2.6f, 2.2f, white ?? fur, rim); // hocico
            Ell(g, hx + 5, hy + 1.1f, 2.4f, 2, white ?? fur, null);
        }
        else if (white != null) Ell(g, hx, hy + 3, 3.6f, 2.4f, white, null);

        if (C.Stripe is Color stc)
        {
            using var st = new Pen(Al(stc), 0.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (front)
            {
                g.DrawLine(st, hx - 1.6f, hy - 5.4f, hx - 1.2f, hy - 3.4f);
                g.DrawLine(st, hx, hy - 5.8f, hx, hy - 3.6f);
                g.DrawLine(st, hx + 1.6f, hy - 5.4f, hx + 1.2f, hy - 3.4f);
            }
            else
            {
                g.DrawLine(st, hx - 2.5f, hy - 5, hx - 1.2f, hy - 3.2f);
                g.DrawLine(st, hx - 0.6f, hy - 5.6f, hx + 0.4f, hy - 3.6f);
                g.DrawLine(st, hx - 4.6f, hy - 1.8f, hx - 3, hy - 0.6f);
            }
        }

        // ---- ojos
        using var dark = new SolidBrush(Al(Color.FromArgb(12, 12, 14)));
        using var eye = new SolidBrush(Al(C.Eye));
        if (_blinkLeft > 0)
        {
            using var lid = new Pen(Al(C.Eye), 0.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (front) { g.DrawLine(lid, hx - 3.6f, hy - 0.4f, hx - 1.2f, hy - 0.2f); g.DrawLine(lid, hx + 1.2f, hy - 0.2f, hx + 3.6f, hy - 0.4f); }
            else g.DrawLine(lid, hx + 2, hy - 0.6f, hx + 4.4f, hy - 0.8f);
        }
        else
        {
            using var shine = new SolidBrush(Al(Color.FromArgb(230, 255, 255, 255)));
            float big = _wild ? 1 : 0;
            var eyes = front ? new[] { (-2.4f, -0.5f), (2.4f, -0.5f) } : new[] { (3.1f, -0.8f) };
            foreach (var (ex, ey) in eyes)
            {
                float ew = front ? 2.7f : 2.2f, eh = 2.2f + big * 0.5f;
                Ell(g, hx + ex, hy + ey, ew / 2 + 0.35f, eh / 2 + 0.35f, dark, null);
                Ell(g, hx + ex, hy + ey, ew / 2, eh / 2, eye, null);
                Ell(g, hx + ex + (front ? 0 : 0.3f), hy + ey, big > 0 ? 1.05f : 0.38f, 1.05f, dark, null); // pupila (redonda si está loco)
                Ell(g, hx + ex - 0.45f, hy + ey - 0.5f, 0.38f, 0.38f, shine, null);
            }
        }

        // ---- nariz, boca y bigotes
        using var nose = new SolidBrush(Al(C.Nose));
        if (front)
        {
            g.FillPolygon(nose, new[] { new PointF(hx - 0.9f, hy + 1.6f), new PointF(hx + 0.9f, hy + 1.6f), new PointF(hx, hy + 2.6f) });
            using var mouth = new Pen(Al(C.Mouth), 0.45f);
            Quad(g, mouth, hx, hy + 2.6f, hx - 0.6f, hy + 3.7f, hx - 1.6f, hy + 3.2f);
            Quad(g, mouth, hx, hy + 2.6f, hx + 0.6f, hy + 3.7f, hx + 1.6f, hy + 3.2f);
        }
        else Ell(g, hx + 7.4f, hy + 0.4f, 0.6f, 0.5f, nose, null);

        using var wh = new Pen(Al(C.Whisker), 0.35f);
        float wx = front ? hx : hx + 5.6f, wy = hy + 2.1f;
        foreach (int d in new[] { -1, 1 })
        {
            if (!front && d < 0) continue;
            g.DrawLine(wh, wx + d * 1.8f, wy, wx + d * 8.5f, wy - 1.2f);
            g.DrawLine(wh, wx + d * 1.8f, wy + 0.5f, wx + d * 8.5f, wy + 0.9f);
            g.DrawLine(wh, wx + d * 1.8f, wy + 1, wx + d * 7.5f, wy + 2.6f);
        }
    }

    // ---------------------------------------------------------------- primitivas

    private static void Ell(Graphics g, float cx, float cy, float rx, float ry, Brush fill, Pen rim)
    {
        rx = Math.Max(0.01f, rx);
        ry = Math.Max(0.01f, ry);
        if (rim != null) g.DrawEllipse(rim, cx - rx, cy - ry, rx * 2, ry * 2);
        g.FillEllipse(fill, cx - rx, cy - ry, rx * 2, ry * 2);
    }

    private static PointF Bez(PointF[] P, float t)
    {
        float u = 1 - t;
        return new PointF(
            u * u * u * P[0].X + 3 * u * u * t * P[1].X + 3 * u * t * t * P[2].X + t * t * t * P[3].X,
            u * u * u * P[0].Y + 3 * u * u * t * P[1].Y + 3 * u * t * t * P[2].Y + t * t * t * P[3].Y);
    }

    /// <summary>Trazo que se adelgaza (cola o pata), opcionalmente con anillos (gato atigrado).</summary>
    private void Tail(Graphics g, PointF[] P, float w0, float w1, Brush fill, Pen rim, Color? rings, Brush tip)
    {
        const int N = 18;
        var pts = new PointF[N + 1];
        for (int i = 0; i <= N; i++) pts[i] = Bez(P, i / (float)N);
        var poly = new PointF[(N + 1) * 2];
        for (int i = 0; i <= N; i++)
        {
            var a = pts[Math.Max(0, i - 1)];
            var b = pts[Math.Min(N, i + 1)];
            float dx = b.X - a.X, dy = b.Y - a.Y, d = MathF.Sqrt(dx * dx + dy * dy);
            if (d < 1e-4f) d = 1;
            dx /= d; dy /= d;
            float w = Lerp(w0, w1, i / (float)N) / 2;
            poly[i] = new PointF(pts[i].X - dy * w, pts[i].Y + dx * w);
            poly[poly.Length - 1 - i] = new PointF(pts[i].X + dy * w, pts[i].Y - dx * w);
        }
        if (rim != null) g.DrawPolygon(rim, poly);
        g.FillPolygon(fill, poly);
        Ell(g, pts[N].X, pts[N].Y, w1 / 2, w1 / 2, tip ?? fill, null);

        if (rings is Color rc)
        {
            using var rb = new SolidBrush(Al(rc));
            foreach (float t in new[] { 0.3f, 0.5f, 0.68f, 0.84f })
            {
                int i = (int)MathF.Round(t * N);
                var p = pts[i];
                var q = pts[Math.Min(N, i + 1)];
                float ang = MathF.Atan2(q.Y - p.Y, q.X - p.X), w = Lerp(w0, w1, t) / 2;
                float ux = MathF.Cos(ang) * 0.55f, uy = MathF.Sin(ang) * 0.55f, nx = -MathF.Sin(ang) * w, ny = MathF.Cos(ang) * w;
                g.FillPolygon(rb, new[]
                {
                    new PointF(p.X - ux - nx, p.Y - uy - ny), new PointF(p.X + ux - nx, p.Y + uy - ny),
                    new PointF(p.X + ux + nx, p.Y + uy + ny), new PointF(p.X - ux + nx, p.Y - uy + ny),
                });
            }
        }
    }

    private void Leg(Graphics g, float x0, float y0, float x1, float y1, float w, Brush fill, Pen rim, Brush paw)
    {
        var P = new[] { new PointF(x0, y0), new PointF(Lerp(x0, x1, 0.33f), Lerp(y0, y1, 0.33f)), new PointF(Lerp(x0, x1, 0.66f), Lerp(y0, y1, 0.66f)), new PointF(x1, y1) };
        Ell(g, x0, y0, w * 0.62f, w * 0.62f, fill, rim);   // hombro/muslo redondeado
        Tail(g, P, w * 1.24f, w * 0.8f, fill, rim, null, null);
        Ell(g, x0, y0, w * 0.55f, w * 0.55f, fill, null);
        Ell(g, x1 + 0.5f, y1 - 0.8f, paw != null ? 1.9f : 1.7f, paw != null ? 1.05f : 1f, paw ?? fill, null);
    }

    private static void Ear(Graphics g, PointF p0, PointF tip, PointF p2, Brush fill, Pen rim, Brush inner)
    {
        using (var path = new GraphicsPath())
        {
            // orillas un poco curvas, como la oreja de verdad
            AddQuad(path, p0, new PointF(tip.X - 0.3f, tip.Y + 0.2f), tip);
            AddQuad(path, tip, new PointF(tip.X + 0.3f, tip.Y + 0.4f), p2);
            path.CloseFigure();
            if (rim != null) g.DrawPath(rim, path);
            g.FillPath(fill, path);
        }
        if (inner == null) return;
        float cx = (p0.X + tip.X + p2.X) / 3, cy = (p0.Y + tip.Y + p2.Y) / 3;
        PointF In(PointF p) => new(Lerp(p.X, cx, 0.45f), Lerp(p.Y, cy, 0.45f) + 0.3f);
        g.FillPolygon(inner, new[] { In(p0), In(tip), In(p2) });
    }

    private static void AddQuad(GraphicsPath path, PointF p0, PointF q, PointF p2)
    {
        // curva cuadrática expresada como Bézier cúbica
        var c1 = new PointF(p0.X + 2f / 3 * (q.X - p0.X), p0.Y + 2f / 3 * (q.Y - p0.Y));
        var c2 = new PointF(p2.X + 2f / 3 * (q.X - p2.X), p2.Y + 2f / 3 * (q.Y - p2.Y));
        path.AddBezier(p0, c1, c2, p2);
    }

    private static void Quad(Graphics g, Pen pen, float x0, float y0, float qx, float qy, float x2, float y2)
    {
        using var path = new GraphicsPath();
        AddQuad(path, new PointF(x0, y0), new PointF(qx, qy), new PointF(x2, y2));
        g.DrawPath(pen, path);
    }

    private static Color Darken(Color c, float f) =>
        Color.FromArgb(c.A, (int)(c.R * (1 - f)), (int)(c.G * (1 - f)), (int)(c.B * (1 - f)));
}
