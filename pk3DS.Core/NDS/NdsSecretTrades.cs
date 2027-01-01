#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>The in-game trades of the DS games without the name of the Pokémon they give (see <see cref="SecretNames"/>). Only the dialogues change.</summary>
internal static class NdsSecretTrades
{
    /// <param name="Trade">Its record in the table of trades; -1 when the dialogue is written for one species.</param>
    private sealed record Place(int File, int Trade, int Species, int First = 0, int Last = int.MaxValue);
    private static readonly Place[] Platinum = [new(74, 0, 63), new(97, 1, 441), new(180, 2, 93), new(643, 3, 129)];
    // After line 6 of the last one comes a poster.
    private static readonly Place[] DiamondPearl = [new(67, 0, 63), new(89, 1, 441), new(171, 2, 93), new(584, 3, 129, 0, 6)];
    private const int SurgeFile = 535;
    private static readonly Place[] HeartGoldSoulSilver =
    [
        new(562, 0, 95), new(596, 1, 66), new(608, 2, 100), new(634, 3, 85), new(344, 8, 82), new(345, 8, 82), new(463, 9, 178), new(SurgeFile, 10, 25, 12, 17), new(47, 11, 111), new(537, 12, 374, 0, 8),
    ];
    // Black and White let the game fill in the names; their sequels write them, but for the trades of the Ferris wheel.
    private static readonly int[] BlackWhite = [28, 106, 375, 414, 454];
    private static readonly Place[] Sequels = [new(193, -1, 465), new(529, -1, 548), new(537, -1, 546), new(555, -1, 526), new(594, -1, 479), new(628, -1, 424, 0, 7), new(628, -1, 65, 8, 15), new(673, -1, 0, 100, 125)];
    private const string Offered = "[VAR 0101(0001)]";

    internal static Gen5Change Apply(Gen4Data data, Narc texts)
    {
        var (names, trades) = (data.SpeciesNames(), data.CopyNarc(Gen4Profile.Trades).Files);
        int lines = 0;
        foreach (var place in data.Profile.Kind switch { Gen4Kind.Platinum => Platinum, Gen4Kind.DiamondPearl => DiamondPearl, _ => HeartGoldSoulSilver })
        {
            // A romhack can give another one and say so; the one asked for is never touched.
            int given = BitConverter.ToInt32(trades[place.Trade], 0), asked = BitConverter.ToInt32(trades[place.Trade], 0x4C);
            var offered = new[] { place.Species, given }.Where(s => s > 0 && s < names.Count && (s != asked || place.File == SurgeFile)).SelectMany(s => new[] { names[s], names[s].ToUpperInvariant() });
            lines += Change(texts, place, Gen4Text.Read, Gen4Text.Replace, (line, i) => place.File != SurgeFile ? SecretNames.Hide(line, "en", offered)
                // A Pikachu for another one: «you had a Pikachu… for my French Pikachu?», «my Pikachu and your Pikachu»; line 15 is about all of them.
                : i is 12 or 13 or 17 ? SecretNames.Hide(line, "en", offered, i == 12 ? SecretNames.Turn.Last : SecretNames.Turn.First) : line);
        }
        return Made(lines);
    }

    internal static Gen5Change Apply(Gen5Data data, Narc story)
    {
        var names = data.SpeciesNames();
        string language = data.Profile.GameCode[3] switch { 'S' => "es", 'F' => "fr", 'I' => "it", 'D' => "de", 'J' => "ja", 'K' => "ko", _ => "en" };
        int lines = 0;
        foreach (var place in data.Profile.Sequel ? Sequels : BlackWhite.Select(f => new Place(f, -1, 0)))
            lines += Change(story, place, b => [.. Gen5Text.Read(b).Select(Gen5Text.Show)], (b, changes) => Gen5Text.Replace(b, changes.ToDictionary(c => c.Key, c => Gen5Text.Parse(c.Value))),
                (line, _) => SecretNames.Hide(line, language, place.Species == 0 ? [Offered] : [names[place.Species]]));
        return Made(lines);
    }

    private static int Change(Narc texts, Place place, Func<byte[], IReadOnlyList<string>> read, Func<byte[], IReadOnlyDictionary<int, string>, byte[]> write, Func<string, int, string> hide)
    {
        if (place.File >= texts.Files.Count)
            return 0;
        var lines = read(texts.Files[place.File]);
        var changes = new Dictionary<int, string>();
        for (int i = place.First; i < lines.Count && i <= place.Last; i++)
            if (hide(lines[i], i) is var line && line != lines[i])
                changes[i] = line;
        if (changes.Count > 0)
            texts.Files[place.File] = write(texts.Files[place.File], changes);
        return changes.Count;
    }

    private static Gen5Change Made(int lines) => lines > 0 ? new Gen5Change("Mecánicas", "Intercambios que no dicen qué Pokémon recibes (líneas de diálogo)", 0, lines)
        : throw new InvalidDataException("Ese ajuste ya está aplicado: los diálogos de los intercambios no dicen qué Pokémon recibes.");
}
