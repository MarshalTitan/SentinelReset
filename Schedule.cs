namespace SentinelReset;

public enum Cycle { Daily, Weekly, Tickets, Fashion, Supply }
public enum Region { NorthAmerica, Europe, Japan, Oceania }

public static class Schedule
{
    public static DateTimeOffset Next(Cycle cycle, Region region, DateTimeOffset clock)
    {
        var utc = clock.ToUniversalTime();
        var midnight = new DateTimeOffset(utc.Date, TimeSpan.Zero);
        DateTimeOffset Daily(int h) => midnight.AddHours(utc.Hour < h ? h : h + 24);
        DateTimeOffset Weekly(DayOfWeek day, int hour)
        {
            var t = midnight.AddDays(((int)day - (int)utc.DayOfWeek + 7) % 7).AddHours(hour);
            return t > utc ? t : t.AddDays(7);
        }
        return cycle switch
        {
            Cycle.Daily => Daily(15),
            Cycle.Supply => Daily(20),
            Cycle.Tickets => region switch
            {
                Region.Europe => Weekly(DayOfWeek.Saturday, 19),
                Region.Japan => Weekly(DayOfWeek.Saturday, 12),
                Region.Oceania => Weekly(DayOfWeek.Saturday, 9),
                _ => Weekly(DayOfWeek.Sunday, 2)
            },
            _ => Weekly(DayOfWeek.Tuesday, 8)
        };
    }
    public static DateTimeOffset Judge(DateTimeOffset now) => Next(Cycle.Fashion, Region.NorthAmerica, now).AddDays(-4);
    public static DateTimeOffset NextLeve(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        return new DateTimeOffset(utc.Date, TimeSpan.Zero).AddHours(utc.Hour < 12 ? 12 : 24);
    }
    public static string Remaining(TimeSpan delta)
    {
        if (delta <= TimeSpan.Zero) return "Now";
        if (delta.TotalMinutes < 1) return "<1 min";
        return delta.Days > 0 ? $"{delta.Days}d {delta.Hours}h {delta.Minutes}m" : $"{delta.Hours}h {delta.Minutes:00}m";
    }
}

public sealed class Entry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public Cycle Cycle { get; set; }
    public bool Pinned { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Custom { get; set; }
    public uint Duty { get; set; }
    public int Minutes {get;set;}=20;
    public DateTimeOffset? PlannedFor {get;set;}
    public int Target { get; set; } = 1;
    public int Count { get; set; }
    public bool Observed { get; set; }
    public DateTimeOffset? Updated { get; set; }
    public DateTimeOffset? Boundary { get; set; }
    public int RemindMinutes { get; set; }
    public DateTimeOffset? AlertedBoundary { get; set; }
    internal bool HasManualOverride(DateTimeOffset now, Region region) =>
        !Observed && Updated <= now && Boundary == Schedule.Next(Cycle, region, now);
    internal bool Due(DateTimeOffset now, Region region)
    {
        if (!Enabled || Locked(now) || RemindMinutes is < 1 or > 1440 || Complete(now, region)) return false;
        var boundary = Schedule.Next(Cycle, region, now);
        return AlertedBoundary != boundary && boundary - now <= TimeSpan.FromMinutes(RemindMinutes);
    }
    internal void Resume()
    {
        Updated = Boundary = null;
        Count = 0;
        Observed = false;
    }
    public int Value(DateTimeOffset now, Region region) =>
        Boundary == Schedule.Next(Cycle, region, now) && Updated is { } at && at <= now &&
        Schedule.Next(Cycle, region, at) == Boundary ? Math.Clamp(Count, 0, Math.Max(1, Target)) : 0;
    public bool Complete(DateTimeOffset now, Region region) => Value(now, region) >= Math.Max(1, Target);
    public bool Locked(DateTimeOffset now) => Cycle == Cycle.Fashion && now < Schedule.Judge(now);
    public void Mark(DateTimeOffset now, Region region, int value, bool observed = false)
    {
        if (Locked(now)) return;
        Count = Math.Clamp(value, 0, Math.Max(1, Target)); Updated = now.ToUniversalTime();
        Boundary = Schedule.Next(Cycle, region, now); Observed = observed;
    }
    internal string SourceLabel => !Observed ? "Manual" : Duty != 0 ? "Duty" : Carnivale.Matches(this) ? "Azure" : "Game";
    public string Source(DateTimeOffset now, Region region)
    {
        if (Updated == null || Updated > now || Boundary != Schedule.Next(Cycle, region, now))
            return Duty == 0 ? "Unconfirmed" : "Awaiting duty";
        return $"{SourceLabel} · {Updated.Value.LocalDateTime:g}";
    }
}

public sealed partial class Journal
{
    private static Entry Task(string name, Cycle cycle, bool pinned = false) => new() { Name = name, Cycle = cycle, Pinned = pinned };
    private static Entry AllianceTask() => new() { Name = "Alliance raid rewards", Cycle = Cycle.Weekly, Enabled = false };
    private static Entry WeeklyChallenge(string name) => new() { Name = name, Cycle = Cycle.Weekly, Enabled = false };
    [Newtonsoft.Json.JsonProperty(ObjectCreationHandling = Newtonsoft.Json.ObjectCreationHandling.Replace)]
    public List<Entry> Items { get; set; } =
    [
        Task("Leveling roulette",Cycle.Daily,true),Task("Trials roulette",Cycle.Daily),
        Task("Alliance raid roulette",Cycle.Daily),Task("Frontline daily challenge",Cycle.Daily),
        Task("Allied society quests",Cycle.Daily),Task("Daily hunt bills",Cycle.Daily),
        Task("Mini Cactpot",Cycle.Daily),Task("Grand Company supply",Cycle.Supply),
        Task("Wondrous Tails pickup",Cycle.Weekly,true),Task("Weekly tomestone cap",Cycle.Weekly,true),
        Task("Raid rewards",Cycle.Weekly),Task("Custom deliveries",Cycle.Weekly),
        Task("Weekly elite bills",Cycle.Weekly),Task("Fashion Report judging",Cycle.Fashion),
        Task("Jumbo Cactpot tickets",Cycle.Tickets),
        Task("Expert roulette",Cycle.Daily),Task("Level cap roulette",Cycle.Daily),
        Task("High-level roulette",Cycle.Daily),Task("Main scenario roulette",Cycle.Daily),
        Task("Normal raid roulette",Cycle.Daily),Task("Guildhest roulette",Cycle.Daily),
        Task("Mentor roulette",Cycle.Daily),AllianceTask(),
        ..Carnivale.Tasks.Select(WeeklyChallenge)
    ];
    public Region Region { get; set; }
    public bool Overlay { get; set; }
    public float X { get; set; } = 54;
    public float Y { get; set; } = 136;
    public int Allowances { get; set; }
    public DateTimeOffset? Sampled { get; set; }
    public bool ReadGame { get; set; } = true;
    public bool ManualAllowances { get; set; }
    public bool GameBalance { get; set; }

    // A manual correction, including Undo, wins for the rest of the cycle. A missing
    // sample is never evidence that an already completed task needs to be undone.
    internal bool Apply(Reading reading, DateTimeOffset now)
    {
        if (!ReadGame) return false;
        bool changed = false;
        foreach (var row in Active())
        {
            if (row.Custom || row.Duty != 0 || row.Target != 1 || row.Locked(now)
                || row.HasManualOverride(now, Region) || row.Complete(now, Region)
                || reading.Status(row, Region, now) is not { Confirmed: true }) continue;
            if (row.Boundary <= now) Archive(row);
            row.Mark(now, Region, 1, true);
            changed = true;
        }
        if (!ManualAllowances && reading.Leves is >= 0 and <= 100 and int value &&
            reading.Current(Cycle.Daily, Region, now) && Schedule.NextLeve(reading.At) == Schedule.NextLeve(now) &&
            (!GameBalance || Sampled is null || Sampled > now || Allowances != value ||
             Schedule.NextLeve(Sampled.Value) != Schedule.NextLeve(now)))
        {
            Allowances = value;
            Sampled = now;
            GameBalance = true;
            changed = true;
        }
        return changed;
    }
    public int? Projected(DateTimeOffset now)
    {
        if (Sampled is not { } sample || sample > now) return null;
        int ticks = (int)((Schedule.NextLeve(now) - Schedule.NextLeve(sample)).TotalHours / 12);
        return Math.Clamp(Allowances + 3 * ticks, 0, 100);
    }
    public int Credit(uint id, DateTimeOffset now)
    {
        int updated = 0;
        if (id == 0) return 0;
        RollOver(now);
        foreach (var row in Items)
        {
            if (!row.Enabled || !row.Custom || row.Duty != id || row.Complete(now, Region)) continue;
            row.Mark(now, Region, row.Value(now, Region) + 1, true); updated++;
        }
        return updated;
    }
    public IEnumerable<Entry> Active() => Items.Where(t => t.Enabled);
    public IEnumerable<Entry> Upcoming(DateTimeOffset now) =>
        Active().Where(t => !t.Complete(now, Region)).OrderByDescending(t => t.Pinned)
            .ThenBy(t => Schedule.Next(t.Cycle, Region, now));
}
