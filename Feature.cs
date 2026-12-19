using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.DutyState;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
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
        new(4,"Customize",ObsidianIcon.Tune,true)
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


    private IDisposable? Connect(IDalamudPluginInterface? pi)
    {
        if (duty != null)
        {
            duty.DutyStarted += Begin; duty.DutyRecommenced += Begin;
            duty.DutyWiped += Cancel; duty.DutyCompleted += Complete;
        }
        if (client != null) client.TerritoryChanged += Exit;
        return null;
    }
    private void Disconnect()
    {
        if (duty != null)
        {
            duty.DutyStarted -= Begin; duty.DutyRecommenced -= Begin;
            duty.DutyWiped -= Cancel; duty.DutyCompleted -= Complete;
        }
        if (client != null) client.TerritoryChanged -= Exit;
    }
    private void Exit(uint _)
    {
        observed = 0;
        reading = null;
        readAt = Environment.TickCount64 + 3500;
    }
    private void Fresh()
    {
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
        if (!Live || observed == 0 || Book == null || args.ContentFinderCondition.RowId != observed) return;
        uint id = observed; observed = 0;
        readAt = Environment.TickCount64 + 3500;
        if (Book.Credit(id, Clock()) > 0) Changed("Duty progress recorded.");
    }
    private void Tick(Journal j)
    {
        if (!Live || client?.IsPvP == true || conditions == null || conditions[ConditionFlag.BetweenAreas] ||
            conditions[ConditionFlag.BetweenAreas51] || conditions[ConditionFlag.InCombat] ||
            conditions[ConditionFlag.WatchingCutscene] || conditions[ConditionFlag.WatchingCutscene78] ||
            conditions[ConditionFlag.OccupiedInCutSceneEvent]) return;
        var ms = Environment.TickCount64;
        var now = Clock();
        if (ms < readAt) return;
        readAt = ms + 15000;
        if (j.ReadGame && reader != null)
        {
            try { reading = reader.Read(character, now); }
            catch (Exception) { reading = null; }
            if (!Live || Book != j) return;
            if (reading != null && j.Apply(reading, now)) SaveSoon();
        }
        if (notifications == null || conditions[ConditionFlag.BoundByDuty] || conditions[ConditionFlag.BoundByDuty56] ||
            conditions[ConditionFlag.BoundByDuty95] || conditions[ConditionFlag.Fishing] ||
            conditions[ConditionFlag.Crafting] || conditions[ConditionFlag.Gathering] || conditions[ConditionFlag.Occupied]) return;
        var due = j.Items.Where(t => t.Due(now, j.Region)).ToArray();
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
    private string Describe(Journal j)
    {
        var now = Clock();
        int n = 0, done = 0;
        foreach (var t in j.Active()) { n++; if (t.Complete(now, j.Region)) done++; }
        return $"{done} / {n} confirmed\nDaily in {Schedule.Remaining(Schedule.Next(Cycle.Daily, j.Region, now) - now)}";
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
        }
        var daily = Schedule.Next(Cycle.Daily, j.Region, now);
        var weekly = Schedule.Next(Cycle.Weekly, j.Region, now);
        var items = j.Active().ToArray();
        int done = items.Count(e => e.Complete(now, j.Region));
        Heading(c, "Reset overview", $"Local time   ·   {now.LocalDateTime:ddd, MMM d   HH:mm}   ·   {Regions[(int)j.Region]} draws", 223);
        if (c.Button("overlay", j.Overlay ? "Hide overlay" : "Show overlay", c.Width - 213, 8, 212, 45, ObsidianIcon.List, j.Overlay ? Mint : Silver))
        { j.Overlay = !j.Overlay; Changed(); }
        Metric(c, 108, 0, "Daily reset", Schedule.Remaining(daily - now));
        Metric(c, 108, 1, "Weekly reset", Schedule.Remaining(weekly - now));
        Metric(c, 108, 2, "Confirmed", $"{done} / {items.Length}", Gold);
        var upcoming = j.Upcoming(now).Take(5).ToArray();
        var b = Card(c, 230, 82 + Math.Max(1, upcoming.Length) * 77, "Up next", ObsidianIcon.Star);
        if (upcoming.Length == 0) b.Text(items.Length == 0 ? "Enable tasks under Customize." : "All tracked items complete.", 19, 109, 22, b.Width - 38, Mint);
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
        bool manual = !e.Custom && e.HasManualOverride(now, j.Region) && Reading.Mode(e.Name) == "Game + manual";
        if (!e.Custom && !manual && j.ReadGame && reading != null && reading.Current(e.Cycle, j.Region, now)
            && reading.Tasks.TryGetValue(e.Name, out var live) && (!done || live.Confirmed))
            status = (live.Confirmed ? "Game · " : "Unconfirmed · ") + live.Detail;
        string detail = locked ? $"Opens {Schedule.Judge(now).LocalDateTime:ddd HH:mm}" :
            $"{status}   ·   {Schedule.Remaining(next - now)} left";
        if (manual && j.ReadGame && c.Hit("resume" + tag, 64, y + 39, c.Width - 250, 28, "Resume automatic readings for this task"))
        { e.Resume(); readAt = 0; Changed("Game readings resumed."); }
        c.Text(detail, 67, y + 51, 17, c.Width - 251, manual && j.ReadGame ? Mint : Silver);
        if (locked) c.Text("Upcoming", c.Width - 172, y + 36, 19, 148, Gold, align: 1);
        else if (e.Target <= 1)
        {
            if (c.Button("mark" + tag, done ? "Undo" : "Done", c.Width - 147, y + 15, 128, 43, color: done ? Silver : Mint))
            { e.Mark(now, j.Region, done ? 0 : 1); Changed(); }
        }
        else
        {
            if (c.Button("dec" + tag, "−", c.Width - 160, y + 14, 60, 44)) { e.Mark(now, j.Region, n - 1); Changed(); }
            if (c.Button("inc" + tag, "+", c.Width - 85, y + 14, 65, 44, color: Mint)) { e.Mark(now, j.Region, n + 1); Changed(); }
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
        { j.ReadGame = !j.ReadGame; reading = null; readAt = 0; Changed(); }
        c.Text("Choose how early to be reminded once before each reset. Alerts stay local.", 5, 638, 18, c.Width - 10, Silver);
        float y = 680;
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
            { t.Enabled = !t.Enabled; Changed(); }
            y += 70;
        }
        End(c, y + 12);
    }

    public void ExtraDraw()
    {
        if (Book is not { Overlay: true } j || (player != null && !Live)) return;
        var now = Clock();
        var rows = j.Upcoming(now).Where(e => e.Pinned).Take(4).ToArray();
        float scale = Math.Clamp(ImGuiHelpers.GlobalScale * settings.Design.TextScale, .5f, 3f);
        float w = 382, h = 61 + Math.Max(1, rows.Length) * 45;
        var view = ImGui.GetMainViewport();
        var size = new Vector2(w, h) * scale;
        var pos = new Vector2(j.X, j.Y);
        if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y)) pos = new(54, 136);
        pos = Vector2.Clamp(pos, Vector2.Zero, Vector2.Max(Vector2.Zero, view.Size - size));
        ImGui.SetNextWindowPos(view.Pos + pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        bool visible = ImGui.Begin("##SentinelResetPins", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBackground);
        try
        {
            if (!visible) return;
            var c = new ObsidianCanvas(ImGui.GetWindowPos(), scale, w, h);
            uint accent = settings.Theme == Theme ? Mint : Blue;
            c.Fill(0, 0, w, h, settings.Theme == Theme ? Panel : 0x0c101e, 11, Math.Clamp(settings.Opacity, .25f, 1));
            c.Edge(1, 1, w - 2, h - 2, Rule, 11);
            c.Icon(ObsidianIcon.Calendar, 23, 23, 24, accent);
            c.Text("Pinned resets", 45, 23, 21, w - 89, Ink, true);
            c.Line(13, 45, w - 13, 45);
            c.Icon(ObsidianIcon.Close, w - 23, 23, 18, Silver);
            if (c.Hit("close", w - 45, 0, 45, 45)) { j.Overlay = false; Changed(); }
            c.Hit("move", 0, 0, w - 46, 45, "Drag to move");
            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            { var next = pos + ImGui.GetIO().MouseDelta; j.X = next.X; j.Y = next.Y; }
            if (ImGui.IsItemDeactivated()) Changed();
            if (rows.Length == 0) c.Text("No pending pins", 18, 73, 18, w - 36, Silver);
            int i = 0;
            foreach (var e in rows)
            {
                int y = 74 + 45 * i++;
                c.Text(e.Name, 15, y, 18, w - 147);
                c.Text(e.Locked(now) ? "Upcoming" : Schedule.Remaining(Schedule.Next(e.Cycle, j.Region, now) - now), w - 129, y, 17, 114, accent, align: 1);
            }
        }
        finally { ImGui.End(); }
    }
}
