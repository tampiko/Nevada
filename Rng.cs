namespace Nevada;

/// <summary>Azar con distintas "formas" para que nada se vea mecánico.</summary>
internal static class Rng
{
    private static readonly Random R = new();

    public static float F() => (float)R.NextDouble();
    public static int Int(int max) => R.Next(max);
    public static float Range(float a, float b) => a + (b - a) * F();
    public static bool Chance(float p) => F() < p;

    /// <summary>Distribución exponencial: muchos valores cortos y, de vez en cuando, uno largo.</summary>
    public static float Exp(float mean) => -mean * MathF.Log(1f - F() * 0.9999f);

    public static T Pick<T>(params T[] items) => items[R.Next(items.Length)];
}
