using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Xml.Serialization;
using AutoReroll;
using HarmonyLib;
using Tomlet;
using Torpedia;
using Torpedia.ModSystem;

namespace AutoReroll.Check;

/// <summary>
/// Loads the built mod the way TorpediaML does, in a plain .NET process that has the game's assemblies but no game,
/// and checks it: its hooks, that its roll estimate tracks the game's own generator on the game's own numbers, and
/// that the game and TorpediaML accept its mod.toml and release zip as they read them. build.cmd -Check builds and
/// runs it.
/// </summary>
internal static class Check
{
    private const string ModId = "autoroll";

    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private const BindingFlags Internal = BindingFlags.Static | BindingFlags.NonPublic;

    // What the mod and the loader asked the loader's log for. It is kept here instead of written to the game's folder.
    private static readonly List<string> Log = new();

    // The game's trait roll, for the Monte Carlo: twelve rolled traits in Traits.xml's order, with its conflicts.
    private static readonly (int A, int B)[] VanillaConflicts =
    {
        (0, 4), (1, 3), (2, 6), (7, 9), (8, 9), (10, 11),
    };

    private static readonly string[] TraitNames =
    {
        "Empathetic", "Greedy", "Iron Gut", "Moderate Eater", "Psychopath", "Quick Sleeper",
        "Sensitive Stomach", "Gourmand", "Fussy Eater", "Not Fussy", "Cheerful", "Gloomy",
    };

    private static readonly string[] SkillNames =
    {
        "Crafting", "Cooking", "Mining", "Gathering", "Butchering", "Salvage", "Construction", "Helm",
        "Engineering", "Gunnery", "Combat", "Fitness", "Medicine", "Fishing",
    };

    private static int Main(string[] args)
    {
        if (args.Length != 6)
        {
            Console.WriteLine("usage: Check <refs> <TorpediaML folder> <mod folder> <scratch folder> <Core Data folder> <release zip>");
            return 2;
        }
        int failed;
        try
        {
            failed = Start(args);
        }
        catch (Exception e)
        {
            Console.WriteLine("FAIL the check itself crashed: " + e);
            failed = 1;
        }
        Console.WriteLine();
        foreach (string line in Log)
        {
            Console.WriteLine("log   " + line);
        }
        Console.WriteLine(failed == 0 ? "PASSED: every check held." : $"FAILED: {failed} check(s).");
        return failed;
    }

    // No game, Harmony or loader type may appear in this method: it runs before there is a way to resolve them, and
    // the compiler of the method would need them all.
    private static int Start(string[] args)
    {
        string refs = Path.GetFullPath(args[0]);
        string loaderFolder = Path.GetFullPath(args[1]);
        string mod = Path.GetFullPath(args[2]);
        string scratch = Path.GetFullPath(args[3]);
        string data = Path.GetFullPath(args[4]);
        string zip = Path.GetFullPath(args[5]);

        // The game's assemblies are in refs\ and the loader's in its own folder, and nothing else can resolve them.
        string[] probe = { refs, loaderFolder };
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            foreach (string directory in probe)
            {
                string path = Path.Combine(directory, name.Name + ".dll");
                if (File.Exists(path))
                {
                    return context.LoadFromAssemblyPath(path);
                }
            }
            return null;
        };
        Assembly loader = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(loaderFolder, "TorpediaML.Loader.dll"));
        Assembly game = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(refs, "Torpedia.dll"));
        return Exercise(loader, game, mod, scratch, data, zip);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Exercise(Assembly loader, Assembly game, string mod, string scratch, string data, string zip)
    {
        Console.WriteLine($"      Harmony {typeof(Harmony).Assembly.GetName().Version}, game {game.GetName().Version}, TorpediaML {loader.GetName().Version}");
        int failed = 0;

        // The loader's log file lies in the player's Documents folder. Keep its lines here instead.
        MethodInfo append = AccessTools.Method(loader.GetType("TorpediaML.LogFile", throwOnError: true)!, "Append");
        new Harmony(ModId + ".check").Patch(append, prefix: new HarmonyMethod(typeof(Check), nameof(KeepLog)));

        // What TorpediaML's Loader.Load does: one ModContext for the mod, then each public ITorpediaMod type.
        Type contextType = loader.GetType("TorpediaML.ModContext", throwOnError: true)!;
        ConstructorInfo constructor = contextType.GetConstructors(Hidden)[0];
        Type modInterface = loader.GetType("TorpediaML.ITorpediaMod", throwOnError: true)!;
        Assembly modAssembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(mod, "Code", "AutoReroll.dll"));
        object context = constructor.Invoke(new object[] { ModId, "Auto Reroll", mod });
        int mods = 0;
        foreach (Type type in modAssembly.GetExportedTypes())
        {
            if (type.IsClass && !type.IsAbstract && modInterface.IsAssignableFrom(type))
            {
                modInterface.GetMethod("OnLoad")!.Invoke(Activator.CreateInstance(type), new object[] { context });
                mods++;
            }
        }
        failed += Expect(mods == 1, "the DLL holds exactly one ITorpediaMod class, and OnLoad ran");
        failed += Expect(Log.Any(line => line.Contains("4 hooks")), "the mod logs that all four hooks went in");

        // The hooks, on the game's crew screen drawing and on the Settings window's sections.
        foreach (string target in new[]
                 { "Torpedia.Ui.NewGameUi:DrawName", "Torpedia.Ui.NewGameUi:DrawSetUp", "TorpediaML.ModSettingsTabs:DrawSection" })
        {
            Patches? patches = Harmony.GetPatchInfo(AccessTools.Method(target));
            failed += Expect(patches is not null && patches.Owners.Contains(ModId) && patches.Postfixes.Count == 1,
                target + " carries the mod's postfix");
        }
        Patches? setupPatches = Harmony.GetPatchInfo(AccessTools.Method("Torpedia.Ui.NewGameUi:DrawSetUp"));
        failed += Expect(setupPatches is not null && setupPatches.Prefixes.Count == 1,
            "Torpedia.Ui.NewGameUi:DrawSetUp carries the mod's prefix");

        // The settings, by key, as the Settings window reaches them.
        object window = contextType.GetProperty("Settings")!.GetValue(context)!;
        Dictionary<string, object> settings = ByKey(window);
        failed += Expect(settings.Count == 2, "the mod declares the roll speed and the extra filter column");
        List<string> labels = (List<string>)window.GetType().GetProperty("Labels", Hidden)!.GetValue(window)!;
        foreach (string label in labels)
        {
            Console.WriteLine("      " + label);
        }
        failed += Expect(labels.Count == 2 && labels.All(label => label.Contains("(default: ")),
            "both labels name their defaults the same way");
        failed += Expect(Value<int>(settings["frameBudget"]) == 5 && Value<bool>(settings["extraColumn"]) == false,
            "the defaults are 5 ms per frame and the extra column off");

        Type tuning = modAssembly.GetType("AutoReroll.Tuning", throwOnError: true)!;
        Func<double> budget = () => (double)tuning.GetProperty("FrameBudgetMs", Internal)!.GetValue(null)!;
        Func<bool> extraColumn = () => (bool)tuning.GetProperty("ExtraColumn", Internal)!.GetValue(null)!;
        MethodInfo afterDraw = tuning.GetMethod("AfterDraw", Internal)!;
        void Drawn() => afterDraw.Invoke(null, new object[] { window });

        failed += Expect(budget() == 5.0 && !extraColumn(), "the settings in effect begin at the defaults");
        Hold(settings["frameBudget"], 13);
        Hold(settings["extraColumn"], true);
        Drawn();
        failed += Expect(budget() == 13.0 && extraColumn(),
            "an edit held in the window takes effect at once, before Apply");
        Call(window, "DiscardHeld");
        Drawn();
        failed += Expect(budget() == 5.0 && !extraColumn(), "Discard takes the rows, and the values in effect, back");

        failed += Release(loader, game, mod, scratch, zip);

        // The estimate, against the game's own numbers, which the check reads the way the game does.
        TradeSettingsDef trade = ReadTrade(Path.Combine(data, "Settings", "Trade.xml"));
        Console.WriteLine("      the game's own hire numbers: untrained "
            + trade.HireSkills[0].UntrainedChance.ToString("0.0#", CultureInfo.InvariantCulture) + ", most in one skill "
            + trade.HireSkills[0].MostInOneSkill + ", speciality "
            + trade.HireSpeciality.Chance.ToString("0.0#", CultureInfo.InvariantCulture) + " at "
            + trade.HireSpeciality.ShareMin.ToString("0.0#", CultureInfo.InvariantCulture) + ".."
            + trade.HireSpeciality.ShareMax.ToString("0.0#", CultureInfo.InvariantCulture));
        failed += Expect(trade.HireSkills[0].Tier == 0 && trade.HireSkills[0].MostInOneSkill == 5
            && Math.Abs(trade.HireSkills[0].UntrainedChance - 0.6f) < 1e-4,
            "the tier 0 hire row is the known one; if not, the game changed and the checks' expectations need updating");
        failed += CheckLevelOdds(trade);
        failed += CheckSkillOdds(trade);
        failed += CheckTraitOdds();
        failed += CheckTasteAndGenderOdds();
        return failed;
    }

    private static int CheckTasteAndGenderOdds()
    {
        int failed = 0;
        // The game's taste dealing, as Persona.AssignTastes runs it: a liked ingredient dealt fairly over all of
        // them, then a disliked one fairly over all but the liked. The exact odds against a Monte Carlo of that.
        const int ingredients = 18;
        const int askA = 5, askB = 11;
        var random = new Random(4242);
        long likedSeen = 0, bothSeen = 0;
        int samples = 300_000;
        for (int i = 0; i < samples; i++)
        {
            int liked = random.Next(ingredients);
            int disliked = random.Next(ingredients - 1);
            if (disliked >= liked)
            {
                disliked++;
            }
            if (liked == askA)
            {
                likedSeen++;
                if (disliked == askB)
                {
                    bothSeen++;
                }
            }
        }
        double exactLiked = EstimateMath.TasteOdds(ingredients, askA, -1);
        double exactBoth = EstimateMath.TasteOdds(ingredients, askA, askB);
        double sigmaLiked = Math.Sqrt(exactLiked * (1.0 - exactLiked) / samples);
        double sigmaBoth = Math.Sqrt(exactBoth * (1.0 - exactBoth) / samples);
        failed += Expect(Math.Abs(likedSeen / (double)samples - exactLiked) < Math.Max(4.0 * sigmaLiked, 1e-4),
            $"the exact odds of one liked ingredient, {exactLiked:0.000000}, meet the simulated {likedSeen / (double)samples:0.000000}");
        failed += Expect(Math.Abs(bothSeen / (double)samples - exactBoth) < Math.Max(4.0 * sigmaBoth, 1e-4),
            $"the exact odds of liked and disliked together, {exactBoth:0.0000000}, meet the simulated {bothSeen / (double)samples:0.0000000}");
        failed += Expect(EstimateMath.TasteOdds(ingredients, askA, askA) == 0.0,
            "liking and disliking the same ingredient gives no chance at all");
        failed += Expect(EstimateMath.TasteOdds(ingredients, -1, -1) == 1.0,
            "no taste ask leaves every sailor matching");
        failed += Expect(EstimateMath.GenderOdds(2, -1) == 1.0 && EstimateMath.GenderOdds(2, 0) == 0.5
            && EstimateMath.GenderOdds(2, 1) == 0.5, "a gender ask is an even half of the rolls");
        Console.WriteLine("      one liked ingredient: "
            + (1.0 / exactLiked).ToString("N0", CultureInfo.InvariantCulture) + " rolls; liked and disliked together: "
            + (1.0 / exactBoth).ToString("N0", CultureInfo.InvariantCulture) + " rolls");
        return failed;
    }

    // mod.toml and the zip, as the game and TorpediaML read them on the way to an update.
    private static int Release(Assembly loader, Assembly game, string mod, string scratch, string zip)
    {
        int failed = 0;
        // In the game, VersionInfo reads the version of the entry assembly. Here that is this check, so the game's
        // own informational version is read by hand.
        VersionInfo gameVersion = VersionInfo.Parse(game.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
        Console.WriteLine($"      the game: {gameVersion.VersionString}; the zip: {Path.GetFileName(zip)}");

        // The game's reading, as ContentLibrary.ReadModFolder does it: Tomlet, then ModValidation.
        string toml = File.ReadAllText(Path.Combine(mod, "mod.toml"));
        Mod byGame = TomletMain.To<Mod>(toml);
        List<string> reasons = new();
        bool accepted = ModValidation.Validate(byGame, isCore: false, reasons);
        failed += Expect(accepted, "the game accepts mod.toml" + (accepted ? "" : ": " + string.Join("; ", reasons)));
        failed += Expect(byGame.Id == ModId && byGame.Author.Length > 0, $"mod.toml names the id {ModId} and an author");
        failed += Expect(byGame.GameVersions.Contains(gameVersion),
            $"required_game_version \"{byGame.RequiredGameVersion}\" takes this game, {gameVersion.ToNumericString()}");

        // TorpediaML's reading, for the check it makes at each start.
        Type modUpdates = loader.GetType("TorpediaML.ModUpdates", throwOnError: true)!;
        object read = modUpdates.GetMethod("ReadToml", Internal)!.Invoke(null, new object?[] { toml, null })!;
        string version = (string)read.GetType().GetField("Item1")!.GetValue(read)!;
        string? required = (string?)read.GetType().GetField("Item3")!.GetValue(read);
        Type updater = loader.GetType("TorpediaML.Updater", throwOnError: true)!;
        Type modInstall = loader.GetType("TorpediaML.ModInstall", throwOnError: true)!;
        object running = updater.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        failed += Expect(version == byGame.Version
            && updater.GetMethod("ParseTag", Internal)!.Invoke(null, new object?[] { version, true }) is not null,
            $"TorpediaML reads the version {version} from mod.toml, as a version it can compare");
        string? refusal = (string?)modInstall.GetMethod("LoaderRefusal", Internal)!.Invoke(null, new object?[] { required, running });
        failed += Expect(refusal is null, "the TorpediaML the mod asks for is not above the running one"
            + (refusal is null ? "" : ": " + refusal));

        // The DLL's references, as TorpediaML reads them when it loads a mod's code.
        string dll = Path.Combine(mod, "Code", "AutoReroll.dll");
        MethodInfo referenced = modInstall.GetMethod("ReferencedVersion", Internal)!;
        Version? builtForLoader = referenced.Invoke(null, new object?[] { dll, "TorpediaML.Loader" }) as Version;
        Version? builtForGame = referenced.Invoke(null, new object?[] { dll, "Torpedia" }) as Version;
        MethodInfo codeRefusal = modInstall.GetMethod("CodeRefusal", Internal)!;
        failed += Expect(codeRefusal.Invoke(null, new object?[] { builtForLoader, loader.GetName().Version, "TorpediaML" }) is null,
            "the DLL was built for this TorpediaML or an older one");
        failed += Expect(codeRefusal.Invoke(null, new object?[] { builtForGame, game.GetName().Version, "game" }) is null,
            "the DLL was built for this game or an older one");

        // The zip, as TorpediaML unpacks a download and the game then judges it.
        string updates = Path.Combine(scratch, "Updates");
        string stage = Path.Combine(updates, ModId);
        modInstall.GetMethod("Extract", Internal)!.Invoke(null, new object[] { zip, stage, Type.Missing, Type.Missing });
        string[] staged = Directory.GetFiles(stage, "*", SearchOption.AllDirectories)
            .Select(path => path[(stage.Length + 1)..].Replace('\\', '/')).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Console.WriteLine("      the zip holds, in one folder: " + string.Join(", ", staged));
        failed += Expect(staged.SequenceEqual(new[]
                 { "Code/AutoReroll.dll", "Code/AutoReroll.pdb", "LICENSE", "assets/AutoRerollIcon.png", "mod.toml" }),
            "the zip holds the mod's files, the license among them, and nothing else");
        string license = File.ReadAllText(Path.Combine(stage, "LICENSE"));
        failed += Expect(license.Contains("MIT License") && license.Contains("Pavel Eliseev"),
            "the zip carries the full MIT license text with its copyright holder");
        failed += Expect(SameFile(Path.Combine(stage, "Code", "AutoReroll.dll"), dll),
            "the zip holds the DLL that is built, the one this check loads");
        ModScan scan = ContentLibrary.ScanUserMods(updates);
        failed += Expect(scan.Invalid.Count == 0, "the game finds nothing wrong with the unpacked update"
            + (scan.Invalid.Count == 0 ? "" : ": " + scan.Invalid[0].Reason));
        failed += Expect(scan.Valid.Count == 1 && scan.Valid[0].Id == ModId && scan.Valid[0].Version == version,
            "the game reads the unpacked update as this mod at this version");
        failed += Expect(scan.Valid.Count == 1 && scan.Valid[0].GameVersions.Contains(gameVersion),
            "the game lets the update be installed on this version");
        return failed;
    }

    // ---------------------------------------------------------------- the estimate, against the game

    private static TradeSettingsDef ReadTrade(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using System.Xml.XmlReader reader = System.Xml.XmlReader.Create(stream);
        if (!reader.ReadToFollowing("TradeSettings"))
        {
            throw new InvalidDataException($"No <TradeSettings> in {path}.");
        }
        return (TradeSettingsDef)new XmlSerializer(typeof(TradeSettingsDef)).Deserialize(reader)!;
    }

    // The game's hire curve as plain arrays, and the heaviest weight its rejection sampler cuts against.
    private static (double[] Shares, double[] Weights, double Heaviest) Curve(TradeSettingsDef trade)
    {
        List<HireSkillCurvePoint> points = trade.HireSkillCurve.OrderBy(point => point.Share).ToList();
        double[] shares = points.Select(point => (double)point.Share).ToArray();
        double[] weights = points.Select(point => (double)point.Weight).ToArray();
        return (shares, weights, weights.Max());
    }

    private static double[] LevelOddsOf(TradeSettingsDef trade, HireSkills row)
    {
        (double[] shares, double[] weights, _) = Curve(trade);
        return EstimateMath.LevelProbabilities(shares, weights, row.MostInOneSkill, row.UntrainedChance);
    }

    private static int CheckLevelOdds(TradeSettingsDef trade)
    {
        int failed = 0;
        HireSkills row = trade.HireSkills[0];
        double[] odds = LevelOddsOf(trade, row);
        Console.WriteLine("      the game's level odds at tier 0: "
            + string.Join(", ", odds.Select((odds, level) => $"L{level} {odds:0.0000}")));
        failed += Expect(Math.Abs(odds.Sum() - 1.0) < 1e-6, "the level odds sum to one");
        failed += Expect(odds[0] > row.UntrainedChance && odds[0] < 0.75, "level 0 is the untrained chance plus a slice of the curve");
        failed += Expect(odds[4] > odds[5], "a mid level is likelier than the top one");
        // The game's own sampler, simulated, must land the same spread.
        (double[] shares, double[] weights, double heaviest) = Curve(trade);
        var random = new Random(12345);
        int[] seen = new int[row.MostInOneSkill + 1];
        int samples = 400_000;
        for (int i = 0; i < samples; i++)
        {
            seen[SimulatedLevel(random, shares, weights, heaviest, row.MostInOneSkill, row.UntrainedChance)]++;
        }
        double worst = 0.0;
        for (int level = 0; level <= row.MostInOneSkill; level++)
        {
            worst = Math.Max(worst, Math.Abs(seen[level] / (double)samples - odds[level]));
        }
        failed += Expect(worst < 0.005, $"the curve math and the game's rejection sampler agree within {worst:0.0000} (wanted 0.0050)");
        return failed;
    }

    private static int CheckSkillOdds(TradeSettingsDef trade)
    {
        int failed = 0;
        HireSkills row = trade.HireSkills[0];
        int most = row.MostInOneSkill;
        double[] odds = LevelOddsOf(trade, row);
        double specialityChance = trade.HireSpeciality.Chance;
        double shareMin = trade.HireSpeciality.ShareMin;
        double shareMax = trade.HireSpeciality.ShareMax;

        // The exact odds of one skill reaching a level, and their shape.
        double[] atLeast = new double[most + 2];
        for (int level = 1; level <= most + 1; level++)
        {
            int[] minimums = new int[14];
            minimums[9] = level; // Gunnery
            atLeast[level] = EstimateMath.SkillsProbability(odds, specialityChance, shareMin, shareMax, most, minimums);
        }
        Console.WriteLine("      one skill at Gunnery 4: " + (1.0 / Math.Max(atLeast[4], 1e-12)).ToString("N0", CultureInfo.InvariantCulture)
            + " rolls; at 5: " + (1.0 / Math.Max(atLeast[5], 1e-12)).ToString("N0", CultureInfo.InvariantCulture));
        failed += Expect(atLeast[2] > atLeast[3] && atLeast[3] > atLeast[4] && atLeast[4] >= atLeast[5],
            "the odds fall as the asked-for level rises");
        failed += Expect(atLeast[most + 1] == 0.0, "a level above what the coast can roll at start cannot be matched");
        failed += Expect(atLeast[4] > 0.02 && atLeast[4] < 0.08, "a level 4 ask sits within a few dozen rolls");
        failed += Expect(atLeast[5] > 0.005 && atLeast[5] < 0.05, "the speciality keeps a level 5 ask within a few hundred rolls");

        // Several skills at once, with the speciality able to lift only one of them: the exact odds against a Monte
        // Carlo of the game's whole roll, 400 000 sailors.
        int[][] asks =
        {
            new[] { 13, 5 },          // Fishing 5, and nothing else
            new[] { 13, 5, 0, 3 },    // Fishing 5 and Crafting 3
            new[] { 9, 4, 13, 4 },    // Gunnery 4 and Fishing 4
        };
        var random = new Random(777);
        (double[] shares, double[] weights, double heaviest) = Curve(trade);
        foreach (int[] ask in asks)
        {
            int[] minimums = new int[14];
            for (int i = 0; i < ask.Length; i += 2)
            {
                minimums[ask[i]] = ask[i + 1];
            }
            double exact = EstimateMath.SkillsProbability(odds, specialityChance, shareMin, shareMax, most, minimums);
            long matches = 0;
            int samples = 400_000;
            for (int i = 0; i < samples; i++)
            {
                if (SimulatedSailorMatches(random, shares, weights, heaviest, row, trade.HireSpeciality, minimums))
                {
                    matches++;
                }
            }
            double simulated = matches / (double)samples;
            double sigma = Math.Sqrt(Math.Max(exact, 1e-6) * (1.0 - Math.Max(exact, 1e-6)) / samples);
            failed += Expect(Math.Abs(simulated - exact) < Math.Max(4.0 * sigma, 0.0005),
                $"the exact odds of {DescribeSkills(minimums)}, {exact:0.000000}, meet the simulated {simulated:0.000000}");
        }
        return failed;
    }

    private static int CheckTraitOdds()
    {
        int failed = 0;
        const int traits = 12;
        (int[] Must, int[] MustNot)[] asks =
        {
            (new[] { 7 }, Array.Empty<int>()),          // one trait wanted
            (new[] { 7, 0 }, Array.Empty<int>()),       // two wanted, that can sit together
            (new[] { 7 }, new[] { 8 }),                 // one wanted, one refused
            (Array.Empty<int>(), new[] { 1, 4 }),       // two refused
        };
        var random = new Random(999);
        foreach ((int[] must, int[] mustNot) in asks)
        {
            double exact = EstimateMath.TraitsProbability(traits, VanillaConflicts, must, mustNot, 1, 3);
            long matches = 0;
            int samples = 200_000;
            for (int i = 0; i < samples; i++)
            {
                if (SimulatedTraitsMatch(random, traits, must, mustNot))
                {
                    matches++;
                }
            }
            double simulated = matches / (double)samples;
            double sigma = Math.Sqrt(Math.Max(exact, 1e-6) * (1.0 - Math.Max(exact, 1e-6)) / samples);
            failed += Expect(Math.Abs(simulated - exact) < Math.Max(4.0 * sigma, 0.001),
                $"the exact trait odds of {DescribeTraits(must, mustNot)}, {exact:0.00000}, meet the simulated {simulated:0.00000}");
            Console.WriteLine("      " + DescribeTraits(must, mustNot) + ": "
                + (1.0 / Math.Max(exact, 1e-9)).ToString("N0", CultureInfo.InvariantCulture) + " rolls");
        }
        // What cannot come up at all.
        failed += Expect(EstimateMath.TraitsProbability(traits, VanillaConflicts, new[] { 0, 4 }, Array.Empty<int>(), 1, 3) == 0.0,
            "two conflicting traits asked for together give no chance at all");
        failed += Expect(EstimateMath.TraitsProbability(traits, VanillaConflicts, new[] { 0, 2, 6, 10 }, Array.Empty<int>(), 1, 3) == 0.0,
            "more traits asked for than a sailor can hold give no chance at all");
        failed += Expect(EstimateMath.TraitsProbability(traits, VanillaConflicts, Array.Empty<int>(), Array.Empty<int>(), 1, 3) == 1.0,
            "no traits asked for means every sailor matches");
        return failed;
    }

    private static string DescribeTraits(int[] must, int[] mustNot)
    {
        List<string> parts = new();
        foreach (int trait in must)
        {
            parts.Add(TraitNames[trait] + " wanted");
        }
        foreach (int trait in mustNot)
        {
            parts.Add(TraitNames[trait] + " refused");
        }
        return string.Join(" + ", parts);
    }

    private static string DescribeSkills(int[] minimums)
    {
        List<string> parts = new();
        for (int skill = 0; skill < minimums.Length; skill++)
        {
            if (minimums[skill] > 0)
            {
                parts.Add(SkillNames[skill] + " " + minimums[skill] + "+");
            }
        }
        return string.Join(" + ", parts);
    }

    // The game's own roll, copied from TradeSettingsDef.RollHireSkillLevel, over System.Random.
    private static int SimulatedLevel(Random random, double[] shares, double[] weights, double heaviest, int most,
        double untrained)
    {
        if (random.NextDouble() < untrained)
        {
            return 0;
        }
        double at;
        do
        {
            at = random.NextDouble();
        }
        while (random.NextDouble() * heaviest > WeightAt(shares, weights, at));
        return (int)Math.Round(at * most);
    }

    private static double WeightAt(double[] shares, double[] weights, double at)
    {
        for (int i = 1; i < shares.Length; i++)
        {
            if (!(at > shares[i]))
            {
                double y0 = weights[i - 1], y1 = weights[i];
                return y0 + (y1 - y0) * (at - shares[i - 1]) / (shares[i] - shares[i - 1]);
            }
        }
        return weights[^1];
    }

    // One sailor, as Persona.RollSkills deals a starting one, against what was asked.
    private static bool SimulatedSailorMatches(Random random, double[] shares, double[] weights, double heaviest,
        HireSkills row, HireSpeciality speciality, int[] minimums)
    {
        int[] levels = new int[14];
        for (int skill = 0; skill < 14; skill++)
        {
            levels[skill] = SimulatedLevel(random, shares, weights, heaviest, row.MostInOneSkill, row.UntrainedChance);
        }
        if (random.NextDouble() < speciality.Chance)
        {
            double share = speciality.ShareMin + (speciality.ShareMax - speciality.ShareMin) * random.NextDouble();
            int level = (int)Math.Round(share * row.MostInOneSkill);
            int skill = random.Next(14);
            if (level > levels[skill])
            {
                levels[skill] = level;
            }
        }
        for (int skill = 0; skill < 14; skill++)
        {
            if (levels[skill] < minimums[skill])
            {
                return false;
            }
        }
        return true;
    }

    // The game's own trait roll, copied from Persona.AssignTraits over twelve rolled traits.
    private static bool SimulatedTraitsMatch(Random random, int traitCount, int[] must, int[] mustNot)
    {
        HashSet<int> held = new();
        int wanted = random.Next(1, 4);
        while (wanted > 0)
        {
            int trait = random.Next(traitCount);
            if (held.Contains(trait) || VanillaConflicts.Any(pair =>
                    (pair.A == trait && held.Contains(pair.B)) || (pair.B == trait && held.Contains(pair.A))))
            {
                continue;
            }
            held.Add(trait);
            wanted--;
        }
        return must.All(held.Contains) && mustNot.All(trait => !held.Contains(trait));
    }

    // ---------------------------------------------------------------- the small machinery

    // The settings, by key, as the Settings window reaches them.
    private static Dictionary<string, object> ByKey(object window)
    {
        System.Collections.IEnumerable visible = (System.Collections.IEnumerable)window.GetType()
            .GetProperty("Visible", Hidden)!.GetValue(window)!;
        Dictionary<string, object> byKey = new();
        foreach (object setting in visible)
        {
            byKey[(string)setting.GetType().GetProperty("Key", Hidden)!.GetValue(setting)!] = setting;
        }
        return byKey;
    }

    private static T Value<T>(object setting) => (T)setting.GetType().GetProperty("Value")!.GetValue(setting)!;

    // Holds an edit on a setting, as the Settings window does until Apply, Discard or Default.
    private static void Hold(object setting, object value) =>
        setting.GetType().GetMethod("Hold", Hidden)!.Invoke(setting, new[] { value });

    // DiscardHeld of the loader's settings, as the window's button runs it.
    private static void Call(object window, string method) =>
        window.GetType().GetMethod(method, Hidden)!.Invoke(window, null);

    // Harmony prefix for TorpediaML.LogFile.Append: keeps the line and lets the original run no further.
    private static bool KeepLog(string level, string tag, string message)
    {
        Log.Add($"{level.Trim()} [{tag}] {message}");
        return false;
    }

    private static bool SameFile(string a, string b) =>
        SHA256.HashData(File.ReadAllBytes(a)).AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(b)));

    private static int Expect(bool holds, string what)
    {
        Console.WriteLine((holds ? "ok   " : "FAIL ") + what);
        return holds ? 0 : 1;
    }
}
