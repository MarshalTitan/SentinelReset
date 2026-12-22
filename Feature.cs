using SentinelCore.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.DutyState;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelReset;

internal sealed partial class Feature
{
    public ObsidianPage[] Pages { get; } =
    [
        new(0,"Overview",ObsidianIcon.Grid),new(1,"Daily",ObsidianIcon.Clock),
        new(2,"Weekly",ObsidianIcon.Calendar),new(3,"Allowances",ObsidianIcon.Book),
        new(4,"Customize",ObsidianIcon.Tune,true),
        new(5,"History",ObsidianIcon.History),new(6,"Challenge log",ObsidianIcon.Target),new(7,"Planner",ObsidianIcon.Layers)
    ];
    private static readonly string[] Regions = ["North America", "Europe", "Japan", "Oceania"];
    private static readonly string[] Cycles = ["Daily", "Weekly"];
    private static readonly int[] Minutes = [0, 15, 30, 60, 120, 360, 1440];
    private static readonly string[] Alerts = ["Off", "15 min", "30 min", "1 hour", "2 hours", "6 hours", "1 day"];
    private int cycle, target = 1, trigger, amount;
    private string label = "";
    private uint observed;
    private Guid? selected;
    private Reading? reading;
    private long readAt;


    private ICallGateProvider<string>? duo;
    internal Func<string?>? ReadAzure;
    internal string DuoSummary() => disposed || Book is not { ShareDuo: true } j ||
        (framework != null && !framework.IsInFrameworkUpdateThread) || (player != null && !Live)
            ? "" : j.Counts(Clock()).Shared;
    private void Connect(IDalamudPluginInterface? pi)
    {
        if (duty != null)
        {
            duty.DutyStarted += Begin; duty.DutyRecommenced += Begin;
            duty.DutyWiped += Cancel; duty.DutyCompleted += Complete;
        }
        if (client != null) client.TerritoryChanged += Exit;
        Subscribe();
        if (pi == null) return;
        ReadAzure = () =>
        {
            var gate = pi.GetIpcSubscriber<string>(Carnivale.Channel);
            return gate.HasFunction ? gate.InvokeFunc() : null;
        };
        try
        {
            var provider = pi.GetIpcProvider<string>("Sentinel.SentinelReset.Duo.v1");
            provider.RegisterFunc(DuoSummary);
            duo = provider;
        }
        catch (Exception) { /* Optional read-only local endpoint. */ }
    }
    private void Disconnect()
    {
        if (duty != null)
        {
            duty.DutyStarted -= Begin; duty.DutyRecommenced -= Begin;
            duty.DutyWiped -= Cancel; duty.DutyCompleted -= Complete;
        }
        if (client != null) client.TerritoryChanged -= Exit;
        Unsubscribe();
        ReadAzure = null;
        try { duo?.UnregisterFunc(); } catch (Exception) { }
    }
    private void Exit(uint _)
    {
        observed = 0;
        ticket.Close();
        reading = null;
        readAt = Environment.TickCount64 + 3500;
    }
    private void Fresh()
    {
        previous.Clear();
        planOffset=planMode=0;requested=null;sendFor=0;rosterOverview=[];compareRoster=goalsRequested=false;
        ticket.Close();
        overlayFirst = true;
        pins.Clear();
        historyOffset = challengeOffset = 0;
        label = ""; cycle = trigger = 0; target = 1; selected = null;
        reading = null;
        readAt = Environment.TickCount64 + 3500;
        amount = Book?.Projected(Clock()) ?? 0;
        observed = Book != null && duty?.IsDutyStarted == true ? duty.ContentFinderCondition.RowId : 0;
    }
    private void Begin(IDutyStateEventArgs args) { if (Live) observed = args.ContentFinderCondition.RowId; }
    private void Cancel(IDutyStateEventArgs args) { if (args.ContentFinderCondition.RowId == observed) observed = 0; }
    private void Complete(IDutyStateEventArgs args)
    {
        if (!Live || Book == null) return;
        var now = Clock();
        if (Book.RollOver(now, previous)) SaveSoon();
        if (previous.Count > 0)
        {
            try
            {
                var finished = args.ContentFinderCondition.Value;
                Reading.DutyReturned(previous, id => id switch
                {
                    1 => finished.LevelingRoulette, 2 => finished.HighLevelRoulette,
                    3 => finished.MSQRoulette, 4 => finished.GuildHestRoulette,
                    5 => finished.ExpertRoulette, 6 => finished.TrialRoulette,
                    7 => finished.DailyFrontlineChallenge, 8 => finished.LevelCapRoulette,
                    9 => finished.MentorRoulette, 15 => finished.AllianceRoulette,
                    17 => finished.NormalRaidRoulette, _ => false
                });
            }
            catch (Exception) { /* Wait for a new daily bonus flag instead. */ }
        }
        readAt = Environment.TickCount64 + 3500;
        if (ConsumeDuty(ref observed, args.ContentFinderCondition.RowId, Book, now))
        {
            diagnostics?.Emit(SignalKind.DutyCompleted);
            Changed("Duty progress recorded.");
        }
    }
    internal static bool ConsumeDuty(ref uint pending, uint completed, Journal journal, DateTimeOffset now)
    {
        if (pending == 0 || completed != pending) return false;
        pending = 0;
        return journal.Credit(completed, now) > 0;
    }
    private void Tick(Journal j)
    {
        var now = Clock();
        if (j.RollOver(now, previous))
        {
            diagnostics?.Emit(SignalKind.StateChanged);
            SaveSoon();
            reading = null;
            readAt = 0;
        }
        if (!Live || client?.IsPvP == true || conditions == null || conditions[ConditionFlag.BetweenAreas] ||
            conditions[ConditionFlag.BetweenAreas51] || conditions[ConditionFlag.InCombat] ||
            conditions[ConditionFlag.WatchingCutscene] || conditions[ConditionFlag.WatchingCutscene78] ||
            conditions[ConditionFlag.OccupiedInCutSceneEvent]) return;
        var ms = Environment.TickCount64;
        if (j.ReadGame && ticket.Open) CheckTicket(j, now);
        if (ms < readAt) return;
        readAt = ms + 15000;
        if (j.ReadGame && reader != null)
        {
            Reading? next;
            try { next = reader.Read(character, now); }
            catch (Exception) { next = null; }
            if (!Live || Book != j) return;
            Accept(j, next, now);
        }
        if (notifications == null || conditions[ConditionFlag.BoundByDuty] || conditions[ConditionFlag.BoundByDuty56] ||
            conditions[ConditionFlag.BoundByDuty95] || conditions[ConditionFlag.Fishing] ||
            conditions[ConditionFlag.Crafting] || conditions[ConditionFlag.Gathering] || conditions[ConditionFlag.Occupied]) return;
        var due = j.Items.Where(t => t.Due(now, j.Region) && !Unavailable(t, j, now)).ToArray();
        if (due.Length == 0) return;
        var names = string.Join(", ", due.Take(3).Select(t => t.Name));
        if (due.Length > 3) names += $" + {due.Length - 3} more";
        try
        {
            notifications.AddNotification(new Notification { Title = "Sentinel Reset", Content = "Still pending · " + names });
        }
        catch (Exception) { return; }
        foreach (var task in due) task.AlertedBoundary = Schedule.Next(task.Cycle, j.Region, now);
        SaveSoon();
    }
    internal void Accept(Journal j, Reading? next, DateTimeOffset now)
    {
        if (Book != j || !j.ReadGame) return;
        reading = next;
        if (reading == null) return;
        if (reading.Current(Cycle.Weekly, j.Region, now)) Carnivale.Read(reading, j, character, ReadAzure);
        if (j.TicketsPlayed == 3 && j.TicketDay == Schedule.Next(Cycle.Daily, j.Region, now))
            reading.Tasks["Mini Cactpot"] = ("3 / 3 plays seen", true);
        reading.CheckTransition(previous);
        if(j.ObserveDeadlines(now,reading))SaveSoon();
        if (j.Apply(reading, now)) { diagnostics?.Emit(SignalKind.StateChanged); SaveSoon(); }
    }
    internal string Describe(Journal j)
    {
        var now = Clock();
        int daily = 0, weekly = 0, unavailable = 0, confirmed = 0;
        foreach (var task in j.Active())
        {
            if (task.Complete(now, j.Region)) { confirmed++; continue; }
            if (Unavailable(task, j, now)) { unavailable++; continue; }
            if (task.Cycle is Cycle.Daily or Cycle.Supply) daily++;
            else weekly++;
        }
        var excluded = unavailable == 0 ? "" : $" · {unavailable} unavailable";
        return $"{daily} daily · {weekly} weekly left\n{confirmed} confirmed{excluded}";
    }
    public bool Command(string args)
    {
        if (Book == null || (player != null && !Live)) return false;
        if (args.Equals("refresh", StringComparison.OrdinalIgnoreCase))
        {
            readAt = 0;
            Tell(Book.ReadGame ? "Refreshing when the character is ready." : "Game readings are off under Customize.");
            return true;
        }
        if (!args.Equals("overlay", StringComparison.OrdinalIgnoreCase)) return false;
        Book.Overlay = !Book.Overlay; Changed(); return true;
    }
    private void Page(int page, ObsidianCanvas c, Journal j)
    {
        var now = Clock();
        switch (page)
        {
            case 1: Checklist(c, j, now, true); return;
            case 2: Checklist(c, j, now, false); return;
            case 3: Leves(c, j, now); return;
            case 4: Configure(c, j, now); return;
            case 5: History(c, j, now); return;
            case 6: Challenges(c, j, now); return;
            case 7: WeeklyPlan(c,j,now);return;
        }
        var daily = Schedule.Next(Cycle.Daily, j.Region, now);
        var weekly = Schedule.Next(Cycle.Weekly, j.Region, now);
        var count = j.Counts(now);
        Heading(c, "Reset overview", $"Local time   ·   {now.LocalDateTime:ddd, MMM d   HH:mm}   ·   {Regions[(int)j.Region]} draws", 223);
        if (c.Button("overlay", j.Overlay ? "Hide overlay" : "Show overlay", c.Width - 213, 8, 212, 45, ObsidianIcon.List, j.Overlay ? Mint : Silver))
        { j.Overlay = !j.Overlay; Changed(); }
        Metric(c, 108, 0, "Daily reset", Schedule.Remaining(daily - now));
        Metric(c, 108, 1, "Weekly reset", Schedule.Remaining(weekly - now));
        Metric(c, 108, 2, "Confirmed", $"{count.Done} / {count.Count}", Gold);
        float column = (c.Width - 24) / 3;
        c.Icon(ObsidianIcon.History, c.Width - 27, 136, 21, Silver);
        if (c.Hit("history", c.Width - column, 108, column, 105, "See counted activities and prior cycles"))
        { settings.Page = 5; historyOffset = 0; SaveSoon(); }
        var upcoming = j.Upcoming(now).Where(e => !Unavailable(e, j, now)).Take(5).ToArray();
        var b = Card(c, 230, 82 + Math.Max(1, upcoming.Length) * 77, "Up next", ObsidianIcon.Star);
        if (upcoming.Length == 0) b.Text(count.Count == 0 ? "Enable tasks under Customize." : "No available tasks remaining.", 19, 109, 22, b.Width - 38, Mint);
        int i = 0;
        foreach (var e in upcoming) { Row(b, e, j, now, 68 + i * 77); i++; }
        float y = 247 + b.Height;
        var next = Card(c, y, 226, "Schedule", ObsidianIcon.Calendar);
        Line(next, 95, "Next allowances", Schedule.NextLeve(now).LocalDateTime.ToString("ddd HH:mm"));
        Line(next, 138, "Jumbo Cactpot draw", Schedule.Next(Cycle.Tickets, j.Region, now).LocalDateTime.ToString("ddd HH:mm"), Silver);
        Line(next, 181, "Fashion Report", Schedule.Judge(now) > now ? Schedule.Judge(now).LocalDateTime.ToString("ddd HH:mm") : "Judging open", Silver);
        End(c, y + 240);
    }
    private void Checklist(ObsidianCanvas c, Journal j, DateTimeOffset now, bool day)
    {
        string title = day ? "Daily checklist" : "Weekly checklist";
        Heading(c, title, "Star to pin. Select a manual status to resume game readings where available.");
        var items = j.Active().Where(e => (e.Cycle is Cycle.Daily or Cycle.Supply) == day).ToArray();
        int done = items.Count(e => e.Complete(now, j.Region));
        var box = Card(c, 108, 85 + Math.Max(1, items.Length) * 77, $"{done} of {items.Length} confirmed", ObsidianIcon.BagCheck);
        int i = 0;
        foreach (var item in items) Row(box, item, j, now, 68 + i++ * 77);
        if (items.Length == 0) box.Text("Choose activities under Customize.", 20, 112, 22, c.Width - 40, Silver);
        End(c, 124 + box.Height);
    }
    private void Row(ObsidianCanvas c, Entry e, Journal j, DateTimeOffset now, float y)
    {
        var tag = e.Id.ToString("N");
        var locked = e.Locked(now);
        int n = e.Value(now, j.Region);
        bool done = e.Complete(now, j.Region);
        var next = Schedule.Next(e.Cycle, j.Region, now);
        c.Icon(ObsidianIcon.Star, 35, y + 36, 26, e.Pinned ? Gold : Muted);
        if (c.Hit("pin" + tag, 10, y + 10, 50, 53, "Pin in overview and overlay")) { e.Pinned = !e.Pinned; Changed(); }
        c.Text(e.Name + (e.Target > 1 ? $"   {n}/{e.Target}" : ""), 67, y + 19, 22, c.Width - 251, done ? Mint : Ink, true);
        var status = e.Source(now, j.Region);
        bool manual = !e.Custom && e.HasManualOverride(now, j.Region) && (Reading.Mode(e.Name) is "Game + manual" or "Azure + manual");
        uint statusColor = manual && j.ReadGame ? Mint : Silver;
        if (!e.Custom && !manual && LiveStatus(e, j, now) is { } live && (!done || live.Confirmed))
        {
            if (live.State == Evidence.Locked) statusColor = Gold;
            status = (live.State switch
            {
                Evidence.Complete => "Complete · ",
                Evidence.Incomplete => "Incomplete · ",
                Evidence.Locked => "Locked · ",
                _ => "Unconfirmed · "
            }) + live.Detail;
        }
        else if (!manual && !done && j.ReadGame && Carnivale.Matches(e))
            status = "Unconfirmed · Open the briefing with Azure";
        else if (!manual && !done && j.ReadGame && e.Name == "Mini Cactpot" && j.TicketDay == next)
            status = $"Unconfirmed · {j.TicketsPlayed} / 3 plays seen";
        string detail = locked ? $"Locked · Opens {Schedule.Judge(now).LocalDateTime:ddd HH:mm}" :
            $"{status}   ·   {Schedule.Remaining(next - now)} left";
        if (manual && j.ReadGame && c.Hit("resume" + tag, 64, y + 39, c.Width - 250, 28, "Resume automatic readings for this task"))
        { e.Resume(); readAt = 0; Changed("Game readings resumed."); }
        c.Text(detail, 67, y + 51, 17, c.Width - 251, locked ? Gold : statusColor);
        if (locked) c.Text("Upcoming", c.Width - 172, y + 36, 19, 148, Gold, align: 1);
        else if (e.Target <= 1)
        {
            if (c.Button("mark" + tag, done ? "Undo" : "Done", c.Width - 147, y + 15, 128, 43, color: done ? Silver : Mint))
            { if (j.RollOver(now, previous)) SaveSoon(); e.Mark(now, j.Region, done ? 0 : 1); Changed(); }
        }
        else
        {
            if (c.Button("dec" + tag, "-", c.Width - 160, y + 14, 60, 44)) { if (j.RollOver(now, previous)) SaveSoon(); e.Mark(now, j.Region, n - 1); Changed(); }
            if (c.Button("inc" + tag, "+", c.Width - 85, y + 14, 65, 44, color: Mint)) { if (j.RollOver(now, previous)) SaveSoon(); e.Mark(now, j.Region, n + 1); Changed(); }
        }
    }
    private void Leves(ObsidianCanvas c, Journal j, DateTimeOffset now)
    {
        Heading(c, "Leve allowances", "Game readings update while logged in. Manual balances pause automatic updates.");
        int? amountNow = j.Projected(now);
        var next = Schedule.NextLeve(now);
        var live = j.ReadGame && !j.ManualAllowances && j.GameBalance && reading?.Leves != null &&
                   reading.Current(Cycle.Daily, j.Region, now) && Schedule.NextLeve(reading.At) == next;
        Metric(c, 108, 0, live ? "Game balance" : "Projected", amountNow?.ToString() ?? "Unknown");
        Metric(c, 108, 1, "Next grant", Schedule.Remaining(next - now), Ink);
        Metric(c, 108, 2, "Maximum", "100", Gold);
        var b = Card(c, 230, 260, "Manual balance", ObsidianIcon.Book);
        Field(b, 76, "In game now", () => ImGui.InputInt("##allowances", ref amount, 1, 10));
        if (b.Button("record", "Record", 18, 140, 155, 45, ObsidianIcon.BagCheck, Mint))
        {
            if (amount is < 0 or > 100) Tell("Enter 0 to 100 allowances.");
            else { j.Allowances = amount; j.Sampled = now; j.ManualAllowances = true; j.GameBalance = false; Changed("Manual balance recorded."); }
        }
        if (b.Button("auto", "Use game balance", 188, 140, 230, 45))
        {
            if (!j.ReadGame) Tell("Enable game readings under Customize first.");
            else { j.ManualAllowances = false; readAt = 0; Changed("Waiting for game data."); }
        }
        b.Text(j.Sampled is { } time ? $"{(j.GameBalance ? "Game" : "Manual")}   ·   {j.Allowances} on {time.LocalDateTime:g}" : "No reading for this character yet.", 18, 218, 20, c.Width - 36, Silver);
        if (amountNow is int value)
        {
            var cap = next.AddHours(Math.Max(0, (int)Math.Ceiling((100 - value) / 3.0) - 1) * 12);
            Line(c, 542, "Projected full", value >= 100 ? "At cap" : cap.LocalDateTime.ToString("ddd, MMM d  HH:mm"));
        }
        End(c, 590);
    }
    private void Configure(ObsidianCanvas c, Journal j, DateTimeOffset now)
    {
        Heading(c, "Customize", "Choose a draw region, add reminders or track a specific duty by row ID.");
        var b = Card(c, 108, 428, "New task", ObsidianIcon.Plus);
        int region = (int)j.Region;
        Field(b, 74, "Jumbo draw region", () =>
        {
            if (ImGui.Combo("##region", ref region, Regions, Regions.Length)) { j.Region = (Region)region; Changed(); }
        });
        Field(b, 122, "Name", () => ImGui.InputText("##label", ref label, 65));
        Field(b, 170, "Frequency", () => ImGui.Combo("##cycle", ref cycle, Cycles, 2));
        Field(b, 218, "Target", () => ImGui.InputInt("##target", ref target, 1, 10));
        Field(b, 266, "Duty ID (optional)", () => ImGui.InputInt("##row", ref trigger, 0, 0));
        b.Text("0 = manual. A matching duty clear adds one. Reward eligibility stays manual.", 18, 333, 18, c.Width - 36, Silver);
        if (b.Button("create", "Add task", 18, 365, 165, 44, ObsidianIcon.Plus, Mint))
        {
            if (string.IsNullOrWhiteSpace(label) || trigger < 0 || target is < 1 or > 9999)
                Tell("Enter a name, target (1–9,999) and zero or a positive duty ID.");
            else if (j.Items.Any(t => t.Name.Equals(Clean(label), StringComparison.OrdinalIgnoreCase)))
                Tell("Choose a unique name for this task.");
            else
            {
                j.Items.Insert(0, new() { Name = Clean(label), Custom = true, Cycle = (Cycle)cycle, Duty = (uint)trigger, Target = target, Pinned = true });
                label = ""; target = 1; trigger = 0; Changed("Task added and pinned.");
            }
        }
        if (duty?.ContentFinderCondition.RowId is > 0 and var row && b.Button("here", "Use this duty", 203, 365, 184, 44))
            trigger = (int)row;
        c.Text("Tracked activities", 4, 583, 27, c.Width - 250, Ink, true);
        if (c.Button("game", j.ReadGame ? "Game readings on" : "Game readings off", c.Width - 230, 561, 226, 43, color: j.ReadGame ? Mint : Silver))
        { j.ReadGame = !j.ReadGame; reading = null; ticket.Close(); readAt = 0; Changed(); }
        c.Text("Share counts with Duo", 5, 639, 22, c.Width - 170, Ink, true);
        if (c.Button("duo", j.ShareDuo ? "On" : "Off", c.Width - 138, 617, 136, 43, color: j.ShareDuo ? Mint : Silver))
        { j.ShareDuo = !j.ShareDuo; Changed(); }
        c.Text("Daily and weekly totals only. Choose which friends can see them in Duo.", 5, 688, 18, c.Width - 10, Silver);
        c.Text("Choose how early to be reminded once before each reset. Alerts stay local.", 5, 733, 18, c.Width - 10, Silver);
        float y = 775;
        foreach (var t in j.Items.ToArray())
        {
            var id = t.Id.ToString("N");
            float left = t.Custom ? 437 : 288;
            bool stacked = c.Width - left < 280;
            var nameWidth = c.Width - (stacked ? 0 : left) - 16;
            c.Text(t.Name, 5, y + 13, 21, nameWidth, t.Enabled ? Ink : Muted);
            string source = t.Custom ? (t.Duty == 0 ? "Manual" : $"Duty #{t.Duty}") : j.ReadGame ? Reading.Mode(t.Name) : "Manual";
            c.Text($"{t.Cycle}   ·   {source}", 5, y + 44, 17, nameWidth, Silver);
            if (stacked) y += 55;
            int lead = Math.Max(0, Array.IndexOf(Minutes, t.RemindMinutes));
            c.Cursor(c.Width - left, y + Math.Max(1, (55 - ImGui.GetFrameHeight() / c.Scale) / 2));
            ImGui.SetNextItemWidth(134 * c.Scale);
            if (ImGui.Combo("##alert" + id, ref lead, Alerts, Alerts.Length))
            { t.RemindMinutes = Minutes[lead]; Changed(); }
            if (t.Custom && c.Button("remove" + id, selected == t.Id ? "Confirm" : "Delete", c.Width - 282, y + 6, 129, 42, color: Danger))
            { if (selected == t.Id) { j.Items.Remove(t); selected = null; Changed(); } else selected = t.Id; }
            if (c.Button("enable" + id, t.Enabled ? "Shown" : "Hidden", c.Width - 138, y + 6, 134, 42, color: t.Enabled ? Mint : Silver))
            { t.Enabled = !t.Enabled; if (Carnivale.Matches(t)) readAt = 0; Changed(); }
            y += 70;
        }
        End(c, y + 12);
    }

}
