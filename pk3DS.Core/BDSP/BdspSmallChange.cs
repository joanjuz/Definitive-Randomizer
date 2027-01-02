#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.BDSP;

/// <summary>Changes that are on or off, most of them a few instructions of the program. The names are part of the profiles.</summary>
[Flags]
public enum BdspChange
{
    None = 0,
    NoAffection = 1,
    NoExpShare = 2,
    EndlessMachines = 4,
    FairCapture = 8,
    ShinyUnderground = 16,
    QuickHoney = 32,
    EasyRadar = 64,
    EarlyJudge = 128,
    DisguisedUnderground = 256,
    FastBattles = 512,
    StolenToBag = 1024,
    HiddenPowerType = 2048,
    NoBlur = 4096,
    LegendsReturn = 8192,
    EarlyHyperTraining = 16384,
    UndergroundBike = 32768,
    HardWall = 65536,
    EndlessWall = 131072,
    QuickCenter = 262144,
    NoTrainerBag = 524288,
    EarlyHideaways = 1048576,
    InstantText = 2097152,
    TradesObey = 4194304,
    SecretTrades = 8388608,
    OpenEvents = 16777216,
    AnyDay = 33554432,
}

/// <summary>One of those changes: the mechanic of the window it belongs to, its name and explanation in the window, its line in the history and, when it is in the program, what the instructions of the mod say about it.</summary>
public sealed record BdspSmallChange(BdspChange Key, string Mechanic, string Title, string Help, string History, string ReadMe)
{
    public static IReadOnlyList<BdspSmallChange> All { get; } =
    [
        new(BdspChange.NoAffection, "Battle", "Quitar la mecánica de afecto en combate",
            "Con mucha amistad, tus Pokémon ganan más experiencia, esquivan, aguantan con 1 PS, se curan solos y dan más golpes críticos. Marcado, nada de eso ocurre. La amistad sigue subiendo y las evoluciones por amistad funcionan igual.",
            "Combates sin mecánica de afecto", "el afecto, que deja de actuar en combate"),
        new(BdspChange.NoTrainerBag, "Battle", "Sin mochila contra entrenadores",
            "El menú de los combates contra entrenadores no muestra la mochila, igual que en la Torre Batalla: ni objetos curativos ni potenciadores. Los objetos equipados y los del rival funcionan igual, y contra Pokémon salvajes no cambia nada.",
            "Combates contra entrenadores sin mochila", "la mochila, que no se puede usar contra entrenadores"),
        new(BdspChange.TradesObey, "Obedience", "Los Pokémon intercambiados siempre obedecen",
            "Los que recibes en un intercambio te hacen caso siempre, tengan el nivel que tengan y sin importar cuántas medallas lleves. Así puedes usarlos hasta el tope de nivel que elijas.",
            "Los Pokémon intercambiados siempre obedecen", "la obediencia, que los Pokémon intercambiados mantienen a cualquier nivel"),
        new(BdspChange.SecretTrades, "Trades", "No decir qué Pokémon recibes",
            "El diálogo nombra solo el Pokémon que te piden; el que te dan aparece como «Pokémon» y lo descubres al recibirlo. Vale para todos los idiomas del juego.",
            "Intercambios que no dicen qué Pokémon recibes", ""),
        new(BdspChange.NoExpShare, "Experience", "Quitar el Repartir Experiencia automático",
            "Solo ganan experiencia y puntos de esfuerzo los Pokémon que participan en el combate. Sin marcar, todo el equipo gana la mitad aunque no salga.",
            "Experiencia solo para quien combate", "el reparto de experiencia, que queda solo para quien combate"),
        new(BdspChange.FairCapture, "Catching", "Capturar igual a los Pokémon de más nivel que el tuyo",
            "El juego divide por diez la probabilidad de captura cuando el Pokémon salvaje supera en nivel al tuyo. Marcado, deja de hacerlo.",
            "Captura sin penalización por nivel", "la captura, sin penalización si el salvaje te supera en nivel"),
        new(BdspChange.StolenToBag, "Held", "Lo robado a un Pokémon salvaje va a la bolsa",
            "Si tu Pokémon no llevaba nada y termina el combate con un objeto del salvaje, el objeto pasa a la bolsa y el Pokémon queda libre para robar otro.",
            "Objetos robados a la bolsa", "los objetos robados a Pokémon salvajes, que van a la bolsa"),
        new(BdspChange.FastBattles, "Battle", "Combates al doble de velocidad",
            "Animaciones, mensajes y barras de vida van el doble de rápido. Pulsa la palanca derecha durante un combate para volver a la velocidad normal, y otra vez para acelerar: la elección se guarda con la partida. El sonido suena a su velocidad normal, así que puede quedarse atrás.",
            "Combates al doble de velocidad", "la velocidad de los combates, que es el doble (la palanca derecha, al pulsarla en un combate, la quita y la pone)"),
        new(BdspChange.InstantText, "Text", "Texto instantáneo",
            "Cada línea aparece completa. Vale para la velocidad de texto rápida: elígela en las opciones del juego. Las otras dos siguen igual.",
            "Texto instantáneo con la velocidad rápida", "el texto, que con la velocidad rápida aparece línea a línea de golpe"),
        new(BdspChange.DisguisedUnderground, "Underground", "Ocultar qué Pokémon te espera en el Subsuelo",
            "El Pokémon que ves en la guarida no es el que sale en el combate: se muestra otra especie cualquiera, de tierra o de agua según corresponda. No cambia cuáles pueden salir. Los shiny se muestran tal como son.",
            "Pokémon del Subsuelo con otro aspecto", "el aspecto de los Pokémon de las guaridas, que no es el del combate"),
        new(BdspChange.EarlyHideaways, "Underground", "Todos los Pokémon de las guaridas desde el principio",
            "Cada guarida guarda la mayor parte de sus especies para cuando avanzas en la historia o completas la Pokédex de Sinnoh. Marcado, cualquiera puede salir desde la primera visita, también las evolucionadas. El nivel sigue dependiendo de tus medallas.",
            "Guaridas con todos sus Pokémon desde el principio", ""),
        new(BdspChange.ShinyUnderground, "Underground", "Ver los shiny del Subsuelo antes del combate",
            "En las guaridas, los Pokémon shiny se ven ya con su color. No cambia la probabilidad.", "Shiny visibles en las guaridas del Subsuelo", "los shiny de las guaridas del Subsuelo, que se ven con su color"),
        new(BdspChange.UndergroundBike, "Underground", "Usar la bicicleta en el Subsuelo",
            "Se puede montar en los túneles y las guaridas, no en las bases secretas.", "Bicicleta en el Subsuelo", ""),
        new(BdspChange.LegendsReturn, "Legends", "Los legendarios vuelven hasta que los captures",
            "Si debilitas a Dialga o Palkia, Uxie, Azelf, Heatran, Regigigas, Giratina o Arceus, reaparecen al salir y volver a entrar, sin esperar a ganar otra vez la Liga. Los del Parque Hansa siguen pidiendo otra losa.",
            "Legendarios que reaparecen", ""),
        new(BdspChange.OpenEvents, "Events", "Pokémon de evento sin regalo ni partida de otro juego",
            "La señora y el señor mayor de Pueblo Aromaflor entregan sus Pokémon (Mew y Jirachi en el original) sin partidas de Let's Go ni de Espada o Escudo. Darkrai y Shaymin aparecen sin el Carné Socio ni la Carta Prof. Oak, que se repartieron por internet, y la Flauta Azur de Arceus está en tu habitación sin una partida de Leyendas. Lo que pide la historia sigue igual: ganar la Liga, la Pokédex Nacional y, para Darkrai, ayudar antes al hijo del marinero.",
            "Pokémon de evento siempre disponibles", ""),
        new(BdspChange.AnyDay, "Events", "Encuentros de cierto día u hora, siempre",
            "El Drifloon del Valle Eólico está todos los días, no solo los viernes, y el Rotom de la Vieja Mansión a cualquier hora, no solo de noche. Cada uno se puede combatir una vez al día, como en el original.",
            "Drifloon todos los días y Rotom a cualquier hora", ""),
        new(BdspChange.QuickHoney, "Wild", "Árboles de miel al instante",
            "El Pokémon está listo nada más untar la miel, sin esperar seis horas: vuelve a mirar el árbol. Si no ha acudido ninguno, puedes untar otra vez en lugar de esperar un día.",
            "Árboles de miel sin espera", "los árboles de miel, que no hacen esperar"),
        new(BdspChange.EasyRadar, "Wild", "Poké Radar sin mala suerte",
            "La cadena ya no se corta al azar al vencer o capturar, y el radar se recarga con un solo paso. Sigue cortándose si huyes, sales de la hierba o aparece otra especie.",
            "Poké Radar sin cortes al azar", "el Poké Radar, que no se corta al azar y se recarga con un paso"),
        new(BdspChange.QuickCenter, "Center", "Centro Pokémon sin esperas",
            "La enfermera cura al equipo en cuanto aceptas, con el sonido de siempre pero sin las animaciones ni los mensajes de en medio. El Pokérus y la despedida se conservan.",
            "Centro Pokémon sin esperas", ""),
        new(BdspChange.HardWall, "Digging", "La pared aguanta el doble",
            "Cada golpe la desgasta la mitad, con el pico y con el martillo.", "Pared de excavación con el doble de aguante", "la pared de las excavaciones, que aguanta el doble"),
        new(BdspChange.EndlessWall, "Digging", "La pared nunca se derrumba",
            "Puedes excavar hasta sacarlo todo. Si está marcada, la opción anterior no hace falta.", "Pared de excavación que no se derrumba", "la pared de las excavaciones, que no se derrumba"),
        new(BdspChange.EndlessMachines, "Endless", "MT de uso infinito", "Enseñar un movimiento con una MT ya no la gasta.", "MT que no se gastan", "las MT, que no se gastan"),
        new(BdspChange.EarlyHyperTraining, "Breeding", "Superentrenamiento a cualquier nivel",
            "El entrenador de la Zona de Combate acepta Pokémon de cualquier nivel, aunque en el diálogo siga pidiendo el 100. Las Chapas siguen haciendo falta.", "Superentrenamiento sin límite de nivel", ""),
        new(BdspChange.EarlyJudge, "Info", "Ver los valores individuales en las Cajas desde el principio",
            "El botón + de las Cajas enseña la valoración de cada estadística sin tener que ganarla en la Torre Batalla. Los puntos de esfuerzo ya se ven en la gráfica de los datos del Pokémon.",
            "Valoración de estadísticas desde el principio", "la valoración de las estadísticas en las Cajas, disponible desde el principio"),
        new(BdspChange.HiddenPowerType, "Info", "Mostrar el tipo real de Poder Oculto",
            "En el combate, en los datos y en las Cajas, Poder Oculto aparece con el tipo que tiene para ese Pokémon en lugar de Normal.", "Tipo real de Poder Oculto", "el tipo de Poder Oculto, que se muestra el verdadero"),
        new(BdspChange.NoBlur, "Graphics", "Quitar el desenfoque del fondo", "El mapa se ve nítido también a lo lejos.", "Mapa sin desenfoque", "el desenfoque del mapa, que desaparece"),
    ];

    public static IEnumerable<BdspSmallChange> In(BdspChange changes) => All.Where(c => changes.HasFlag(c.Key));
}

/// <summary>The ones that are in the scripts or in a table instead of in the program.</summary>
internal static class BdspTableChanges
{
    private const string E = BdspProject.Scripts;
    internal const BdspChange All = BdspChange.LegendsReturn | BdspChange.EarlyHyperTraining | BdspChange.UndergroundBike | BdspChange.QuickCenter | BdspChange.EarlyHideaways | BdspChange.SecretTrades | BdspChange.OpenEvents | BdspChange.AnyDay;
    // Where each legendary Pokémon is, and the flag that keeps it away until the League is won again.
    private static readonly (string Script, int Lost)[] Legends =
        [("d05r0114", 1623), ("d05r0115", 1623), ("d05r0116", 1509), ("d16r0103", 1622), ("d17r0104", 1615), ("d20r0106", 1621), ("d28r0103", 1620), ("d29r0103", 1619)];
    private const string Training = "d31r0101", Common = "common_scr";
    // The scripts that ask for the save of another game, for a gift of the Internet, or for the day or the hour.
    private static readonly string[] Events = ["t03", "t01r0202", "d05r0116", "c02", "c02r0401", "d30r0101", "d18", "r224"], Days = ["d02", "d25r0106"];
    // The tunnels and the hideaways; the ones after them are the secret bases.
    private static bool IsTunnel(UnityValue zone) => zone["MapType"].Int == 5 && zone["ZoneID"].Int is >= 508 and <= 617;

    internal static void Apply(BdspTables t, BdspTables original, BdspChange changes)
    {
        if (changes.HasFlag(BdspChange.LegendsReturn))
            foreach (var (script, lost) in Legends)
                foreach (var copy in t.Copies(E, script))
                    new BdspScript(copy).LetLegendReturn(lost);
        foreach (var (change, scripts) in new[] { (BdspChange.OpenEvents, Events), (BdspChange.AnyDay, Days) })
            if (changes.HasFlag(change))
                foreach (string script in scripts)
                    foreach (var copy in t.Copies(E, script))
                        new BdspScript(copy).AnswerYes(change == BdspChange.AnyDay);
        if (changes.HasFlag(BdspChange.EarlyHyperTraining))
            foreach (var copy in t.Copies(E, Training))
                new BdspScript(copy).TrainAtAnyLevel();
        if (changes.HasFlag(BdspChange.UndergroundBike))
            foreach (var zone in t.Table(BdspProject.Settings, "MapInfo")["ZoneData"].Items.Where(IsTunnel))
                zone["Bicycle"].Int = 1;
        if (changes.HasFlag(BdspChange.EarlyHideaways))
            OpenHideaways(t);
        if (changes.HasFlag(BdspChange.SecretTrades))
            BdspTrades.Keep(t, original);
        if (changes.HasFlag(BdspChange.QuickCenter))
            foreach (var copy in t.Copies(E, Common))
                new BdspScript(copy).HealAtOnce();
    }

    private static string[] Hideaways(BdspTables t) => [.. t.Assets(BdspProject.Underground).Where(a => a.StartsWith("UgEncount_", StringComparison.Ordinal))];

    // Every species of the first of the six moments; without a weight for the moment being played, the game would never draw it.
    private static void OpenHideaways(BdspTables t)
    {
        var there = new HashSet<int>();
        foreach (var row in Hideaways(t).SelectMany(a => t.Table(BdspProject.Underground, a)["table"].Items))
        {
            row["zukanflag"].Int = 1;
            there.Add(row["monsno"].Int);
        }
        foreach (var row in t.Table(BdspProject.Underground, "UgPokemonData")["table"].Items.Where(r => there.Contains(r["monsno"].Int)))
            for (int i = 0; i < row["flagrate"].Items.Count && i < 6; i++)
                if (row["flagrate"][i].Int == 0)
                    row["flagrate"][i].Int = BdspData.HideawayWeights[0][i];
    }

    /// <summary>Whether at each of the six moments every species of every hideaway is there and has a weight.</summary>
    internal static bool EveryHideawaySpeciesCanAppear(BdspTables t)
    {
        var weights = t.Peek(BdspProject.Underground, "UgPokemonData")["table"].Items.ToDictionary(r => r["monsno"].Int, r => r["flagrate"].Items);
        return Hideaways(t).SelectMany(a => t.Peek(BdspProject.Underground, a)["table"].Items).All(r => r["zukanflag"].Int == 1 && weights[r["monsno"].Int].Take(6).All(w => w.Int > 0));
    }

    internal static BdspChange Found(BdspTables t, BdspTables original) =>
        (BdspTrades.Keeps(t, original) ? BdspChange.SecretTrades : 0) |
        (Legends.All(l => t.PeekCopies(E, l.Script).All(c => new BdspScript(c).LegendReturns(l.Lost))) ? BdspChange.LegendsReturn : 0) |
        (Events.All(s => t.PeekCopies(E, s).All(c => !new BdspScript(c).Asks(false))) ? BdspChange.OpenEvents : 0) |
        (Days.All(s => t.PeekCopies(E, s).All(c => !new BdspScript(c).Asks(true))) ? BdspChange.AnyDay : 0) |
        (t.PeekCopies(E, Training).All(c => new BdspScript(c).TrainsAtAnyLevel) ? BdspChange.EarlyHyperTraining : 0) |
        (t.Peek(BdspProject.Settings, "MapInfo")["ZoneData"].Items.Where(IsTunnel).All(z => z["Bicycle"].Int == 1) ? BdspChange.UndergroundBike : 0) |
        (Hideaways(t).All(a => t.Peek(BdspProject.Underground, a)["table"].Items.All(r => r["zukanflag"].Int == 1)) ? BdspChange.EarlyHideaways : 0) |
        (t.PeekCopies(E, Common).All(c => new BdspScript(c).HealsAtOnce) ? BdspChange.QuickCenter : 0);
}
