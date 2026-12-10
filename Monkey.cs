using System.Drawing.Drawing2D;

namespace Nevada;

/// <summary>
/// Chango que cruza la pantalla colgado del borde de arriba, de mano en mano (como en las barras).
/// Tiene dos manos de verdad: una agarra el borde mientras la otra se suelta, pasa por debajo y se agarra
/// más adelante; luego cambian de papel. El cuerpo avanza sin cortes (más rápido abajo, más lento en los
/// extremos) y cada chango tiene su propio ritmo, que además varía un poco en cada columpio.
/// A veces frena poco a poco, te voltea a ver y se rasca la cabeza. En temporada navideña trae suéter y gorrito.
/// </summary>
internal sealed class Monkey
{
    private enum St { Swinging, Pausing, Gone }

    public bool Gone => _st == St.Gone;
    public float GripX => _gx;
    public int Dir => _dir;

    /// <summary>Tamaño respecto al dibujo base (~45 unidades de alto).</summary>
    private const float Size = 1.6f;
    private const float Arm = 15f;        // distancia mano → hombros (unidades)
    private const float Bone = 8.4f;      // brazo y antebrazo (unidades); 2·8.4 > 15, así el codo se dobla un poco
    private const float Ease = 0.35f;     // cuánto más rápido va abajo que en los extremos

    private St _st = St.Swinging;
    private readonly int _dir;
    private readonly bool _xmas;
    private float _k, _kTarget;
    private float _nextGy;                // altura del borde donde va a agarrar la siguiente mano (pantalla)
    private float _gx, _gy;               // mano que agarra (pantalla)
    private float _fx, _fy;               // la otra mano: donde se soltó (pantalla)
    private bool _pivotIsFar;             // qué mano está agarrando: la lejana o la cercana
    private float _u;                     // avance del columpio actual (0 → 1)
    private float _period, _periodTarget; // segundos por columpio (cambia poco a poco)
    private readonly float _basePeriod, _thMax, _step;
    private float _speed = 1f;            // 0 = detenido, 1 = normal (sube y baja suave)
    private bool _wantPause;
    private float _clock, _pauseLeft;
    private float _tail, _blinkTimer = Rng.Range(1, 4), _blinkLeft, _look, _lookTarget, _scratch, _scratchTarget;
    private float _th, _thPrev;           // ángulo del cuerpo (para dibujar y para el gorrito)
    private readonly float _spanLeft, _spanRight;
    private readonly Monkey _leader;      // el de adelante en la tropa (para no chocar)

    public Monkey(World world, int dir, float startOffset, Monkey leader, bool xmas)
    {
        _dir = dir;
        _xmas = xmas;
        _leader = leader;
        _spanLeft = world.Monitors.Min(m => m.Bounds.Left);
        _spanRight = world.Monitors.Max(m => m.Bounds.Right);

        // cada chango con su propio ritmo y su propio balanceo
        _basePeriod = Rng.Range(0.48f, 0.8f);
        _period = _periodTarget = _basePeriod * Rng.Range(0.9f, 1.1f);
        _thMax = Rng.Range(0.66f, 0.86f);
        _step = 2 * Arm * MathF.Sin(_thMax);   // así el cuerpo pasa de un agarre al otro sin brincos
        _u = Rng.Range(0f, 0.6f);              // no todos empiezan en el mismo punto del columpio
        _pivotIsFar = Rng.Chance(0.5f);
        _clock = Rng.Range(0, 10);

        _gx = dir > 0 ? _spanLeft - startOffset : _spanRight + startOffset;
        UpdateScaleAndTop(world);
        _fx = _gx - _dir * _step * _k;
        _fy = _gy;
        _nextGy = TopAt(world, _gx + _dir * _step * _k);
        Pose(0);
    }

    public static bool ChristmasSeason(DateTime d) =>
        d.Month == 12 || (d.Month == 1 && d.Day <= 6) || (d.Month == 11 && d.Day >= 15);

    private void UpdateScaleAndTop(World world)
    {
        // borde superior y escala del monitor donde está la mano que agarra
        MonitorInfo m = null;
        foreach (var mi in world.Monitors)
            if (_gx >= mi.Bounds.Left && _gx < mi.Bounds.Right) { m = mi; break; }
        // fuera de las pantallas (entrando o saliendo): el monitor más cercano
        m ??= world.Monitors.OrderBy(x => _gx < x.Bounds.Left ? x.Bounds.Left - _gx : _gx - x.Bounds.Right).First();
        _gy = m.Bounds.Top;
        _kTarget = m.Scale * Size;
        if (_k == 0) _k = _kTarget;
    }

    private float TopAt(World world, float x)
    {
        foreach (var mi in world.Monitors)
            if (x >= mi.Bounds.Left && x < mi.Bounds.Right) return mi.Bounds.Top;
        return world.Monitors.OrderBy(mi => x < mi.Bounds.Left ? mi.Bounds.Left - x : x - mi.Bounds.Right).First().Bounds.Top;
    }

    public RectangleF Bounds => new(_gx - 50 * _k, MathF.Min(MathF.Min(_gy, _fy), _nextGy) - 2, 100 * _k, 54 * _k + MathF.Abs(_nextGy - _gy));

    public void Update(float dt, World world)
    {
        _clock += dt;
        _tail += dt * 2.2f;
        _blinkTimer -= dt;
        if (_blinkTimer <= 0) { _blinkLeft = 0.15f; _blinkTimer = Rng.Range(2f, 6f); }
        if (_blinkLeft > 0) _blinkLeft -= dt;
        Smooth(ref _look, _lookTarget, dt * 5);
        Smooth(ref _scratch, _scratchTarget, dt * 5);
        Smooth(ref _period, _periodTarget, dt * 2);
        Smooth(ref _k, _kTarget, dt * 3);

        // Velocidad deseada: normal; más lenta si alcanzó al de adelante; frena antes de una pausa.
        float target = 1f;
        if (_leader is { Gone: false } l)
        {
            float gap = (l._gx - _gx) * _dir;
            target = Math.Clamp((gap - 50 * _k) / (35 * _k), 0f, 1f);
        }
        if (_st == St.Pausing) target = 0;
        else if (_wantPause) target = Math.Min(target, Gfx.Lerp(1f, 0.25f, _u));
        Smooth(ref _speed, target, dt * 3);

        switch (_st)
        {
            case St.Swinging:
                _u += dt / _period * _speed;
                if (_u >= 1)
                {
                    // la mano que viajaba ya agarró el borde: ahora ella sostiene y la otra se suelta
                    _u -= 1;
                    float oldGx = _gx, oldGy = _gy;
                    _gx += _dir * _step * _k;
                    UpdateScaleAndTop(world);
                    _nextGy = TopAt(world, _gx + _dir * _step * _k); // la altura del siguiente agarre se decide al soltarse
                    _fx = oldGx;
                    _fy = oldGy;
                    _pivotIsFar = !_pivotIsFar;
                    _periodTarget = _basePeriod * Rng.Range(0.88f, 1.12f); // cada columpio un poquito distinto

                    float rear = _gx - _dir * 45 * _k;
                    if (_dir > 0 ? rear > _spanRight + 10 : rear < _spanLeft - 10) { _st = St.Gone; break; }

                    if (_wantPause)
                    {
                        _wantPause = false;
                        _st = St.Pausing;
                        _u = 0;
                        _pauseLeft = Rng.Range(1.5f, 3.5f);
                        _lookTarget = 1;
                        _scratchTarget = Rng.Chance(0.5f) ? 1 : 0;
                    }
                    else if (_gx > _spanLeft + 80 * _k && _gx < _spanRight - 80 * _k && Rng.Chance(0.03f))
                        _wantPause = true; // va a frenar durante el siguiente columpio
                }
                break;

            case St.Pausing:
                _pauseLeft -= dt;
                if (_pauseLeft < 0.6f) { _lookTarget = 0; _scratchTarget = 0; }
                if (_pauseLeft <= 0 && _scratch < 0.05f) _st = St.Swinging; // arranca suave (la velocidad sube poco a poco)
                break;
        }
        _thPrev = _th;
        Pose(dt);
    }

    /// <summary>Ángulo del cuerpo según el avance del columpio (continuo entre columpios).</summary>
    private void Pose(float dt)
    {
        float u = _u;
        float uu = u - Ease * MathF.Sin(MathF.Tau * u) / MathF.Tau;   // lento en los extremos, rápido abajo
        float bx = Arm * MathF.Sin(_thMax) * (2 * uu - 1);
        _th = MathF.Asin(Math.Clamp(bx / Arm, -1f, 1f));
        if (_st == St.Pausing) _th += MathF.Sin(_clock * 2.1f) * 0.05f; // se mece tantito mientras descansa
    }

    private static void Smooth(ref float v, float target, float f) => v += (target - v) * Math.Min(1f, f);

    // ---------------------------------------------------------------- dibujo (unidades; origen = mano que agarra)

    private static readonly Color Fur = Gfx.Rgb(110, 68, 41), FurDark = Gfx.Rgb(79, 47, 27), Face = Gfx.Rgb(230, 189, 143),
        FaceDark = Gfx.Rgb(201, 149, 106), EarIn = Gfx.Rgb(212, 154, 116), Red = Gfx.Rgb(201, 33, 43), RedDark = Gfx.Rgb(154, 22, 32),
        RedLight = Gfx.Rgb(224, 70, 76), WhiteC = Gfx.Rgb(246, 242, 234), Rim = Gfx.Rgb(40, 22, 12, 217), EyeC = Gfx.Rgb(26, 18, 16),
        Shine = Gfx.Rgb(255, 255, 255, 242), PomRim = Gfx.Rgb(170, 160, 150, 204);

    public void Draw(Graphics g)
    {
        var saved = g.Save();
        g.TranslateTransform(_gx, _gy);
        g.ScaleTransform(_dir * _k, _k);

        float th = _th, phi = th * 0.8f;
        float hatLag = Math.Clamp(-(_th - _thPrev) * 12f, -0.6f, 0.6f);
        float legLag = -MathF.Sin(MathF.Tau * _u) * 0.5f * (_st == St.Pausing ? 0.2f : 1f);

        // Si el siguiente borde está a otra altura (otro monitor), en este columpio el chango brinca: el cuerpo sube o baja junto con la mano.
        float leap = 0;
        if (_st == St.Swinging && MathF.Abs(_nextGy - _gy) > 0.5f)
        {
            float v = Math.Clamp((_u - 0.06f) / 0.86f, 0f, 1f);
            leap = (_nextGy - _gy) / _k * (v * v * (3 - 2 * v));
        }
        var C = new PointF(Arm * MathF.Sin(th), Arm * MathF.Cos(th) + leap); // centro de los hombros
        PointF At(float x, float y)
        {
            float c = MathF.Cos(phi), s = MathF.Sin(phi);
            return new PointF(C.X + x * c - y * s, C.Y + x * s + y * c);
        }
        PointF L(PointF a, PointF b, float t) => new(Gfx.Lerp(a.X, b.X, t), Gfx.Lerp(a.Y, b.Y, t));

        // ---- dónde está cada mano
        var pivot = new PointF(0, -0.6f);
        var from = new PointF((_fx - _gx) * _dir / _k, (_fy - _gy) / _k - 0.6f);   // donde se soltó
        PointF free;
        if (_st == St.Swinging)
        {
            // viaja hacia el siguiente agarre pasando por debajo del borde (no arrastra la mano)
            float v = Math.Clamp((_u - 0.06f) / 0.86f, 0f, 1f), e = v * v * (3 - 2 * v);
            free = L(from, new PointF(_step, (_nextGy - _gy) / _k - 0.6f), e);
            free.Y += 4.5f * MathF.Sin(MathF.PI * v);
        }
        else free = from;
        var H = At(3.2f, -3.2f); // cabeza
        if (_scratch > 0.02f)
            free = L(free, new PointF(H.X + 3, H.Y - 6 + MathF.Sin(_clock * 18) * 1.2f), _scratch); // se rasca

        var shFar = At(-0.4f, 0.4f);
        var shNear = At(3.2f, 2.4f);
        var handFar = _pivotIsFar ? pivot : free;
        var handNear = _pivotIsFar ? free : pivot;

        var torsoC = At(1.2f, 10);
        var hip = At(1, 17.5f);
        float tw = MathF.Sin(_tail);

        // ---- lado lejano (más oscuro, detrás): brazo y pierna
        var K1 = At(4.5f + legLag * 3, 22);
        var F1 = At(1.5f + legLag * 5, 27.5f);
        using (var far = new Silhouette())
        {
            ArmShape(far, shFar, handFar, 3);
            far.Ellipse(handFar.X, handFar.Y, 1.9f, 1.5f);
            far.Taper(new[] { hip, L(hip, K1, 0.6f), K1, F1 }, 3.8f, 2.4f);
            far.Ellipse(F1.X + 0.6f, F1.Y, 2.1f, 1.4f);
            Shade.Body(g, far, FurDark, Rim, 0.4f, r => Shade.VBand(g, r, 0, 0.5f, Color.FromArgb(40, Face), Color.FromArgb(0, Face)));
        }
        if (_xmas)
            using (var farSleeve = new Silhouette())
            {
                SleeveShape(farSleeve, shFar, handFar, 3);
                Shade.Body(g, farSleeve, RedDark, Gfx.Rgb(70, 8, 12, 200), 0.3f, r => Shade.VBand(g, r, 0.4f, 1, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(80, 40, 0, 4)));
            }

        // ---- silueta principal de pelo: cola, pierna y brazo cercanos, torso, cabeza y orejas
        var K2 = At(6 + legLag * 2, 21);
        var F2 = At(5.5f + legLag * 4, 27);
        using (var fur = new Silhouette())
        {
            PointF T0 = At(-2.5f, 17), T1 = At(-10, 20 + tw * 2), T2 = At(-16, 12 + tw * 3), T3 = At(-12 + tw, 6 + tw * 2);
            fur.Taper(new[] { T0, T1, T2, T3 }, 2.6f, 1.4f, 18);
            fur.Taper(new[] { T3, new PointF(T3.X + 3.5f, T3.Y - 2.5f), new PointF(T3.X + 4.5f, T3.Y + 1.5f), new PointF(T3.X + 1.6f, T3.Y + 1.8f) }, 1.4f, 1.1f, 10);
            fur.Taper(new[] { At(2.5f, 16.5f), new PointF(Gfx.Lerp(hip.X, K2.X, 0.6f) + 1, Gfx.Lerp(hip.Y, K2.Y, 0.6f)), K2, F2 }, 4.2f, 2.6f);
            fur.Ellipse(F2.X + 0.7f, F2.Y, 2.2f, 1.5f);
            fur.Ellipse(torsoC.X, torsoC.Y, 6.6f, 9.2f, phi);
            ArmShape(fur, shNear, handNear, 3.1f);
            fur.Ellipse(handNear.X, handNear.Y, 1.9f, 1.5f);
            fur.Ellipse(H.X - 5.4f, H.Y + 0.4f, 2.6f, 2.7f);
            fur.Ellipse(H.X + 5.6f, H.Y + 0.6f, 2.5f, 2.6f);
            fur.Ellipse(H.X, H.Y, 6.1f, 5.8f);
            var neck = At(2, 0.6f);
            fur.Ellipse(neck.X, neck.Y, 3.6f, 3.4f);
            Shade.Body(g, fur, Fur, Rim, 0.4f, r =>
            {
                Shade.VBand(g, r, 0, 0.4f, Color.FromArgb(70, Gfx.Rgb(200, 150, 110)), Color.FromArgb(0, 200, 150, 110));
                Shade.VBand(g, r, 0.6f, 1, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(70, 20, 10, 4));
                if (!_xmas) Shade.Soft(g, At(2.2f, 11).X, At(2.2f, 11).Y, 3.8f, 6.2f, Color.FromArgb(220, Face), 9, phi); // panza
                Shade.Soft(g, handNear.X, handNear.Y, 1.8f, 1.4f, Color.FromArgb(200, FaceDark), 6);
                Shade.Soft(g, F2.X + 0.7f, F2.Y, 2, 1.4f, Color.FromArgb(200, FaceDark), 6);
                Shade.Soft(g, H.X + 5.5f, H.Y + 0.6f, 1.4f, 1.6f, Color.FromArgb(220, EarIn), 6);   // orejas por dentro
                Shade.Soft(g, H.X - 5.3f, H.Y + 0.4f, 1.5f, 1.7f, Color.FromArgb(220, EarIn), 6);
                Shade.Fur(g, r, 4242, 110, Gfx.Rgb(190, 140, 100, 48), 1.3f, phi + 1.4f, 0.22f);
                Shade.Fur(g, r, 977, 70, Gfx.Rgb(0, 0, 0, 36), 1.2f, phi + 1.4f, 0.22f);
            });
        }

        // ---- suéter navideño (torso y manga cercana) encima, con volumen y tejido
        if (_xmas)
        {
            using var sw = new Silhouette();
            sw.Ellipse(torsoC.X, torsoC.Y, 6.9f, 9.6f, phi);
            SleeveShape(sw, shNear, handNear, 3.1f);
            Shade.Body(g, sw, Red, Gfx.Rgb(90, 10, 16, 200), 0.35f, r =>
            {
                Shade.VBand(g, r, 0, 0.4f, Color.FromArgb(90, RedLight), Color.FromArgb(0, RedLight));
                Shade.VBand(g, r, 0.55f, 1, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(90, 60, 0, 6));
                var b1 = At(1.2f, 7.5f);
                Gfx.RectR(g, b1.X, b1.Y, phi, -7, -1.1f, 14, 2.2f, WhiteC);                  // franja blanca tejida
                for (float i = -6; i <= 6; i += 2.2f) Gfx.RectR(g, b1.X, b1.Y, phi, i - 0.45f, -0.45f, 0.9f, 0.9f, RedDark);
                var b2 = At(1.2f, 17.4f);
                Gfx.RectR(g, b2.X, b2.Y, phi, -7, -1.4f, 14, 2.6f, WhiteC);                  // orilla de abajo
                Shade.Fur(g, r, 31, 90, Gfx.Rgb(255, 255, 255, 34), 0.8f, phi + 1.57f, 0.18f); // tejido
                Shade.Fur(g, r, 57, 60, Gfx.Rgb(0, 0, 0, 34), 0.8f, phi + 1.57f, 0.18f);
            });
        }

        // ---- cara de corazón difuminada, ojos, nariz y sonrisa
        float look = _look, fxc = H.X + Gfx.Lerp(1.2f, 0, look);
        using (var face = new Silhouette())
        {
            face.Ellipse(fxc - 1.9f, H.Y - 0.6f, 2.6f, 2.6f);
            face.Ellipse(fxc + 1.9f, H.Y - 0.6f, 2.6f, 2.6f);
            face.Ellipse(fxc, H.Y + 2.4f, 3.6f, 2.8f);
            Shade.Body(g, face, Face, Gfx.Rgb(150, 100, 70, 120), 0.25f, r =>
            {
                Shade.VBand(g, r, 0.5f, 1, Color.FromArgb(0, FaceDark), Color.FromArgb(150, FaceDark));
                Shade.Soft(g, fxc, H.Y - 1.6f, 3.2f, 1.2f, Gfx.Rgb(255, 235, 210, 90), 6);
            });
        }
        if (_blinkLeft > 0)
        {
            Gfx.QuadStroke(g, new PointF(fxc - 2.8f, H.Y - 0.6f), new PointF(fxc - 1.9f, H.Y), new PointF(fxc - 1, H.Y - 0.6f), EyeC, 0.45f);
            Gfx.QuadStroke(g, new PointF(fxc + 1, H.Y - 0.6f), new PointF(fxc + 1.9f, H.Y), new PointF(fxc + 2.8f, H.Y - 0.6f), EyeC, 0.45f);
        }
        else
            foreach (float ex in new[] { -1.85f, 1.85f })
            {
                float px = fxc + ex + Gfx.Lerp(0.35f, 0, look);
                Gfx.Ell(g, px, H.Y - 0.6f, 1.0f, 1.2f, Gfx.Rgb(255, 250, 240));
                Gfx.Ell(g, px + Gfx.Lerp(0.15f, 0, look), H.Y - 0.55f, 0.82f, 0.98f, Gfx.Rgb(70, 40, 24));
                Gfx.Ell(g, px + Gfx.Lerp(0.15f, 0, look), H.Y - 0.5f, 0.48f, 0.55f, EyeC);
                Gfx.Ell(g, px - 0.25f, H.Y - 0.95f, 0.26f, 0.26f, Shine);
            }
        Gfx.Ell(g, fxc - 0.55f, H.Y + 1.6f, 0.34f, 0.26f, FurDark);
        Gfx.Ell(g, fxc + 0.55f, H.Y + 1.6f, 0.34f, 0.26f, FurDark);
        Gfx.QuadStroke(g, new PointF(fxc - 1.7f, H.Y + 2.9f), new PointF(fxc, H.Y + 4.2f), new PointF(fxc + 1.7f, H.Y + 2.9f), Gfx.Rgb(90, 50, 30, 200), 0.4f);

        // gorrito de Santa (se ladea con el balanceo)
        if (_xmas) DrawHat(g, At(3.0f, -8.2f), phi - 0.25f - hatLag * 0.6f, hatLag);

        g.Restore(saved);
    }

    /// <summary>Codo por cinemática inversa: brazo y antebrazo del mismo largo; el codo apunta hacia abajo y atrás.</summary>
    private static PointF Elbow(PointF S, PointF H)
    {
        float dx = H.X - S.X, dy = H.Y - S.Y, d = MathF.Sqrt(dx * dx + dy * dy);
        if (d < 1e-4f) return S;
        float h = MathF.Sqrt(MathF.Max(0, Bone * Bone - d * d / 4));
        var mid = new PointF((S.X + H.X) / 2, (S.Y + H.Y) / 2);
        float nx = -dy / d, ny = dx / d;
        if (ny - 0.5f * nx < 0) { nx = -nx; ny = -ny; } // escoge el lado de abajo/atrás
        return new PointF(mid.X + nx * h, mid.Y + ny * h);
    }

    private static void ArmShape(Silhouette sil, PointF S, PointF H, float w)
    {
        var el = Elbow(S, H);
        PointF L(PointF a, PointF b, float t) => new(Gfx.Lerp(a.X, b.X, t), Gfx.Lerp(a.Y, b.Y, t));
        sil.Taper(new[] { S, L(S, el, 0.85f), L(H, el, 0.85f), H }, w * 1.2f, w * 0.85f);
        sil.Ellipse(el.X, el.Y, w * 0.5f, w * 0.5f, 0, 14);
    }

    private static void SleeveShape(Silhouette sil, PointF S, PointF H, float w)
    {
        // la manga cubre el brazo hasta un poco antes del codo, y termina en un puño blanco
        var el = Elbow(S, H);
        PointF L(PointF a, PointF b, float t) => new(Gfx.Lerp(a.X, b.X, t), Gfx.Lerp(a.Y, b.Y, t));
        sil.Taper(new[] { S, L(S, el, 0.35f), L(S, el, 0.65f), L(S, el, 0.92f) }, w * 1.6f, w * 1.4f);
    }

    private static void DrawHat(Graphics g, PointF basePt, float angle, float hl)
    {
        var s = g.Save();
        g.TranslateTransform(basePt.X, basePt.Y);
        g.RotateTransform(angle * 180f / MathF.PI);
        using (var path = new GraphicsPath())
        {
            Gfx.AddQuad(path, new PointF(-5.4f, 0), new PointF(-4, -7), new PointF(-1 + hl * 2, -9.5f));
            Gfx.AddQuad(path, new PointF(-1 + hl * 2, -9.5f), new PointF(3 + hl * 3, -11.5f), new PointF(6.5f + hl * 3, -8.5f));
            Gfx.AddQuad(path, new PointF(6.5f + hl * 3, -8.5f), new PointF(3, -6), new PointF(4.8f, 0));
            path.CloseFigure();
            Gfx.PathStroke(g, path, Gfx.Rgb(90, 10, 16, 200), 0.6f);
            Gfx.GradPath(g, path, new PointF(-5, -10), new PointF(5, 0), RedLight, RedDark);
        }
        // pompón y orilla de peluche esponjados (sin contorno duro)
        Shade.Soft(g, 6.7f + hl * 3, -8.5f, 2.2f, 2.2f, WhiteC, 7);
        Gfx.Ell(g, 6.7f + hl * 3, -8.5f, 1.5f, 1.5f, WhiteC);
        using (var trim = new Silhouette())
        {
            for (int i = 0; i < 7; i++) trim.Ellipse(-5.6f + i * 1.85f, 0.1f + (i % 2) * 0.25f, 1.35f, 1.5f);
            Shade.Body(g, trim, WhiteC, Gfx.Rgb(190, 180, 170, 150), 0.25f, r => Shade.VBand(g, r, 0.5f, 1, Gfx.Rgb(0, 0, 0, 0), Gfx.Rgb(150, 140, 130, 120)));
        }
        g.Restore(s);
    }

}
