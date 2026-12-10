using System.Drawing.Drawing2D;

namespace Nevada;

/// <summary>
/// Chango que cruza la pantalla colgado del borde de arriba, de mano en mano (como en las barras),
/// de un extremo de los monitores al otro. A veces se detiene, te voltea a ver y se rasca la cabeza.
/// En temporada navideña trae suéter rojo y gorrito de Santa.
/// </summary>
internal sealed class Monkey
{
    private enum St { Swinging, Pausing, Gone }

    public bool Gone => _st == St.Gone;
    public float GripX => _gx;
    public int Dir => _dir;

    /// <summary>Tamaño respecto al dibujo base (~45 unidades de alto).</summary>
    private const float Size = 1.6f;
    private const float Arm = 15f;      // largo del brazo (unidades)

    private St _st = St.Swinging;
    private readonly int _dir;
    private readonly bool _xmas;
    private float _k;
    private float _gx, _gy;              // mano que agarra el borde (pantalla)
    private float _t, _period, _thMax, _th, _thPrev, _step;
    private float _tail, _blinkTimer = Rng.Range(1, 4), _blinkLeft, _look, _lookTarget, _scratch, _scratchTarget, _pauseLeft;
    private readonly float _spanLeft, _spanRight;
    private Monkey _leader;              // el de adelante en la tropa (para no chocar)

    public Monkey(World world, int dir, float startOffset, Monkey leader, bool xmas)
    {
        _dir = dir;
        _xmas = xmas;
        _leader = leader;
        _spanLeft = world.Monitors.Min(m => m.Bounds.Left);
        _spanRight = world.Monitors.Max(m => m.Bounds.Right);
        // la tropa va al mismo ritmo que el de adelante (con una pizca de diferencia)
        _period = leader != null ? leader._period * Rng.Range(0.97f, 1.03f) : Rng.Range(0.5f, 0.62f);
        _thMax = leader != null ? leader._thMax : Rng.Range(0.72f, 0.85f);
        _step = 2 * Arm * MathF.Sin(_thMax);   // así, al cambiar de mano, el cuerpo queda del otro lado sin brincar
        _th = -_thMax;
        _gx = dir > 0 ? _spanLeft - startOffset : _spanRight + startOffset;
        UpdateScaleAndTop(world);
    }

    public static bool ChristmasSeason(DateTime d) =>
        d.Month == 12 || (d.Month == 1 && d.Day <= 6) || (d.Month == 11 && d.Day >= 15);

    private void UpdateScaleAndTop(World world)
    {
        // el borde superior y la escala del monitor donde está la mano
        MonitorInfo m = null;
        foreach (var mi in world.Monitors)
            if (_gx >= mi.Bounds.Left && _gx < mi.Bounds.Right) { m = mi; break; }
        m ??= _dir > 0 ? world.Monitors.OrderBy(x => x.Bounds.Left).First() : world.Monitors.OrderBy(x => -x.Bounds.Right).First();
        _gy = m.Bounds.Top;
        _k = m.Scale * Size;
    }

    public RectangleF Bounds => new(_gx - 45 * _k, _gy - 2, 90 * _k, 52 * _k);

    public void Update(float dt, World world)
    {
        _tail += dt * 2.2f;
        _blinkTimer -= dt;
        if (_blinkTimer <= 0) { _blinkLeft = 0.15f; _blinkTimer = Rng.Range(2f, 6f); }
        if (_blinkLeft > 0) _blinkLeft -= dt;
        Ease(ref _look, _lookTarget, dt * 5);
        Ease(ref _scratch, _scratchTarget, dt * 5);
        _thPrev = _th;

        switch (_st)
        {
            case St.Swinging:
            {
                // si alcanzó al de adelante, espera tantito (y si ese se detuvo a verte, también te voltea a ver)
                if (_leader is { Gone: false } l && (l._gx - _gx) * _dir < 55 * _k)
                {
                    bool watching = l._st == St.Pausing && l._lookTarget > 0.5f;
                    StartPause(Rng.Range(0.5f, 1.2f), lookAtYou: watching && Rng.Chance(0.6f));
                    break;
                }
                _t += dt;
                float u = Math.Min(1f, _t / _period);
                _th = -_thMax * MathF.Cos(MathF.PI * u); // péndulo: de atrás hacia adelante
                if (u >= 1)
                {
                    // la mano libre ya agarró el borde más adelante: cambia de mano
                    _gx += _dir * _step * _k;
                    _th = -_thMax;
                    _t = 0;
                    UpdateScaleAndTop(world);

                    float rear = _gx - _dir * 40 * _k;
                    if (_dir > 0 ? rear > _spanRight + 10 : rear < _spanLeft - 10) { _st = St.Gone; break; }

                    // de vez en cuando se detiene a verte (solo si está dentro de la pantalla)
                    if (_gx > _spanLeft + 60 * _k && _gx < _spanRight - 60 * _k && Rng.Chance(0.025f))
                        StartPause(Rng.Range(1.5f, 3.5f), lookAtYou: true);
                }
                break;
            }

            case St.Pausing:
                // se queda colgando: el balanceo se va calmando
                _th += (0 - _th) * Math.Min(1f, dt * 3f);
                _pauseLeft -= dt;
                if (_pauseLeft <= 0)
                {
                    _lookTarget = 0;
                    _scratchTarget = 0;
                    // retoma el columpio desde donde va (sin brincos)
                    float u = MathF.Acos(Math.Clamp(-_th / _thMax, -1f, 1f)) / MathF.PI;
                    _t = u * _period;
                    _st = St.Swinging;
                }
                break;
        }
    }

    private void StartPause(float seconds, bool lookAtYou)
    {
        _st = St.Pausing;
        _pauseLeft = seconds;
        _lookTarget = lookAtYou ? 1 : 0;
        _scratchTarget = lookAtYou && Rng.Chance(0.5f) ? 1 : 0; // a veces se rasca la cabeza
    }

    private static void Ease(ref float v, float target, float f) => v += (target - v) * Math.Min(1f, f);

    // ---------------------------------------------------------------- dibujo (como monkeydraw.js)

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
        float swingSpeed = (_th - _thPrev);
        float legLag = -MathF.Sin(MathF.PI * Math.Min(1f, _t / _period)) * 0.6f * (_st == St.Swinging ? 1 : 0.2f);
        float hatLag = Math.Clamp(-swingSpeed * 12f, -0.6f, 0.6f);
        float reach = _st == St.Swinging ? Seg(_t / _period, 0.6f, 1f) : 0;

        var S = new PointF(Arm * MathF.Sin(th), Arm * MathF.Cos(th)); // hombro del brazo que agarra
        PointF At(float x, float y)
        {
            float c = MathF.Cos(phi), s = MathF.Sin(phi);
            return new PointF(S.X + x * c - y * s, S.Y + x * s + y * c);
        }
        PointF L(PointF a, PointF b, float t) => new(Gfx.Lerp(a.X, b.X, t), Gfx.Lerp(a.Y, b.Y, t));

        var torsoC = At(1.2f, 10);
        var hip = At(1, 17.5f);
        var S2 = At(3.4f, 2.6f);
        var H = At(4.4f, -2.6f);
        float tw = MathF.Sin(_tail);

        // mano libre: cuelga, se estira al siguiente agarre, o se rasca la cabeza
        PointF hand;
        if (_scratch > 0.02f)
        {
            var rest = At(8, 12);
            hand = new PointF(Gfx.Lerp(rest.X, H.X + 3, _scratch), Gfx.Lerp(rest.Y, H.Y - 6 + MathF.Sin(_tail * 6) * 1.2f, _scratch));
        }
        else hand = L(At(8.5f, 12.5f), new PointF(_step, -0.6f), reach);
        float freeBend = _scratch > 0.02f ? 2.4f : Gfx.Lerp(2.2f, -0.6f, reach);

        // ---- pierna lejana (más oscura, detrás)
        var K1 = At(4.5f + legLag * 3, 22);
        var F1 = At(1.5f + legLag * 5, 27.5f);
        using (var far = new Silhouette())
        {
            far.Taper(new[] { hip, L(hip, K1, 0.6f), K1, F1 }, 3.8f, 2.4f);
            far.Ellipse(F1.X + 0.6f, F1.Y, 2.1f, 1.4f);
            Shade.Body(g, far, FurDark, Rim, 0.4f, r => Shade.VBand(g, r, 0, 0.5f, Color.FromArgb(40, Face), Color.FromArgb(0, Face)));
        }

        // ---- silueta principal de pelo: cola, brazos, pierna cercana, torso, cabeza y orejas (una sola pieza)
        using (var fur = new Silhouette())
        {
            PointF T0 = At(-2.5f, 17), T1 = At(-10, 20 + tw * 2), T2 = At(-16, 12 + tw * 3), T3 = At(-12 + tw, 6 + tw * 2);
            fur.Taper(new[] { T0, T1, T2, T3 }, 2.6f, 1.4f, 18);
            fur.Taper(new[] { T3, new PointF(T3.X + 3.5f, T3.Y - 2.5f), new PointF(T3.X + 4.5f, T3.Y + 1.5f), new PointF(T3.X + 1.6f, T3.Y + 1.8f) }, 1.4f, 1.1f, 10);
            ArmShape(fur, S, new PointF(0, 0), -1.2f, 3);
            fur.Ellipse(0, -0.6f, 1.9f, 1.5f);
            var K2 = At(6 + legLag * 2, 21);
            var F2 = At(5.5f + legLag * 4, 27);
            fur.Taper(new[] { At(2.5f, 16.5f), new PointF(Gfx.Lerp(hip.X, K2.X, 0.6f) + 1, Gfx.Lerp(hip.Y, K2.Y, 0.6f)), K2, F2 }, 4.2f, 2.6f);
            fur.Ellipse(F2.X + 0.7f, F2.Y, 2.2f, 1.5f);
            fur.Ellipse(torsoC.X, torsoC.Y, 6.6f, 9.2f, phi);
            ArmShape(fur, S2, hand, freeBend, 3.1f);
            fur.Ellipse(hand.X, hand.Y, 1.9f, 1.5f);
            fur.Ellipse(H.X - 5.4f, H.Y + 0.4f, 2.6f, 2.7f);
            fur.Ellipse(H.X + 5.6f, H.Y + 0.6f, 2.5f, 2.6f);
            fur.Ellipse(H.X, H.Y, 6.1f, 5.8f);
            fur.Ellipse(At(2.4f, 0.8f).X, At(2.4f, 0.8f).Y, 3.6f, 3.4f); // cuello
            Shade.Body(g, fur, Fur, Rim, 0.4f, r =>
            {
                Shade.VBand(g, r, 0, 0.4f, Color.FromArgb(70, Gfx.Rgb(200, 150, 110)), Color.FromArgb(0, 200, 150, 110));
                Shade.VBand(g, r, 0.6f, 1, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(70, 20, 10, 4));
                if (!_xmas) Shade.Soft(g, At(2.2f, 11).X, At(2.2f, 11).Y, 3.8f, 6.2f, Color.FromArgb(220, Face), 9, phi); // panza
                Shade.Soft(g, hand.X, hand.Y, 1.8f, 1.4f, Color.FromArgb(200, FaceDark), 6);
                Shade.Soft(g, 0, -0.6f, 1.8f, 1.4f, Color.FromArgb(200, FaceDark), 6);
                Shade.Soft(g, F2.X + 0.7f, F2.Y, 2, 1.4f, Color.FromArgb(200, FaceDark), 6);
                Shade.Soft(g, H.X + 5.5f, H.Y + 0.6f, 1.4f, 1.6f, Color.FromArgb(220, EarIn), 6);   // orejas por dentro
                if (!_xmas) Shade.Soft(g, H.X - 5.3f, H.Y + 0.4f, 1.5f, 1.7f, Color.FromArgb(220, EarIn), 6);
                Shade.Fur(g, r, 4242, 110, Gfx.Rgb(190, 140, 100, 48), 1.3f, phi + 1.4f, 0.22f);
                Shade.Fur(g, r, 977, 70, Gfx.Rgb(0, 0, 0, 36), 1.2f, phi + 1.4f, 0.22f);
            });
        }

        // ---- suéter navideño (torso y mangas) encima, con su propio volumen y tejido
        if (_xmas)
        {
            using var sw = new Silhouette();
            sw.Ellipse(torsoC.X, torsoC.Y, 6.9f, 9.6f, phi);
            SleeveShape(sw, S, new PointF(0, 0), -1.2f, 3);
            SleeveShape(sw, S2, hand, freeBend, 3.1f);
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
        float look = _look, fx = H.X + Gfx.Lerp(1.2f, 0, look);
        using (var face = new Silhouette())
        {
            face.Ellipse(fx - 1.9f, H.Y - 0.6f, 2.6f, 2.6f);
            face.Ellipse(fx + 1.9f, H.Y - 0.6f, 2.6f, 2.6f);
            face.Ellipse(fx, H.Y + 2.4f, 3.6f, 2.8f);
            Shade.Body(g, face, Face, Gfx.Rgb(150, 100, 70, 120), 0.25f, r =>
            {
                Shade.VBand(g, r, 0.5f, 1, Color.FromArgb(0, FaceDark), Color.FromArgb(150, FaceDark));
                Shade.Soft(g, fx, H.Y - 1.6f, 3.2f, 1.2f, Gfx.Rgb(255, 235, 210, 90), 6);
            });
        }
        if (_blinkLeft > 0)
        {
            Gfx.QuadStroke(g, new PointF(fx - 2.8f, H.Y - 0.6f), new PointF(fx - 1.9f, H.Y), new PointF(fx - 1, H.Y - 0.6f), EyeC, 0.45f);
            Gfx.QuadStroke(g, new PointF(fx + 1, H.Y - 0.6f), new PointF(fx + 1.9f, H.Y), new PointF(fx + 2.8f, H.Y - 0.6f), EyeC, 0.45f);
        }
        else
            foreach (float ex in new[] { -1.85f, 1.85f })
            {
                float px = fx + ex + Gfx.Lerp(0.35f, 0, look);
                Gfx.Ell(g, px, H.Y - 0.6f, 1.0f, 1.2f, Gfx.Rgb(255, 250, 240));
                Gfx.Ell(g, px + Gfx.Lerp(0.15f, 0, look), H.Y - 0.55f, 0.82f, 0.98f, Gfx.Rgb(70, 40, 24));
                Gfx.Ell(g, px + Gfx.Lerp(0.15f, 0, look), H.Y - 0.5f, 0.48f, 0.55f, EyeC);
                Gfx.Ell(g, px - 0.25f, H.Y - 0.95f, 0.26f, 0.26f, Shine);
            }
        Gfx.Ell(g, fx - 0.55f, H.Y + 1.6f, 0.34f, 0.26f, FurDark);
        Gfx.Ell(g, fx + 0.55f, H.Y + 1.6f, 0.34f, 0.26f, FurDark);
        Gfx.QuadStroke(g, new PointF(fx - 1.7f, H.Y + 2.9f), new PointF(fx, H.Y + 4.2f), new PointF(fx + 1.7f, H.Y + 2.9f), Gfx.Rgb(90, 50, 30, 200), 0.4f);

        // gorrito de Santa (se ladea con el balanceo)
        if (_xmas) DrawHat(g, At(4.2f, -7.6f), phi - 0.25f - hatLag * 0.6f, hatLag);

        g.Restore(saved);
    }

    private static void ArmShape(Silhouette sil, PointF S, PointF H, float bend, float w)
    {
        var el = Elbow(S, H, bend);
        PointF L(PointF a, PointF b, float t) => new(Gfx.Lerp(a.X, b.X, t), Gfx.Lerp(a.Y, b.Y, t));
        sil.Taper(new[] { S, L(S, el, 0.7f), L(H, el, 0.7f), H }, w * 1.2f, w * 0.85f);
    }

    private static void SleeveShape(Silhouette sil, PointF S, PointF H, float bend, float w)
    {
        var el = Elbow(S, H, bend);
        PointF L(PointF a, PointF b, float t) => new(Gfx.Lerp(a.X, b.X, t), Gfx.Lerp(a.Y, b.Y, t));
        sil.Taper(new[] { S, L(S, el, 0.4f), L(S, el, 0.75f), L(S, el, 0.95f) }, w * 1.6f, w * 1.4f);
    }

    private static PointF Elbow(PointF S, PointF H, float bend)
    {
        float mx = (S.X + H.X) / 2, my = (S.Y + H.Y) / 2, dx = H.X - S.X, dy = H.Y - S.Y, d = MathF.Sqrt(dx * dx + dy * dy);
        if (d < 1e-4f) d = 1;
        return new PointF(mx - dy / d * bend, my + dx / d * bend);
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

    private static float Seg(float p, float a, float b) => Math.Clamp((p - a) / (b - a), 0f, 1f);
}
