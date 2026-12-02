using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace Nevada;

internal sealed class UpdateInfo
{
    public Version Version;
    public string Tag;
    public string InstallerUrl;   // asset "Nevada-Setup-x.y.z.exe" del release
    public string PageUrl;        // página del release (por si no hay instalador)
}

/// <summary>
/// Busca versiones nuevas en los Releases de GitHub.
/// Cada release debe tener un tag tipo "v0.3.0" y adjunto el instalador (lo hace el workflow).
/// </summary>
internal static class Updater
{
    /// <summary>Repositorio público donde publicas los releases (usuario/repositorio).</summary>
    public const string Repo = "tampiko/nevada";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Nevada", Current.ToString()));
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return c;
    }

    public static Version Current => Normalize(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0));

    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    /// <summary>Regresa la versión nueva, o null si ya estás al día (o no hubo conexión).</summary>
    public static async Task<UpdateInfo> CheckAsync()
    {
        using var resp = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest");
        if (!resp.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return null;
        latest = Normalize(latest);
        if (latest <= Current) return null;

        string installer = null;
        if (root.TryGetProperty("assets", out var assets))
        {
            foreach (var a in assets.EnumerateArray())
            {
                string name = a.GetProperty("name").GetString() ?? "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                {
                    installer = a.GetProperty("browser_download_url").GetString();
                    break;
                }
            }
        }

        return new UpdateInfo
        {
            Version = latest,
            Tag = tag,
            InstallerUrl = installer,
            PageUrl = root.TryGetProperty("html_url", out var page) ? page.GetString() : $"https://github.com/{Repo}/releases",
        };
    }

    public static async Task<string> DownloadAsync(UpdateInfo info)
    {
        string path = Path.Combine(Path.GetTempPath(), $"Nevada-Setup-{info.Version.ToString(3)}.exe");
        using var resp = await Http.GetAsync(info.InstallerUrl, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        await using (var file = File.Create(path))
            await resp.Content.CopyToAsync(file);
        return path;
    }
}
