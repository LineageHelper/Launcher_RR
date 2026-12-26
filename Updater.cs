using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace Launcher;

public record AppInfo(string Id, string Name, string Description, string Repo, string Asset, string Exe, string[]? Keep,
    string? DescriptionUk = null, string? DescriptionEn = null);
public record Release(string Tag, string Url);

static class Updater
{
    public static readonly string Root = AppContext.BaseDirectory;
    public static readonly string Repo = Assembly.GetExecutingAssembly()
        .GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "Repo").Value ?? "";

    static readonly HttpClient Http = Create();
    static HttpClient Create()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("MyLauncher");
        return h;
    }

    public static async Task<List<AppInfo>> Catalog()
    {
        var cache = Path.Combine(Root, "catalog.json");
        try
        {
            var text = await Http.GetStringAsync($"https://raw.githubusercontent.com/{Repo}/HEAD/catalog.json");
            Parse(text); // не сохраняем битый файл
            File.WriteAllText(cache, text);
        }
        catch when (File.Exists(cache)) { }
        return Parse(File.ReadAllText(cache));
    }

    static List<AppInfo> Parse(string json) => JsonSerializer.Deserialize<List<AppInfo>>(json,
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    public static async Task<Release> Latest(string repo, string asset)
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest"));
        var tag = doc.RootElement.GetProperty("tag_name").GetString()!;
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            if (string.Equals(a.GetProperty("name").GetString(), asset, StringComparison.OrdinalIgnoreCase))
                return new Release(tag, a.GetProperty("browser_download_url").GetString()!);
        throw new Exception($"{L.T("noAsset")}: {asset} ({tag})");
    }

    static async Task Download(string url, string file, IProgress<int> progress)
    {
        using var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        r.EnsureSuccessStatusCode();
        long total = r.Content.Headers.ContentLength ?? 0, done = 0;
        await using var src = await r.Content.ReadAsStreamAsync();
        await using var dst = File.Create(file);
        var buf = new byte[81920];
        int n;
        while ((n = await src.ReadAsync(buf)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n));
            done += n;
            if (total > 0) progress.Report((int)(done * 100 / total));
        }
        if (total > 0 && done != total) throw new Exception(L.T("partial"));
    }

    public static string Dir(AppInfo a) => Path.Combine(Root, "apps", a.Id);

    public static string? Installed(AppInfo a)
    {
        var f = Path.Combine(Dir(a), ".version");
        return File.Exists(f) && File.Exists(Path.Combine(Dir(a), a.Exe)) ? File.ReadAllText(f) : null;
    }

    public static async Task Install(AppInfo a, Release rel, IProgress<int> progress)
    {
        var zip = Path.GetTempFileName();
        var tmp = Path.Combine(Path.GetTempPath(), "launcher_" + Guid.NewGuid().ToString("N"));
        try
        {
            await Download(rel.Url, zip, progress);
            await Task.Run(() =>
            {
                ZipFile.ExtractToDirectory(zip, tmp);
                foreach (var src in Directory.GetFiles(tmp, "*", SearchOption.AllDirectories))
                {
                    var name = Path.GetRelativePath(tmp, src);
                    var dst = Path.Combine(Dir(a), name);
                    // настройки пользователя не затираем
                    if (File.Exists(dst) && a.Keep?.Contains(name, StringComparer.OrdinalIgnoreCase) == true) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(src, dst, true);
                }
                File.WriteAllText(Path.Combine(Dir(a), ".version"), rel.Tag);
            });
        }
        finally
        {
            try { File.Delete(zip); Directory.Delete(tmp, true); } catch { }
        }
    }

    public static async Task<Release?> SelfUpdate()
    {
        var rel = await Latest(Repo, "Launcher.exe");
        var cur = Assembly.GetExecutingAssembly().GetName().Version!;
        return Version.TryParse(rel.Tag.TrimStart('v'), out var v) &&
               v > new Version(cur.Major, cur.Minor, cur.Build) ? rel : null;
    }

    public static async Task ApplySelf(Release rel, IProgress<int> progress)
    {
        var exe = Environment.ProcessPath!;
        await Download(rel.Url, exe + ".new", progress);
        File.Move(exe, exe + ".old", true); // запущенный exe можно переименовать
        try { File.Move(exe + ".new", exe); }
        catch { File.Move(exe + ".old", exe); throw; }
    }
}
