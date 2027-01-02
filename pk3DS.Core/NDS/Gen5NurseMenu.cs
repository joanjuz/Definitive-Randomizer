#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// When the player tells the nurse of the Pokémon Center that the team does not need to rest, she also offers to remember a move, change a nickname or
/// change a nature. The first two open the screens the game already has. The nature is a byte of its own in these games: one command of the scripts that
/// no script uses gets a short routine that writes it and works the stats out again.
/// </summary>
internal static class Gen5NurseMenu
{
    internal const int Price = 3000;
    private const int NatureCommand = 0x119, EditCommand = 0x111, Remember = 1, Rename = 2, Nature = 3;
    private const ushort Choice = 0x802B, Slot = 0x802C, Result = 0x802D, Up = 0x802E, Down = 0x802F;
    private static readonly byte[] Mark = "NMNU"u8.ToArray();

    private const int Anything = 0, FirstService = 1, Which = 4, Egg = 5, NoMoves = 6, NoMoney = 7, More = 8, Less = 9, Done = 10, FirstStat = 11, Nothing = 16;
    private static readonly string[] Lines =
    [
        "Is there anything else I can do\\xFFFEfor your Pokémon?", "Remember a move", "Change a nickname", "Change a nature", "Which Pokémon will it be?",
        "I’m sorry, I can’t do that\\xFFFEfor an Egg.", "That Pokémon has no moves\\xFFFEto remember.", "It costs $3,000.\\xFFFEYou don’t have enough money.",
        "It costs $3,000.\\xFFFEWhich stat should grow more?", "And which one should grow less?\\xFFFEThe same one makes the nature neutral.", "All done!\\xFFFEYour Pokémon’s nature has changed.",
        "Attack", "Defense", "Speed", "Sp. Atk", "Sp. Def", "No, thanks",
    ];

    // The unused command and the one that writes a contest stat, whose calls the new routine needs; the calls and the addresses change with the game.
    private const string Unused = "F8B5061C0D1C????????041C301C291C????????071C301C291C????????061C281C391C9522????????0004020C05487100405A824201D1012000E0002020800020F8BD????????";
    private const string Edit = "F8B5061C0D1C????????071C301C291C????????041C301C291C????????1049061C00239A00885A844214D10D48805A86420ED8281C391C00AA????????012807D10098211C321C????????0098????????0020F8BD";
    private const string Routine = "F8B5061C0D1C00000000071C301C291C00000000041C281C391C00AA00000000012807D100987021221C00000000009800000000" + "0020F8BD";
    // «No» at the counter: the goodbye, and the end of the script.
    private const string Goodbye = "0400????????1E00060000000400????????30002F000200";

    private static int TextFile(Gen5Data data) => data.Profile.Sequel ? 512 : 346;
    internal static int Overlay(Gen5Data data) => data.Profile.Sequel ? 12 : 10;
    internal static bool Has(NdsTweakOptions o) => o.RememberMoves || o.RenameInMenu || o.ChangeNature;

    /// <summary>Why the nurse of this game cannot do it, or null.</summary>
    internal static string? Problem(Gen5Data data)
    {
        const string other = "el guion de la enfermera no es el esperado";
        try
        {
            byte[] code = data.OriginalOverlay(Overlay(data));
            int at = Single(code, Unused), edit = Single(code, Edit);
            if (at < 0 || edit < 0)
                return "el código de los guiones no es el esperado";
            // Both are in the table of commands, at their numbers.
            uint address = data.OverlayAddress(Overlay(data));
            int entry = Position(code, address + (uint)at + 1), other1 = Position(code, address + (uint)edit + 1);
            if (entry < 0 || entry - other1 != (NatureCommand - EditCommand) * 4)
                return "el código de los guiones no es el esperado";
            return Nurse(data.CopyNarc(Gen5Profile.Scripts).Files) is { } && data.CopyNarc(Gen5Profile.TextStory).Files.Count > TextFile(data) ? null : other;
        }
        catch (InvalidDataException)
        {
            return other;
        }
    }

    internal static IEnumerable<Gen5Change> Apply(Gen5Data data, NdsTweakOptions options, IReadOnlyList<byte[]> scripts, Action<int, byte[]> replace, Func<int, byte[]> overlay, Dictionary<string, byte[]> files)
    {
        if (Problem(data) is { } problem)
            throw new ArgumentException("Mecánica no disponible: " + problem + ".", nameof(options));
        var (file, call) = Nurse(scripts) ?? throw new InvalidDataException("El guion del Centro Pokémon ya está cambiado o no es el del juego.");
        byte[] script = scripts[file];
        int target = call + 6 + BinaryPrimitives.ReadInt32LittleEndian(script.AsSpan(call + 2)), goodbye = target, line;
        bool[] on = [false, options.RememberMoves, options.RenameInMenu, options.ChangeNature];
        if (target >= 8 && script.AsSpan(target - 4, 4).SequenceEqual(Mark))
        {
            // She already offers something: the menu is written again with everything.
            goodbye = BinaryPrimitives.ReadInt32LittleEndian(script.AsSpan(target - 8));
            line = BinaryPrimitives.ReadUInt16LittleEndian(script.AsSpan(target + 4)) - Anything;
            for (int at = target + 19; BinaryPrimitives.ReadUInt16LittleEndian(script.AsSpan(at)) == 0xAF; at += 8)
                if (BinaryPrimitives.ReadUInt16LittleEndian(script.AsSpan(at + 6)) is > 0 and <= Nature and var had)
                    on[had] = true;
            script = script[..(target - 8)];
        }
        else
        {
            var text = data.CopyNarc(Gen5Profile.TextStory);
            line = Gen5Text.Read(text.Files[TextFile(data)]).Count;
            text.Files[TextFile(data)] = Gen5Text.Add(text.Files[TextFile(data)], Lines);
            files[data.PathOf(Gen5Profile.TextStory)] = text.Write();
        }
        int start = (script.Length + 3 & ~3) + 8;
        byte[] body = Body(data.Profile.Sequel, on, line, start, goodbye), result = new byte[start + body.Length];
        script.CopyTo(result, 0);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(start - 8), goodbye);
        Mark.CopyTo(result, start - 4);
        body.CopyTo(result, start);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(call + 2), start - call - 6);
        replace(file, result);
        if (on[Nature])
            NatureRoutine(data.OriginalOverlay(Overlay(data)), overlay(Overlay(data)));
        if (options.RememberMoves)
            yield return new Gen5Change("Mecánicas", "La enfermera recuerda movimientos", 0, 1);
        if (options.RenameInMenu)
            yield return new Gen5Change("Mecánicas", "La enfermera cambia motes", 0, 1);
        if (options.ChangeNature)
            yield return new Gen5Change("Mecánicas", "La enfermera cambia la naturaleza (₽)", 0, Price);
    }

    private static void NatureRoutine(byte[] original, byte[] code)
    {
        int at = Single(original, Unused), edit = Single(original, Edit);
        byte[] routine = Convert.FromHexString(Routine);
        var value = Gen5SinglePurchase.Target(original, edit + 6); var member = Gen5SinglePurchase.Target(original, edit + Edit.IndexOf("00AA", StringComparison.Ordinal) / 2 + 2);
        var write = Gen5SinglePurchase.Target(original, edit + Edit.IndexOf("321C", StringComparison.Ordinal) / 2 + 2); var stats = Gen5SinglePurchase.Target(original, edit + Edit.IndexOf("0098????", StringComparison.Ordinal) / 2 + 2);
        byte[] whole = (byte[])original.Clone();
        routine.CopyTo(whole, at);
        foreach (var (place, to) in new[] { (6, value), (16, value), (28, member), (42, write), (48, stats) })
            Gen5SinglePurchase.Link(whole, at + place, to);
        var ready = whole.AsSpan(at, routine.Length);
        if (!code.AsSpan(at, routine.Length).SequenceEqual(original.AsSpan(at, routine.Length)) && !code.AsSpan(at, routine.Length).SequenceEqual(ready))
            throw new InvalidDataException("Otra modificación ocupa la orden de la naturaleza.");
        ready.CopyTo(code.AsSpan(at));
    }

    private static int Single(byte[] data, string pattern) => NdsQuickCenter.Find(data, pattern) is [var one] ? one : -1;

    private static int Position(byte[] code, uint word)
    {
        int found = -1;
        for (int i = 0; i + 4 <= code.Length; i += 4)
            if (BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(i)) == word)
            {
                if (found >= 0)
                    return -1;
                found = i;
            }
        return found;
    }

    // The file of the nurse, the only one that heals with the machine, and where it calls the goodbye after «No».
    private static (int File, int Call)? Nurse(IReadOnlyList<byte[]> scripts)
    {
        (int, int)? one = null;
        for (int i = 0; i < scripts.Count; i++)
        {
            if (Single(scripts[i], Goodbye) is not (>= 0 and var at) || Single(scripts[i], "1E00100000003D0000040700000000000400") < 0 && Single(scripts[i], "1E00100000001E0004000000") < 0)
                continue;
            if (one is not null)
                return null;
            one = (i, at + 12);
        }
        return one;
    }

    private static byte[] Body(bool sequel, bool[] on, int line, int start, int goodbye)
    {
        var code = new List<byte>();
        var labels = new Dictionary<string, int>();
        var jumps = new List<(int At, string Label)>();
        void Put(params int[] words)
        {
            foreach (int word in words)
            {
                code.Add((byte)word);
                code.Add((byte)(word >> 8));
            }
        }
        void Go(string label)
        {
            Put(0x1E);
            jumps.Add((code.Count, label));
            code.AddRange(new byte[4]);
        }
        void If(int variable, int value, string label)
        {
            Put(0x19, variable, value, 0x1F);
            code.Add(1);
            jumps.Add((code.Count, label));
            code.AddRange(new byte[4]);
        }
        void Ask(int message) => Put(0x3D, 0x400, line + message, 0, 0);
        void Close() => Put(0x3E);
        void Say(int message)
        {
            Ask(message);
            Put(0x32);
            Close();
            Go("menu");
        }
        // A list at the right of the screen; B answers 0xFFFE.
        void List(ushort variable, IEnumerable<(int Line, int Value)> options, string cancel)
        {
            Put(0xB2);
            code.AddRange([0x1F, 0x01, 0x00, 0x00, 0x01]);
            Put(variable);
            foreach (var (text, value) in options)
                Put(0xAF, line + text, 0xFFFF, value);
            Put(0xB0);
            if (cancel.Length == 0)
                return;
            If(variable, 0xFFFE, cancel);
            If(variable, 0xFFFD, cancel);
        }
        void Choose()
        {
            Ask(Which);
            Close();
            if (sequel)
                Put(0x107, 0, Result, Slot, 0);
            else
                Put(0x107, Result, Slot, 0);
            If(Result, 0, "menu");
            Put(0x102, Result, Slot);
            If(Result, 1, "egg");
        }

        labels["menu"] = 0;
        Ask(Anything);
        List(Choice, Enumerable.Range(Remember, 3).Where(i => on[i]).Select(i => (FirstService + i - 1, i)).Append((Nothing, 0)), "");
        for (int i = Remember; i <= Nature; i++)
            if (on[i])
                If(Choice, i, "service" + i);
        Close();
        foreach (ushort variable in new[] { Choice, Slot, Result, Up, Down })
            Put(0x28, variable, 0);
        Go("goodbye");
        labels["goodbye"] = goodbye - start;
        if (on[Remember])
        {
            labels["service1"] = code.Count;
            Close();
            Choose();
            Put(sequel ? 0x1D5 : 0x1E8, Result, Slot);
            If(Result, 0, "none");
            Put(sequel ? 0x1D6 : 0x1E9, Result, Slot);
            Go("menu");
            labels["none"] = code.Count;
            Say(NoMoves);
        }
        if (on[Rename])
        {
            labels["service2"] = code.Count;
            Close();
            Choose();
            Put(0x105, Result, Slot, 1);
            Go("menu");
        }
        if (on[Nature])
        {
            labels["service3"] = code.Count;
            Close();
            Put(0xFB, Result, Price);
            If(Result, 0, "poor");
            Choose();
            var stats = Enumerable.Range(0, 5).Select(i => (FirstStat + i, i)).ToArray();
            Ask(More);
            List(Up, stats, "leave");
            Close();
            Ask(Less);
            List(Down, stats, "leave");
            Close();
            // The natures go in the order of what they raise and then of what they lower.
            Put(0x2B, Up, 5);
            Put(0x26, Up, Down);
            Put(NatureCommand, Slot, Up);
            Put(0xFA, Price);
            Put(0xA6, 0x655);
            Say(Done);
            labels["poor"] = code.Count;
            Say(NoMoney);
            labels["leave"] = code.Count;
            Close();
            Go("menu");
        }
        labels["egg"] = code.Count;
        Say(Egg);
        byte[] result = [.. code];
        foreach (var (at, label) in jumps)
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(at), labels[label] - at - 4);
        return result;
    }
}
