namespace Nevada;

internal enum FlakeKind
{
    Dot,      // copito normal (la mayoría)
    Crystal,  // copo grande con forma de estrella de 6 puntas
    Clump,    // terrón de nieve que se cae de una ventana
    Powder,   // polvito que salta cuando un terrón choca
    Ember,    // chispa de una ventana que se quema
    Smoke,    // humo
    Ash,      // ceniza que cae y se queda un rato en el suelo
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
    public float Life;         // vida restante (polvito, chispas, humo, ceniza)
    public float MaxLife;
    public int Rgb;            // color de la chispa
    public bool Resting;       // ceniza ya en el suelo
    public Ledge IgnoreLedge;  // nieve que tiró el gato: no vuelve a caer en la misma ventana
}
