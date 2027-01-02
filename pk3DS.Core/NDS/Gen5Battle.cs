#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Battle mechanics of Black/White and their sequels, all in the overlay of the battles: the signed ARM9 does not change. The experience in percent and
/// the level caps go in the function that shares the experience, written again in less space (see native/nds/gen5-battle). The Bag and the held items are
/// changes of what the game already checks: it already gives back after a trainer battle what was not used up.
/// </summary>
internal static partial class Gen5Battle
{
    private sealed record Form(string Code, int Table, string Original, (int At, Call To)[] Calls, (int At, Call To)[] Known);

    private const string Mismatch = "el código de los combates no es el esperado";
    // «Can the Bag be used?»: against a wild Pokémon (0) or a trainer (1).
    private const string Bag = "201C........10BD201C........002801D0012801D1012010BD0020";
    private const int BagTrainer = 18;
    // After a battle against a trainer (1), each Pokémon gets back what it held, unless that is something that is used up.
    private const string Held = "28680068012833D1381C........0024099000282CD92868211C406A........0A90381C211C........061C0A9806210022........0004000C10210890........002803D1301C0621089A0AE0301C06210022........0899814204D0301C06210022........";
    private const int HeldKinds = 6, HeldItem = 0x36;
    // Whatever it held comes back; against a wild Pokémon, one that held nothing keeps what it has now.
    private static readonly byte[] HeldAll = Convert.FromHexString("0204120C03D12868006800281" + "1D0301C06210CE0");
    /// <summary>When the ARM9 prepares a battle it looks at a flag of the story.</summary>
    private const string Story = "201C....................002803D0281C0221";

    // The ARM9: a flag of the story from the save, the badges when a battle is prepared, and where the save is.
    private const string Flagged = "0698........96210901........", Prepared = "........0090381C............0098........291C..310870", Saved = "08B506480068................052800D30420";
    private const uint Memory = 0x02004000;

    // The team screen: «take one of this item away». The Bag screen and, in the sequels, the script that asks about another Repel: what follows setting the steps.
    private const string UsedUp = "4068004B1847........08B5031C....80..18581B8840680122........08BD";
    private const string RepelBlack = "0006010E381C........281C0121........", RepelSequel = "0006010E381C........2959381C0904090C........281C0121........", RepelField = "0006010E201C........0198291C01223B1C........281C";
    private const int RarerFrom = 9;
    private static readonly byte[] Cures = [23, 29, 41], Nothing = Convert.FromHexString("C046C046");
    private const byte RareCandy = 50;

    // The sequels: how many times a wild Pokemon is drawn, one more two with the Shiny Charm. What follows the call is the loop.
    private const string Draws = "301C........0026059000280FD90699281C221C........071C";

    private static Form Of(Gen5Data data) => data.Profile.Sequel ? Sequel : Black;
    private static Form OfTeam(Gen5Data data) => data.Profile.Sequel ? SequelTeam : BlackTeam;

    /// <summary>Why this game cannot take these mechanics, or null.</summary>
    internal static string? Problem(Gen5Data data)
    {
        try
        {
            byte[] original = data.OriginalOverlay(data.Profile.BattleOverlay);
            Build(data, data.Profile.BattleOverlay, original, Of(data));
            Build(data, data.Profile.TeamScreenOverlay, data.OriginalOverlay(data.Profile.TeamScreenOverlay), OfTeam(data));
            return Gen5SinglePurchase.Find(original, Bag) >= 0 && Gen5SinglePurchase.Find(original, Held) >= 0 ? null : Mismatch;
        }
        catch (InvalidDataException)
        {
            return Mismatch;
        }
    }

    /// <summary>Why this game cannot have items that are never used up, or null.</summary>
    internal static string? EndlessProblem(Gen5Data data)
    {
        if (Problem(data) is { } problem)
            return problem;
        return RepelPlaces(data).All(p => p.At >= 0) && UsedUpAt(data.OriginalOverlay(data.Profile.TeamScreenOverlay)) >= 0 ? null : "el código de la mochila no es el esperado";
    }

    /// <summary>Why the chance of a shiny wild Pokémon cannot change, or null.</summary>
    internal static string? ShinyProblem(Gen5Data data)
    {
        try
        {
            return WildPlace(data).At >= 0 ? null : "el código de los encuentros no es el esperado";
        }
        catch (InvalidDataException)
        {
            return "el código de los encuentros no es el esperado";
        }
    }

    // Where the number of draws goes, and the code it is part of in Black/White.
    private static (int At, byte[]? Code) WildPlace(Gen5Data data)
    {
        byte[] original = data.OriginalOverlay(data.Profile.FieldOverlay);
        if (data.Profile.Sequel)
            return (Gen5SinglePurchase.Find(original, Draws), null);
        int start = Gen5SinglePurchase.Find(original, BlackWild.Original);
        if (start < 0)
            return (-1, null);
        byte[] whole = (byte[])original.Clone();
        Convert.FromHexString(BlackWild.Code).CopyTo(whole, start);
        var targets = BlackWild.Known.ToDictionary(k => k.To, k => Gen5SinglePurchase.Target(original, start + k.At));
        foreach (var (at, to) in BlackWild.Calls)
            Gen5SinglePurchase.Link(whole, start + at, targets[to]);
        return (start, whole[start..(start + BlackWild.Code.Length / 2)]);
    }

    /// <summary>A wild Pokémon is drawn up to that many times until it is shiny.</summary>
    private static void Shiny(Gen5Data data, int rolls, byte[] overlay, List<Gen5Change> changes)
    {
        if (rolls is < 1 or > BDSP.BdspExtras.MostRolls)
            throw new ArgumentException($"Las tiradas de shiny deben estar entre 1 y {BDSP.BdspExtras.MostRolls}.");
        var (at, code) = WildPlace(data);
        if (at < 0)
            throw new ArgumentException("Mecánica no disponible: " + ShinyProblem(data) + ".");
        int before = Rolls(data);
        // A byte moved to its place: above 255 the number can be one less, or up to three less above 511. The sequels add the one they begin with.
        int wanted = code is null ? rolls - 1 : rolls, shift = 0;
        while (wanted >> shift > 255)
            shift++;
        ushort value = (ushort)((code is null ? 0x2000 : 0x2700) | wanted >> shift), move = (ushort)(shift << 6 | (code is null ? 0 : 0x3F));
        if (code is null)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(overlay.AsSpan(at), value);
            BinaryPrimitives.WriteUInt16LittleEndian(overlay.AsSpan(at + 2), move);
            BinaryPrimitives.WriteUInt16LittleEndian(overlay.AsSpan(at + 4), 0x1980);
        }
        else
        {
            BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(4), value);
            BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(6), move);
            code.CopyTo(overlay, at);
        }
        changes.Add(new Gen5Change("Mecánicas", "Tiradas de shiny", before, rolls));
    }

    /// <summary>How many times a wild Pokémon is drawn now.</summary>
    internal static int Rolls(Gen5Data data)
    {
        var (at, code) = WildPlace(data);
        byte[] original = data.OriginalOverlay(data.Profile.FieldOverlay), now = data.ReadOverlay(data.Profile.FieldOverlay);
        if (at < 0 || now.AsSpan(at, 8).SequenceEqual(original.AsSpan(at, 8)))
            return 1;
        int place = at + (code is null ? 0 : 4);
        return (now[place] << (BinaryPrimitives.ReadUInt16LittleEndian(now.AsSpan(place + 2)) >> 6 & 31)) + (code is null ? 1 : 0);
    }

    private static IEnumerable<(int Overlay, int At)> RepelPlaces(Gen5Data data)
    {
        bool sequel = data.Profile.Sequel;
        int bag = Gen5SinglePurchase.Find(data.OriginalOverlay(data.Profile.BagOverlay), sequel ? RepelSequel : RepelBlack);
        yield return (data.Profile.BagOverlay, bag < 0 ? -1 : bag + (sequel ? 24 : 14));
        if (!sequel)
            yield break;
        int field = Gen5SinglePurchase.Find(data.OriginalOverlay(data.Profile.FieldOverlay), RepelField);
        yield return (data.Profile.FieldOverlay, field < 0 ? -1 : field + 18);
    }

    private static int UsedUpAt(byte[] screen)
    {
        // The one just before it, with the same look, asks how many are left.
        int at = Gen5SinglePurchase.Find(screen, UsedUp);
        return at < 0 ? -1 : at + 10;
    }

    /// <summary>Which items are never used up now.</summary>
    internal static (bool Candy, bool Repel, bool Cure) Endless(Gen5Data data)
    {
        int screen = data.Profile.TeamScreenOverlay, start = Gen5SinglePurchase.Find(data.OriginalOverlay(screen), OfTeam(data).Original);
        byte[] now = data.ReadOverlay(screen);
        bool own = start >= 0 && !now.AsSpan(start, 32).SequenceEqual(data.OriginalOverlay(screen).AsSpan(start, 32));
        int list = start + OfTeam(data).Table + RarerFrom;
        var (bag, at) = RepelPlaces(data).First();
        return (own && now[list] == RareCandy, at >= 0 && data.ReadOverlay(bag).AsSpan(at, 4).SequenceEqual(Nothing), own && now[list + 1] == Cures[0]);
    }

    /// <summary>Whether held items come back, whether the Bag is closed against trainers, the experience in percent and the level caps (null: none) now.</summary>
    internal static (bool Held, bool NoBag, int Percent, int[]? Caps) Read(Gen5Data data)
    {
        byte[] original = data.OriginalOverlay(data.Profile.BattleOverlay), now = data.ReadOverlay(data.Profile.BattleOverlay);
        var form = Of(data);
        int bag = Gen5SinglePurchase.Find(original, Bag), held = Gen5SinglePurchase.Find(original, Held), start = Gen5SinglePurchase.Find(original, form.Original), table = start + form.Table;
        bool changed = start >= 0 && !now.AsSpan(start, 16).SequenceEqual(original.AsSpan(start, 16));
        int[] caps = changed ? [.. Enumerable.Range(0, 9).Select(i => (int)now[table + 2 + i])] : [];
        return (held >= 0 && now[held + HeldKinds + 1] != original[held + HeldKinds + 1], bag >= 0 && now[bag + BagTrainer] == 0,
            changed ? BinaryPrimitives.ReadUInt16LittleEndian(now.AsSpan(table)) : 100, caps.Any(c => c != 100) ? caps : null);
    }

    // The badges, compared with eight: with them every Pokémon obeys. They are compared with zero.
    private const string Obedience = "082E..D2381C0F21........0004040C711C0A20";

    internal static bool Has(NdsTweakOptions o) => o.ShinyRolls != 0 || o.EndlessCandy || o.EndlessCure || o.EndlessRepel || o.PersistentItems || o.ExperiencePercent != 0 || o.PlayerLevelCaps is { Length: > 0 } || o.SwitchChanges.HasFlag(BDSP.BdspChange.NoTrainerBag) || o.SwitchChanges.HasFlag(BDSP.BdspChange.TradesObey);

    internal static IEnumerable<Gen5Change> Apply(Gen5Data data, NdsTweakOptions options, Func<int, byte[]> overlays)
    {
        if (Problem(data) is { } problem)
            throw new ArgumentException("Mecánica no disponible: " + problem + ".", nameof(options));
        byte[] original = data.OriginalOverlay(data.Profile.BattleOverlay);
        // Asked for only when it changes: what is asked for is written in the ROM.
        byte[] Battle() => overlays(data.Profile.BattleOverlay);
        var now = Read(data);
        var changes = new List<Gen5Change>();
        if (options.SwitchChanges.HasFlag(BDSP.BdspChange.NoTrainerBag))
        {
            if (now.NoBag)
                throw new InvalidDataException("Ese ajuste ya está aplicado (la mochila contra entrenadores).");
            Battle()[Gen5SinglePurchase.Find(original, Bag) + BagTrainer] = 0;
            changes.Add(new Gen5Change("Mecánicas", "Mochila contra entrenadores", 1, 0));
        }
        if (options.SwitchChanges.HasFlag(BDSP.BdspChange.TradesObey))
        {
            int at = Gen5SinglePurchase.Find(original, Obedience);
            if (at < 0)
                throw new InvalidDataException("No se encontró la comprobación de obediencia.");
            byte[] overlay = Battle();
            if (overlay[at] != 8)
                throw new InvalidDataException("Ese ajuste ya está aplicado (la obediencia de los intercambiados).");
            overlay[at] = 0;
            changes.Add(new Gen5Change("Mecánicas", "Los Pokémon intercambiados siempre obedecen", 0, 1));
        }
        if (options.PersistentItems)
        {
            if (now.Held)
                throw new InvalidDataException("Los objetos persistentes ya están activados.");
            int held = Gen5SinglePurchase.Find(original, Held);
            byte[] overlay = Battle();
            overlay[held + HeldKinds + 1] = 0xD8;
            HeldAll.CopyTo(overlay, held + HeldItem);
            changes.Add(new Gen5Change("Mecánicas", "Objetos persistentes", 0, 1));
        }
        if (options.ShinyRolls != 0)
            Shiny(data, options.ShinyRolls, overlays(data.Profile.FieldOverlay), changes);
        int percent = options.ExperiencePercent;
        if (percent != 0 && percent is < BDSP.BdspExtras.LeastExperience or > BDSP.BdspExtras.MostExperience)
            throw new ArgumentException($"La experiencia debe estar entre el {BDSP.BdspExtras.LeastExperience} y el {BDSP.BdspExtras.MostExperience} %.");
        int[]? caps = options.PlayerLevelCaps is { Length: > 0 } levels ? BDSP.BdspExtras.Caps(levels) : null;
        if (percent != 0 || caps is not null)
        {
            var (at, code) = Build(data, data.Profile.BattleOverlay, original, Of(data));
            int table = Of(data).Table;
            BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(table), (ushort)(percent != 0 ? percent : now.Percent));
            for (int i = 0; i < 9; i++)
            {
                int before = now.Caps?[i] ?? 100, after = caps?[i] ?? before;
                code[table + 2 + i] = (byte)after;
                if (before != after)
                    changes.Add(new Gen5Change("Tope de nivel", i == 8 ? "Hasta ganar la Liga" : $"Con {i} medallas", now.Caps is null ? 0 : before, after));
            }
            code.CopyTo(Battle(), at);
            if (percent != 0)
                changes.Add(new Gen5Change("Mecánicas", "Experiencia de los combates (%)", now.Percent, percent));
        }
        if (caps is not null || options.EndlessCandy || options.EndlessCure)
            Screen(data, options, caps ?? now.Caps, overlays(data.Profile.TeamScreenOverlay), changes);
        if (options.EndlessRepel)
        {
            if (EndlessProblem(data) is { } missing)
                throw new ArgumentException("Mecánica no disponible: " + missing + ".", nameof(options));
            if (Endless(data).Repel)
                throw new InvalidDataException("Ese ajuste ya está aplicado (repelentes infinitos).");
            foreach (var (id, at) in RepelPlaces(data))
                Nothing.CopyTo(overlays(id), at);
            changes.Add(new Gen5Change("Mecánicas", "Repelentes infinitos", 0, 1));
        }
        return changes;
    }

    // The team screen: whether an item would do something, with the level caps, and the items that are not taken away after using them.
    private static void Screen(Gen5Data data, NdsTweakOptions options, int[]? caps, byte[] overlay, List<Gen5Change> changes)
    {
        var form = OfTeam(data);
        int id = data.Profile.TeamScreenOverlay;
        byte[] original = data.OriginalOverlay(id);
        var (at, code) = Build(data, id, original, form);
        var (candy, _, cure) = Endless(data);
        if (options.EndlessCandy && candy || options.EndlessCure && cure)
            throw new InvalidDataException("Ese ajuste ya está aplicado (" + (options.EndlessCandy && candy ? "caramelo infinito" : "cura infinita") + ").");
        for (int i = 0; i < 9; i++)
            code[form.Table + i] = (byte)(caps?[i] ?? 100);
        if (candy || options.EndlessCandy)
            code[form.Table + RarerFrom] = RareCandy;
        if (cure || options.EndlessCure)
            Cures.CopyTo(code, form.Table + RarerFrom + 1);
        code.CopyTo(overlay, at);
        if (options.EndlessCandy)
            changes.Add(new Gen5Change("Mecánicas", "Caramelo Raro infinito", 0, 1));
        if (options.EndlessCure)
            changes.Add(new Gen5Change("Mecánicas", "Curas infinitas", 0, 1));
        if (!candy && !cure && !options.EndlessCandy && !options.EndlessCure)
            return;
        if (EndlessProblem(data) is { } missing)
            throw new ArgumentException("Mecánica no disponible: " + missing + ".", nameof(options));
        int used = UsedUpAt(original);
        Gen5SinglePurchase.Link(overlay, used + 2, (at + (data.Profile.Sequel ? SequelUsed : BlackUsed), false));
        overlay[used + 6] = 0x08;
        overlay[used + 7] = 0xBD;
    }

    // The new routine with the calls of this game; it is never longer than the original code.
    private static (int At, byte[] Code) Build(Gen5Data data, int overlay, byte[] original, Form form)
    {
        int start = Gen5SinglePurchase.Find(original, form.Original);
        byte[] arm9 = data.ReadArm9();
        int story = Gen5SinglePurchase.Find(arm9, Story), flagged = Gen5SinglePurchase.Find(arm9, Flagged), prepared = Gen5SinglePurchase.Find(arm9, Prepared), saved = Gen5SinglePurchase.Find(arm9, Saved);
        if (start < 0 || story < 0 || flagged < 0 || prepared < 0 || saved < 0)
            throw new InvalidDataException(Mismatch);
        uint address = data.OverlayAddress(overlay);
        int memory = (int)(address - Memory);
        var targets = form.Known.ToDictionary(k => k.To, k => Gen5SinglePurchase.Target(original, start + k.At));
        (int, bool) InArm9(int call)
        {
            var (to, arm) = Gen5SinglePurchase.Target(arm9, call);
            return (to - memory, arm);
        }
        int removal = UsedUpAt(original);
        if (form == OfTeam(data))
            targets[Call.Remove] = removal >= 0 ? Gen5SinglePurchase.Target(original, removal + 16) : throw new InvalidDataException(Mismatch);
        targets[Call.Events] = InArm9(story + 2);
        targets[Call.EventsOf] = InArm9(flagged + 2);
        targets[Call.Flag] = InArm9(story + 8);
        targets[Call.Progress] = InArm9(prepared);
        targets[Call.Badges] = InArm9(prepared + 16);
        if (targets[Call.Flag] != InArm9(flagged + 10))
            throw new InvalidDataException(Mismatch);
        if (targets.TryGetValue(Call.Most, out var most))
        {
            // «Experience at level 100» jumps to the function of the ARM9 whose address it keeps at its end.
            if (most.To < 0 || most.To + 0x18 > original.Length || !original.AsSpan(most.To, 14).SequenceEqual(Convert.FromHexString("0349021C9089515C024B64221847")))
                throw new InvalidDataException(Mismatch);
            targets[Call.AtLevel] = ((int)(BinaryPrimitives.ReadUInt32LittleEndian(original.AsSpan(most.To + 0x14)) - 1 - address), false);
        }
        byte[] code = Convert.FromHexString(form.Code), whole = (byte[])original.Clone();
        code.CopyTo(whole, start);
        foreach (var (at, to) in form.Calls)
            Gen5SinglePurchase.Link(whole, start + at, targets[to]);
        // The routine of the team screen keeps before its table where the ARM9 has the save.
        if (form == OfTeam(data))
            arm9.AsSpan(saved + 0x1C, 4).CopyTo(whole.AsSpan(start + form.Table - 4));
        return (start, whole[start..(start + code.Length)]);
    }
}
