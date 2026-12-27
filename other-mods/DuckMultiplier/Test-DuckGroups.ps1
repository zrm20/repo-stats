$ErrorActionPreference = 'Stop'

$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'DuckGroups.cs') -Raw
Add-Type -TypeDefinition ($source + @'

public static class DuckGroupChecks
{
    private static readonly DuckGroups<object> groups = new DuckGroups<object>();
    private static readonly HashSet<object> destroyed = new HashSet<object>();

    private static DuckGroups<object>.Group Reserve(object source, int limit, bool expected)
    {
        DuckGroups<object>.Group group;
        if (groups.TryReserve(source, limit, destroyed.Contains, out group) != expected)
            throw new Exception("Unexpected reservation result at limit " + limit);
        return group;
    }

    public static void Run()
    {
        var original = new object();
        Reserve(original, 1, false);
        var first = Reserve(original, 3, true);
        var second = Reserve(original, 3, true);
        Reserve(original, 3, false);
        groups.Cancel(second);

        var copy = new object();
        groups.Register(copy, first);
        var child = new object();
        groups.Register(child, Reserve(copy, 3, true));
        Reserve(original, 3, false);
        Reserve(child, 3, false);

        var other = new object();
        groups.Register(new object(), Reserve(other, 3, true));
        destroyed.Add(original);
        groups.Register(new object(), Reserve(child, 3, true));
        Reserve(copy, 3, false);
        destroyed.Add(child);
        groups.Register(new object(), Reserve(copy, 3, true));
        Reserve(copy, 3, false);

        groups.Reset();
        Reserve(copy, 2, true);
        Reserve(copy, 2, false);
        groups.Reset();

        if (DuckGroups<object>.DefaultLimit != 12)
            throw new Exception("Expected default limit of 12.");
        for (int i = 1; i < 12; i++)
            groups.Register(new object(), Reserve(copy, 12, true));
        Reserve(copy, 12, false);
    }
}
'@)
[DuckGroupChecks]::Run()
Write-Output 'Passed limits 1, 2, 3 and 12, pending reservations, cancellation, child bounces, independent groups, destruction and reset.'
