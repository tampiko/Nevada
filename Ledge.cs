using System.Drawing.Drawing2D;

namespace Nevada;

/// <summary>
/// Una "repisa" donde se acumula nieve: el borde superior de una ventana o el suelo
/// (borde superior de la barra de tareas, o el fondo del monitor si no hay barra).
/// Guarda un mapa de alturas: cuánta nieve hay en cada columna de píxeles.
/// </summary>
internal sealed class Ledge
{
    public readonly IntPtr Hwnd;
    public readonly bool IsGround;
    public int Left;
    public int Top;
    public float Scale;
    public float[] H;
    public readonly List<(int A, int B)> Visible = new();

    public int Width => H.Length;
    public int Right => Left + H.Length;
    private float MaxH => (IsGround ? 16f : 20f) * Scale;

    public Ledge(IntPtr hwnd, int left, int top, int width, float scale, bool isGround)
    {
        Hwnd = hwnd;
        Left = left;
        Top = top;
        Scale = scale;
        IsGround = isGround;
        H = new float[Math.Max(1, width)];
        if (isGround) Visible.Add((Left, Right));
    }

    /// <summary>Límite de altura: en las orillas de una ventana la nieve se redondea y no sobresale.</summary>
    private float Cap(int i)
    {
        if (IsGround) return MaxH;
        float edge = Math.Min(i, H.Length - 1 - i);
        return Math.Min(MaxH, 1.2f * Scale + edge * 0.8f);
    }

    public bool IsVisibleAt(float x)
    {
        foreach (var (a, b) in Visible)
            if (x >= a && x < b) return true;
        return false;
    }

    public float HeightAt(float x)
    {
        int i = (int)MathF.Floor(x) - Left;
        return i >= 0 && i < H.Length ? H[i] : 0f;
    }

    public float SurfaceY(float x) => Top - HeightAt(x);

    public float Average(float xc, float r)
    {
        int a = Math.Max(0, (int)(xc - r) - Left), b = Math.Min(H.Length - 1, (int)(xc + r) - Left);
        if (b < a) return 0;
        float sum = 0;
        for (int i = a; i <= b; i++) sum += H[i];
        return sum / (b - a + 1);
    }

    public void Deposit(float x, float area)
    {
        int i = (int)MathF.Floor(x) - Left;
        Add(i, area * 0.5f);
        Add(i - 1, area * 0.25f);
        Add(i + 1, area * 0.25f);
        Relax(i - 10, i + 10);
    }

    private void Add(int i, float a)
    {
        if (i < 0 || i >= H.Length) return;
        H[i] = Math.Min(H[i] + a, Cap(i));
    }

    /// <summary>La nieve no puede formar paredes: si una columna es mucho más alta que su vecina, se desliza.</summary>
    private void Relax(int a, int b)
    {
        a = Math.Max(0, a);
        b = Math.Min(H.Length - 2, b);
        float slope = 1.1f * Scale;
        for (int it = 0; it < 3; it++)
        {
            for (int i = a; i <= b; i++)
            {
                float d = H[i] - H[i + 1];
                if (d > slope)
                {
                    float t = (d - slope) * 0.5f;
                    H[i] -= t;
                    H[i + 1] = Math.Min(H[i + 1] + t, Cap(i + 1));
                }
                else if (d < -slope)
                {
                    float t = (-d - slope) * 0.5f;
                    H[i + 1] -= t;
                    H[i] = Math.Min(H[i] + t, Cap(i));
                }
            }
        }
    }

    /// <summary>Quita nieve en forma de cuenco (para huellas o para construir un muñeco).</summary>
    public void Dig(float xc, float r, float depth)
    {
        int a = Math.Max(0, (int)(xc - r) - Left), b = Math.Min(H.Length - 1, (int)(xc + r) - Left);
        for (int i = a; i <= b; i++)
        {
            float dx = (i + Left - xc) / r;
            float f = 1f - dx * dx;
            if (f > 0) H[i] = Math.Max(0f, H[i] - depth * f);
        }
    }

    public void Clear() => Array.Clear(H);

    public void ResizeWidth(int width)
    {
        var old = H;
        H = new float[Math.Max(1, width)];
        Array.Copy(old, H, Math.Min(old.Length, H.Length));
        for (int i = 0; i < H.Length; i++) H[i] = Math.Min(H[i], Cap(i));
        if (IsGround) { Visible.Clear(); Visible.Add((Left, Right)); }
    }

    private static readonly SolidBrush PileShade = new(Color.FromArgb(150, 214, 226, 243));

    public void Draw(Graphics g, Rectangle view, Brush fill, Pen edge)
    {
        if (Top < view.Top - 2 || Top - MaxH > view.Bottom) return;
        foreach (var (va, vb) in Visible)
        {
            int a = Math.Max(va, view.Left), b = Math.Min(vb, view.Right);
            if (b - a < 2) continue;
            int i = a - Left, end = b - Left;
            while (i < end)
            {
                while (i < end && H[i] <= 0.2f) i++;
                if (i >= end) break;
                int s = i;
                while (i < end && H[i] > 0.2f) i++;
                DrawRun(g, s, i, fill, edge);
            }
        }
    }

    private void DrawRun(Graphics g, int s, int e, Brush fill, Pen edge)
    {
        var pts = new List<PointF>((e - s) / 2 + 4) { new(Left + s, Top + 0.5f) };
        for (int j = s; j < e; j += 2) pts.Add(new PointF(Left + j, Top - H[j]));
        pts.Add(new PointF(Left + e - 1, Top - H[e - 1]));
        pts.Add(new PointF(Left + e, Top + 0.5f));
        var arr = pts.ToArray();
        g.FillPolygon(fill, arr, FillMode.Winding);

        // volumen: la parte de abajo del montón, un poco azulada (sombra)
        var shade = new PointF[arr.Length];
        for (int i = 0; i < arr.Length; i++)
            shade[i] = i == 0 || i == arr.Length - 1 ? arr[i] : new PointF(arr[i].X, Top - (Top - arr[i].Y) * 0.42f);
        g.FillPolygon(PileShade, shade, FillMode.Winding);
        if (arr.Length > 3) g.DrawLines(edge, arr[1..^1]);
    }
}
