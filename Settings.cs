using System.Text.Json;

namespace Nevada;

/// <summary>Preferencias del usuario, guardadas en %APPDATA%\Nevada\config.json.</summary>
internal sealed class Settings
{
    /// <summary>Cantidad de nieve: 1.0 = normal, 0.1 = casi nada, 3.0 = ventisca.</summary>
    public float Density { get; set; } = 1f;

    /// <summary>Si la nevada sube y baja sola (ratos tranquilos y ratos de más nieve).</summary>
    public bool NaturalVariation { get; set; } = true;

    public bool Snowing { get; set; } = true;

    /// <summary>Que pase la barredora cuando haya mucha nieve en el suelo.</summary>
    public bool PlowEnabled { get; set; } = true;

    /// <summary>Gato negro que tira la nieve acumulada en las ventanas.</summary>
    public bool CatEnabled { get; set; } = true;

    /// <summary>Changos que cruzan colgados del borde de arriba (con suéter y gorrito en Navidad).</summary>
    public bool MonkeysEnabled { get; set; } = true;

    /// <summary>Ovni que cruza la pantalla en las horas dobles (11:11, 12:12…).</summary>
    public bool UfoEnabled { get; set; } = true;

    /// <summary>Poder agarrar los muñecos con el mouse y llevarlos a otro lado (u otro monitor).</summary>
    public bool DragEnabled { get; set; } = true;

    /// <summary>Quemar las ventanas al cerrarlas.</summary>
    public bool BurnEnabled { get; set; } = true;
    public BurnStyle BurnStyle { get; set; } = BurnStyle.Fuego;
    public float BurnDuration { get; set; } = 1.2f;
    public const float MinBurn = 0.4f, MaxBurn = 4f;

    /// <summary>Buscar versiones nuevas al iniciar y cada 12 horas.</summary>
    public bool CheckUpdates { get; set; } = true;

    public DateTime LastUpdateCheck { get; set; }

    public const float MinDensity = 0.1f, MaxDensity = 3f;

    private static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nevada", "config.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
                s.Density = Math.Clamp(s.Density, MinDensity, MaxDensity);
                s.BurnDuration = Math.Clamp(s.BurnDuration, MinBurn, MaxBurn);
                return s;
            }
        }
        catch { /* archivo dañado: usamos los valores de fábrica */ }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* no es grave si no se pudo guardar */ }
    }
}
