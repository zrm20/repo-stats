using LovePotion;

static void Expect(string? expected, string? actual)
{
    if (actual != expected)
        throw new Exception($"Expected '{expected ?? "game"}', got '{actual ?? "game"}'.");
}

static Func<int, int> Draws(params (int Bound, int Result)[] draws)
{
    int index = 0;
    return bound =>
    {
        if (index >= draws.Length || draws[index].Bound != bound)
            throw new Exception($"Unexpected draw with bound {bound}.");
        return draws[index++].Result;
    };
}

var config = Directory.CreateTempSubdirectory();
try
{
    var directory = config.CreateSubdirectory("LovePotion");
    var path = Path.Combine(directory.FullName, "phrases.json");
    PhraseEngine Load(PhraseSource source, Func<int, int> next) => new(config.FullName, source, next);

    var game = new PhraseEngine(config.FullName, PhraseSource.GameOnly, Draws(),
        _ => throw new Exception("GameOnly read the file."));
    Expect(null, game.Select("Sam", "Alex"));
    Expect(null, game.LoadDiagnostic);

    void CheckEmpty()
    {
        var user = Load(PhraseSource.UserOnly, Draws());
        if (user.LoadDiagnostic == null)
            throw new Exception("Missing load diagnostic.");
        Expect("", user.Select("Sam", "Alex"));
        Expect("", user.Select(null, null));
        Expect(null, Load(PhraseSource.Both, Draws()).Select("Sam", "Alex"));
    }

    CheckEmpty();
    Directory.CreateDirectory(path);
    CheckEmpty();
    Directory.Delete(path);
    File.WriteAllBytes(path, [0x5b, 0x22, 0xff, 0x22, 0x5d]);
    CheckEmpty();
    foreach (var invalid in new[]
    {
        "", "[]", "{}", "[1, null]", "[\"partial\"", "[\"valid\"] []", "[\"{unknown}\"]",
        "['single quotes']", "[\"trailing comma\", ]", "[\"missing\",, 1]", "[/*comment*/ \"line\"]"
    })
    {
        File.WriteAllText(path, invalid);
        CheckEmpty();
    }

    File.WriteAllText(path, """
        [null, false, 42, {"text":"skip"}, ["skip"], " ", "  /command", "<b>no</b>",
         "line\nbreak", "{unknown}", "{playerName", "bad}", "Hi 🌷",
         "{holderName} loves {playerName}", "{{{playerName}}}"]
        """);
    var userOnly = Load(PhraseSource.UserOnly, Draws((3, 0), (3, 1), (3, 2), (1, 0), (2, 1)));
    Expect(null, userOnly.LoadDiagnostic);
    Expect("Hi 🌷", userOnly.Select("Sam", "Alex"));
    Expect("Alex loves this potion", userOnly.Select("this potion", "Alex"));
    Expect("{{holderName}}", userOnly.Select("{holderName}", "Alex"));
    Expect("Hi 🌷", userOnly.Select(null, null));
    Expect("{Sam}", userOnly.Select("Sam", " "));

    int reads = 0;
    var both = new PhraseEngine(config.FullName, next: Draws((2, 0), (2, 1), (3, 1)), readFile: file =>
    {
        Expect(path, file);
        reads++;
        return File.ReadAllText(file);
    });
    File.WriteAllText(path, """["{playerName}"]""");
    Expect(null, both.Select("Sam", "Alex"));
    Expect("Alex loves Sam", both.Select("Sam", "Alex"));
    if (reads != 1)
        throw new Exception("Expected one startup read.");

    var names = Load(PhraseSource.UserOnly, Draws((1, 0)));
    Expect(null, names.LoadDiagnostic);
    Expect(new string('a', 120), names.Select(new string('a', 120), null));
    foreach (var invalid in new[] { null, " ", " /command", "<size=5>", "a\tb", new string('a', 121) })
        Expect("", names.Select(invalid, null));
    Expect(null, Load(PhraseSource.Both, Draws()).Select(null, "Alex"));
    Console.WriteLine("Passed file, snapshot, template, length, eligibility and source selection checks.");
}
finally
{
    config.Delete(recursive: true);
}
