namespace SentinelReset;

internal static class Demo
{
    public static Feature Create(Settings settings)
    {
        var time = new DateTimeOffset(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);
        var f = new Feature(settings, () => { }) { Clock = () => time };
        f.SelectCharacter(1);
        var j = f.Book!;
        foreach (int i in new[] { 1, 2, 5, 6, 7, 11 }) j.Items[i].Mark(time, j.Region, 1);
        j.Sampled = time.AddDays(-1); j.Allowances = 78;
        j.Items.Add(new Entry { Name = "Weekly trial clears", Cycle = Cycle.Weekly, Duty = 42, Custom = true, Target = 3, Pinned = true });
        j.Credit(42, time);
        f.SelectCharacter(0); f.SelectCharacter(1);
        return f;
    }
}
