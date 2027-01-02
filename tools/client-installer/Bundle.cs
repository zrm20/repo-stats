using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using RepoStats.Mods;

namespace ClientInstaller;

internal sealed class Bundle : IDisposable
{
    private const string Loader = "BepInEx-BepInExPack";
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("repo-client-");
    internal string Root => temp.FullName;
    internal string Version => File.ReadAllText(Path.Combine(Root, "version.txt"));
    internal string Pack => Directory.GetDirectories(Path.Combine(Root, "prebuilt"), Loader + "-*").Single();
    internal string LoaderFiles => Path.Combine(Pack, "BepInExPack");
    internal Catalog Catalog => new(Root, true);

    public void Dispose() => temp.Delete(true);

    internal void Extract()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("client.zip")
            ?? throw new InvalidDataException("Missing client bundle.");
        using var archive = new ZipArchive(stream);
        archive.ExtractToDirectory(Root);
    }

    internal void Build(string mods, string version, string loaderVersion, string output)
    {
        var catalog = new Catalog(mods, false);
        var roots = catalog.Entries.Values.Where(e => e.Shared && !e.DependencyOnly).ToArray();
        if (roots.Length == 0)
            throw new InvalidDataException("No everyone client packages in the catalog.");

        var entries = new Dictionary<string, Entry>(Paths.Names);
        var loaderId = Loader + "-" + loaderVersion;
        void Include(Entry entry)
        {
            if (!entry.Shared)
                throw new InvalidDataException($"Host-only dependency: {entry.Id}");
            if (entries.ContainsKey(entry.Id))
                return;

            var payload = catalog.Load(entry);
            var source = entry.Kind == "source";
            var path = source ? $"payload/{entry.Id}.dll" : entry.Path;
            var hashes = new Dictionary<string, string>();
            foreach (var (destination, file) in payload.Files)
            {
                var relative = source ? path : path + destination[entry.Id.Length..];
                hashes.Add(destination, Copy(file, relative));
            }
            if (!source)
                Copy(Paths.Within(mods, path + "/manifest.json"), path + "/manifest.json");

            var dependencies = source
                ? entry.Dependencies.Select(d => d == Loader ? loaderId : d).ToArray()
                : entry.Dependencies;
            if (dependencies.Any(d => d == Loader || d.StartsWith(Loader + "-") && d != loaderId))
                throw new InvalidDataException($"Expected loader pin {loaderId} for {entry.Id}.");
            entries.Add(entry.Id, entry with
            {
                Kind = source ? "dll" : entry.Kind, Path = path, Hashes = hashes, Dependencies = dependencies
            });

            foreach (var dependency in dependencies)
            {
                if (dependency == loaderId)
                    continue;
                var supplied = catalog.Entries.Values.SingleOrDefault(e => e.Path == "prebuilt/" + dependency)
                    ?? throw new InvalidDataException($"Missing pinned dependency: {dependency}");
                Include(supplied);
            }
        }

        foreach (var entry in roots)
            Include(entry);
        var pack = "prebuilt/" + loaderId;
        var manifest = Paths.Within(mods, pack + "/manifest.json");
        var metadata = Paths.Read<Manifest>(manifest);
        if (metadata.Name != "BepInExPack" || metadata.version_number != loaderVersion ||
            metadata.Dependencies is not { Length: 0 })
            throw new InvalidDataException($"Invalid loader manifest: {loaderId}");
        Copy(manifest, pack + "/manifest.json");
        var files = Paths.Within(mods, pack + "/BepInExPack");
        var hashes = new Dictionary<string, string>();
        foreach (var name in new[] { "winhttp.dll", "doorstop_config.ini" })
            hashes.Add(name, Copy(Paths.Within(files, name), pack + "/BepInExPack/" + name));
        var core = Paths.Within(files, "BepInEx/core");
        foreach (var file in Directory.GetFiles(core, "*.dll"))
        {
            var name = Path.GetFileName(file);
            var relative = "BepInEx/core/" + name;
            hashes.Add(relative, Copy(Paths.Within(core, name), pack + "/BepInExPack/" + relative));
        }
        File.WriteAllBytes(Path.Combine(Root, "loader.json"), JsonSerializer.SerializeToUtf8Bytes(hashes));
        File.WriteAllText(Path.Combine(Root, "version.txt"), version);
        File.WriteAllBytes(Path.Combine(Root, "catalog.json"), JsonSerializer.SerializeToUtf8Bytes(
            entries.Values, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        Verify();
        ZipFile.CreateFromDirectory(Root, output);
    }

    private string Copy(string file, string relative)
    {
        var destination = Paths.Within(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(file, destination);
        return Manager.Hash(destination);
    }

    internal void Verify()
    {
        foreach (var (path, hash) in Paths.Read<Dictionary<string, string>>(Path.Combine(Root, "loader.json")))
            if (Manager.Hash(Paths.Within(LoaderFiles, path)) != hash)
                throw new InvalidDataException($"Loader hash mismatch: {path}");
        foreach (var path in new[] { "winhttp.dll", "doorstop_config.ini", "BepInEx/core/BepInEx.dll", "BepInEx/core/0Harmony.dll" })
            if (!File.Exists(Paths.Within(LoaderFiles, path)))
                throw new FileNotFoundException($"Missing BepInEx file: {path}");
        using var test = new Bundle();
        var game = test.Root;
        File.Create(Path.Combine(game, "REPO.exe")).Dispose();
        Directory.CreateDirectory(Path.Combine(game, "REPO_Data", "Managed"));
        File.Create(Path.Combine(game, "REPO_Data", "Managed", "Assembly-CSharp.dll")).Dispose();
        var install = new Installation(this, game);
        var changes = install.Plan(false);
        if (changes.Count == 0)
            throw new InvalidDataException("Empty client payload.");
        InstallerForm.Verify(this, game);
        var plugins = Path.Combine(game, "BepInEx", "plugins");
        foreach (var change in changes)
            if (Manager.Hash(Paths.Within(plugins, change.Path)) != change.After)
                throw new InvalidDataException($"Installed hash mismatch: {change.Path}");
        install.Apply(true, false);
        if (changes.Any(change => File.Exists(Paths.Within(plugins, change.Path))))
            throw new InvalidDataException("Client removal left managed files behind.");
    }
}
