using System.Text.Json;

namespace RepoStats.Mods;

internal sealed class Transaction(string plugins, string state)
{
    private readonly string staging = Paths.Within(state, "staging");
    private readonly string pending = Paths.Within(state, "pending");
    private readonly string finished = Paths.Within(state, "finished");
    private readonly string ledger = Paths.Within(state, "installed.json");
    private const string LedgerPath = ".repo-stats/installed.json";

    // Only a pending journal can have touched the destination. A rename marks the commit.
    internal void Recover()
    {
        Clean(staging);
        Clean(finished);
        if (!Directory.Exists(pending))
            return;

        var changes = Paths.Read<Change[]>(Paths.Within(pending, "changes.json"));
        for (var index = changes.Length - 1; index >= 0; index--)
        {
            var change = changes[index];
            if (change.Path != LedgerPath && !change.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Invalid recovery path: {change.Path}");
            var target = Paths.Within(plugins, change.Path);
            var backup = Paths.Within(pending, $"old-{index}");
            var staged = Paths.Within(pending, $"new-{index}");
            if (File.Exists(backup) && Manager.Hash(backup) != change.Before)
                throw new IOException($"Changed backup: {backup}");
            if (File.Exists(backup) || change.Before == null && !File.Exists(staged))
            {
                if (File.Exists(target))
                {
                    if (Manager.Hash(target) != change.After)
                        throw new IOException($"Recovery conflict: {target}");
                    File.Delete(target);
                }
                if (File.Exists(backup))
                    File.Move(backup, target);
            }
        }
        Directory.Move(pending, finished);
        Clean(finished);
    }

    internal void Commit(InstallPlan plan)
    {
        var changes = new List<Change>(plan.Changes);
        if (plan.StateChanged)
            changes.Add(new Change(LedgerPath,
                File.Exists(ledger) ? Manager.Hash(ledger) : null,
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(plan.Ledger))));

        Directory.CreateDirectory(staging);
        try
        {
            for (var index = 0; index < changes.Count; index++)
            {
                var change = changes[index];
                if (change.After == null)
                    continue;
                var copy = Path.Combine(staging, $"new-{index}");
                if (change.Path == LedgerPath)
                    File.WriteAllBytes(copy, plan.Ledger);
                else
                    File.Copy(plan.Sources[change.Path], copy);
                if (Manager.Hash(copy) != change.After)
                    throw new IOException($"Staged hash mismatch: {change.Path}");
            }
            File.WriteAllBytes(Path.Combine(staging, "changes.json"), JsonSerializer.SerializeToUtf8Bytes(changes));
            Directory.Move(staging, pending);
            for (var index = 0; index < changes.Count; index++)
            {
                var change = changes[index];
                var target = Paths.Within(plugins, change.Path);
                if (change.Before != null)
                {
                    if (Manager.Hash(target) != change.Before)
                        throw new IOException($"Changed during installation: {target}");
                    File.Move(target, Path.Combine(pending, $"old-{index}"));
                }
                if (change.After != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Move(Path.Combine(pending, $"new-{index}"), target);
                }
            }
            Directory.Move(pending, finished);
        }
        catch
        {
            Recover();
            throw;
        }
        Clean(finished);
    }

    private static void Clean(string directory)
    {
        if (!Directory.Exists(directory))
            return;
        foreach (var file in Directory.EnumerateFileSystemEntries(directory))
        {
            var name = Path.GetFileName(file);
            if (name != "changes.json" && !System.Text.RegularExpressions.Regex.IsMatch(name, @"\A(new|old)-[0-9]+\z"))
                throw new IOException($"Unexpected transaction file: {file}");
            File.Delete(Paths.Within(directory, name));
        }
        Directory.Delete(directory);
    }
}
