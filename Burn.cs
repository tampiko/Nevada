using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Nevada;

internal enum BurnStyle { Fuego, Magico, Verde, Papel }

/// <summary>
/// Una ventana que se está quemando: su última foto, un mapa de ruido que decide por dónde
/// avanza el fuego (irregular, como papel) y la imagen resultante de cada cuadro.
/// Es el mismo algoritmo del demo web.
/// </summary>
internal sealed class Burn : IDisposable
{
    public readonly Rectangle Rect;
    public bool Done { get; private set; }

    private readonly int _w, _h;
    private readonly int[] _src, _out;
    private readonly Bitmap _bmp;
    private readonly float _dur, _scale;
    private readonly bool _paper;
    private readonly int[] _lut;          // paleta del fuego (256 colores)
    private float[] _field;               // 0..1: cuándo se quema cada píxel
    private readonly Task _prep;
    private float _t;
    private int _lastEdgeCount = 1;

    private const float Edge = 0.045f, Char = 0.09f;

    private static readonly Dictionary<BurnStyle, int[][]> Palettes = new()
    {
        [BurnStyle.Fuego] = new[] { new[] { 255, 255, 230 }, new[] { 255, 220, 90 }, new[] { 255, 140, 20 }, new[] { 220, 50, 10 }, new[] { 90, 15, 5 } },
        [BurnStyle.Magico] = new[] { new[] { 235, 255, 255 }, new[] { 120, 230, 255 }, new[] { 60, 140, 255 }, new[] { 120, 60, 230 }, new[] { 40, 10, 80 } },
        [BurnStyle.Verde] = new[] { new[] { 245, 255, 230 }, new[] { 180, 255, 90 }, new[] { 60, 220, 60 }, new[] { 20, 140, 40 }, new[] { 5, 50, 15 } },
        [BurnStyle.Papel] = new[] { new[] { 255, 200, 120 }, new[] { 200, 110, 40 }, new[] { 120, 60, 20 }, new[] { 60, 30, 10 }, new[] { 25, 12, 5 } },
    };

    public static int[] BuildLut(BurnStyle style)
    {
        var p = Palettes[style];
        var lut = new int[256];
        for (int i = 0; i < 256; i++)
        {
            float t = i / 255f * 0.9999f * (p.Length - 1);
            int k = (int)t;
            float f = t - k;
            int r = (int)(p[k][0] + (p[k + 1][0] - p[k][0]) * f);
            int g = (int)(p[k][1] + (p[k + 1][1] - p[k][1]) * f);
            int b = (int)(p[k][2] + (p[k + 1][2] - p[k][2]) * f);
            lut[i] = (r << 16) | (g << 8) | b;
        }
        return lut;
    }

    /// <param name="snap">Foto de la ventana (se adueña de ella y la libera).</param>
    public Burn(Bitmap snap, Point position, float duration, BurnStyle style, float scale)
    {
        _w = snap.Width;
        _h = snap.Height;
        Rect = new Rectangle(position.X, position.Y, _w, _h);
        _dur = Math.Max(0.2f, duration);
        _scale = scale;
        _paper = style == BurnStyle.Papel;
        _lut = BuildLut(style);

        int n = _w * _h;
        _src = new int[n];
        var bd = snap.LockBits(new Rectangle(0, 0, _w, _h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < _h; y++)
                Marshal.Copy(bd.Scan0 + y * bd.Stride, _src, y * _w, _w);
        }
        finally { snap.UnlockBits(bd); }
        snap.Dispose();

        // Mientras se calcula el mapa de ruido, se ve la ventana tal cual (tapa la animación de cierre de Windows).
        _out = new int[n];
        for (int i = 0; i < n; i++) _out[i] = _src[i] | unchecked((int)0xFF000000);
        _bmp = new Bitmap(_w, _h, PixelFormat.Format32bppPArgb);
        Upload();

        // El fuego nace cerca de la ✕ (arriba a la derecha) y en otro punto al azar de la mitad de abajo.
        float ox = _w - 23 * scale, oy = 16 * scale;
        float o2x = Rng.F() * _w, o2y = _h * (0.5f + Rng.F() * 0.5f);
        int seed = Rng.Int(100000);
        _prep = Task.Run(() => _field = BuildField(_w, _h, ox, oy, o2x, o2y, seed, scale));
    }

    // ---------------------------------------------------------------- mapa de ruido

    private static float[] BuildField(int w, int h, float ox, float oy, float o2x, float o2y, int seed, float scale)
    {
        // Se calcula a media resolución y se amplía suavemente (es 4 veces más rápido y no se nota).
        int hw = (w + 1) / 2 + 1, hh = (h + 1) / 2 + 1;
        var half = new float[hw * hh];
        float sc = 1f / (38f * scale), maxd = MathF.Sqrt(w * (float)w + h * (float)h);
        float mn = float.MaxValue, mx = float.MinValue;
        for (int y = 0; y < hh; y++)
        {
            for (int x = 0; x < hw; x++)
            {
                float px = x * 2, py = y * 2;
                float d1 = MathF.Sqrt((px - ox) * (px - ox) + (py - oy) * (py - oy));
                float d2 = MathF.Sqrt((px - o2x) * (px - o2x) + (py - o2y) * (py - o2y)) * 1.15f;
                float v = Fbm(px * sc, py * sc, seed) * 0.62f + MathF.Min(d1, d2) / maxd * 0.55f;
                half[y * hw + x] = v;
                if (v < mn) mn = v;
                if (v > mx) mx = v;
            }
        }
        float inv = 1f / Math.Max(1e-5f, mx - mn);

        var f = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            float fy = y * 0.5f;
            int y0 = (int)fy;
            float ty = fy - y0;
            int r0 = y0 * hw, r1 = Math.Min(y0 + 1, hh - 1) * hw;
            for (int x = 0; x < w; x++)
            {
                float fx = x * 0.5f;
                int x0 = (int)fx, x1 = Math.Min(x0 + 1, hw - 1);
                float tx = fx - x0;
                float a = half[r0 + x0] + (half[r0 + x1] - half[r0 + x0]) * tx;
                float b = half[r1 + x0] + (half[r1 + x1] - half[r1 + x0]) * tx;
                f[y * w + x] = (a + (b - a) * ty - mn) * inv;
            }
        }
        return f;
    }

    private static float Hash(int x, int y, int s)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + s * 982451653);
            h = (h ^ (h >> 13)) * 1274126177u;
            return (h ^ (h >> 16)) / 4294967295f;
        }
    }

    private static float Noise(float x, float y, int s)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        float xf = x - xi, yf = y - yi;
        float u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
        float a = Hash(xi, yi, s), b = Hash(xi + 1, yi, s), c = Hash(xi, yi + 1, s), d = Hash(xi + 1, yi + 1, s);
        return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
    }

    private static float Fbm(float x, float y, int s)
    {
        float t = 0, amp = 0.5f, f = 1;
        for (int o = 0; o < 4; o++)
        {
            t += amp * Noise(x * f, y * f, s + o * 17);
            amp *= 0.5f;
            f *= 2.03f;
        }
        return t;
    }

    // ---------------------------------------------------------------- cada cuadro

    public void Update(float dt, World world)
    {
        if (Done || !_prep.IsCompleted) return;
        var field = _field;
        if (field == null) { Done = true; return; } // falló el cálculo: no quemamos

        _t += dt;
        float thr = _t / _dur * 1.2f - 0.08f;
        int n = _w * _h;
        int every = Math.Max(1, _lastEdgeCount / 16); // ~16 partículas por cuadro, sin importar el tamaño
        int edgeCount = 0;

        for (int i = 0; i < n; i++)
        {
            float d = field[i] - thr;
            if (d < -Edge) { _out[i] = 0; continue; }

            int s = _src[i];
            if (d < 0)
            {
                // orilla encendida
                float t = 1 + d / Edge;
                int c = _lut[(int)((_paper ? 0.6f + t * 0.4f : 1 - t) * 255)];
                int A = (int)((_paper ? 0.95f : 0.55f + 0.45f * t) * 255);
                int R = ((c >> 16) & 255) * A / 255, G = ((c >> 8) & 255) * A / 255, B = (c & 255) * A / 255;
                _out[i] = (A << 24) | (R << 16) | (G << 8) | B;

                if (++edgeCount % every == 0) SpawnFrom(i, world);
                continue;
            }
            if (d < Char)
            {
                // chamuscado: se oscurece antes de quemarse
                float k = 1 - d / Char, dk = 1 - k * 0.88f;
                int R = (int)(((s >> 16) & 255) * dk + k * 40);
                int G = (int)(((s >> 8) & 255) * dk + k * 18);
                int B = (int)((s & 255) * dk + k * 6);
                _out[i] = unchecked((int)0xFF000000) | (R << 16) | (G << 8) | B;
                continue;
            }
            _out[i] = s | unchecked((int)0xFF000000);
        }
        _lastEdgeCount = Math.Max(1, edgeCount);
        Upload();
        if (thr > 1.06f) Done = true;
    }

    private void SpawnFrom(int i, World world)
    {
        float x = Rect.X + i % _w, y = Rect.Y + i / _w, s = _scale, r = Rng.F();
        if (r < 0.55f && !_paper)
            world.AddFx(FlakeKind.Ember, x, y, (Rng.F() - 0.5f) * 40 * s, -(60 + Rng.F() * 90) * s,
                (1 + Rng.F() * 1.8f) * s, 0.6f + Rng.F() * 0.9f, _lut[(int)(Rng.Range(0.1f, 0.5f) * 255)], s);
        else if (r < 0.75f)
            world.AddFx(FlakeKind.Smoke, x, y, (Rng.F() - 0.5f) * 15 * s, -(25 + Rng.F() * 25) * s,
                (6 + Rng.F() * 8) * s, 1.4f + Rng.F(), 0, s);
        else
            world.AddFx(FlakeKind.Ash, x, y, (Rng.F() - 0.5f) * 30 * s, (10 + Rng.F() * 30) * s,
                (1.2f + Rng.F() * 2) * s, 4 + Rng.F() * 3, 0, s);
    }

    private void Upload()
    {
        var bd = _bmp.LockBits(new Rectangle(0, 0, _w, _h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < _h; y++)
                Marshal.Copy(_out, y * _w, bd.Scan0 + y * bd.Stride, _w);
        }
        finally { _bmp.UnlockBits(bd); }
    }

    public void Draw(Graphics g) => g.DrawImage(_bmp, Rect.X, Rect.Y, _w, _h);

    public void Dispose() => _bmp.Dispose();
}
