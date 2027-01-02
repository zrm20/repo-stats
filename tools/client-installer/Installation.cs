using RepoStats.Mods;

namespace ClientInstaller;

internal sealed class Installation
{
    private readonly Bundle bundle;
    private readonly string game;
    private readonly string plugins;
    internal bool NeedsLoader => !Directory.Exists(Path.Combine(game, "BepInEx", "core"));

    internal Installation(Bundle bundle, string game)
    {
        this.bundle = bundle;
        this.game = Path.GetFullPath(game);
        foreach (var file in new[] { "REPO.exe", "REPO_Data/Managed/Assembly-CSharp.dll" })
            if (!File.Exists(Paths.Within(this.game, file)))
                throw new InvalidDataException("Select the Steam REPO folder containing REPO.exe and REPO_Data.");
        plugins = Paths.Within(this.game, "BepInEx/plugins");
    }

    private Manager ManagerFor(string target) => new(target, bundle.Root, Selection.Client);

    internal IReadOnlyList<Change> Plan(bool remove)
    {
        if (remove)
            return Directory.Exists(plugins) ? ManagerFor(plugins).Plan(true) : [];
        if (NeedsLoader)
            SetupFiles();
        else
            CheckLoader();
        if (!NeedsLoader && Directory.Exists(plugins))
            return ManagerFor(plugins).Plan(false);
        return Manager.PreviewSetup(plugins, bundle.Root, Path.Combine(bundle.LoaderFiles, "BepInEx"));
    }

    private void CheckLoader()
    {
        if (!File.Exists(Paths.Within(game, "winhttp.dll")) ||
            !File.Exists(Paths.Within(game, "doorstop_config.ini")))
            throw new InvalidDataException("Incomplete BepInEx installation. Check the Steam game folder.");
        if (!Manager.HasLoader(Path.Combine(game, "BepInEx"), bundle.Root, Path.GetFileName(bundle.Pack)))
            throw new InvalidDataException("BepInEx is incomplete or does not match the bundled version.");
    }

    private (string Source, string Target)[] SetupFiles()
    {
        var files = Directory.GetFiles(bundle.LoaderFiles, "*", SearchOption.AllDirectories)
            .Select(path => (Source: path, Target: Paths.Within(game,
                Path.GetRelativePath(bundle.LoaderFiles, path).Replace('\\', '/'))))
            .Append((Source: Path.Combine(bundle.Pack, "manifest.json"),
                Target: Paths.Within(game, "BepInEx/manifest.json"))).ToArray();
        foreach (var (_, target) in files)
            if (File.Exists(target) || Directory.Exists(target))
                throw new IOException($"BepInEx setup conflict: {target}");
        return files;
    }

    private void Setup(List<string> created)
    {
        foreach (var (source, target) in SetupFiles())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            created.Add(target);
            using var input = File.OpenRead(source);
            input.CopyTo(output);
        }
    }

    internal void Apply(bool remove, bool setup)
    {
        if (remove && !Directory.Exists(plugins))
            return;
        var created = new List<string>();
        try
        {
            if (!remove)
            {
                if (NeedsLoader)
                {
                    if (!setup)
                        throw new InvalidOperationException("BepInEx is required. Confirm setup or use --setup.");
                    Setup(created);
                }
                Directory.CreateDirectory(plugins);
                CheckLoader();
            }
            ManagerFor(plugins).Apply(remove);
        }
        catch
        {
            foreach (var file in created)
                File.Delete(file);
            throw;
        }
    }
}
