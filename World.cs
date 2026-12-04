namespace Nevada;

internal sealed class MonitorInfo
{
    public Rectangle Bounds;
    public float Scale = 1f;
    public Ledge Ground;
    public OverlayWindow Overlay;
    public bool Hidden;
    public bool ClearedWhileHidden;
    public float SpawnAcc;
    public float PlowAt;   // cuándo pasará la barredora (0 = no programada)
}

/// <summary>Toda la simulación: copos, nieve acumulada, ventanas y muñecos.</summary>
internal sealed class World : IDisposable
{
    public readonly List<MonitorInfo> Monitors = new();
    public readonly WindowTracker Tracker = new();

    public bool Snowing = true;
    public float BaseIntensity = 1f;
    public bool NaturalVariation = true;
    public bool PlowEnabled = true;

    // quemar ventanas al cerrarlas
    public readonly WindowSnapshots Snapshots = new();
    public bool BurnEnabled = true;
    public BurnStyle BurnStyle = BurnStyle.Fuego;
    public float BurnDuration = 1.2f;
    private readonly List<Burn> _burns = new();
    private Dictionary<IntPtr, Rectangle> _prevWins = new(), _curWins = new();

    private readonly Dictionary<IntPtr, Ledge> _ledges = new();
    private readonly List<Ledge> _allLedges = new();
    private readonly List<Flake> _flakes = new();
    private readonly List<Snowman> _snowmen = new();
    private readonly List<Plow> _plows = new();
    private float _plowCheckTimer;
    private readonly HashSet<IntPtr> _seen = new();
    private readonly List<IntPtr> _gone = new();

    private float _time;
    private float _wind, _windTarget, _windTimer;
    private float _intensity = 1f, _intensityTarget = 1f, _intensityTimer;
    private float _nextSnowmanAt = Rng.Range(30f, 75f);
    private float _groundTimer;

    private const float FlakesPer1080p = 260f;

    // ---------------------------------------------------------------- monitores

    public void SetMonitors(IEnumerable<(Rectangle bounds, float scale, OverlayWindow overlay)> monitors)
    {
        Monitors.Clear();
        _plows.Clear();
        Tracker.ClearIgnore();
        foreach (var (b, s, o) in monitors)
        {
            var m = new MonitorInfo { Bounds = b, Scale = s, Overlay = o };
            m.Ground = new Ledge(IntPtr.Zero, b.Left, GroundTopFor(b, WindowTracker.Taskbars()), b.Width, s, true);
            Monitors.Add(m);
            Tracker.Ignore(o.Handle);
        }
        foreach (var l in _ledges.Values) l.Clear();
    }

    /// <summary>El "suelo" es el borde de arriba de la barra de tareas; si no hay (o se oculta), el fondo del monitor.</summary>
    private static int GroundTopFor(Rectangle mon, List<Rectangle> taskbars)
    {
        foreach (var tb in taskbars)
        {
            if (!tb.IntersectsWith(mon)) continue;
            bool atBottom = tb.Bottom >= mon.Bottom - 2 && tb.Top > mon.Top + mon.Height / 2;
            bool wide = tb.Width >= mon.Width / 2;
            if (atBottom && wide && tb.Top < mon.Bottom - 4) return tb.Top;
        }
        return mon.Bottom;
    }

    private MonitorInfo MonitorAt(int x, int y)
    {
        foreach (var m in Monitors)
            if (m.Bounds.Contains(x, y)) return m;
        return null;
    }

    /// <summary>Suelo bajo la coordenada x (si hay monitores apilados, el más cercano a nearY).</summary>
    public Ledge GroundAt(float x, float nearY)
    {
        Ledge best = null;
        float bestD = float.MaxValue;
        foreach (var m in Monitors)
        {
            if (x < m.Bounds.Left || x >= m.Bounds.Right) continue;
            float d = MathF.Abs(m.Ground.Top - nearY);
            if (d < bestD) { bestD = d; best = m.Ground; }
        }
        return best;
    }

    // ---------------------------------------------------------------- simulación

    public void Prefill()
    {
        foreach (var m in Monitors)
        {
            int n = (int)TargetCount(m);
            for (int i = 0; i < n; i++)
                _flakes.Add(NewFlake(m, m.Bounds.Top + Rng.F() * (m.Ground.Top - m.Bounds.Top)));
        }
    }

    private float TargetCount(MonitorInfo m) =>
        FlakesPer1080p * BaseIntensity * _intensity * (m.Bounds.Width * (float)m.Bounds.Height) / (1920f * 1080f);

    public void Update(float dt)
    {
        _time += dt;
        UpdateWeather(dt);

        _groundTimer -= dt;
        if (_groundTimer <= 0)
        {
            _groundTimer = 2f;
            var tbs = WindowTracker.Taskbars();
            foreach (var m in Monitors) m.Ground.Top = GroundTopFor(m.Bounds, tbs);
        }

        SyncWindows(dt);

        _allLedges.Clear();
        _allLedges.AddRange(_ledges.Values);
        foreach (var m in Monitors) _allLedges.Add(m.Ground);

        if (Snowing) SpawnFlakes(dt);
        Snapshots.Paused = Monitors.Any(m => m.Hidden);
        for (int i = _burns.Count - 1; i >= 0; i--)
        {
            _burns[i].Update(dt, this);
            if (_burns[i].Done) { _burns[i].Dispose(); _burns.RemoveAt(i); }
        }

        UpdateFlakes(dt);
        UpdatePlows(dt);
        UpdateSnowmen(dt);
    }

    // ---------------------------------------------------------------- barredora

    private void UpdatePlows(float dt)
    {
        for (int i = _plows.Count - 1; i >= 0; i--)
        {
            _plows[i].Update(dt, this, _snowmen);
            if (_plows[i].Done) _plows.RemoveAt(i);
        }

        _plowCheckTimer -= dt;
        if (_plowCheckTimer > 0) return;
        _plowCheckTimer = 1f;

        foreach (var m in Monitors)
        {
            if (!PlowEnabled || HasPlow(m)) { m.PlowAt = 0; continue; }
            var g = m.Ground;
            bool full = g.Average(g.Left + g.Width / 2f, g.Width / 2f) >= 0.55f * 16f * m.Scale;
            if (!full) { m.PlowAt = 0; continue; }
            // Hay mucha nieve: la barredora llega en un rato (aleatorio), no en el instante.
            if (m.PlowAt == 0) m.PlowAt = _time + Rng.Range(8f, 45f);
            else if (_time >= m.PlowAt) { _plows.Add(new Plow(m)); m.PlowAt = 0; }
        }
    }

    private bool HasPlow(MonitorInfo m)
    {
        foreach (var p in _plows)
            if (p.Monitor == m) return true;
        return false;
    }

    /// <summary>Manda la barredora ya, al monitor con más nieve.</summary>
    public void SendPlowNow()
    {
        MonitorInfo best = null;
        float bestAvg = -1;
        foreach (var m in Monitors)
        {
            if (HasPlow(m)) continue;
            float avg = m.Ground.Average(m.Ground.Left + m.Ground.Width / 2f, m.Ground.Width / 2f);
            if (avg > bestAvg) { bestAvg = avg; best = m; }
        }
        if (best != null) _plows.Add(new Plow(best));
    }

    public void AddPowder(float x, float y, float vx, float vy, float s) =>
        _flakes.Add(new Flake
        {
            Kind = FlakeKind.Powder, X = x, Y = y, Vx = vx, Vy = vy, Scale = s,
            R = Rng.Range(0.8f, 2f) * s, Life = Rng.Range(0.35f, 0.7f),
        });

    private void UpdateWeather(float dt)
    {
        _windTimer -= dt;
        if (_windTimer <= 0)
        {
            _windTarget = Rng.Chance(0.15f) ? Rng.Range(-45f, 45f) : Rng.Range(-18f, 18f); // a veces una ráfaga
            _windTimer = Rng.Range(4f, 14f);
        }
        _wind += (_windTarget - _wind) * Math.Min(1f, dt * 0.4f);

        _intensityTimer -= dt;
        if (!NaturalVariation)
        {
            _intensityTarget = 1f; // cantidad fija: exactamente la que eligió el usuario
        }
        else if (_intensityTimer <= 0)
        {
            _intensityTarget = Rng.Range(0.45f, 1.4f); // ratos tranquilos y ratos de más nieve
            _intensityTimer = Rng.Range(20f, 90f);
        }
        _intensity += (_intensityTarget - _intensity) * Math.Min(1f, dt * 0.1f);
    }

    // ---------------------------------------------------------------- ventanas

    private void SyncWindows(float dt)
    {
        var wins = Tracker.Scan();
        _seen.Clear();

        (_prevWins, _curWins) = (_curWins, _prevWins);
        _curWins.Clear();
        foreach (var w in wins)
            if (w.Candidate) _curWins[w.Hwnd] = w.Rect;
        DetectClosedWindows();

        for (int idx = 0; idx < wins.Count; idx++)
        {
            var w = wins[idx];
            if (!w.Candidate) continue;
            var r = w.Rect;
            var mon = MonitorAt(r.Left + r.Width / 2, r.Top);
            if (mon == null) continue;
            if (r.Top <= mon.Bounds.Top + 6) continue;      // maximizada o pegada arriba: no hay donde caer
            if (r.Top >= mon.Ground.Top - 30) continue;     // casi tapada por la barra

            _seen.Add(w.Hwnd);
            if (_ledges.TryGetValue(w.Hwnd, out var L))
            {
                if (L.Left != r.Left || L.Top != r.Top)
                {
                    // ¡La movieron! La nieve se cae, con algo de la inercia del movimiento.
                    float inv = 1f / Math.Max(dt, 0.016f);
                    Shed(L, (r.Left - L.Left) * inv, (r.Top - L.Top) * inv);
                    L.Left = r.Left;
                    L.Top = r.Top;
                    L.Scale = mon.Scale;
                    if (L.Width != r.Width) L.ResizeWidth(r.Width);
                }
                else if (L.Width != r.Width)
                {
                    L.ResizeWidth(r.Width); // solo la estiraron del lado derecho
                }
            }
            else
            {
                L = new Ledge(w.Hwnd, r.Left, r.Top, r.Width, mon.Scale, false);
                _ledges[w.Hwnd] = L;
            }
            ComputeVisible(L, wins, idx);
        }

        // Ventanas que se cerraron, minimizaron o maximizaron: su nieve también cae.
        _gone.Clear();
        foreach (var kv in _ledges)
            if (!_seen.Contains(kv.Key)) _gone.Add(kv.Key);
        foreach (var h in _gone)
        {
            Shed(_ledges[h], 0, 0);
            _ledges.Remove(h);
        }
    }

    /// <summary>Una ventana que estaba y ya no está: ¿se cerró (quemar) o solo se minimizó / cambió de escritorio?</summary>
    private void DetectClosedWindows()
    {
        Snapshots.Enabled = BurnEnabled;
        Snapshots.SetCandidates(_curWins.Keys.ToArray());
        if (!BurnEnabled) return;

        foreach (var (h, rect) in _prevWins)
        {
            if (_curWins.ContainsKey(h)) continue;
            bool closed = !Native.IsWindow(h)
                          || (!Native.IsIconic(h) && !Native.IsWindowVisible(h) && !Native.IsCloaked(h));
            if (!closed) continue;

            var snap = Snapshots.Take(h);
            if (snap == null) continue; // nunca alcanzamos a tomarle foto
            var mon = MonitorAt(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2)
                      ?? MonitorAt(rect.Left + 1, rect.Top + 1);
            float scale = mon?.Scale ?? 1f;
            try { _burns.Add(new Burn(snap, rect.Location, BurnDuration, BurnStyle, scale)); }
            catch { snap.Dispose(); }
        }
    }

    public void AddFx(FlakeKind kind, float x, float y, float vx, float vy, float r, float life, int rgb, float scale) =>
        _flakes.Add(new Flake
        {
            Kind = kind, X = x, Y = y, Vx = vx, Vy = vy, R = r, Life = life, MaxLife = life, Rgb = rgb,
            Phase = Rng.F() * MathF.Tau, Scale = scale,
        });

    /// <summary>Qué partes del borde superior se ven (no están tapadas por ventanas que están encima).</summary>
    private static void ComputeVisible(Ledge L, List<TrackedWindow> wins, int idx)
    {
        var iv = new List<(int A, int B)> { (L.Left, L.Right) };
        for (int j = 0; j < idx && iv.Count > 0; j++)
        {
            var o = wins[j].Rect;
            if (o.Top <= L.Top && o.Bottom > L.Top)
                iv = Subtract(iv, o.Left, o.Right);
        }
        L.Visible.Clear();
        L.Visible.AddRange(iv);
    }

    private static List<(int A, int B)> Subtract(List<(int A, int B)> iv, int a, int b)
    {
        var res = new List<(int A, int B)>(iv.Count + 1);
        foreach (var (A, B) in iv)
        {
            if (b <= A || a >= B) { res.Add((A, B)); continue; }
            if (a > A) res.Add((A, a));
            if (b < B) res.Add((b, B));
        }
        return res;
    }

    /// <summary>Convierte la nieve acumulada en terrones que caen.</summary>
    private void Shed(Ledge L, float vx, float vy)
    {
        vx = Math.Clamp(vx, -900f, 900f) * 0.35f;
        vy = Math.Clamp(vy, -900f, 900f) * 0.25f;
        float s = L.Scale;
        foreach (var (A, B) in L.Visible)
        {
            for (int x = A; x < B; x += 4)
            {
                int i = x - L.Left;
                float area = 0, hmax = 0;
                for (int c = 0; c < 4; c++)
                {
                    int j = i + c;
                    if (j < 0 || j >= L.Width) continue;
                    area += L.H[j];
                    hmax = Math.Max(hmax, L.H[j]);
                }
                if (area < 0.8f) continue;
                _flakes.Add(new Flake
                {
                    Kind = FlakeKind.Clump,
                    X = x + 2,
                    Y = L.Top - hmax * Rng.F(),
                    Vx = vx + Rng.Range(-25f, 25f) * s,
                    Vy = Math.Min(vy, 0) + Rng.Range(-10f, 40f) * s,
                    R = Math.Clamp(MathF.Sqrt(area) * 0.55f, 1f * s, 4.5f * s),
                    Mass = area * 0.85f,
                    Scale = s,
                });
            }
        }
        L.Clear();
    }

    // ---------------------------------------------------------------- copos

    private void SpawnFlakes(float dt)
    {
        foreach (var m in Monitors)
        {
            float rate = TargetCount(m) * 50f * m.Scale / Math.Max(200, m.Bounds.Height);
            m.SpawnAcc += rate * dt;
            while (m.SpawnAcc >= 1f)
            {
                m.SpawnAcc -= 1f;
                _flakes.Add(NewFlake(m, m.Bounds.Top - 10 * m.Scale));
            }
        }
    }

    private static Flake NewFlake(MonitorInfo m, float y)
    {
        float s = m.Scale;
        var f = new Flake
        {
            Scale = s,
            X = m.Bounds.Left + Rng.F() * m.Bounds.Width,
            Y = y,
            Phase = Rng.F() * MathF.Tau,
            SwayFreq = Rng.Range(0.6f, 1.8f),
            Rot = Rng.F() * MathF.Tau,
        };
        if (Rng.Chance(0.05f))
        {
            f.Kind = FlakeKind.Crystal; // los copos "de dibujo"
            f.R = s * Rng.Range(3.5f, 6.5f);
            f.Vy = s * Rng.Range(28f, 42f);
            f.RotSpeed = Rng.Range(-1.2f, 1.2f);
            f.Alpha = Rng.Range(0.75f, 0.95f);
            f.WindFactor = 0.8f;
            f.SwayAmp = s * Rng.Range(8f, 20f);
        }
        else
        {
            float d = Rng.F();
            float r = 0.7f + d * d * 2.3f; // muchos chiquitos, pocos grandes
            f.Kind = FlakeKind.Dot;
            f.R = s * r;
            f.Vy = s * (22f + r * 12f + Rng.F() * 14f); // los grandes (más "cerca") caen más rápido
            f.Alpha = Math.Min(1f, 0.45f + 0.5f * r / 3f);
            f.WindFactor = 0.5f + 0.5f * r / 3f;
            f.SwayAmp = s * Rng.Range(4f, 16f);
        }
        return f;
    }

    private void UpdateFlakes(float dt)
    {
        int vLeft = int.MaxValue, vRight = int.MinValue, vBottom = int.MinValue;
        foreach (var m in Monitors)
        {
            vLeft = Math.Min(vLeft, m.Bounds.Left);
            vRight = Math.Max(vRight, m.Bounds.Right);
            vBottom = Math.Max(vBottom, m.Bounds.Bottom);
        }

        for (int n = _flakes.Count - 1; n >= 0; n--)
        {
            var f = _flakes[n];
            float oy = f.Y;

            switch (f.Kind)
            {
                case FlakeKind.Dot:
                case FlakeKind.Crystal:
                    f.Phase += f.SwayFreq * dt;
                    f.X += (_wind * f.Scale * f.WindFactor + MathF.Sin(f.Phase) * f.SwayAmp) * dt;
                    f.Y += f.Vy * dt;
                    f.Rot += f.RotSpeed * dt;
                    break;
                case FlakeKind.Clump:
                    f.Vy += 1100f * f.Scale * dt;
                    f.Vx *= 1f - Math.Min(1f, 0.6f * dt);
                    f.X += f.Vx * dt;
                    f.Y += f.Vy * dt;
                    break;
                case FlakeKind.Powder:
                    f.Life -= dt;
                    f.Vy += 500f * f.Scale * dt;
                    f.X += f.Vx * dt;
                    f.Y += f.Vy * dt;
                    if (f.Life <= 0) RemoveAt(n);
                    continue;
                case FlakeKind.Ember:
                    f.Life -= dt;
                    f.Vy -= 20f * f.Scale * dt;
                    f.Vx += (Rng.F() - 0.5f) * 80f * f.Scale * dt;
                    f.X += f.Vx * dt;
                    f.Y += f.Vy * dt;
                    if (f.Life <= 0) RemoveAt(n);
                    continue;
                case FlakeKind.Smoke:
                    f.Life -= dt;
                    f.X += f.Vx * dt;
                    f.Y += f.Vy * dt;
                    f.R += 10f * f.Scale * dt;
                    if (f.Life <= 0) RemoveAt(n);
                    continue;
                case FlakeKind.Ash:
                    f.Life -= dt;
                    if (f.Life <= 0) { RemoveAt(n); continue; }
                    if (f.Resting) continue;
                    f.Phase += dt * 3;
                    f.X += (f.Vx + MathF.Sin(f.Phase) * 18f * f.Scale) * dt;
                    f.Vy = Math.Min(45f * f.Scale, f.Vy + 20f * f.Scale * dt);
                    float ay = f.Y + f.Vy * dt;
                    // se posa sobre la nieve/suelo o sobre una ventana
                    foreach (var L in _allLedges)
                    {
                        if (f.X < L.Left || f.X >= L.Right || !L.IsVisibleAt(f.X)) continue;
                        float sy = L.SurfaceY(f.X);
                        if (f.Y <= sy && ay >= sy) { ay = sy - 0.5f; f.Resting = true; f.Life = Math.Min(f.Life, 3f); break; }
                    }
                    f.Y = ay;
                    if (f.Y > vBottom + 20) RemoveAt(n);
                    continue;
            }

            // ¿Aterrizó en alguna superficie visible?
            Ledge hit = null;
            float hitY = float.MaxValue;
            foreach (var L in _allLedges)
            {
                if (f.X < L.Left || f.X >= L.Right) continue;
                float sy = L.SurfaceY(f.X);
                if (oy <= sy + 0.5f && f.Y >= sy && sy < hitY && L.IsVisibleAt(f.X))
                {
                    hit = L;
                    hitY = sy;
                }
            }

            if (hit != null)
            {
                if (f.Kind == FlakeKind.Clump)
                {
                    hit.Deposit(f.X, f.Mass);
                    if (f.Vy > 150 * f.Scale) Splash(f.X, hitY, f.Scale);
                }
                else
                {
                    float r = Math.Min(f.R, 2.2f * f.Scale);
                    hit.Deposit(f.X, r * r * 0.9f);
                }
                RemoveAt(n);
                continue;
            }

            if (f.Y > vBottom + 20 || f.X < vLeft - 60 || f.X > vRight + 60) RemoveAt(n);
        }
    }

    private void Splash(float x, float y, float s)
    {
        int n = 2 + Rng.Int(3);
        for (int i = 0; i < n; i++)
            _flakes.Add(new Flake
            {
                Kind = FlakeKind.Powder, X = x, Y = y - 1, Scale = s,
                Vx = Rng.Range(-60f, 60f) * s, Vy = Rng.Range(-120f, -40f) * s,
                R = Rng.Range(0.6f, 1.4f) * s, Life = Rng.Range(0.25f, 0.5f),
            });
    }

    private void RemoveAt(int i)
    {
        int last = _flakes.Count - 1;
        _flakes[i] = _flakes[last];
        _flakes.RemoveAt(last);
    }

    // ---------------------------------------------------------------- muñecos

    private void UpdateSnowmen(float dt)
    {
        for (int i = _snowmen.Count - 1; i >= 0; i--)
        {
            _snowmen[i].Update(dt, this);
            if (_snowmen[i].Gone) _snowmen.RemoveAt(i);
        }

        if (_time >= _nextSnowmanAt)
        {
            // Si no se pudo (poca nieve todavía), lo vuelve a intentar al rato.
            _nextSnowmanAt = _time + (TrySpawnSnowman(false) ? 40f + Rng.Exp(110f) : Rng.Range(8f, 20f));
        }
    }

    public bool TrySpawnSnowman(bool force)
    {
        if (Monitors.Count == 0) return false;
        if (_snowmen.Count >= (force ? 6 : 3)) return false;

        for (int attempt = 0; attempt < 20; attempt++)
        {
            var m = Monitors[Rng.Int(Monitors.Count)];
            if ((m.Hidden || HasPlow(m)) && !force) continue;
            int onThis = 0;
            foreach (var sm in _snowmen)
                if (sm.X >= m.Bounds.Left && sm.X < m.Bounds.Right) onThis++;
            if (onThis >= (force ? 4 : 2)) continue;

            float k = m.Scale;
            if (m.Bounds.Width < 200 * k) continue;
            float x = m.Bounds.Left + 60 * k + Rng.F() * (m.Bounds.Width - 120 * k);

            bool tooClose = false;
            foreach (var sm in _snowmen)
                if (MathF.Abs(sm.X - x) < 90 * k) { tooClose = true; break; }
            if (tooClose) continue;

            if (!force && m.Ground.Average(x, 24 * k) < 3.2f * k) continue;

            _snowmen.Add(new Snowman(x, m.Ground.Top, k));
            return true;
        }
        return false;
    }

    public void Dispose()
    {
        Snapshots.Dispose();
        foreach (var b in _burns) b.Dispose();
        _burns.Clear();
    }

    public void MeltEverything()
    {
        foreach (var l in _ledges.Values) l.Clear();
        foreach (var m in Monitors) m.Ground.Clear();
        _snowmen.Clear();
        _flakes.RemoveAll(f => f.Kind != FlakeKind.Dot && f.Kind != FlakeKind.Crystal);
    }

    // ---------------------------------------------------------------- dibujo

    private static readonly SolidBrush PileFill = new(Color.FromArgb(250, 250, 252, 255));
    private static readonly Pen PileEdge = new(Color.FromArgb(150, 185, 200, 222), 1f);
    private static readonly SolidBrush FxBrush = new(Color.White);
    private static readonly SolidBrush ClumpBrush = new(Color.FromArgb(245, 248, 250, 255));
    private static readonly SolidBrush[] DotBrushes = Enumerable.Range(0, 17)
        .Select(i => new SolidBrush(Color.FromArgb(i * 255 / 16, 255, 255, 255))).ToArray();
    private static readonly Pen CrystalPen = new(Color.FromArgb(235, 255, 255, 255), 1.2f)
    {
        StartCap = System.Drawing.Drawing2D.LineCap.Round,
        EndCap = System.Drawing.Drawing2D.LineCap.Round,
    };

    public void Render(MonitorInfo m, Graphics g)
    {
        var view = m.Bounds;
        g.TranslateTransform(-view.Left, -view.Top);

        foreach (var L in _ledges.Values) L.Draw(g, view, PileFill, PileEdge);
        foreach (var mon in Monitors) mon.Ground.Draw(g, view, PileFill, PileEdge);

        foreach (var b in _burns)
            if (b.Rect.IntersectsWith(view)) b.Draw(g);

        // La barredora solo se dibuja en su monitor (no "se asoma" al de al lado).
        foreach (var p in _plows)
            if (p.Monitor == m) p.Draw(g);

        var viewF = (RectangleF)view;
        foreach (var sm in _snowmen)
            if (sm.Bounds.IntersectsWith(viewF)) sm.Draw(g);

        foreach (var f in _flakes)
        {
            float r = f.R;
            if (f.X + r * 2 < view.Left || f.X - r * 2 > view.Right || f.Y + r * 2 < view.Top || f.Y - r * 2 > view.Bottom)
                continue;
            switch (f.Kind)
            {
                case FlakeKind.Dot:
                    g.FillEllipse(DotBrushes[(int)(f.Alpha * 16)], f.X - r, f.Y - r, r * 2, r * 2);
                    break;
                case FlakeKind.Clump:
                    g.FillEllipse(ClumpBrush, f.X - r, f.Y - r, r * 2, r * 2);
                    break;
                case FlakeKind.Powder:
                    float a = Math.Clamp(f.Life * 2.5f, 0f, 1f);
                    g.FillEllipse(DotBrushes[(int)(a * 16)], f.X - r, f.Y - r, r * 2, r * 2);
                    break;
                case FlakeKind.Crystal:
                    DrawCrystal(g, f);
                    break;
                case FlakeKind.Ember:
                {
                    float ea = f.Life / f.MaxLife * (0.6f + 0.4f * Rng.F()); // parpadea
                    float rr = r * (0.6f + 0.6f * f.Life / f.MaxLife);
                    FxBrush.Color = Color.FromArgb((int)(ea * 60), Color.FromArgb(f.Rgb));
                    g.FillEllipse(FxBrush, f.X - rr * 3, f.Y - rr * 3, rr * 6, rr * 6);
                    FxBrush.Color = Color.FromArgb((int)(ea * 255), Color.FromArgb(f.Rgb));
                    g.FillEllipse(FxBrush, f.X - rr, f.Y - rr, rr * 2, rr * 2);
                    break;
                }
                case FlakeKind.Smoke:
                    FxBrush.Color = Color.FromArgb((int)(f.Life / f.MaxLife * 40), 70, 70, 78);
                    g.FillEllipse(FxBrush, f.X - r, f.Y - r, r * 2, r * 2);
                    break;
                case FlakeKind.Ash:
                    FxBrush.Color = Color.FromArgb((int)(Math.Min(1f, f.Life / f.MaxLife * 2f) * 255), 45, 40, 38);
                    g.FillRectangle(FxBrush, f.X, f.Y - r * 0.7f, r, r * 0.7f);
                    break;
            }
        }
    }

    private static void DrawCrystal(Graphics g, Flake f)
    {
        float r = f.R;
        CrystalPen.Width = Math.Max(1f, 0.9f * f.Scale);
        for (int i = 0; i < 6; i++)
        {
            float ang = f.Rot + i * MathF.PI / 3f;
            float cx = MathF.Cos(ang), cy = MathF.Sin(ang);
            float ex = f.X + cx * r, ey = f.Y + cy * r;
            g.DrawLine(CrystalPen, f.X, f.Y, ex, ey);
            // ramitas
            float bx = f.X + cx * r * 0.55f, by = f.Y + cy * r * 0.55f, b = r * 0.35f;
            for (int sgn = -1; sgn <= 1; sgn += 2)
            {
                float a2 = ang + sgn * 0.8f;
                g.DrawLine(CrystalPen, bx, by, bx + MathF.Cos(a2) * b, by + MathF.Sin(a2) * b);
            }
        }
    }
}
