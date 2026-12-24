using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;

/// <summary>
/// Real-file probe for the X/Y integration (Player Level Caps, mints, icons, Persistent Items) on an isolated project copy.
/// It writes only inside the given copy and restores it through the history. Technical evidence, not gameplay.
/// </summary>
internal static class XYIntegrationProbe
{
    private static readonly int[] CapsA = [16, 30, 37, 45, 47, 52, 65, 78, 82, 85];
    private static readonly int[] CapsB = [14, 27, 34, 38, 41, 46, 55, 66, 70, 74];
    private static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    /// <summary>Hashes of every file below the project except the history storage.</summary>
    private static Dictionary<string, string> Snapshot(string root)
    {
        var history = Path.GetFullPath(Path.Combine(root, "3ds-progressive-history.json"));
        return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains("3ds-progressive-history", StringComparison.OrdinalIgnoreCase) && !f.Contains(Path.DirectorySeparatorChar + ".progressive", StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(f).EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
            .Where(f => new FileInfo(f).Length < 64 << 20 || f.Contains("ExeFS", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cro", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(f => Path.GetRelativePath(root, f), f => Hash(File.ReadAllBytes(f)), StringComparer.OrdinalIgnoreCase);
    }

    private static GameProjectSession Open(string root) => GameProjectSession.Open(root, false);

    private static void Step(string root, string step, Action<Action<bool, string>> check, Action<bool, string> outer)
    {
        Console.WriteLine("  · " + step);
        switch (step)
        {
            case "caps":
            {
                var service = new GameXYPlayerCapsService(Open(root)); var p = service.Preview(CapsA); service.Apply(p);
                var s = new GameXYPlayerCapsService(Open(root)).Inspect();
                outer(s.State == Gen6XYPlayerCapsPatch.State.Installed && s.Caps!.SequenceEqual(CapsA), "caps installed with table A");
                break;
            }
            case "caps-update":
            {
                var service = new GameXYPlayerCapsService(Open(root)); service.Apply(service.Preview(CapsB));
                var s = new GameXYPlayerCapsService(Open(root)).Inspect();
                outer(s.State == Gen6XYPlayerCapsPatch.State.Installed && s.Caps!.SequenceEqual(CapsB), "caps updated to table B");
                break;
            }
            case "caps-remove":
            {
                var service = new GameXYPlayerCapsService(Open(root)); service.Apply(service.Preview(null));
                outer(new GameXYPlayerCapsService(Open(root)).Inspect().State == Gen6XYPlayerCapsPatch.State.Original, "caps removed by the service");
                break;
            }
            case "mints":
            {
                var service = new Gen6NatureMintService(Open(root), true); var preview = service.Inspect();
                outer(preview.State == Gen6MintNativeState.Original, "mints admissible before install: " + preview.Report);
                if (preview.State == Gen6MintNativeState.Original) service.Apply(preview);
                outer(new Gen6NatureMintService(Open(root), true).Inspect().State == Gen6MintNativeState.Installed, "mints installed");
                break;
            }
            case "icons":
            {
                var service = new Gen6MintIconService(Open(root)); var preview = Task.Run(() => service.PrepareAsync()).GetAwaiter().GetResult();
                outer(preview.State == Gen6MintNativeState.Original && preview.Proposal is not null, "icons admissible: " + preview.Report);
                if (preview.Proposal is not null) service.Apply(preview);
                break;
            }
            case "pi":
            {
                var state = GameGen6PersistentItemsService.Inspect(Open(root));
                outer(state.Allowed, "Persistent Items admissible: " + state.Reason);
                if (!state.Allowed) break;
                var service = new GameGen6PersistentItemsService(Open(root));
                service.Apply(service.Preview(new Dictionary<string, int> { ["Enable"] = 1 }, [1]));
                outer(GameGen6PersistentItemsService.Inspect(Open(root)).Allowed, "Persistent Items installed and still admissible");
                break;
            }
            case "mega" or "mega-remove":
            {
                bool on = step == "mega"; var service = new GameGen6MegaAbilitySyncService(Open(root));
                service.Apply(service.Preview(new Dictionary<string, int> { ["Enable"] = on ? 1 : 0 }, [1]));
                var state = GameGen6MegaAbilitySyncService.InspectProject(Open(root));
                outer(state.Available && state.Installed == on, "Mega Ability Sync " + (on ? "installed" : "removed") + ": " + state.Text);
                outer(new GameCroIntegrityService(Open(root)).Preview(true).Changes.Count == 0, "CRO hashes and static.crr right after " + step);
                break;
            }
            case "classes":
            {
                // Scramble the class of every third trainer (replacing the file, never writing through a hard link),
                // then restore through the service: every byte must return except nothing else may change.
                var p = Open(root); var reference = p.GameConfiguration.GetGARCReference("trdata");
                string path = Path.Combine(p.GameConfiguration.RomFS, reference.Reference); byte[] before = File.ReadAllBytes(path);
                var records = new pk3DS.Core.CTR.GARC.MemGARC(before).Files;
                for (int id = 3; id < records.Length; id += 3) records[id][1] = (byte)(records[id][1] ^ 0x05);
                byte[] scrambled = GarcTransaction.Build(before, reference, records); File.Delete(path); File.WriteAllBytes(path, scrambled);
                var service = new GameXYTrainerClassService(Open(root)); var proposal = service.Preview();
                outer(proposal.Changes.Count > 0, "class restoration proposes " + proposal.Changes.Count + " changes");
                service.Apply(proposal);
                var restored = new pk3DS.Core.CTR.GARC.MemGARC(File.ReadAllBytes(path)).Files; var scrambledRecords = new pk3DS.Core.CTR.GARC.MemGARC(scrambled).Files;
                byte[] classes = GameXYTrainerClassService.OriginalClasses();
                outer(restored.Skip(1).Select((r, i) => r[1] == classes[i + 1]).All(v => v), "every class is the original one");
                outer(restored.Zip(scrambledRecords).All(z => z.First.Length == z.Second.Length && z.First.Where((b, i) => i != 1 && b != z.Second[i]).Count() == 0), "no byte other than the class changed");
                outer(new GameXYTrainerClassService(Open(root)).Preview().Changes.Count == 0, "restoration is idempotent");
                File.Delete(path); File.WriteAllBytes(path, before);
                break;
            }
            default: throw new ArgumentException("Paso desconocido: " + step);
        }
        // After every step the whole composition is still accredited and the caps state is consistent.
        try { _ = Gen6MintRuntimeDependencies.Capture(Open(root), requireInstalled: false, requireMintTextSlots: false); outer(true, "composition accredited after " + step); }
        catch (Exception e) { outer(false, "composition accredited after " + step + ": " + e.Message); }
        try { _ = new GameXYPlayerCapsService(Open(root)).Inspect(); outer(true, "caps admission after " + step); }
        catch (Exception e) { outer(false, "caps admission after " + step + ": " + e.Message); }
    }

    /// <summary>Applies the steps in order, then undoes every history entry it created (LIFO) and compares all bytes.</summary>
    internal static void Order(string root, string[] steps, Action<bool, string> check)
    {
        Console.WriteLine("Orden: " + string.Join(" → ", steps));
        var before = Snapshot(root);
        int existing = Open(root).History.Read().Entries.Count;
        foreach (string step in steps) Step(root, step, null!, check);
        var session = Open(root);
        var entries = session.History.Read().Entries;
        for (int i = entries.Count - 1; i >= existing; i--)
        {
            string? why = RestorePoints.WhyNot(session.History.StorageDirectory, root, entries[i].Id);
            check(why is null, "undo available: " + entries[i].Action + (why is null ? "" : " — " + why));
            if (why is not null) return;
            RestorePoints.Undo(session.History, root, entries[i].Id);
            session = Open(root);
        }
        var after = Snapshot(root);
        var changed = before.Keys.Where(k => !after.TryGetValue(k, out var h) || h != before[k]).Concat(after.Keys.Where(k => !before.ContainsKey(k))).ToArray();
        check(changed.Length == 0, "LIFO undo restores every byte" + (changed.Length == 0 ? "" : ": " + string.Join(", ", changed.Take(8))));
    }

    /// <summary>Applies the steps without undoing them (the copy keeps the result).</summary>
    internal static void Apply(string root, string[] steps, Action<bool, string> check)
    { foreach (string step in steps) Step(root, step, null!, check); }

    internal static void Inspect(string root)
    {
        var p = Open(root);
        try { var c = Gen6MintRuntimeDependencies.Capture(p, requireInstalled: false); Console.WriteLine("Contrato XY: acreditado · " + GameXYPlayerCapsService.TitleName(c.TitleId)); }
        catch (Exception e) { Console.WriteLine("Contrato XY: RECHAZADO · " + e.Message); }
        try { var s = new GameXYPlayerCapsService(p).Inspect(); Console.WriteLine("Player Level Caps: " + s.State + (s.Caps is null ? "" : " · " + string.Join(",", s.Caps))); }
        catch (Exception e) { Console.WriteLine("Player Level Caps: RECHAZADO · " + e.Message); }
        Console.WriteLine("Mentas: " + new Gen6NatureMintService(p, true).Inspect().State);
        var pi = GameGen6PersistentItemsService.Inspect(p); Console.WriteLine("Persistent Items: " + (pi.Allowed ? pi.State : "RECHAZADO · " + pi.Reason));
        var reminder = Gen6MoveReminderProfile.Inspect(p.GameConfiguration); Console.WriteLine("Recordador: " + (reminder.Allowed ? "acreditado" : "RECHAZADO · " + reminder.Reason));
    }

    /// <summary>Preview-only checks on a project that must not be written: install/update/removal proposals.</summary>
    internal static void PreviewOnly(string root, Action<bool, string> check)
    {
        var p = Open(root); var service = new GameXYPlayerCapsService(p); var state = service.Inspect();
        var install = service.Preview(CapsB); check(install.Files.Count > 0, "update/install proposal builds: " + install.Files.Count + " files");
        if (state.State == Gen6XYPlayerCapsPatch.State.Installed) { var removal = service.Preview(null); check(removal.Files.Count > 0, "removal proposal builds"); var same = service.Preview(state.Caps!); check(same.Files.All(f => !f.Path.EndsWith(".code.bin", StringComparison.OrdinalIgnoreCase)), "same caps leave code.bin unchanged"); }
    }
}
