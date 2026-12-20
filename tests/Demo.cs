namespace SentinelReset;

internal static class Demo
{
    public static Feature Create(Settings settings, bool showCarnivale = false)
    {
        var time = new DateTimeOffset(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);
        var f = new Feature(settings, () => { }) { Clock = () => time };
        f.SelectCharacter(1);
        var j = f.Book!;
        j.Items[3].Mark(time.AddDays(-1), j.Region, 1, true);
        j.RollOver(time);
        foreach (int i in new[] { 1, 2, 5, 6, 7, 11 }) j.Items[i].Mark(time, j.Region, 1);
        j.Sampled = time.AddDays(-1); j.Allowances = 78;
        j.Items.Add(new Entry { Name = "Weekly trial clears", Cycle = Cycle.Weekly, Duty = 42, Custom = true, Target = 3, Pinned = true });
        j.Credit(42, time);
        f.SelectCharacter(0); f.SelectCharacter(1);
        var status = new Reading(time)
        {
            Challenges = [
                new("Feeling Lucky", Evidence.Complete), new("Dungeon Master", Evidence.Incomplete),
                new("You're the Hest Around I", Evidence.Complete), new("You're the Hest Around II", Evidence.Incomplete),
                new("Aqua Gleam Hunter Force I", Evidence.Locked), new("Tails of Derring-do Bad and Good Luck", Evidence.Incomplete),
                new("A Wolf in Your Belly", Evidence.Complete), new("Thrown to the Wolves", Evidence.Incomplete)
            ]
        };
        status.Roulette("Leveling roulette", false, 100, 16);
        status.Roulette("Expert roulette", false, 100, 100);
        status.Roulette("Frontline daily challenge", false, 100, 30);
        status.Locked("Mentor roulette", "Mentor requirement");
        status.Tomes(220,450);
        status.Allied(6,6);
        if (showCarnivale)
        {
            foreach (var row in j.Items.Where(Carnivale.Matches)) row.Enabled = true;
            f.ReadAzure = () => CarnivaleTests.Snapshot(time);
        }
        f.Accept(j, status, time);
        return f;
    }
}
