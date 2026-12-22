using Newtonsoft.Json;

namespace SentinelReset;

internal static class CycleTests
{
    public static void Run(Action<bool, string> check)
    {
        var reset = new DateTimeOffset(2026, 12, 19, 15, 0, 0, TimeSpan.Zero);
        var first = reset.AddHours(-1);
        var second = reset.AddHours(1);
        const string frontline = "Frontline daily challenge";
        static Reading Frontline(DateTimeOffset at, bool earned = true)
        {
            var reading = new Reading(at);
            reading.Roulette(frontline, earned, 100, 30);
            return reading;
        }
        var active = new Journal();
        var today = Frontline(second);
        check(active.Counts(first) is { Count: 22, Done: 0 } && active.Apply(Frontline(first), first) &&
            active.Counts(first) is { Count: 22, Done: 1 }, "Frontline moves the default count from zero to one");
        var previous = new HashSet<string>();
        check(active.RollOver(reset, previous) && active.Counts(reset).Done == 0 && active.History is
            [{ Name: frontline, Source: "Game" }] && !active.RollOver(reset) && active.History.Count == 1,
            "Daily cutoff archives exactly one previous completion");
        var cached = Frontline(reset.AddSeconds(50));
        cached.CheckTransition(previous);
        check(!active.Apply(cached, cached.At) && active.Counts(cached.At).Done == 0 && previous.Contains(frontline),
            "A stale positive client flag alone cannot renew a completed roulette");
        var held = new HashSet<string> { frontline, "Expert roulette" };
        Reading.DutyReturned(held, id => id == 7);
        var fresh = Frontline(second);
        fresh.Roulette("Expert roulette", true, 100, 100);
        fresh.CheckTransition(held);
        check(held.SetEquals(["Expert roulette"]) && fresh.Tasks[frontline].Confirmed &&
            !fresh.Tasks["Expert roulette"].Confirmed, "Frontline cannot renew an unrelated stale daily flag");
        var cleared = Frontline(reset.AddMinutes(2), false);
        cleared.CheckTransition(previous);
        check(!active.Apply(cleared, cleared.At) && cleared.Tasks[frontline].State == Evidence.Incomplete && previous.Count == 0,
            "New negative flag confirms incomplete and permits a new observation");
        today.CheckTransition(previous);
        check(active.Apply(today, second) && active.Counts(second).Done == 1 &&
            !active.Apply(today, second.AddSeconds(10)) && active.Counts(second.AddSeconds(10)).Done == 1,
            "Frontline after reset and same-day repeat both show one of 22");
        var repeat = JsonConvert.DeserializeObject<Journal>(JsonConvert.SerializeObject(active))!;
        check(!repeat.Prepare(second.AddMinutes(2)) && repeat.Counts(second.AddMinutes(2)).Done == 1 &&
            repeat.History.Count == 1, "Reload keeps history separate");
        var weekly = repeat.Items.Single(e => e.Name == "Raid rewards");
        weekly.Mark(second, repeat.Region, 1);
        var supply = repeat.Items.Single(e => e.Cycle == Cycle.Supply);
        supply.Mark(second, repeat.Region, 1);
        check(repeat.Counts(second).Done == 3 && repeat.RollOver(reset.AddHours(5)) &&
            repeat.Counts(reset.AddHours(5)).Done == 2 && repeat.History.Count == 2, "Grand Company expires independently");
        var offline = reset.AddDays(1);
        check(repeat.Prepare(offline) && repeat.Counts(offline).Done == 1 && repeat.History.Count == 3 &&
            repeat.Counts(offline).Weekly == 1, "Relog after a daily reset retains a valid weekly completion");
        check(repeat.Prepare(reset.AddDays(4)) && repeat.Counts(reset.AddDays(4)).Done == 0 && repeat.History.Count == 4,
            "Offline weekly rollover archives weekly entries once");
        var clone = JsonConvert.DeserializeObject<Journal>(JsonConvert.SerializeObject(active))!;
        clone.Items.Add(new Entry { Name = frontline, Updated = second, Boundary = reset.AddDays(1), Count = 1 });
        check(clone.Prepare(second) && clone.Counts(second) is { Count: 22, Done: 1 }, "Duplicate built-in names reconcile on migration");
        var row = clone.Items.Single(e => e.Name == frontline);
        var duplicate = JsonConvert.DeserializeObject<Entry>(JsonConvert.SerializeObject(row))!;
        duplicate.Mark(second.AddSeconds(1), clone.Region, 0);
        clone.Items.Add(duplicate);
        check(clone.Prepare(second.AddSeconds(2)) && clone.Counts(second.AddSeconds(2)).Done == 0 &&
            row.HasManualOverride(second.AddSeconds(2), clone.Region), "Most recent manual correction survives duplicate reconciliation");
        row.Resume();
        check(clone.Apply(today, second) && clone.Counts(second).Done == 1, "Login captures already-complete roulette without duty event");
        uint pending = 170;
        var direct = new Journal();
        var custom = new Entry { Name = "Three clears", Custom = true, Duty = 170, Target = 3 };
        direct.Items.Add(custom);
        check(!Feature.ConsumeDuty(ref pending, 172, direct, second) && pending == 170 &&
              Feature.ConsumeDuty(ref pending, 170, direct, second) &&
              !Feature.ConsumeDuty(ref pending, 170, direct, second) && custom.Count == 1 && direct.Counts(second).Done == 0,
            "A duty end event consumes one matching start and duplicate events give no credit");
        var sample = new Reading(second);
        sample.Roulette("Expert roulette", true, 42, 100);
        sample.Progress("Weekly tomestone cap", "Partial", false);
        check(sample.Tasks["Expert roulette"].State == Evidence.Locked &&
            sample.Tasks["Weekly tomestone cap"].State == Evidence.Incomplete &&
            !sample.Tasks.ContainsKey("Raid rewards") && !active.Apply(sample, second), "Locked, incomplete and unknown remain distinct");
        var visits = new TicketVisit();
        var saucer = new Journal();
        check(!visits.Finished(second, 4), "Loading a lottery result mid-game gives no ticket");
        visits.Start(second);
        check(!visits.Finished(second, 4), "A refreshed result without observing a play cannot duplicate the ticket");
        for (int i = 1; i <= 3; i++)
        {
            visits.Start(second);
            check(!visits.Finished(second, 2) && visits.Finished(second, 3) && saucer.RecordTicket(second)
                && !visits.Finished(second, 4) && saucer.TicketsPlayed == i && saucer.Counts(second).Done == (i == 3 ? 1 : 0),
                $"One credit per observed Mini Cactpot board, ticket {i}");
        }
        visits.Start(second);
        check(!visits.Finished(second.AddDays(1), 3) && saucer.RollOver(second.AddDays(1)) &&
            saucer.TicketsPlayed == 0 && saucer.Counts(second.AddDays(1)).Done == 0, "Lottery play spanning reset cannot cross-credit");
        var fashion = new Reading(second);
        fashion.Fashion(false, 92, 105);
        fashion.Fashion(true, 0, 105);
        check(fashion.Tasks.Count == 0, "Fashion preview or missing score stays unknown");
        fashion.Fashion(true, 92, 105);
        check(active.Apply(fashion, second) && active.Counts(second).Weekly == 1, "Positive judging result adds one weekly confirmation");
        var prefs = new Settings { Page = 5, Theme = 1 };
        prefs.Migrate();
        check(prefs is { Page: 8, Theme: 1, Version: 3 }, "Migration retains Appearance and Modern 2");
        using var feature = new Feature(prefs, () => { }) { Clock = () => second };
        feature.SelectCharacter(7);
        check(feature.DuoSummary() == "", "Duo sharing starts disabled");
        feature.Book!.ShareDuo = true;
        feature.Book.Items.Add(new Entry { Custom = true, Name = "Private task" });
        feature.Book.Apply(Frontline(second), second);
        check(feature.DuoSummary() == "1|16|0|7", "Duo receives four numbers only");
        feature.SelectCharacter(8);
        check(feature.DuoSummary() == "" && feature.Book!.Counts(second).Done == 0, "Duo permission and progress are character-specific");
        feature.SelectCharacter(7);
        feature.SelectCharacter(0);
        check(feature.DuoSummary() == "", "Logout revokes the local reading");
    }
}
