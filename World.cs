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

    // changos que cruzan colgados del borde de arriba
    public bool MonkeysEnabled = true;
    private readonly List<Monkey> _monkeys = new();
    private float _nextMonkeysAt = Rng.Range(60f, 180f);

    // ovni que cruza en las horas dobles (11:11, 12:12…)
    public bool UfoEnabled = true;
    private readonly List<Ufo> _ufos = new();
    private DateTime _ufoShownFor = DateTime.MinValue; // la hora doble que ya tuvo su ovni
    private float _ufoCheckTimer;

    // gato que tira la nieve
    public bool CatEnabled = true;
    private readonly List<Cat> _cats = new();
    private float _catAt, _nextCatAllowed = Rng.Range(20f, 60f), _catCheckTimer;
    private (Ledge L, (int A, int B) Span, float Scale, float At)? _friendPending; // el amigo llega un poco después
    private bool _catsActive;
    private readonly List<Burn> _burns = new();
    private Dictionary<IntPtr, Rectangle> _prevWins = new(), _curWins = new();

    private readonly Dictionary<IntPtr, Ledge> _ledges = new();
    private readonly List<Ledge> _allLedges = new();
    private readonly List<Flake> _flakes = new();
    private readonly List<Snowman> _snowmen = new();
    private readonly List<Plow> _plows = new();
    private float _plowCheckTimer, _plowAt;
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

    /// <summary>El suelo del monitor más cercano en horizontal (para soltar un muñeco fuera de las pantallas).</summary>
    public Ledge NearestGround(float x)
    {
        Ledge best = null;
        float bestD = float.MaxValue;
        foreach (var m in Monitors)
        {
            float d = x < m.Bounds.Left ? m.Bounds.Left - x : x >= m.Bounds.Right ? x - m.Bounds.Right + 1 : 0;
            if (d < bestD) { bestD = d; best = m.Ground; }
        }
        return best;
    }

    /// <summary>El muñeco bajo el cursor (el de más adelante), si hay.</summary>
    public Snowman SnowmanAt(Point p)
    {
        for (int i = _snowmen.Count - 1; i >= 0; i--)
            if (_snowmen[i].HitTest(p)) return _snowmen[i];
        return null;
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
        UpdateCat(dt);
        UpdateMonkeys(dt);
        UpdateUfos(dt);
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

        if (!PlowEnabled || _plows.Count > 0) { _plowAt = 0; return; }

        // Basta con que UN monitor esté lleno; la barredora pasa por todos.
        var fullest = Fullest(out float avg);
        if (fullest == null || avg < 0.55f * 16f * fullest.Scale) { _plowAt = 0; return; }

        // Llega en un rato (aleatorio), no en el instante.
        if (_plowAt == 0) _plowAt = _time + Rng.Range(8f, 45f);
        else if (_time >= _plowAt) { _plows.Add(new Plow(this, fullest)); _plowAt = 0; }
    }

    // ---------------------------------------------------------------- changos

    private void UpdateMonkeys(float dt)
    {
        for (int i = _monkeys.Count - 1; i >= 0; i--)
        {
            _monkeys[i].Update(dt, this);
            if (_monkeys[i].Gone) _monkeys.RemoveAt(i);
        }
        if (_monkeys.Count > 0)
        {
            _nextMonkeysAt = _time + 180f + Rng.Exp(180f); // la siguiente tropa pasa en 3 a ~10 minutos
            return;
        }
        if (MonkeysEnabled && _time >= _nextMonkeysAt && !Monitors.Any(m => m.Hidden)) SpawnMonkeys();
    }

    /// <summary>Manda una tropa de 1 a 3 changos que cruzan todos los monitores por el borde de arriba.</summary>
    public bool SpawnMonkeys()
    {
        if (_monkeys.Count > 0 || Monitors.Count == 0) return false;
        int n = 1 + (Rng.Chance(0.55f) ? 1 : 0) + (Rng.Chance(0.25f) ? 1 : 0);
        int dir = Rng.Chance(0.5f) ? 1 : -1;
        bool xmas = Monkey.ChristmasSeason(DateTime.Now);
        float offset = 50;
        Monkey leader = null;
        for (int i = 0; i < n; i++)
        {
            var m = new Monkey(this, dir, offset, leader, xmas);
            _monkeys.Add(m);
            leader = m;
            offset += Rng.Range(140f, 200f);
        }
        _nextMonkeysAt = _time + 180f + Rng.Exp(180f);
        return true;
    }

    // ---------------------------------------------------------------- ovni

    /// <summary>Hora doble: la hora y los minutos iguales, en reloj de 24 horas (00:00, 01:01 … 12:12 … 23:23).</summary>
    public static bool IsDoubleHour(DateTime t) => t.Hour == t.Minute;

    private void UpdateUfos(float dt)
    {
        for (int i = _ufos.Count - 1; i >= 0; i--)
        {
            _ufos[i].Update(dt, this);
            if (_ufos[i].Done) _ufos.RemoveAt(i);
        }

        _ufoCheckTimer -= dt;
        if (_ufoCheckTimer > 0) return;
        _ufoCheckTimer = 1f;

        var now = DateTime.Now;
        if (!UfoEnabled || !IsDoubleHour(now)) return;
        var key = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
        if (_ufoShownFor == key) return; // una sola pasada por hora doble, no durante todo el minuto
        // si todos los monitores están en pantalla completa, espera (dentro del mismo minuto) a que se vea algo
        if (Monitors.Count == 0 || Monitors.All(m => m.Hidden)) return;
        if (SpawnUfo()) _ufoShownFor = key;
    }

    /// <summary>Manda el ovni a cruzar todos los monitores (también desde el menú, para probarlo).</summary>
    public bool SpawnUfo()
    {
        if (_ufos.Count > 0 || Monitors.Count == 0) return false;
        _ufos.Add(new Ufo(this));
        return true;
    }

    // ---------------------------------------------------------------- gato

    public Ledge LedgeOf(IntPtr hwnd) => _ledges.TryGetValue(hwnd, out var l) ? l : null;

    /// <summary>Manotazo del gato: la nieve de ese tramo sale volando hacia un lado y cae frente a la ventana.</summary>
    public void KnockSnow(Ledge L, float x0, float x1, int dir, float s, float speed = 170f)
    {
        int a = Math.Max(0, (int)x0 - L.Left), b = Math.Min(L.Width - 1, (int)x1 - L.Left);
        for (int x = a; x <= b; x += 3)
        {
            float area = 0, hm = 0;
            for (int c = 0; c < 3 && x + c <= b; c++)
            {
                area += L.H[x + c];
                hm = Math.Max(hm, L.H[x + c]);
                L.H[x + c] = 0;
            }
            if (area < 0.5f) continue;
            _flakes.Add(new Flake
            {
                Kind = FlakeKind.Clump,
                X = L.Left + x + 1,
                Y = L.Top - hm * Rng.F(),
                Vx = dir * Rng.Range(speed * 0.4f, speed) * s,
                Vy = -Rng.Range(30f, 130f) * s,
                R = Math.Clamp(MathF.Sqrt(area) * 0.55f, 1f * s, 4.5f * s),
                Mass = area * 0.85f,
                Scale = s,
                IgnoreLedge = L,
            });
        }
    }

    private void UpdateCat(float dt)
    {
        for (int i = _cats.Count - 1; i >= 0; i--)
        {
            _cats[i].Update(dt, this, _cats);
            if (_cats[i].Gone) _cats.RemoveAt(i);
        }

        // El amigo naranja llega unos segundos después, por la otra orilla.
        if (_friendPending is { } fp && _time >= fp.At)
        {
            _friendPending = null;
            if (_ledges.ContainsValue(fp.L) && _cats.Count == 1 && _cats[0].Hwnd == fp.L.Hwnd)
            {
                bool otherSide = _cats[0].X > (fp.Span.A + fp.Span.B) / 2f;
                _cats.Add(new Cat(fp.L, fp.Span, fp.Scale, CatKind.Naranja, fromLeft: !otherSide));
            }
        }

        if (_cats.Count > 0 || _friendPending != null) { _catsActive = true; return; }
        if (_catsActive)
        {
            // ya se fueron: tardan un rato (aleatorio) en volver
            _catsActive = false;
            _nextCatAllowed = _time + Rng.Range(40f, 150f);
        }

        _catCheckTimer -= dt;
        if (_catCheckTimer > 0) return;
        _catCheckTimer = 2f;
        if (!CatEnabled || _time < _nextCatAllowed) { _catAt = 0; return; }

        // ¿Alguna ventana con el borde muy cargado de nieve?
        bool any = FindSnowyLedge(minFill: 0.55f, out _, out _) != null;
        if (!any) { _catAt = 0; return; }
        if (_catAt == 0) _catAt = _time + Rng.Range(4f, 20f);
        else if (_time >= _catAt) { _catAt = 0; TrySpawnCat(false); }
    }

    private Ledge FindSnowyLedge(float minFill, out (int A, int B) span, out float scale)
    {
        Ledge best = null;
        float bestAvg = 0;
        span = default;
        scale = 1;
        foreach (var L in _ledges.Values)
        {
            // el tramo visible más ancho del borde
            (int A, int B) widest = default;
            foreach (var v in L.Visible)
                if (v.B - v.A > widest.B - widest.A) widest = v;
            if (widest.B - widest.A < 200 * L.Scale) continue;
            float avg = L.Average((widest.A + widest.B) / 2f, (widest.B - widest.A) / 2f);
            if (avg < minFill * 20f * L.Scale || avg <= bestAvg) continue;
            if (MonitorAt((widest.A + widest.B) / 2, L.Top - 1) is not { Hidden: false }) continue;
            best = L;
            bestAvg = avg;
            span = widest;
            scale = L.Scale;
        }
        return best;
    }

    /// <summary>
    /// Llama a los gatos a la ventana con más nieve en su borde. Casi siempre llega el negro y, si la ventana
    /// es ancha, a veces su amigo naranja por el otro lado; otras veces llega el naranja solo.
    /// </summary>
    public bool TrySpawnCat(bool force)
    {
        if (_cats.Count > 0 || _friendPending != null) return false;
        var L = FindSnowyLedge(force ? 0.1f : 0.55f, out var span, out float scale);
        if (L == null) return false;

        bool fromLeft = Rng.Chance(0.5f);
        bool wide = span.B - span.A >= 380 * scale;
        var first = Rng.Chance(0.3f) ? CatKind.Naranja : CatKind.Negro;
        _cats.Add(new Cat(L, span, scale, first, fromLeft));
        if (first == CatKind.Negro && wide && (force || Rng.Chance(0.55f)))
            _friendPending = (L, span, scale, _time + Rng.Range(1.5f, 4f));
        return true;
    }

    private MonitorInfo Fullest(out float bestAvg)
    {
        MonitorInfo best = null;
        bestAvg = -1;
        foreach (var m in Monitors)
        {
            float avg = m.Ground.Average(m.Ground.Left + m.Ground.Width / 2f, m.Ground.Width / 2f);
            if (avg > bestAvg) { bestAvg = avg; best = m; }
        }
        return best;
    }

    private bool PlowActive => _plows.Count > 0;

    /// <summary>Manda la barredora ya; entra por el lado del monitor con más nieve.</summary>
    public void SendPlowNow()
    {
        if (_plows.Count > 0) return;
        var fullest = Fullest(out _);
        if (fullest != null) _plows.Add(new Plow(this, fullest));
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
                if (f.X < L.Left || f.X >= L.Right || L == f.IgnoreLedge) continue;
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
            if ((m.Hidden || PlowActive) && !force) continue;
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
        _cats.Clear();
        _friendPending = null;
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
        var viewF = (RectangleF)view;
        g.TranslateTransform(-view.Left, -view.Top);

        foreach (var L in _ledges.Values) L.Draw(g, view, PileFill, PileEdge);
        foreach (var mon in Monitors) mon.Ground.Draw(g, view, PileFill, PileEdge);

        foreach (var b in _burns)
            if (b.Rect.IntersectsWith(view)) b.Draw(g);

        foreach (var p in _plows)
            if (p.Bounds.IntersectsWith(viewF)) p.Draw(g);

        foreach (var sm in _snowmen)
            if (sm.Bounds.IntersectsWith(viewF)) sm.Draw(g);

        foreach (var c in _cats)
            if (c.Bounds.IntersectsWith(viewF)) c.Draw(g);

        foreach (var mk in _monkeys)
            if (mk.Bounds.IntersectsWith(viewF)) mk.Draw(g);

        foreach (var u in _ufos)
            if (u.Bounds.IntersectsWith(viewF)) u.Draw(g);

        foreach (var f in _flakes)
        {
            float r = f.R;
            if (f.X + r * 2 < view.Left || f.X - r * 2 > view.Right || f.Y + r * 2 < view.Top || f.Y - r * 2 > view.Bottom)
                continue;
            switch (f.Kind)
            {
                case FlakeKind.Dot:
                    if (r > 2.2f * f.Scale) // los copos grandes (más "cerca") con un halo suave
                        g.FillEllipse(DotBrushes[(int)(f.Alpha * 3)], f.X - r * 1.9f, f.Y - r * 1.9f, r * 3.8f, r * 3.8f);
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
        // copo de 6 brazos, cada uno con dos pares de ramitas, y un hexágono al centro
        float r = f.R;
        CrystalPen.Width = Math.Max(0.8f, 0.7f * f.Scale);
        var hex = new PointF[6];
        for (int i = 0; i < 6; i++)
        {
            float ang = f.Rot + i * MathF.PI / 3f;
            float cx = MathF.Cos(ang), cy = MathF.Sin(ang);
            g.DrawLine(CrystalPen, f.X, f.Y, f.X + cx * r, f.Y + cy * r);
            foreach (var (at, len) in new[] { (0.45f, 0.32f), (0.72f, 0.22f) })
            {
                float bx = f.X + cx * r * at, by = f.Y + cy * r * at, b = r * len;
                for (int sgn = -1; sgn <= 1; sgn += 2)
                {
                    float a2 = ang + sgn * 0.75f;
                    g.DrawLine(CrystalPen, bx, by, bx + MathF.Cos(a2) * b, by + MathF.Sin(a2) * b);
                }
            }
            hex[i] = new PointF(f.X + cx * r * 0.18f, f.Y + cy * r * 0.18f);
        }
        g.DrawPolygon(CrystalPen, hex);
    }
}
