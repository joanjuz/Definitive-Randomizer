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
        Retry = 346, Wild = 401, SpecialWild = 402, FirstBattle = 403, ByVersion = 840, SeenEntry = 1132, ChosenSpecies = 995, SpecialGift = 1214;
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

    /// <summary>
    /// A place of the script that names a species: a battle, the cry before it, the checks that go with it, an egg or a gift. Their order is the same
    /// before and after any change, because what the starters add is left out.
    /// </summary>
    internal sealed record Spot(int Species, bool Battle, bool Gift, bool Egg, UnityValue? Argument, UnityValue? LevelArgument, int Level, UnityValue Label, int Index);

    internal IReadOnlyList<Spot> Spots()
    {
        var spots = new List<Spot>();
        foreach (var (label, index, a) in All())
        {
            if (label["Label"].Text.StartsWith("dr_", StringComparison.Ordinal))
                continue;
            int id = Id(a);
            void Add(int at, bool battle = false, bool gift = false, bool egg = false, int level = 0)
            {
                if (at < a.Count && IsNumber(a[at]))
                    spots.Add(new(Value(a[at]), battle, gift, egg, a[at], level > 0 && level < a.Count && IsNumber(a[level]) ? a[level] : null, level > 0 && level < a.Count && IsNumber(a[level]) ? Value(a[level]) : 0, label, index));
            }
            if (BattleCommands.Contains(id)) Add(1, battle: true, level: 2);
            else if (id is Voice or SeenEntry) Add(1);
            else if (id is Retry or ByVersion) for (int i = 1; i <= 3; i++) Add(i);
            else if (id == AddEgg) Add(1, gift: true, egg: true);
            else if (id == ExtraName) Add(2);
            else if (id == AddPokemon) Add(1, gift: true, level: 2);
            else if (id == SpecialGift && Special[Value(a[1])] is var gift) spots.Add(new(gift.Species, false, true, false, null, null, gift.Level, label, index));
        }
        return spots;
    }

    internal void SetSpecies(int spot, int species) => Change(spot, species, null);
    internal void SetLevel(int spot, int level) => Change(spot, null, level);
    private void Change(int spot, int? species, int? level)
    {
        var s = Spots()[spot];
        if (s.Argument is null)
        {
            // The special gifts of the game always give the same Pokémon: an ordinary one takes their place.
            var a = Args(s.Label["Commands"].Items[s.Index]);
            Replace(s.Label, s.Index, Make((Command, AddPokemon), (Number, species ?? s.Species), (Number, level ?? s.Level), (Number, 0), (a[2]["argType"].Int, a[2]["data"].Int)));
            return;
        }
        if (species is { } now) Set(s.Argument, now);
        if (level is { } at && s.LevelArgument is { } argument) Set(argument, at);
    }

    /// <summary>Commands or labels in plain text, for checks.</summary>
    internal IEnumerable<string> Dump(string[] wanted) => table["Scripts"].Items.Where(s => wanted.Any(w => s["Label"].Text.StartsWith(w, StringComparison.Ordinal)) || s["Commands"].Items.Any(c => Args(c).Count > 0 && wanted.Contains(Id(Args(c)).ToString())))
        .Select(s => s["Label"].Text + ": " + string.Join("; ", s["Commands"].Items.Select(Args).Where(a => a.Count > 0 && (s["Label"].Text.StartsWith("dr_", StringComparison.Ordinal) || Id(a) is AddPokemon or CallIf or FirstNumber or ExtraName)).Select(a =>
            Id(a) + "(" + string.Join(",", a.Items.Skip(1).Select(x => x["argType"].Int switch { Number => Value(x).ToString(), Work => "@" + x["data"].Int, Text => table["StrList"][x["data"].Int].Text, _ => "?" })) + ")")));

    // ---- trades ----------------------------------------------------------------------------------------------------------------
    /// <summary>The comparison after reading which Pokémon was chosen: "not equal to the species" or, when any is good, "equal to 0" (an egg).</summary>
    private UnityValue TradeCheck()
    {
        var all = All().ToArray();
        int at = Array.FindIndex(all, c => Id(c.Args) == ChosenSpecies);
        if (at < 0 || at + 1 >= all.Length || all[at + 1].Args is not { Count: 5 } check || Id(check) != CallIf || check[1]["data"].Int != all[at].Args[3]["data"].Int || !IsNumber(check[3]))
            throw new InvalidDataException("El guion del intercambio no tiene la forma esperada.");
        return check;
    }
    /// <summary>The species the trade asks for, or 0 when any is good.</summary>
    internal int TradeAsks() => TradeCheck() is var c && table["StrList"][c[2]["data"].Int].Text == "NE" ? Value(c[3]) : 0;
    internal void SetTradeAsks(int species)
    {
        var check = TradeCheck();
        check[2]["data"].Int = String(species == 0 ? "EQ" : "NE");
        Set(check[3], species);
    }

    // ---- items -----------------------------------------------------------------------------------------------------------------
    internal IEnumerable<(int Item, Action<int> Set)> Items() => LabeledItems().Select(i => (i.Item, i.Set));
    /// <summary>The items with the label of the script that gives each one: the objects of the maps name it.</summary>
    internal IEnumerable<(string Label, int Item, Action<int> Set)> LabeledItems()
    {
        foreach (var (label, index, a) in All())
        {
            if (Id(a) == FieldItem && IsNumber(a[1]))
                yield return (label["Label"].Text, Value(a[1]), v => Set(a[1], v));
            // A hidden item: the first command of its label loads the item.
            else if (index == 0 && Id(a) == Load && label["Label"].Text.StartsWith("ev_hide_item_", StringComparison.Ordinal) && IsNumber(a[2]))
                yield return (label["Label"].Text, Value(a[2]), v => Set(a[2], v));
        }
    }

    // ---- legendary Pokémon and training -------------------------------------------------------------------------------------------
    private const int Jump = 24, JumpIf = 32, SetFlag = 41, ClearFlag = 43, JumpIfFlag = 45, Flag = 3;
    private const int Pillar = 84, PillarAgain = 5, PillarCaught = 308, Volcano = 90;     // the state of Spear Pillar and of Heatran's chamber
    private (UnityValue Label, int Index, UnityValue Args) Lost(int flag, int command) =>
        All().SingleOrDefault(c => Id(c.Args) == command && c.Args[1]["argType"].Int == Flag && c.Args[1]["data"].Int == flag && c.Label["Label"].Text.EndsWith("_capture_ng", StringComparison.Ordinal));
    internal bool LegendReturns(int flag) => Lost(flag, ClearFlag).Label is not null;

    /// <summary>
    /// When a legendary Pokémon is not caught, its script raises a flag that only winning the League lowers. Now it lowers it at once, and leaves the
    /// place as the League would: the Pokémon is there again when the player comes back.
    /// </summary>
    internal void LetLegendReturn(int flag)
    {
        if (LegendReturns(flag))
            return;
        var (label, index, args) = Lost(flag, SetFlag);
        if (label is null)
            throw new InvalidDataException("El guion del legendario no tiene la forma esperada.");
        args[0]["data"].Int = ClearFlag;
        string name = table["m_Name"].Text;
        if (name == "d16r0103")
            Insert(label, index + 1, [Make((Command, Load), (Work, Volcano), (Number, 1))]);
        if (name is not ("d05r0114" or "d05r0115"))
            return;
        // Dialga or Palkia: the map only prepares the second meeting in the state that the League sets.
        string scene = (name == "d05r0114" ? "ev_ad" : "ev_bd") + "05r0114_flag_change_scene_0";
        var place = table["Scripts"].Items.Single(s => s["Label"].Text == scene + "4");
        int last = place["Commands"].Items.FindLastIndex(c => Args(c).Count > 1 && Id(Args(c)) == Jump);
        Args(place["Commands"].Items[last])[1]["data"].Int = String(scene + "5");
        Insert(place, last, [Make((Command, JumpIfFlag), (Flag, PillarCaught), (Text, String(scene + "4_end"))), Make((Command, Load), (Work, Pillar), (Number, PillarAgain))]);
    }

    // ---- events and days ---------------------------------------------------------------------------------------------------------------
    private const int HasItem = 192, TimeZone = 554, WeekDay = 658, GiftSent = 731, OtherSave = 1027;
    private const int OakLetter = 452, MemberCard = 454, CardSent = 275, LetterSent = 276, Friday = 5, Night = 3;
    /// <summary>The questions about another save, a gift of the Internet, the day or the hour, with the variable of the answer and the one wanted.</summary>
    private IEnumerable<(UnityValue Label, int Index, UnityValue Answer, int Wanted)> Questions(bool day) => All().Select(c => (c.Label, c.Index, c.Args, Id: Id(c.Args))).Where(c => day
            ? c.Id is WeekDay or TimeZone
            : c.Id == OtherSave || c.Id == GiftSent && c.Args[1]["argType"].Int == Work && c.Args[1]["data"].Int is CardSent or LetterSent || c.Id == HasItem && IsNumber(c.Args[1]) && Value(c.Args[1]) is OakLetter or MemberCard)
        .Select(c => (c.Label, c.Index, c.Args[c.Id is GiftSent ? 2 : c.Id is HasItem ? 3 : 1], c.Id switch { WeekDay => Friday, TimeZone => Night, _ => 1 }));
    internal bool Asks(bool day) => Questions(day).Any();
    /// <summary>The answer is written in its variable instead of being asked: the rest of the script, with what the story wants, stays.</summary>
    internal void AnswerYes(bool day)
    {
        foreach (var (label, index, answer, wanted) in Questions(day).ToArray())
            Replace(label, index, Make((Command, Load), (Work, answer["argType"].Int == Work ? answer["data"].Int : throw new InvalidDataException("El guion del evento no tiene la forma esperada.")), (Number, wanted)));
    }

    private (UnityValue Label, int Index, UnityValue Args) LevelCheck() =>
        All().SingleOrDefault(c => c.Label["Label"].Text == "ev_d31r0101_tokkun_02_00" && Id(c.Args) == JumpIf && IsNumber(c.Args[3]) && Value(c.Args[3]) == 100);
    internal bool TrainsAtAnyLevel => LevelCheck().Label is null;
    internal void TrainAtAnyLevel()
    {
        if (LevelCheck() is { Label: { } label, Index: var index })
            label["Commands"].Items.RemoveAt(index);
    }

    // ---- the Pokémon Center ---------------------------------------------------------------------------------------------------------
    private const int Heal = 480, PlaySound = 109, IfFlag = 46, Pokerus = 69, Message = 70, WaitKey = 78;
    private UnityValue Commands(string label) => table["Scripts"].Items.SingleOrDefault(s => s["Label"].Text == label)?["Commands"] ?? throw new InvalidDataException("El guion del Centro Pokémon no tiene la forma esperada.");
    internal bool HealsAtOnce => Commands("_pc_kaifuku_yes").Items.Select(Args).FirstOrDefault(a => a.Count > 0) is { } first && Id(first) == Heal;
    /// <summary>
    /// The nurse heals the team as soon as the player says yes, with the same command and sound as always, and says goodbye. What is between them (the
    /// Poké Balls on the machine, the bows and three messages) goes away. Waking up there after losing has labels of its own and is not touched.
    /// </summary>
    internal void HealAtOnce()
    {
        if (HealsAtOnce)
            return;
        var yes = Commands("_pc_kaifuku_yes");
        if (yes.Items.Select(Args).Count(a => a.Count > 0 && Id(a) == Jump) != 2 || !All().Any(c => Id(c.Args) == IfFlag && c.Label["Label"].Text == "_pc_kaifuku_yes"))
            throw new InvalidDataException("El guion del Centro Pokémon no tiene la forma esperada.");
        yes.Items.Clear();
        yes.Items.AddRange([Make((Command, Heal)), Make((Command, PlaySound), (Text, String("S_ME051"))), Make((Command, IfFlag), (Flag, Pokerus), (Text, String("ev_pc_pokerus_chk"))), Make((Command, Jump), (Text, String("ev_pc_kaihuku_after")))]);
        foreach (string after in new[] { "ev_pc_kaihuku_after", "gold_pc_kaihuku_02" })
        {
            var list = Commands(after).Items;
            int last = list.FindLastIndex(c => Args(c).Count > 0 && Id(Args(c)) == Message), first = list.FindIndex(c => Args(c).Count > 0 && Id(Args(c)) != JumpIf);
            if (last <= first || !list.Skip(last).Any(c => Args(c).Count > 0 && Id(Args(c)) == WaitKey))
                throw new InvalidDataException("El guion del Centro Pokémon no tiene la forma esperada.");
            list.RemoveRange(first, last - first);
        }
    }

    /// <summary>
    /// A nurse outside a Pokémon Center: she asks, heals and says goodbye with the commands and the messages of the game. The one of the Center also
    /// works the machine of the counter, which is not there.
    /// </summary>
    internal void AddNurse(string label)
    {
        if (table["Scripts"].Items.Any(s => s["Label"].Text == label))
            return;
        var ask = Commands("ev_heal_p01_ask").Items.Where(c => Args(c).Count > 0).ToArray();
        var first = Commands("ev_heal_p01").Items.Where(c => Args(c).Count > 0).ToArray();
        var hello = first.LastOrDefault(c => Id(Args(c)) == Message);
        var bye = Commands("_pc_kaifuku_no").Items.Where(c => Args(c).Count > 0).ToArray();
        if (hello is null || Id(Args(first[0])) != 151 || ask.Length < 3 || Id(Args(ask[0])) != 96 || Id(Args(ask[1])) != JumpIf || Id(Args(ask[2])) != JumpIf || Args(ask[1])[4]["argType"].Int != Text || bye.Length == 0 || Id(Args(bye[0])) != Message)
            throw new InvalidDataException("El guion del Centro Pokémon no tiene la forma esperada.");
        var yes = ask[1].Clone();
        Args(yes)[4]["data"].Int = String(label + "_yes");
        Append(label, [first[0].Clone(), hello.Clone(), ask[0].Clone(), yes, .. ask.Skip(2).Select(c => c.Clone())]);
        Append(label + "_yes", [Make((Command, Heal)), Make((Command, PlaySound), (Text, String("S_ME051"))), .. bye.Select(c => c.Clone())]);
    }
    private void Append(string name, UnityValue[] commands)
    {
        var label = table["Scripts"][0].Clone();
        label["Label"].Text = name;
        label["Commands"].Items.Clear();
        label["Commands"].Items.AddRange(commands);
        table["Scripts"].Items.Add(label);
    }

    // ---- starters ----------------------------------------------------------------------------------------------------------------
    private UnityValue? Added(string prefix, int i) => table["Scripts"].Items.FirstOrDefault(s => s["Label"].Text == $"{prefix}_{i + 1}_{table["m_Name"].Text}");
    private bool Renew(string prefix, int[] species)
    {
        if (Added(prefix, 0) is null)
            return false;
        for (int i = 0; i < 3; i++)
            Set(Args(Added(prefix, i)!["Commands"].Items[0])[2], species[i]);
        return true;
    }
    /// <summary>What each case gives now.</summary>
    internal int[] StarterSpecies() => [.. Starters.Select((s, i) => Added("dr_gift", i) is { } label ? Value(Args(label["Commands"].Items[0])[2]) : s)];

    /// <summary>Gives the new species of the chosen case. The game keeps remembering the case by its original number.</summary>
    internal void StarterGift(int[] starters)
    {
        if (Renew("dr_gift", starters))
            return;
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
            int[] order = [starters[shift], starters[(shift + 1) % 3], starters[(shift + 2) % 3]];
            if (Renew(prefix, order))
                continue;
            var uses = All().Where(c => Id(c.Args) == command).Reverse().ToArray();
            if (uses.Length == 0)
                continue;
            AddLabels(prefix, FreeWork, order);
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
