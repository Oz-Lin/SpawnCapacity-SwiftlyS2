using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpawnCapacity;

internal sealed record GlobalSettings
{
    public bool AutoCreateMapConfig { get; init; } = true;
    public NewMapDefaults MapDefaults { get; init; } = new();
}

internal sealed record NewMapDefaults : SpawnPolicy
{
    public bool Enabled { get; init; } = false;
    internal Settings ToSettings() => new()
    {
        Enabled = Enabled, TargetT = TargetT, TargetCT = TargetCT, Radius = Radius,
        Spacing = Spacing, MaxProbes = MaxProbes, AutoGenerate = AutoGenerate
    };
}

internal static class MapConfig
{
    private const int MaxBytes = 65536;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };

    internal static bool ValidMapName(string name) =>
        name.Length is >= 1 and <= 120 && name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-');

    internal static Settings? Load(string pluginPath, string map, out bool created)
    {
        created = false;
        if (!ValidMapName(map)) return null;

        var defaults = Read<GlobalSettings>(Path.Combine(pluginPath, "defaults.json")) ?? new();
        var template = defaults.MapDefaults?.ToSettings()
            ?? throw new InvalidDataException("defaults.json: MapDefaults must be an object.");
        template.Validate();

        var folder = Path.Combine(pluginPath, "maps");
        var file = Path.Combine(folder, map + ".json");
        var settings = Read<Settings>(file);
        if (settings is null)
        {
            if (!defaults.AutoCreateMapConfig) return null;
            Directory.CreateDirectory(folder);
            created = WriteNew(file, template);
            // If another creator won the race, use its validated config.
            settings = created ? template : Read<Settings>(file);
        }
        settings?.Validate();
        return settings;
    }

    private static T? Read<T>(string file) where T : class
    {
        FileStream stream;
        try { stream = File.OpenRead(file); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (stream)
        {
            // Read into a bounded buffer, even if the file changes after opening.
            if (stream.Length > MaxBytes)
                throw new InvalidDataException($"{Path.GetFileName(file)} exceeds 64 KiB.");
            var buffer = new byte[MaxBytes + 1];
            int count = stream.ReadAtLeast(buffer, buffer.Length, false);
            if (count > MaxBytes)
                throw new InvalidDataException($"{Path.GetFileName(file)} exceeds 64 KiB.");
            // Keep the original File.ReadAllText BOM detection for existing files.
            using var reader = new StreamReader(new MemoryStream(buffer, 0, count));
            return JsonSerializer.Deserialize<T>(reader.ReadToEnd(), Json)
                ?? throw new InvalidDataException($"{Path.GetFileName(file)} must contain a JSON object.");
        }
    }

    private static bool WriteNew(string file, Settings settings)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream) JsonSerializer.Serialize(stream, settings, Json);
            try { File.Move(temp, file, overwrite: false); }
            catch (IOException) when (File.Exists(file)) { return false; }
            return true;
        }
        finally { File.Delete(temp); }
    }
}
