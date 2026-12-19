using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelReset;

internal sealed partial class Feature
{
    private int historyOffset, challengeOffset;
    private void History(ObsidianCanvas c, Journal j, DateTimeOffset now)
    {
        var totals = j.Counts(now);
        Heading(c, "Completion history", "Current totals include only visible activities. Prior cycles are archived separately.");
        Metric(c, 108, 0, "Daily", $"{totals.Daily} / {totals.Days}");
        Metric(c, 108, 1, "Weekly", $"{totals.Weekly} / {totals.Weeks}");
        Metric(c, 108, 2, "Archived", j.History.Count.ToString(), Silver);
        const int size = 7;
        int total = totals.Done + j.History.Count;
        historyOffset = Math.Clamp(historyOffset, 0, Math.Max(0, (total - 1) / size * size));
        int count = Math.Min(size, total - historyOffset);
        var box = Card(c, 230, 88 + 75 * Math.Max(1, count), "Activities", ObsidianIcon.History);
        int i = 0;
        void Show(string name, string when, string label, bool active)
        {
            float y = 89 + (i++) * 75;
            box.Text(name, 18, y, 22, box.Width - 160, Ink, true);
            box.Text(label, box.Width - 128, y, 18, 110, active ? Mint : Silver, align: 1);
            box.Text(when, 18, y + 33, 17, box.Width - 30, Silver);
        }
        foreach (var row in j.Active().Where(e => e.Complete(now, j.Region)).OrderByDescending(e => e.Updated)
                     .Skip(historyOffset).Take(count))
            Show(row.Name, $"{row.Source(now, j.Region)}   ·   Resets {row.Boundary?.LocalDateTime:g}", "Counted", true);
        foreach (var ended in j.History.Skip(Math.Max(0, historyOffset - totals.Done)).Take(count - i))
            Show(ended.Name, $"{ended.Source} · {ended.At.LocalDateTime:g}   ·   Ended {ended.End.LocalDateTime:g}", "Archived", false);
        if (count == 0) box.Text("No completed activities recorded yet.", 18, 111, 20, box.Width - 36, Silver);
        Pager(c, box.Height + 249, ref historyOffset, total, size);
        End(c, box.Height + 303);
    }

    private void Challenges(ObsidianCanvas c, Journal j, DateTimeOffset now)
    {
        Heading(c, "Challenge log", "Weekly game flags are shown separately from your checklist totals.");
        var sample = j.ReadGame && reading?.Current(Cycle.Weekly, j.Region, now) == true ? reading : null;
        if (sample?.Challenges is not { Count: > 0 } rows)
        {
            var info = Card(c, 108, 215, sample?.ChallengeLocked == true ? "Locked" : "Unconfirmed", ObsidianIcon.Book);
            info.Text(!j.ReadGame ? "Turn on game readings under Customize." :
                sample?.ChallengeLocked == true ? "Complete Rising to the Challenge to unlock this log." :
                "Open the game’s Timers and Challenge Log to load this week’s flags.", 19, 106, 20, info.Width - 38, Silver);
            if (j.ReadGame && info.Button("refreshNotes", "Refresh", 18, 148, 136, 43, color: Mint)) readAt = 0;
            End(c, 345);
            return;
        }
        const int size = 9;
        int done = rows.Count(e => e.State == Evidence.Complete);
        int locked = rows.Count(e => e.State == Evidence.Locked);
        challengeOffset = Math.Clamp(challengeOffset, 0, (rows.Count - 1) / size * size);
        int count = Math.Min(size, rows.Count - challengeOffset);
        var box = Card(c, 108, 83 + count * 54, $"{done} complete   ·   {locked} locked", ObsidianIcon.Target);
        for (int i = 0; i < count; i++)
        {
            var row = rows[challengeOffset + i];
            var (label, color) = row.State switch
            {
                Evidence.Complete => ("Complete", Mint),
                Evidence.Incomplete => ("Incomplete", Silver),
                _ => ("Locked", Gold)
            };
            Line(box, 94 + i * 54, row.Name, label, color);
        }
        Pager(c, box.Height + 125, ref challengeOffset, rows.Count, size);
        End(c, box.Height + 179);
    }
}
