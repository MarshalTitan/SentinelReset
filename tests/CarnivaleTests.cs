using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace SentinelReset;

internal static class CarnivaleTests
{
    private sealed record Stage(string Name, bool? Done, uint Id, string Hint = "Private requirements");
    private static readonly Stage[] Stages =
    [
        new("Advanced · #28 Final act", null, 28),
        new("Novice · #2 Opening act", true, 2),
        new("Moderate · #13 Second act", false, 13)
    ];

    internal static string Snapshot(DateTimeOffset at, ulong id = 1, int version = 1, bool duplicate = false) =>
        JsonConvert.SerializeObject(new
        {
            Version = version,
            CharacterKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"SentinelAzure/{id:X16}"))),
            ObservedUnix = at.ToUnixTimeSeconds(),
            Stages = new[] { 2, 13, 28 }, // Lifetime clears must not earn weekly rewards.
            Weekly = duplicate ? new[] { Stages[0], Stages[1], Stages[1] } : Stages
        });

    internal static void Run(Action<bool, string> check)
    {
        var reset = new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);
        var now = reset.AddMinutes(-1);
        var old = new Journal();
        old.Items.RemoveAll(Carnivale.Matches);
        var custom = new Entry { Name = Carnivale.Tasks[0], Custom = true, Cycle = Cycle.Weekly };
        old.Items.Add(custom);
        check(old.Prepare(now) && !old.Prepare(now) && old.Items.Count(Carnivale.Matches) == 2 &&
            old.Items.Single(e => e.Name == custom.Name) == custom && old.Counts(now).Count == 23,
            "Carnivale migration is idempotent and respects matching custom tasks");

        int reads = 0;
        using var f = new Feature(new Settings(), () => { }) { Clock = () => now };
        f.SelectCharacter(1);
        var j = f.Book!;
        var rows = j.Items.Where(Carnivale.Matches).ToArray();
        var payload = Snapshot(now);
        f.ReadAzure = () => { reads++; return payload; };
        f.Accept(j, new Reading(now), now);
        check(reads == 0 && j.Counts(now).Count == 22 && rows.Length == 3, "Hidden Carnivale rows leave default totals and IPC idle");
        foreach (var row in rows) row.Enabled = true;
        j.ReadGame = false;
        f.Accept(j, new Reading(now), now);
        check(reads == 0, "Game readings opt-out covers Azure");
        j.ReadGame = true;
        var reading = new Reading(now);
        f.Accept(j, reading, now);
        check(reads == 1 && j.Counts(now).Weekly == 1 && rows[0].SourceLabel == "Azure" &&
            reading.Tasks[rows[0].Name].Confirmed && reading.Tasks[rows[1].Name].State == Evidence.Incomplete &&
            reading.Tasks[rows[2].Name].State == Evidence.Unknown,
            "Reordered current Azure stages distinguish true, false and unknown");
        f.Accept(j, new Reading(now.AddSeconds(5)), now.AddSeconds(5));
        check(rows[0].Updated == now && !JsonConvert.SerializeObject(j).Contains("Opening act"),
            "Repeat IPC adds no credits or transient stage text to the journal");
        rows[0].Mark(now, j.Region, 0);
        f.Accept(j, new Reading(now), now);
        check(!rows[0].Complete(now, j.Region) && rows[0].HasManualOverride(now, j.Region), "Manual undo wins over Azure");
        rows[0].Resume();
        f.Accept(j, new Reading(now), now);
        check(rows[0].Complete(now, j.Region) && j.RollOver(reset) && j.Counts(reset).Done == 0 &&
            j.History is [{ Source: "Azure" }] && !j.RollOver(reset), "Tuesday archives each Azure confirmation once");

        now = reset.AddSeconds(40);
        var invalidPayloads = new string?[] { null, "{}", "{bad", new string(' ', 262145), Snapshot(now, 2),
            Snapshot(now, version: 2), Snapshot(now, duplicate: true), Snapshot(now.AddSeconds(1)),
            Snapshot(now.AddSeconds(-30)), Snapshot(reset.AddSeconds(-1)), Snapshot(now).Replace("Advanced", "Novice"),
            Snapshot(now).Replace("#28", "#3"), Snapshot(now).Replace("\"Done\":true", "\"Done\":\"true\""),
            Snapshot(now).Replace("\"Version\":1", "\"Version\":1,\"Version\":1") };
        check(invalidPayloads.All(invalid =>
        {
            var unavailable = new Reading(now);
            Carnivale.Read(unavailable, j, 1, () => invalid);
            return unavailable.Tasks.Count == 0 && !j.Apply(unavailable, now);
        }), "Reject untrusted, stale or conflicting weekly evidence");
        var near = new Reading(reset.AddSeconds(3));
        Carnivale.Read(near, j, 1, () => Snapshot(near.At));
        var late = new Reading(now);
        Carnivale.Read(late, j, 1, () => Snapshot(now.AddSeconds(-10)));
        check(near.Tasks.Count == 0 && late.Tasks.Count == 3 && !j.Apply(late, now.AddSeconds(20)),
            "Post-reset grace and actual observation age both apply");
        var other = new Reading(now);
        other.Progress("Custom deliveries", "12 / 12", true);
        f.ReadAzure = () => throw new InvalidOperationException();
        f.Accept(j, other, now);
        check(j.Counts(now).Weekly == 1 && j.Items.Single(e => e.Name == "Custom deliveries").Complete(now, j.Region),
            "Azure unload does not block independent readings");
        f.SelectCharacter(2);
        var second = f.Book!;
        foreach (var row in second.Items.Where(Carnivale.Matches)) row.Enabled = true;
        f.ReadAzure = () => Snapshot(now);
        f.Accept(second, new Reading(now), now);
        check(second.Counts(now).Done == 0, "An older character's snapshot cannot credit the new journal");
    }
}
