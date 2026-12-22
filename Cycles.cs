namespace SentinelReset;

public sealed record Completion(Guid Id, string Name, Cycle Cycle, DateTimeOffset End, DateTimeOffset At, string Source);
internal readonly record struct Totals(int Daily, int Days, int Weekly, int Weeks)
{
    internal int Done => Daily + Weekly;
    internal int Count => Days + Weeks;
    internal string Shared => FormattableString.Invariant($"{Daily}|{Days}|{Weekly}|{Weeks}");
}

public sealed partial class Journal
{
    private const int HistoryLimit = 512;
    public List<Completion> History { get; set; } = [];
    public bool ShareDuo { get; set; }
    public int TicketsPlayed { get; set; }
    public DateTimeOffset? TicketDay { get; set; }
    public float OverlayWidth { get; set; } = 430;
    public float OverlayHeight { get; set; } = 237;
    public float? OverlayOpacity { get; set; }
    public bool OverlayMinimized { get; set; }

    // Existing installations have all 22 built-ins, with unique names. Reconcile
    // accidental duplicates once on load. Never merge distinct custom tasks by name.
    internal bool Prepare(DateTimeOffset now)
    {
        bool changed = false;
        var seen = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid>();
        var unique = new List<Entry>();
        History ??= [];
        Expiring ??= [];
        Budget=Math.Clamp(Budget,1,1440);
        foreach (var row in Items ?? [])
        {
            if (row == null || string.IsNullOrWhiteSpace(row.Name)) { changed = true; continue; }
            if (row.Id == Guid.Empty) { row.Id = Guid.NewGuid(); changed = true; }
            var key = row.Custom ? "C" + row.Id.ToString("N") : "B" + row.Name.Trim();
            if (!seen.TryGetValue(key, out var first))
            {
                if (!ids.Add(row.Id)) { row.Id = Guid.NewGuid(); ids.Add(row.Id); changed = true; }
                seen.Add(key, row);
                unique.Add(row);
                continue;
            }
            changed = true;
            if (first.Cycle != row.Cycle) continue;
            if (row.Boundary <= now) Archive(row);
            if (row.Updated is not { } at || at > now || at <= first.Updated) continue;
            if (first.Boundary <= now) Archive(first);
            first.Updated = row.Updated;
            first.Count = row.Count;
            first.Boundary = row.Boundary;
            first.Observed = row.Observed;
        }
        if (!unique.Any(e => e.Name.Equals("Alliance raid rewards", StringComparison.OrdinalIgnoreCase)))
        {
            unique.Add(AllianceTask());
            changed = true;
        }
        foreach (var name in Carnivale.Tasks)
        {
            if (unique.Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
            unique.Add(WeeklyChallenge(name));
            changed = true;
        }
        Items = unique;
        return RollOver(now) || changed;
    }

    private void Archive(Entry row)
    {
        if (row.Boundary is not { } end || row.Updated is not { } at || at >= end ||
            row.Count < Math.Max(1, row.Target) || History.Exists(h => h.End == end &&
                (h.Id == row.Id || (!row.Custom && h.Name == row.Name)))) return;
        Expiring.RemoveAll(x=>x.Task==row.Id && x.End==end);
        var record = new Completion(row.Id, row.Name, row.Cycle, end, at, row.SourceLabel);
        int i = History.FindIndex(h => h.End < end || h.End == end && h.At < at);
        History.Insert(i < 0 ? History.Count : i, record);
        if (History.Count > HistoryLimit) History.RemoveRange(HistoryLimit, History.Count - HistoryLimit);
    }

    internal bool RollOver(DateTimeOffset now, HashSet<string>? pending = null)
    {
        bool changed = false;
        foreach (var row in Items)
        {
            if (row.Boundary is not { } end || end > now) continue;
            if (pending != null && row.Observed && !row.Custom && Reading.Roulettes.ContainsKey(row.Name))
                pending.Add(row.Name);
            Archive(row);
            row.Resume();
            changed = true;
        }
        if (TicketDay <= now) { TicketDay = null; TicketsPlayed = 0; changed = true; }
        return changed;
    }

    internal Totals Counts(DateTimeOffset now)
    {
        int daily = 0, days = 0, weekly = 0, weeks = 0;
        foreach (var row in Items)
        {
            if (!row.Enabled) continue;
            if (row.Cycle is Cycle.Daily or Cycle.Supply)
            {
                days++;
                if (row.Complete(now, Region)) daily++;
            }
            else
            {
                weeks++;
                if (row.Complete(now, Region)) weekly++;
            }
        }
        return new(daily, days, weekly, weeks);
    }

    internal bool RecordTicket(DateTimeOffset now)
    {
        var task = Items.Find(e => e is { Custom: false, Enabled: true, Name: "Mini Cactpot" });
        if (!ReadGame || task == null || task.HasManualOverride(now, Region) || task.Complete(now, Region)) return false;
        RollOver(now);
        var end = Schedule.Next(Cycle.Daily, Region, now);
        if (TicketDay != end) { TicketDay = end; TicketsPlayed = 0; }
        TicketsPlayed = Math.Clamp(TicketsPlayed, 0, 2) + 1;
        if (TicketsPlayed == 3) task.Mark(now, Region, 1, true);
        return true;
    }
}
