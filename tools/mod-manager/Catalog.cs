using System.Text.Json;
using System.Text.RegularExpressions;

namespace RepoStats.Mods;

internal static class Paths
{
    internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal static string Id(string value)
    {
        if (!Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9_.-]*\z"))
            throw new InvalidDataException($"Invalid mod ID: {value}");
        return value;
    }

    internal static string Within(string root, string relative)
    {
        var path = root;
        foreach (var part in relative.Split('/'))
        {
            if ((part != ".repo-stats" && !Regex.IsMatch(part, @"\A[A-Za-z0-9_ -][A-Za-z0-9_. -]*\z")) ||
                part.EndsWith('.') || part.EndsWith(' ') ||
                Regex.IsMatch(part, @"\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)", RegexOptions.IgnoreCase))
                throw new InvalidDataException($"Unsafe path: {relative}");
            if (File.Exists(path))
                throw new IOException($"Expected a directory: {path}");
            path = Path.Combine(path, part);
            if (File.Exists(path) || Directory.Exists(path))
            {
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException($"Linked path: {path}");
            }
            else if (new FileInfo(path).LinkTarget != null)
                throw new InvalidDataException($"Linked path: {path}");
        }
        return path;
    }

    internal static T Read<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidDataException($"Empty JSON: {path}");
}

internal sealed record Entry(string Id, string Kind, string Path, string Requirement,
    string[] Dependencies, bool DependencyOnly, Dictionary<string, string>? Hashes)
{
    internal bool Shared => Requirement == "everyone";
}

internal sealed record Manifest(string Name, string version_number, string[] Dependencies);

internal sealed record Payload(string Identity, Dictionary<string, string> Files);

internal sealed class Catalog
{
    internal readonly Dictionary<string, Entry> Entries = new(Paths.Names);
    private readonly string root;
    private readonly bool client;

    internal Catalog(string root, bool client)
    {
        this.root = Path.GetFullPath(root);
        this.client = client;
        foreach (var entry in Paths.Read<Entry[]>(Paths.Within(this.root, "catalog.json")))
        {
            if (!Entries.TryAdd(Paths.Id(entry.Id), entry) ||
                entry.Requirement is not ("host-only" or "everyone") ||
                entry.Dependencies == null ||
                (client && (!entry.Shared || entry.Hashes == null)))
                throw new InvalidDataException($"Invalid catalog entry: {entry.Id}");
            foreach (var dependency in entry.Dependencies)
                Paths.Id(dependency);

            var path = Paths.Within(this.root, entry.Path);
            var valid = entry.Kind switch
            {
                "source" => !client && entry.Path.StartsWith("source/", StringComparison.Ordinal) &&
                    Path.GetFileName(path) == entry.Id + ".csproj" && File.Exists(path),
                "dll" => client && entry.Path == $"payload/{entry.Id}.dll",
                "prebuilt" => entry.Path.StartsWith("prebuilt/", StringComparison.Ordinal) &&
                    entry.Path.Split('/').Length == 2 && Directory.Exists(path),
                _ => false
            };
            if (!valid)
                throw new InvalidDataException($"Invalid package path for {entry.Id}: {entry.Path}");
        }
    }

    internal Payload Load(Entry entry)
    {
        var files = new Dictionary<string, string>(Paths.Names);
        var identity = entry.Id;
        if (entry.Kind == "source")
        {
            var directory = entry.Path[..entry.Path.LastIndexOf('/')];
            files.Add(entry.Id + ".dll", Paths.Within(root,
                $"{directory}/bin/Release/netstandard2.1/{entry.Id}.dll"));
        }
        else if (entry.Kind == "dll")
        {
            files.Add(entry.Id + ".dll", Paths.Within(root, entry.Path));
        }
        else
        {
            var directory = Paths.Within(root, entry.Path);
            var manifest = Paths.Read<Manifest>(Paths.Within(directory, "manifest.json"));
            var name = Path.GetFileName(directory);
            var suffix = $"-{entry.Id}-{manifest.version_number}";
            if (manifest.Name != entry.Id || !Version.TryParse(manifest.version_number, out _) ||
                !name.EndsWith(suffix, StringComparison.Ordinal) ||
                !entry.Dependencies.SequenceEqual(manifest.Dependencies))
                throw new InvalidDataException($"Manifest mismatch: {name}");
            Paths.Id(name[..^suffix.Length]);
            identity = name;
            Collect(directory, entry.Id, "", files);
            if (!files.ContainsKey($"{entry.Id}/{entry.Id}.dll"))
                throw new InvalidDataException($"Missing {entry.Id}.dll in {name}");
        }

        foreach (var (destination, source) in files)
        {
            if (!File.Exists(source))
                throw new FileNotFoundException($"Missing build or package file: {source}");
            if (client && (!entry.Hashes!.TryGetValue(destination, out var expected) ||
                !Paths.Names.Equals(expected, Manager.Hash(source))))
                throw new InvalidDataException($"Bundle hash mismatch: {destination}");
        }
        if (client && entry.Hashes!.Count != files.Count)
            throw new InvalidDataException($"Incomplete bundle: {entry.Id}");
        return new Payload(identity, files);
    }

    private static void Collect(string directory, string id, string prefix, Dictionary<string, string> files)
    {
        foreach (var item in Directory.EnumerateFileSystemEntries(directory))
        {
            var name = Path.GetFileName(item);
            var path = Paths.Within(directory, name);
            if (name == ".repo-stats")
                throw new InvalidDataException($"Reserved package path: {path}");
            if (Directory.Exists(path))
            {
                Collect(path, id, prefix + name + "/", files);
                continue;
            }
            if (prefix == "" && name is "manifest.json" or "README.md" or "CHANGELOG.md" or "icon.png")
                continue;
            if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Unsupported package file: {path}");
            files.Add(id + "/" + prefix + name, path);
        }
    }
}
