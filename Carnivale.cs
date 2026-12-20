using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SentinelReset;

internal static class Carnivale
{
    internal const string Channel = "Sentinel.SentinelAzure.Progress.v1";
    private static readonly string[] Tiers = ["Novice", "Moderate", "Advanced"];
    internal static readonly string[] Tasks = Tiers.Select(t => "Masked Carnivale · " + t).ToArray();
    internal static bool Matches(Entry row) => !row.Custom && row.Cycle == Cycle.Weekly &&
        row.Duty == 0 && row.Target == 1 && Tasks.Contains(row.Name);

    // Only project the fields needed here. The provider's spellbook, queue, hints
    // and character key are never copied into the journal or shared with Duo.
    private sealed record Snapshot(int Version, string? CharacterKey, long ObservedUnix, Stage?[]? Weekly);
    private sealed record Stage(string? Name, uint Id, bool? Done);
    private static readonly JsonSerializerOptions Options = new() { MaxDepth = 24, AllowDuplicateProperties = false };

    internal static void Read(Reading sample, Journal journal, ulong character, Func<string?>? fetch)
    {
        if (fetch == null || character == 0 || !journal.ReadGame || !journal.Active().Any(Matches)) return;
        var now = sample.At;
        var start = Schedule.Next(Cycle.Weekly, journal.Region, now).AddDays(-7);
        // The client's weekly flags may be retained briefly across the cutoff.
        if (now < start.AddSeconds(30)) return;
        string? raw;
        try { raw = fetch(); }
        catch (Exception) { return; } // Optional provider may unload between discovery and invocation.
        if (raw is not { Length: > 2 and <= 262144 }) return;
        Snapshot? data;
        try { data = JsonSerializer.Deserialize<Snapshot>(raw, Options); }
        catch (JsonException) { return; }
        if (data is not { Version: 1, Weekly: { Length: 3 } stages } ||
            data.ObservedUnix < start.AddSeconds(30).ToUnixTimeSeconds() ||
            data.ObservedUnix > now.ToUnixTimeSeconds() ||
            data.ObservedUnix <= now.ToUnixTimeSeconds() - 30) return;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"SentinelAzure/{character:X16}")));
        if (!string.Equals(data.CharacterKey, key, StringComparison.Ordinal)) return;

        // Each weekly reward belongs to a difficulty, not a lifetime stage clear.
        // Validate the complete set before offering any of its flags for credit.
        var ids = new HashSet<uint>();
        var statuses = new Dictionary<string, Observation>();
        foreach (var stage in stages)
        {
            if (stage is not { Id: > 0 and <= 255, Name: { Length: > 0 and <= 160 } name } ||
                !ids.Add(stage.Id) || name.Any(char.IsControl)) return;
            int index = Array.FindIndex(Tiers, t => name.StartsWith($"{t} · #{stage.Id} ", StringComparison.Ordinal));
            if (index < 0) return;
            var state = stage.Done switch { true => Evidence.Complete, false => Evidence.Incomplete, null => Evidence.Unknown };
            var detail = "Azure · " + name[(Tiers[index].Length + 3)..];
            if (!statuses.TryAdd(Tasks[index], new Observation(detail, state, data.ObservedUnix))) return;
        }
        foreach (var row in journal.Active())
            if (Matches(row)) sample.Tasks[row.Name] = statuses[row.Name];
    }
}
