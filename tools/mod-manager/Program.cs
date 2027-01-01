using RepoStats.Mods;
using System.Text;

Console.OutputEncoding = new UTF8Encoding(false);
try
{
    if (args is ["list", var root, var action])
    {
        var catalog = new Catalog(root, false);
        foreach (var entry in catalog.Entries.Values)
        {
            if (entry.DependencyOnly || (action == "3" && entry.Kind != "source"))
                continue;
            var project = entry.Kind == "source" ? entry.Path : "-";
            Console.WriteLine($"{entry.Id}\t{project}\t{entry.Requirement}");
        }
        return 0;
    }
    if (args is [var operation, var mode, var plugins, var catalogRoot, .. var ids] &&
        operation is "plan" or "install" or "remove")
    {
        var selection = mode switch
        {
            "host" => Selection.Host,
            "everyone" => Selection.Everyone,
            "client" => Selection.Client,
            _ => throw new ArgumentException($"Unknown selection: {mode}")
        };
        var manager = new Manager(plugins, catalogRoot, selection);
        if (operation == "plan")
        {
            foreach (var change in manager.Plan(false, ids))
                Console.WriteLine($"{change.Path} {change.Before ?? "absent"} -> {change.After ?? "absent"}");
        }
        else
            manager.Apply(operation == "remove", ids);
        return 0;
    }
    throw new ArgumentException("Usage: install|remove|plan host|everyone|client PLUGINS CATALOG_ROOT [HOST_IDS...]");
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
