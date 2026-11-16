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

    /// <summary>Adds <c>bmp.settings.json</c> (beside the program) and the generated secrets to the configuration; returns the data folder.</summary>
    public static string AddLocalSettings(WebApplicationBuilder builder)
    {
        // The settings file edited by the person who installs: the database, the address, the switches. A variable still wins over the file.
        builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "bmp.settings.json"), optional: true, reloadOnChange: false);
        builder.Configuration.AddEnvironmentVariables();

        var configured = builder.Configuration["Standalone:DataDirectory"];
        var dataDirectory = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? Path.Combine(AppContext.BaseDirectory, "data") : configured);
        Directory.CreateDirectory(dataDirectory);

        var secrets = LoadOrCreateSecrets(Path.Combine(dataDirectory, "machine-secrets.json"));
        var defaults = new Dictionary<string, string?>
        {
            ["Logging:File:Path"] = Path.Combine(dataDirectory, "logs"),
            ["Storage:AttachmentsRoot"] = Path.Combine(dataDirectory, "attachments"),
        };
        foreach (var (key, value) in secrets)
        {
            defaults[key] = value;
        }

        // Only what nobody chose: a value already in the settings file or in a variable is kept.
        builder.Configuration.AddInMemoryCollection(defaults.Where(pair => string.IsNullOrWhiteSpace(builder.Configuration[pair.Key])));
        return dataDirectory;
    }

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
