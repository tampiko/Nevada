using System.Drawing.Drawing2D;

namespace Nevada;

/// <summary>
/// Gato negro que se sube al borde de una ventana con mucha nieve y, como hacen los gatos con los vasos,
/// la va tirando a manotazos: empieza en una orilla, se va hacia el centro y sigue hasta la otra orilla.
/// Cada parada es semialeatoria: a veces voltea a verte, a veces da 1, 2 o 3 manotazos, a veces hacia atrás.
/// </summary>
internal sealed class Cat
{
    private enum St { Jumping, Walking, Sitting, Looking, Swatting, Pausing, Leaving, Vanishing, Gone }

    public readonly IntPtr Hwnd;
    public bool Gone => _st == St.Gone;

    private St _st = St.Jumping;
    private float _t, _x, _y, _k;
    private int _face;                 // hacia dónde mira de perfil (1 derecha, -1 izquierda)
    private readonly int _inward;      // hacia dónde avanza por la ventana
    private readonly float _a, _b;     // tramo visible del borde por donde camina
    private readonly int _left0, _top0;

    // animación
    private float _jx0, _jy0, _jx1, _jy1, _jdur;
    private float _targetX, _walkPh, _tail, _sit, _look, _lookTarget, _paw, _alpha = 1f;
    private float _blinkTimer = Rng.Range(1, 4), _blinkLeft, _waitDur;
    private int _swatsLeft, _stops;
    private bool _struck, _looked;
    private bool _stepPositive;

    public Cat(Ledge ledge, (int A, int B) span, float scale)
    {
        Hwnd = ledge.Hwnd;
        _left0 = ledge.Left;
        _top0 = ledge.Top;
        _k = scale;
        _a = span.A;
        _b = span.B;

        bool fromLeft = Rng.Chance(0.5f);
        _inward = fromLeft ? 1 : -1;
        _face = _inward;
        float edge = fromLeft ? _a : _b;

        // Salta desde un lado de la ventana hasta la orilla del borde.
        _jx0 = edge - _inward * 26 * _k;
        _jy0 = ledge.Top + 44 * _k;
        _jx1 = edge + _inward * 14 * _k;
        _jy1 = StandY(ledge, _jx1);
        _jdur = 0.55f;
        _x = _jx0;
        _y = _jy0;
    }

    private static float StandY(Ledge l, float x) => l.Top - l.HeightAt(x) * 0.85f;

    public RectangleF Bounds => new(_x - 40 * _k, _y - 45 * _k, 80 * _k, 50 * _k);

    public void Update(float dt, World world)
    {
        _t += dt;
        _tail += dt * (_st == St.Swatting ? 6f : 2.5f);
        _blinkTimer -= dt;
        if (_blinkTimer <= 0) { _blinkLeft = 0.15f; _blinkTimer = Rng.Range(2f, 6f); }
        if (_blinkLeft > 0) _blinkLeft -= dt;
        Ease(ref _look, _lookTarget, dt * 6);

        var L = world.LedgeOf(Hwnd);
        bool lost = L == null || L.Left != _left0 || L.Top != _top0 || !L.IsVisibleAt(_x);
        if (lost && _st is not (St.Jumping or St.Leaving or St.Vanishing))
        {
            // ¡Movieron la ventana o la taparon! El gato se asusta y se va de un brinco.
            StartJump(_x - _face * 30 * _k, _y - 34 * _k, 0.4f);
            _st = St.Vanishing;
            _t = 0;
        }

        switch (_st)
        {
            case St.Jumping:
            {
                float p = Math.Min(1f, _t / _jdur);
                Arc(p);
                if (p >= 1 && L != null)
                {
                    _y = StandY(L, _x);
                    Go(St.Sitting);
                }
                else if (p >= 1) Go(St.Gone);
                break;
            }

            case St.Walking:
            {
                Ease(ref _sit, 0, dt * 10);
                float dx = _targetX - _x, step = 42 * _k * dt;
                _face = MathF.Sign(dx) == 0 ? _face : MathF.Sign(dx);
                if (MathF.Abs(dx) <= step) { _x = _targetX; Go(St.Sitting); }
                else _x += MathF.Sign(dx) * step;
                _walkPh += dt * 10;
                bool pos = MathF.Sin(_walkPh) > 0;
                if (pos != _stepPositive) { L?.Dig(_x + _face * 6 * _k, 2 * _k, 0.6f * _k); _stepPositive = pos; } // huellitas
                if (L != null) _y += (StandY(L, _x) - _y) * Math.Min(1f, dt * 12);
                break;
            }

            case St.Sitting:
                Ease(ref _sit, 1, dt * 10);
                if (L != null) _y += (StandY(L, _x) - _y) * Math.Min(1f, dt * 12);
                if (_t < 0.3f || L == null) break;
                if (!_looked && Rng.Chance(_stops == 0 ? 0.6f : 0.18f))
                {
                    // voltea a verte, como diciendo "¿y?"
                    _looked = true;
                    _lookTarget = 1;
                    _waitDur = Rng.Range(0.8f, 2f);
                    Go(St.Looking);
                }
                else
                {
                    _looked = false;
                    _lookTarget = 0;
                    ChooseSwatSide(L);
                    _swatsLeft = 2 + Rng.Int(2);
                    _struck = false;
                    Go(St.Swatting);
                }
                break;

            case St.Looking:
                if (_t >= _waitDur) Go(St.Sitting);
                break;

            case St.Swatting:
            {
                // levanta la pata, ¡zas!, y la regresa
                const float wind = 0.14f, strike = 0.21f, end = 0.4f;
                if (_t < wind) _paw = -_t / wind * 0.4f;
                else if (_t < strike) _paw = -0.4f + (_t - wind) / (strike - wind) * 1.4f;
                else _paw = 1f - (_t - strike) / (end - strike);

                if (!_struck && _t >= strike - 0.02f && L != null)
                {
                    _struck = true;
                    float px = _x + _face * 15 * _k;
                    world.KnockSnow(L, px - 13 * _k, px + 14 * _k, _face, _k);
                    if (Rng.Chance(0.5f)) _face = -_face; // a veces alterna de lado entre manotazos
                }
                if (_t >= end)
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
                float next = _x + _inward * Rng.Range(24f, 36f) * _k;
                bool atEnd = _inward > 0 ? next > _b - 14 * _k : next < _a + 14 * _k;
                bool clean = L.Average((_a + _b) / 2f, (_b - _a) / 2f) < 1.2f * _k;
                if (atEnd || clean || _stops > 45)
                {
                    // terminó: brinca fuera por la otra orilla
                    float edge = _inward > 0 ? _b : _a;
                    _face = _inward;
                    StartJump(edge + _inward * 40 * _k, L.Top + 70 * _k, 0.6f);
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

    private void ChooseSwatSide(Ledge L)
    {
        // Casi siempre hacia donde hay más nieve; a veces al azar (es un gato).
        float r = 28 * _k;
        float ahead = L.Average(_x + _inward * r, 12 * _k), behind = L.Average(_x - _inward * r, 12 * _k);
        int side = ahead >= behind ? _inward : -_inward;
        if (Rng.Chance(0.25f)) side = Rng.Chance(0.5f) ? 1 : -1;
        _face = side;
    }

    private void StartJump(float x1, float y1, float dur)
    {
        _jx0 = _x; _jy0 = _y; _jx1 = x1; _jy1 = y1; _jdur = dur;
        _lookTarget = 0;
    }

    private void Arc(float p)
    {
        _x = _jx0 + (_jx1 - _jx0) * p;
        _y = _jy0 + (_jy1 - _jy0) * p - MathF.Sin(MathF.PI * p) * 26 * _k;
    }

    private void Go(St s) { _st = s; _t = 0; }

    private static void Ease(ref float v, float target, float f) => v += (target - v) * Math.Min(1f, f);
    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    // ---------------------------------------------------------------- dibujo (de perfil, mirando a la derecha)

    public void Draw(Graphics g)
    {
        if (_alpha <= 0.01f) return;
        float k = _k, s = _sit;
        int A = (int)(_alpha * 255);
        using var fur = new SolidBrush(Color.FromArgb(A, 20, 20, 24));
        using var rim = new Pen(Color.FromArgb((int)(A * 0.75f), 92, 92, 104), 0.9f * k); // contorno para que se vea en fondos oscuros
        using var legPen = new Pen(fur.Color, 2.8f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var legRim = new Pen(rim.Color, 4.4f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        var saved = g.Save();
        g.TranslateTransform(_x, _y);
        g.ScaleTransform(_face, 1);

        bool walking = _st == St.Walking || _st is St.Jumping or St.Leaving or St.Vanishing;
        float wp = walking ? MathF.Sin(_walkPh) : 0;
        float swish = MathF.Sin(_tail);

        // cola
        var t0 = new PointF(Lerp(-11, -7, s) * k, Lerp(-12, -3, s) * k);
        var t1 = new PointF(Lerp(-20, -16, s) * k, Lerp(-14, 0, s) * k);
        var t2 = new PointF(Lerp(-24, -22, s) * k, Lerp(-20, -4, s) * k + swish * 2 * k);
        var t3 = new PointF(Lerp(-22 + swish * 3, -19 + swish * 2, s) * k, Lerp(-26, -8, s) * k);
        g.DrawBezier(legRim, t0, t1, t2, t3);
        g.DrawBezier(legPen, t0, t1, t2, t3);

        // patas traseras (de pie) y anca (sentado)
        if (s < 0.95f)
        {
            float back = 1 - s;
            Leg(g, legRim, legPen, -8 * k, -7 * k, (-8 + wp * 2) * k, 0, back);
            Leg(g, legRim, legPen, -5 * k, -7 * k, (-5 - wp * 2) * k, 0, back);
        }
        if (s > 0.05f)
        {
            float hw = 12 * k * s, hh = 10 * k * s;
            Blob(g, fur, rim, -4 * k - hw / 2, -hh, hw, hh);
            Blob(g, fur, rim, -1 * k, -2.2f * k, 6 * k * s, 2.4f * k);
        }

        // cuerpo
        float bx = Lerp(0, -2, s) * k, by = Lerp(-10, -12, s) * k, bw = Lerp(24, 13, s) * k, bh = Lerp(11, 19, s) * k;
        Blob(g, fur, rim, bx - bw / 2, by - bh / 2, bw, bh);

        // patas delanteras (una es la del manotazo)
        float fx1 = Lerp(7, 3, s) * k, fx2 = Lerp(9.5f, 5.5f, s) * k, fy = Lerp(-8, -12, s) * k;
        Leg(g, legRim, legPen, fx1, fy, fx1 + wp * -2 * k, 0, 1);
        if (_paw != 0)
        {
            // pata extendida: arriba en el impulso, al frente y abajo en el golpe
            float px = _paw < 0 ? Lerp(fx2, 9 * k, -_paw / 0.4f) : Lerp(fx2, 17 * k, _paw);
            float py = _paw < 0 ? Lerp(0, -20 * k, -_paw / 0.4f) : Lerp(0, -3 * k, _paw);
            Leg(g, legRim, legPen, fx2, fy - 2 * k, px, py, 1);
        }
        else Leg(g, legRim, legPen, fx2, fy, fx2 + wp * 2 * k, 0, 1);

        // cabeza
        float hx = Lerp(12, 3, s) * k, hy = Lerp(-16, -25, s) * k, hr = 6 * k;
        bool front = _look > 0.5f; // volteando a verte
        if (front)
        {
            Ear(g, fur, rim, hx, hy, hr, -1, true);
            Ear(g, fur, rim, hx, hy, hr, 1, true);
        }
        else
        {
            Ear(g, fur, rim, hx, hy, hr, -1, false);
            Ear(g, fur, rim, hx, hy, hr, 1, false);
        }
        Blob(g, fur, rim, hx - hr, hy - hr, hr * 2, hr * 2);
        if (!front) Blob(g, fur, rim, hx + hr * 0.55f, hy - 0.2f * k, 3.4f * k, 3.2f * k); // hocico

        // ojos
        using var eye = new SolidBrush(Color.FromArgb(A, 190, 226, 70));
        using var pupil = new SolidBrush(Color.FromArgb(A, 10, 10, 10));
        if (_blinkLeft > 0)
        {
            using var lid = new Pen(Color.FromArgb(A, 190, 226, 70), 0.8f * k);
            if (front) { g.DrawLine(lid, hx - 3.4f * k, hy - 0.8f * k, hx - 1.2f * k, hy - 0.8f * k); g.DrawLine(lid, hx + 1.2f * k, hy - 0.8f * k, hx + 3.4f * k, hy - 0.8f * k); }
            else g.DrawLine(lid, hx + 1.6f * k, hy - 1 * k, hx + 4 * k, hy - 1 * k);
        }
        else if (front)
        {
            foreach (float ex in new[] { -2.3f, 2.3f })
            {
                g.FillEllipse(eye, hx + ex * k - 1.3f * k, hy - 1.8f * k, 2.6f * k, 2f * k);
                g.FillEllipse(pupil, hx + ex * k - 0.35f * k, hy - 1.75f * k, 0.7f * k, 1.9f * k);
            }
        }
        else
        {
            g.FillEllipse(eye, hx + 1.6f * k, hy - 2 * k, 2.6f * k, 1.9f * k);
            g.FillEllipse(pupil, hx + 2.6f * k, hy - 1.95f * k, 0.7f * k, 1.8f * k);
        }

        // bigotes
        using var wh = new Pen(Color.FromArgb((int)(A * 0.6f), 170, 170, 180), 0.5f * k);
        float wx = front ? hx : hx + 4.5f * k, wy = hy + 1.6f * k;
        g.DrawLine(wh, wx, wy, wx + 6 * k, wy - 0.8f * k);
        g.DrawLine(wh, wx, wy + 0.6f * k, wx + 6 * k, wy + 1.2f * k);
        if (front) { g.DrawLine(wh, wx, wy, wx - 6 * k, wy - 0.8f * k); g.DrawLine(wh, wx, wy + 0.6f * k, wx - 6 * k, wy + 1.2f * k); }

        g.Restore(saved);
    }

    private static void Leg(Graphics g, Pen rim, Pen fill, float x0, float y0, float x1, float y1, float vis)
    {
        if (vis <= 0.02f) return;
        y1 = y0 + (y1 - y0) * vis;
        g.DrawLine(rim, x0, y0, x1, y1);
        g.DrawLine(fill, x0, y0, x1, y1);
    }

    private static void Blob(Graphics g, Brush fill, Pen rim, float x, float y, float w, float h)
    {
        if (w <= 0.1f || h <= 0.1f) return;
        g.DrawEllipse(rim, x, y, w, h);
        g.FillEllipse(fill, x, y, w, h);
    }

    private static void Ear(Graphics g, Brush fill, Pen rim, float hx, float hy, float r, int side, bool front)
    {
        PointF[] pts = front
            ? new[] { new PointF(hx + side * r * 0.15f, hy - r * 0.75f), new PointF(hx + side * r * 0.75f, hy - r * 1.55f), new PointF(hx + side * r * 0.95f, hy - r * 0.35f) }
            : side < 0
                ? new[] { new PointF(hx - r * 0.75f, hy - r * 0.5f), new PointF(hx - r * 0.55f, hy - r * 1.6f), new PointF(hx + r * 0.1f, hy - r * 0.85f) }
                : new[] { new PointF(hx + r * 0.15f, hy - r * 0.9f), new PointF(hx + r * 0.65f, hy - r * 1.6f), new PointF(hx + r * 0.85f, hy - r * 0.4f) };
        g.DrawPolygon(rim, pts);
        g.FillPolygon(fill, pts);
    }
}
