$ErrorActionPreference = 'Stop'

# Compile the same decision source as the plugin, with a deterministic random stream.
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'BellaRoll.cs') -Raw
Add-Type -TypeDefinition ($source + @'

public sealed class RollCheck : System.Random
{
    private int next;

    public override int Next(int maxValue)
    {
        if (maxValue != 100)
            throw new System.Exception("Expected rolls in [0, 100).");
        return next++;
    }

    public static void Run()
    {
        if (BellaRoll.DefaultChance != 10)
            throw new System.Exception("Expected a 10% default.");
        for (int chance = 0; chance <= 100; chance++)
        {
            var stream = new RollCheck();
            int hits = 0;
            for (int roll = 0; roll < 100; roll++)
            {
                if (BellaRoll.Hits(stream, chance))
                    hits++;
                if (stream.next != roll + 1)
                    throw new System.Exception("Expected exactly one draw per decision.");
            }
            if (hits != chance)
                throw new System.Exception("Unexpected hit count " + hits + " at " + chance + "%.");
        }
    }
}
'@)
[RollCheck]::Run()
Write-Output 'Passed all 101 percentages over rolls 0-99 with one draw each. Default 10%, hits at 0/10/100% = 0/10/100.'
