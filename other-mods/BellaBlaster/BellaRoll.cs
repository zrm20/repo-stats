internal static class BellaRoll
{
    internal const int DefaultChance = 10;

    internal static bool Hits(System.Random random, int chance)
    {
        return random.Next(100) < chance;
    }
}
