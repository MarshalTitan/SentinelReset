using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;

namespace SentinelReset;

// Count each Mini Cactpot board at most once. An addon refresh or reopening
// the plugin during the results screen cannot synthesize another ticket.
internal sealed class TicketVisit
{
    private DateTimeOffset? day;
    private bool playing;
    internal bool Open => day.HasValue;
    internal void Start(DateTimeOffset now) { day = Schedule.Next(Cycle.Daily, default, now); playing = false; }
    internal void Close() { day = null; playing = false; }
    internal bool Finished(DateTimeOffset now, int stage)
    {
        if (!Open) return false;
        if (stage is 1 or 2) playing = true;
        if (stage is not (3 or 4)) return false;
        var valid = playing && day == Schedule.Next(Cycle.Daily, default, now);
        Close();
        return valid;
    }
}

internal sealed partial class Feature
{
    private readonly HashSet<string> previous = [];
    private readonly TicketVisit ticket = new();
    private static readonly string[] Windows = ["ContentsFinder", "ContentsNote", "ContentsTimer", "WeeklyBingo",
        "SatisfactionSupply", "Currency", "FashionCheck", "LotteryDaily"];
    private static readonly AddonEvent[] Events = [AddonEvent.PostSetup, AddonEvent.PostRefresh, AddonEvent.PreFinalize];
    private long lastWake;

    private void Subscribe()
    {
        if (lifecycle == null) return;
        foreach (var kind in Events)
            try { lifecycle.RegisterListener(kind, Windows, Wake); }
            catch (Exception) { /* Keep the bounded periodic checks. */ }
    }
    private void Unsubscribe()
    {
        if (lifecycle == null) return;
        foreach (var kind in Events)
            try { lifecycle.UnregisterListener(kind, Windows, Wake); }
            catch (Exception) { }
    }
    private void Wake(AddonEvent kind, AddonArgs args)
    {
        if (disposed || Book is not { ReadGame: true } j) return;
        if (args.AddonName == "LotteryDaily")
        {
            if (!Live) return;
            var now = Clock();
            if (kind == AddonEvent.PostSetup) ticket.Start(now);
            if (ticket.Open) CheckTicket(j, now);
            if (kind == AddonEvent.PreFinalize) ticket.Close();
        }
        long ms = Environment.TickCount64;
        if (ms - lastWake < 1500) return;
        lastWake = ms;
        readAt = Math.Min(readAt, ms + 250);
    }
    private void CheckTicket(Journal j, DateTimeOffset now)
    {
        try
        {
            if (ticket.Finished(now, ResetReader.LotteryStatus(character)) && j.RecordTicket(now)) SaveSoon();
        }
        catch (Exception) { ticket.Close(); }
    }

    private Observation? LiveStatus(Entry row, Journal j, DateTimeOffset now) =>
        !row.Custom && j.ReadGame && reading != null && reading.Current(row.Cycle, j.Region, now) &&
            reading.Tasks.TryGetValue(row.Name, out var status) ? status : null;

    private bool Unavailable(Entry row, Journal j, DateTimeOffset now) =>
        LiveStatus(row, j, now)?.State == Evidence.Locked;
}
