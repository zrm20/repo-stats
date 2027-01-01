using System.Security.Cryptography;
using System.Text.Json;

namespace RepoStats.Mods;

public enum Selection { Host, Everyone, Client }

public sealed record Change(string Path, string? Before, string? After);

internal sealed record Installed(string Identity, bool Shared, Dictionary<string, string> Files, string[] Dependencies);
internal sealed record Group(bool Shared, Dictionary<string, Installed> Packages);

public sealed class Manager
{
    private readonly string plugins;
    private readonly string state;
    private readonly string catalogRoot;
    private readonly Selection selection;
    private readonly string? previewLoader;

    public Manager(string plugins, string catalogRoot, Selection selection)
        : this(plugins, catalogRoot, selection, null)
    {
    }

    private Manager(string plugins, string catalogRoot, Selection selection, string? previewLoader)
    {
        this.plugins = Path.GetFullPath(plugins);
        if (!Directory.Exists(this.plugins) && previewLoader == null)
            throw new DirectoryNotFoundException(this.plugins);
        this.previewLoader = previewLoader;
        state = Paths.Within(this.plugins, ".repo-stats");
        this.catalogRoot = catalogRoot;
        this.selection = selection;
    }

    // Preview a fresh client target against the bundled loader without creating game files.
    internal static IReadOnlyList<Change> PreviewSetup(string plugins, string catalogRoot, string loader)
        => new Manager(plugins, catalogRoot, Selection.Client, loader).Plan(false);

    internal static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public IReadOnlyList<Change> Plan(bool remove, params string[] ids)
    {
        if (Directory.Exists(Paths.Within(state, "pending")))
            throw new IOException("Interrupted installation. Retry install or removal to recover.");
        return Prepare(remove, ids).Changes;
    }

    public void Apply(bool remove, params string[] ids)
    {
        // An interrupted transaction must be rolled back before checking the old ledger.
        if (Directory.Exists(state))
        {
            using var recoveryLock = Lock();
            new Transaction(plugins, state).Recover();
        }
        // Validate the entire request before creating any destination files.
        var preview = Prepare(remove, ids);
        if (preview.Changes.Count == 0 && !preview.StateChanged)
            return;

        Directory.CreateDirectory(state);
        using var guard = Lock();
        var transaction = new Transaction(plugins, state);
        transaction.Recover();
        var plan = Prepare(remove, ids);
        if (!plan.Changes.SequenceEqual(preview.Changes) || !plan.Ledger.SequenceEqual(preview.Ledger))
            throw new IOException("Install plan changed. Retry the operation.");
        transaction.Commit(plan);
    }

    private FileStream Lock() => new(Paths.Within(state, "lock"), FileMode.OpenOrCreate,
        FileAccess.ReadWrite, FileShare.None);

    private InstallPlan Prepare(bool remove, string[] ids)
    {
        bool shared = selection != Selection.Host;
        if (shared ? ids.Length != 0 : ids.Length == 0)
            throw new ArgumentException("Select individual host IDs or the entire everyone set.");
        var ledger = Paths.Within(state, "installed.json");
        var groups = new Dictionary<string, Group>(Paths.Names);
        if (File.Exists(ledger))
        {
            foreach (var (id, group) in Paths.Read<Dictionary<string, Group>>(ledger))
                groups.Add(Paths.Id(id), group);
        }
        var before = Flatten(groups);
        var installed = groups.Values.SelectMany(group => group.Packages)
            .DistinctBy(pair => pair.Value.Identity).ToDictionary(pair => pair.Value.Identity);
        var sources = new Dictionary<string, string>(Paths.Names);
        var catalog = remove ? null : new Catalog(catalogRoot, selection == Selection.Client);
        if (shared)
        {
            foreach (var id in groups.Keys.Where(id => groups[id].Shared).ToArray())
                groups.Remove(id);
            ids = remove ? [] : catalog!.Entries.Values.Where(e => e.Shared && !e.DependencyOnly)
                .Select(e => e.Id).ToArray();
        }

        var missing = new HashSet<string>(Paths.Names);
        foreach (var id in ids)
        {
            if (groups.TryGetValue(id, out var current) && current.Shared != shared)
                throw new InvalidDataException($"Invalid selection: {id}");
            if (remove && current == null)
            {
                // Legacy installs have no ledger. Distinguish them from an absent mod.
                Paths.Id(id);
                foreach (var path in new[] { $"{id}.dll", $"{id}/{id}.dll" })
                {
                    var target = Paths.Within(plugins, path);
                    if (File.Exists(target) && !before.ContainsKey(path))
                        throw new IOException($"Unmanaged DLL: {target}. Move it outside the plugins directory to uninstall.");
                }
            }
            groups.Remove(id);
            if (remove)
                continue;
            if (!catalog!.Entries.TryGetValue(id, out var entry) || entry.Shared != shared || entry.DependencyOnly)
                throw new InvalidDataException($"Invalid selection: {id}");
            var packages = Resolve(catalog, entry, installed, sources, missing);
            groups.Add(entry.Id, new Group(shared, packages));
        }
        if (missing.Count != 0)
            throw new InvalidDataException($"Missing dependencies: {string.Join(", ", missing)}");
        var after = Flatten(groups);
        CheckConflicts(after.Keys);
        var changes = new List<Change>();
        foreach (var path in before.Keys.Union(after.Keys, Paths.Names))
        {
            var target = Paths.Within(plugins, path);
            before.TryGetValue(path, out var oldHash);
            after.TryGetValue(path, out var newHash);
            if (oldHash == newHash && !sources.ContainsKey(path))
                continue;
            if (Directory.Exists(target))
                throw new IOException($"Directory conflict: {target}");
            if (File.Exists(target))
            {
                if (oldHash == null)
                    throw new IOException($"Unmanaged DLL: {target}. Move it aside before installing.");
                if (Hash(target) != oldHash)
                    throw new IOException($"Modified managed file: {target}");
            }
            else if (oldHash != null)
                throw new IOException($"Missing managed file: {target}");
            if (oldHash != newHash)
                changes.Add(new Change(path, oldHash, newHash));
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(groups, new JsonSerializerOptions { WriteIndented = true });
        return new InstallPlan(changes, sources, bytes,
            File.Exists(ledger) ? !File.ReadAllBytes(ledger).SequenceEqual(bytes) : groups.Count > 0);
    }

    private void CheckConflicts(IEnumerable<string> selected)
    {
        var names = new Dictionary<string, string>(Paths.Names);
        foreach (var path in selected)
        {
            if (!names.TryAdd(Path.GetFileName(path), path))
                throw new InvalidDataException($"Duplicate DLL: {path}");
        }
        if (names.Count == 0 || !Directory.Exists(plugins))
            return;
        foreach (var file in Directory.EnumerateFiles(plugins, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        }))
        {
            if (names.TryGetValue(Path.GetFileName(file), out var path) &&
                !Paths.Names.Equals(Paths.Within(plugins, path), file))
                throw new IOException($"Conflicting DLL: {file}");
        }
    }

    private static Dictionary<string, string> Flatten(Dictionary<string, Group> groups)
    {
        var files = new Dictionary<string, string>(Paths.Names);
        var versions = new Dictionary<string, Installed>(Paths.Names);
        foreach (var (id, package) in groups.Values.SelectMany(group => group.Packages))
        {
            Paths.Id(id);
            if (versions.TryGetValue(id, out var previous) &&
                (previous.Identity != package.Identity || previous.Shared != package.Shared ||
                 previous.Files.Count != package.Files.Count ||
                 previous.Files.Any(file => package.Files.GetValueOrDefault(file.Key) != file.Value)))
                throw new InvalidDataException($"Conflicting versions or files for {id}");
            versions[id] = package;
            foreach (var (path, hash) in package.Files)
            {
                if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                    (path != id + ".dll" && !path.StartsWith(id + "/", StringComparison.Ordinal)) ||
                    (files.TryGetValue(path, out var existing) && existing != hash))
                    throw new InvalidDataException($"File conflict: {path}");
                files[path] = hash;
            }
        }
        return files;
    }

    private Dictionary<string, Installed> Resolve(Catalog catalog, Entry entry,
        Dictionary<string, KeyValuePair<string, Installed>> installed,
        Dictionary<string, string> sources, HashSet<string> missing)
    {
        var packages = new Dictionary<string, Installed>(Paths.Names);
        var visiting = new HashSet<string>(Paths.Names);
        void Resolve(string id, Installed package)
        {
            if (entry.Shared && !package.Shared)
                throw new InvalidDataException($"Host-only dependency: {id}");
            if (visiting.Contains(id))
                throw new InvalidDataException($"Dependency cycle: {id}");
            if (packages.TryGetValue(id, out var previous))
            {
                if (previous.Identity != package.Identity)
                    throw new InvalidDataException($"Dependency version conflict: {id}");
                return;
            }
            visiting.Add(id);
            packages.Add(id, package);
            foreach (var dependency in package.Dependencies)
            {
                var supplied = catalog.Entries.Values.SingleOrDefault(e => e.Path == "prebuilt/" + dependency);
                if (supplied != null)
                {
                    Resolve(supplied.Id, Load(catalog, supplied, sources));
                }
                else if (installed.TryGetValue(dependency, out var existing))
                {
                    foreach (var (path, hash) in existing.Value.Files)
                    {
                        var file = Paths.Within(plugins, path);
                        if (!File.Exists(file) || Hash(file) != hash)
                            throw new IOException($"Missing or modified dependency: {file}");
                    }
                    Resolve(existing.Key, existing.Value);
                }
                else if (!InstalledDependency(dependency))
                    missing.Add(dependency);
            }
            visiting.Remove(id);
        }
        Resolve(entry.Id, Load(catalog, entry, sources));
        return packages;
    }

    private static Installed Load(Catalog catalog, Entry entry, Dictionary<string, string> sources)
    {
        var payload = catalog.Load(entry);
        var hashes = new Dictionary<string, string>(Paths.Names);
        foreach (var (path, source) in payload.Files)
        {
            hashes.Add(path, Hash(source));
            sources[path] = source;
        }
        return new Installed(payload.Identity, entry.Shared, hashes, entry.Dependencies);
    }

    private bool InstalledDependency(string dependency)
    {
        const string loader = "BepInEx-BepInExPack";
        if (dependency == loader || dependency.StartsWith(loader + "-", StringComparison.Ordinal))
        {
            return HasLoader(previewLoader ?? Directory.GetParent(plugins)!.FullName, catalogRoot, dependency);
        }

        var parts = dependency.Split('-');
        if (parts.Length != 3 || !Version.TryParse(parts[2], out _))
            throw new InvalidDataException($"Invalid dependency: {dependency}");
        var directory = Paths.Within(plugins, dependency);
        var metadata = Paths.Within(directory, "manifest.json");
        return File.Exists(metadata) && Matches(metadata, parts[1], parts[2]) &&
            File.Exists(Paths.Within(directory, parts[1] + ".dll"));
    }

    internal static bool HasLoader(string parent, string catalogRoot, string dependency)
    {
        const string loader = "BepInEx-BepInExPack";
        if (!File.Exists(Paths.Within(parent, "core/BepInEx.dll")) ||
            !File.Exists(Paths.Within(parent, "core/0Harmony.dll")))
            return false;
        if (dependency == loader)
            return true;
        var version = dependency[(loader.Length + 1)..];
        if (!Version.TryParse(version, out _))
            throw new InvalidDataException($"Invalid loader version: {dependency}");
        var manifest = Paths.Within(parent, "manifest.json");
        if (File.Exists(manifest))
            return Matches(manifest, "BepInExPack", version);

        // An existing manual installation may have no manifest. Compare its core
        // to the supplied pack instead of inferring the pack version from a DLL.
        var pack = Paths.Within(Path.GetFullPath(catalogRoot), "prebuilt/" + dependency);
        var metadataPath = Paths.Within(pack, "manifest.json");
        if (!File.Exists(metadataPath) || !Matches(metadataPath, "BepInExPack", version))
            return false;
        foreach (var file in new[] { "BepInEx.dll", "0Harmony.dll" })
        {
            var reference = Paths.Within(pack, "BepInExPack/BepInEx/core/" + file);
            if (!File.Exists(reference) || Hash(reference) != Hash(Paths.Within(parent, "core/" + file)))
                return false;
        }
        return true;
    }

    private static bool Matches(string path, string name, string version)
    {
        var manifest = Paths.Read<Manifest>(path);
        return manifest.Name == name && manifest.version_number == version && manifest.Dependencies is { Length: 0 };
    }
}

internal sealed record InstallPlan(List<Change> Changes, Dictionary<string, string> Sources,
    byte[] Ledger, bool StateChanged);
