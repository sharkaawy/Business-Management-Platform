using System.Security.Cryptography;
using System.Text.Json;

namespace Bmp.Standalone;

/// <summary>
/// What a single machine needs before the host is built: a per-machine settings file, a data folder, and the secrets that
/// are generated once on this machine instead of being shipped (the token signing key, the passwords of the first accounts).
/// </summary>
internal static class StandaloneBootstrap
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>
    /// Adds <c>bmp.settings.json</c> (beside the program) and the generated secrets to the configuration; returns the data folder.
    /// Two modes decide what is on by default. <b>Local</b> (a machine in front of the client): plain HTTP, the API reference, the browser opens.
    /// <b>Hosted</b> (a web host such as Plesk on Windows, under IIS): the sign-in cookie is secure, no API reference, no browser, and the data folder
    /// is <c>App_Data</c>, which IIS never serves. The mode is read from <c>Standalone:Mode</c>; when it is not set, running under IIS means Hosted.
    /// A value in the settings file or in a variable always wins over these defaults.
    /// </summary>
    public static string AddLocalSettings(WebApplicationBuilder builder)
    {
        // The settings file edited by the person who installs: the database, the address, the switches. A variable still wins over the file.
        var home = HomeDirectory();
        Directory.CreateDirectory(home);
        builder.Configuration.AddJsonFile(Path.Combine(home, "bmp.settings.json"), optional: true, reloadOnChange: false);
        builder.Configuration.AddEnvironmentVariables();

        var hosted = IsHosted(builder.Configuration);
        var configured = builder.Configuration["Standalone:DataDirectory"];
        var dataDirectory = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? Path.Combine(home, hosted ? "App_Data" : "data") : configured);
        Directory.CreateDirectory(dataDirectory);

        var secrets = LoadOrCreateSecrets(Path.Combine(dataDirectory, "machine-secrets.json"));
        var defaults = new Dictionary<string, string?>
        {
            ["Standalone:Mode"] = hosted ? "Hosted" : "Local",
            ["Auth:SecureCookies"] = hosted ? "true" : "false",
            ["OpenApi:Enabled"] = hosted ? "false" : "true",
            ["Standalone:OpenBrowser"] = hosted ? "false" : "true",
            ["Standalone:Https"] = "false", // TLS is the web host's job when hosted; set true only for Kestrel with its own certificate
            ["Logging:File:Path"] = Path.Combine(dataDirectory, "logs"),
            ["Storage:AttachmentsRoot"] = Path.Combine(dataDirectory, "attachments"),
            ["Backup:Directory"] = Path.Combine(dataDirectory, "backups"),
        };
        foreach (var (key, value) in secrets)
        {
            defaults[key] = value;
        }

        // Only what nobody chose: a value already in the settings file or in a variable is kept.
        builder.Configuration.AddInMemoryCollection(defaults.Where(pair => string.IsNullOrWhiteSpace(builder.Configuration[pair.Key])));
        return dataDirectory;
    }

    /// <summary>
    /// Where the settings file and the data live. Beside the program when it is run by hand (a folder that is carried around);
    /// <c>%ProgramData%\BMP</c> when it is a Windows service (the installer's layout: the program folder can be replaced by an upgrade
    /// and removed by an uninstall without touching the settings or the data). <c>BMP_HOME</c> chooses another folder.
    /// </summary>
    private static string HomeDirectory()
    {
        var chosen = Environment.GetEnvironmentVariable("BMP_HOME");
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            return Path.GetFullPath(chosen);
        }

        return Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BMP")
            : AppContext.BaseDirectory;
    }

    /// <summary>Hosted when <c>Standalone:Mode</c> says so; when it says nothing, when IIS started the process (the ASP.NET Core Module sets <c>APP_POOL_ID</c>).</summary>
    private static bool IsHosted(IConfiguration configuration) => configuration["Standalone:Mode"] switch
    {
        { } mode when mode.Equals("Hosted", StringComparison.OrdinalIgnoreCase) => true,
        { } mode when mode.Equals("Local", StringComparison.OrdinalIgnoreCase) => false,
        _ => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APP_POOL_ID")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_IIS_PHYSICAL_PATH")),
    };

    private static Dictionary<string, string> LoadOrCreateSecrets(string file)
    {
        var secrets = File.Exists(file)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? []
            : [];
        var changed = false;
        foreach (var (key, create) in new (string, Func<string>)[]
        {
            ("Jwt:SigningKey", () => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48))),
            ("PlatformAdmin:Password", Password),
            ("Demo:Password", Password),
        })
        {
            if (!secrets.ContainsKey(key))
            {
                secrets[key] = create();
                changed = true;
            }
        }

        if (changed)
        {
            File.WriteAllText(file, JsonSerializer.Serialize(secrets, Indented));
        }

        return secrets;
    }

    /// <summary>Twelve characters with an upper-case letter, a lower-case letter and a digit, which is what the account rules ask for. No look-alikes (0/O, 1/l).</summary>
    internal static string Password()
    {
        const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string Lower = "abcdefghijkmnopqrstuvwxyz";
        const string Digits = "23456789";
        var all = Upper + Lower + Digits;
        var chars = new List<char> { Pick(Upper), Pick(Lower), Pick(Digits) };
        while (chars.Count < 12)
        {
            chars.Add(Pick(all));
        }

        for (var i = chars.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string([.. chars]);
    }

    private static char Pick(string set) => set[RandomNumberGenerator.GetInt32(set.Length)];
}
