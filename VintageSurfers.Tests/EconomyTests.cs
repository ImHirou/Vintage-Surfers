using Newtonsoft.Json;
using ProtoBuf;
using VintageSurfers.Economy;
using VintageSurfers.Layout;
using VintageSurfers.Network;
using VintageSurfers.Run;

internal static partial class Tests
{
    private static void Economy(string assets)
    {
        var rules = JsonConvert.DeserializeObject<ShopRules>(File.ReadAllText(Path.Combine(assets, "vintagesurfers/config/shop.json")))!;
        int previous = 0;
        for (int level = 1; level <= BoosterTuning.MaxLevel; level++)
        {
            int price = rules.UpgradePrice(level);
            Check(price > previous && price % 10 == 0, $"upgrade level {level} costs {price}, more than level {level - 1}");
            previous = price;
        }

        Check(rules.UpgradePrice(1) == 150, "the first upgrade costs 150");
        Check(rules.TemporalGear > 0 && rules.Skin.Parts["hairbase"] > 0 && rules.Clothes.Slots["UpperBody"] > 0, "prices are loaded");
        foreach (string part in CharacterSetup.StartingSkin.Keys)
        {
            Check(rules.Skin.Parts.ContainsKey(part), $"skin part {part} has a price");
        }

        Check(CharacterSetup.StartingSkin["hairbase"] == "bald" && CharacterSetup.StartingSkin["underwear"] == "none" &&
              CharacterSetup.StartingSkin["beard"] == "none" && CharacterSetup.StartingSkin["mustache"] == "none" &&
              CharacterSetup.StartingSkin["hairextra"] == "none", "the Seraph starts bald and naked");
    }

    private static void Boosters()
    {
        foreach (BoosterKind kind in new[] { BoosterKind.Glider, BoosterKind.Magnet, BoosterKind.Boots, BoosterKind.Multiplier })
        {
            for (int level = 1; level <= BoosterTuning.MaxLevel; level++)
            {
                Check(BoosterTuning.Duration(kind, level) > BoosterTuning.Duration(kind, level - 1), $"{kind} lasts longer at level {level}");
            }
        }

        Check(BoosterTuning.Duration(BoosterKind.Glider, 0) > BoosterTuning.DescentSeconds + 2, "a flight is longer than its descent");
        Check(BoosterTuning.LandingS(100, 7) > 100 + 60, "the landing is well ahead of the take-off");
        Check(BoosterTuning.FlightAltitude > ObstacleCatalog.Height(ObstacleKind.Wall) + 2, "the glider flies above every obstacle");

        double previous = 0;
        for (double s = 0; s < 20000; s += 50)
        {
            double speed = RunnerTuning.SpeedAt(s);
            Check(speed >= previous && speed <= RunnerTuning.SpeedCap, $"speed grows and stays capped at s={s}");
            previous = speed;
        }

        Check(RunnerTuning.SpeedAt(0) == RunnerTuning.StartSpeed, "runs start at the start speed");
    }

    private static void Packets()
    {
        RoundTrip(new RunStarted { RunId = 7, Seed = long.MaxValue - 5, StartS = -10.5, ReviveCost = 4, Revived = true },
            (a, b) => a.RunId == b.RunId && a.Seed == b.Seed && a.StartS == b.StartS && a.ReviveCost == b.ReviveCost && a.Revived == b.Revived);
        RoundTrip(new RunEvent { RunId = 3, Kind = RunEventKind.FlightStart, S = 1234.5, Gears = 77, Value = 2, Score = 99999 },
            (a, b) => a.RunId == b.RunId && a.Kind == b.Kind && a.S == b.S && a.Gears == b.Gears && a.Value == b.Value && a.Score == b.Score);
        RoundTrip(new RunEnded { RunId = 3, Score = 12345, Gears = 88, Distance = 2000.25, BestScore = 20000, NewRecord = true, TemporalGears = 1 },
            (a, b) => a.Score == b.Score && a.Gears == b.Gears && a.Distance == b.Distance && a.NewRecord == b.NewRecord && a.TemporalGears == b.TemporalGears);
        RoundTrip(new TrackStatus { ReadyUpTo = 512, Target = 1024 }, (a, b) => a.ReadyUpTo == b.ReadyUpTo && a.Target == b.Target);
        RoundTrip(new ShopBuy { ItemId = "skin:hairbase:afro" }, (a, b) => a.ItemId == b.ItemId);
        RoundTrip(new ShopEquip { ItemId = "cloth:game:clothes-foot-acrobat", Remove = true }, (a, b) => a.ItemId == b.ItemId && a.Remove == b.Remove);
        RoundTrip(new ShopResult { Ok = true, Message = "Куплено" }, (a, b) => a.Ok == b.Ok && a.Message == b.Message);
        RoundTrip(new RunStartRequest(), (_, _) => true);
    }

    private static void RoundTrip<T>(T packet, Func<T, T, bool> same)
    {
        using var stream = new MemoryStream();
        Serializer.Serialize(stream, packet);
        stream.Position = 0;
        T copy = Serializer.Deserialize<T>(stream);
        Check(same(packet, copy), $"{typeof(T).Name} survives the network");
    }
}
