#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.BDSP;

/// <summary>An event script. A command is a list of arguments: the first is its number; the others are numbers, variables, flags or texts.</summary>
internal sealed class BdspScript(UnityValue table)
{
    // Kinds of argument.
    private const int Command = 0, Number = 1, Work = 2, Text = 5;
    // Commands, by their number in EvCmdID.
    private const int Return = 29, CallIf = 33, Load = 60, Voice = 112, FieldItem = 187, AddPokemon = 218, AddEgg = 219, ExtraName = 322, FirstName = 323, RivalName = 324, SupportName = 325, FirstNumber = 326,
        Retry = 346, Wild = 401, SpecialWild = 402, FirstBattle = 403, ByVersion = 840, SpecialGift = 1214;
    /// <summary>The scripts of 1.3.0 with a scripted battle, a gift or an egg.</summary>
    internal static readonly HashSet<string> HoldsPokemon = ["d02", "d05r0114", "d05r0115", "d05r0116", "d10r0202", "d10r0301", "d10r0302", "d10r0303", "d10r0401", "d10r0402", "d10r0403", "d10r0501", "d10r0502", "d10r0601", "d10r0902",
        "d16r0103", "d17r0104", "d18", "d20r0106", "d25r0106", "d27r0101", "d28r0103", "d29r0103", "d30r0101", "r209", "c05", "d24r0105", "c05r0901", "t03"];
    // Which Pokémon a special gift gives, its level, and the original species.
    private static readonly Dictionary<int, (int Species, int Level)> Special = new() { [0] = (151, 1), [1] = (385, 5), [2] = (133, 5) };
    private static readonly int[] Starters = [387, 390, 393];
    private const int FreeWork = 240, FreeWork2 = 242; // not used by the three scripts that name or give a starter

    private IEnumerable<(UnityValue Label, int Index, UnityValue Args)> All() =>
        table["Scripts"].Items.SelectMany(s => s["Commands"].Items.Select((c, i) => (s, i, Args(c)))).Where(x => x.Item3.Count > 0);
    // Each command wraps its arguments in a record.
    private static UnityValue Args(UnityValue command) => command.IsList ? command : command["Arg"];
    private static int Id(UnityValue args) => args[0]["data"].Int;
    private static bool IsNumber(UnityValue a) => a["argType"].Int == Number;
    private static int Value(UnityValue a) => (int)BitConverter.Int32BitsToSingle(a["data"].Int);
    private static void Set(UnityValue a, int value) => a["data"].Int = BitConverter.SingleToInt32Bits(value);
    private static readonly HashSet<int> BattleCommands = [Wild, SpecialWild, FirstBattle];

    internal int[] Battles() => [.. All().Where(c => BattleCommands.Contains(Id(c.Args)) && IsNumber(c.Args[1])).Select(c => Value(c.Args[1])).Distinct()];

    /// <summary>The battle, the cry before it and the check that lets it be tried again must name the same species.</summary>
    internal void ReplaceBattle(int old, int now)
    {
        foreach (var (_, _, a) in All().ToArray())
            if (Id(a) is Wild or SpecialWild or FirstBattle or Voice or Retry or ByVersion)
                foreach (var arg in a.Items.Skip(1).Take(Id(a) is ByVersion or Retry ? 3 : 1).Where(x => IsNumber(x) && Value(x) == old))
                    _pending.Add((arg, now));
    }
    private readonly List<(UnityValue Arg, int Value)> _pending = [];
    internal void Apply() { foreach (var (arg, value) in _pending) Set(arg, value); _pending.Clear(); }

    internal (int Species, bool Egg)[] Gifts() => [.. All().Where(c => Id(c.Args) is AddEgg or SpecialGift && IsNumber(c.Args[1])).Select(c => Id(c.Args) == AddEgg ? (Value(c.Args[1]), true) : (Special[Value(c.Args[1])].Species, false)).Distinct()];

    internal void ReplaceGift(int old, int now)
    {
        foreach (var (label, index, a) in All().ToArray())
        {
            int id = Id(a);
            if (id == AddEgg && Value(a[1]) == old)
                _pending.Add((a[1], now));
            else if (id == ExtraName && IsNumber(a[2]) && Value(a[2]) == old)
                _pending.Add((a[2], now));
            else if (id == SpecialGift && Special[Value(a[1])] is var gift && gift.Species == old)
                Replace(label, index, Make((Command, AddPokemon), (Number, now), (Number, gift.Level), (Number, 0), (a[2]["argType"].Int, a[2]["data"].Int)));
        }
    }

    /// <summary>Commands or labels in plain text, for checks.</summary>
    internal IEnumerable<string> Dump(string[] wanted) => table["Scripts"].Items.Where(s => wanted.Any(w => s["Label"].Text.StartsWith(w, StringComparison.Ordinal)) || s["Commands"].Items.Any(c => Args(c).Count > 0 && wanted.Contains(Id(Args(c)).ToString())))
        .Select(s => s["Label"].Text + ": " + string.Join("; ", s["Commands"].Items.Select(Args).Where(a => a.Count > 0 && (s["Label"].Text.StartsWith("dr_", StringComparison.Ordinal) || Id(a) is AddPokemon or CallIf or FirstNumber or ExtraName)).Select(a =>
            Id(a) + "(" + string.Join(",", a.Items.Skip(1).Select(x => x["argType"].Int switch { Number => Value(x).ToString(), Work => "@" + x["data"].Int, Text => table["StrList"][x["data"].Int].Text, _ => "?" })) + ")")));

    // ---- items -----------------------------------------------------------------------------------------------------------------
    internal IEnumerable<(int Item, Action<int> Set)> Items()
    {
        foreach (var (label, index, a) in All())
        {
            if (Id(a) == FieldItem && IsNumber(a[1]))
                yield return (Value(a[1]), v => Set(a[1], v));
            // A hidden item: the first command of its label loads the item.
            else if (index == 0 && Id(a) == Load && label["Label"].Text.StartsWith("ev_hide_item_", StringComparison.Ordinal) && IsNumber(a[2]))
                yield return (Value(a[2]), v => Set(a[2], v));
        }
    }

    // ---- starters ----------------------------------------------------------------------------------------------------------------
    /// <summary>Gives the new species of the chosen case. The game keeps remembering the case by its original number.</summary>
    internal void StarterGift(int[] starters)
    {
        var (label, index, args) = All().Single(c => Id(c.Args) == AddPokemon);
        AddLabels("dr_gift", FreeWork, starters);
        int species = args[1]["data"].Int;
        args[1]["data"].Int = FreeWork;
        if (args[1]["argType"].Int != Work || species == FreeWork)
            throw new InvalidDataException("El guion del inicial no tiene la forma esperada.");
        Insert(label, index, Choose("dr_gift"));
    }

    /// <summary>Texts that name the starter of the player, the rival or the partner.</summary>
    internal void StarterNames(int[] starters)
    {
        // The rival takes the one that beats the player's; the partner, the one that is left.
        foreach (var (command, prefix, shift) in new[] { (FirstName, "dr_first", 0), (RivalName, "dr_rival", 1), (SupportName, "dr_partner", 2) })
        {
            var uses = All().Where(c => Id(c.Args) == command).Reverse().ToArray();
            if (uses.Length == 0)
                continue;
            AddLabels(prefix, FreeWork, [starters[shift], starters[(shift + 1) % 3], starters[(shift + 2) % 3]]);
            foreach (var (label, index, a) in uses)
            {
                Replace(label, index, Make((Command, ExtraName), (Number, Value(a[1])), (Work, FreeWork), (Number, 0), (Number, 0)));
                Insert(label, index, Choose(prefix));
            }
        }
    }

    private UnityValue[] Choose(string prefix) =>
    [
        Make((Command, FirstNumber), (Work, FreeWork2)),
        .. Starters.Select((s, i) => Make((Command, CallIf), (Work, FreeWork2), (Text, String("EQ")), (Number, s), (Text, String($"{prefix}_{i + 1}_{table["m_Name"].Text}")))),
    ];

    private void AddLabels(string prefix, int work, int[] species)
    {
        for (int i = 0; i < 3; i++)
        {
            var label = table["Scripts"][0].Clone();
            label["Label"].Text = $"{prefix}_{i + 1}_{table["m_Name"].Text}";
            label["Commands"].Items.Clear();
            label["Commands"].Items.Add(Make((Command, Load), (Work, work), (Number, species[i])));
            label["Commands"].Items.Add(Make((Command, Return)));
            table["Scripts"].Items.Add(label);
        }
    }

    private int String(string text)
    {
        var list = table["StrList"];
        int at = list.Items.FindIndex(s => s.Text == text);
        if (at >= 0)
            return at;
        var added = list[0].Clone();
        added.Text = text;
        list.Items.Add(added);
        return list.Count - 1;
    }

    private UnityValue Make(params (int Kind, int Value)[] args)
    {
        var command = All().First().Label["Commands"].Items.First(c => Args(c).Count > 0).Clone();
        var list = Args(command);
        var model = list[0].Clone();
        list.Items.Clear();
        foreach (var (kind, value) in args)
        {
            var a = model.Clone();
            a["argType"].Int = kind;
            if (kind == Number)
                Set(a, value);
            else
                a["data"].Int = value;
            list.Items.Add(a);
        }
        return command;
    }

    private static void Replace(UnityValue label, int index, UnityValue command) => label["Commands"].Items[index] = command;
    private static void Insert(UnityValue label, int index, UnityValue[] commands) => label["Commands"].Items.InsertRange(index, commands);
}
