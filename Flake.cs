namespace Nevada;

internal enum FlakeKind
{
    Dot,      // copito normal (la mayoría)
    Crystal,  // copo grande con forma de estrella de 6 puntas
    Clump,    // terrón de nieve que se cae de una ventana
    Powder,   // polvito que salta cuando un terrón choca
}

internal sealed class Flake
{
    public FlakeKind Kind;
    public float X, Y, Vx, Vy;
    public float R;            // radio en píxeles
    public float Scale;        // escala DPI del monitor donde nació
    public float Phase, SwayAmp, SwayFreq, WindFactor;
    public float Rot, RotSpeed;
    public float Alpha = 1f;
    public float Mass;         // nieve que aporta al caer (terrones)
    public float Life;         // vida restante (polvito)
}
