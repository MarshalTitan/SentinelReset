using Dalamud.Game;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using ContentRoulette = Lumina.Excel.Sheets.ContentRoulette;
using MobHuntOrderType = Lumina.Excel.Sheets.MobHuntOrderType;
using Native = FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace SentinelReset;

// Live details are deliberately transient. Only completed tasks and the last
// validated leve sample are journaled. Readings never contain a character ID.
internal sealed class Reading(DateTimeOffset now)
{
    internal readonly Dictionary<string, (string Detail, bool Confirmed)> Tasks = new();
    internal readonly DateTimeOffset At = now;
    internal int? Leves;
    internal static readonly Dictionary<string, byte> Roulettes = new()
    {
        ["Leveling roulette"] = 1, ["High-level roulette"] = 2, ["Main scenario roulette"] = 3,
        ["Guildhest roulette"] = 4, ["Expert roulette"] = 5, ["Trials roulette"] = 6,
        ["Frontline daily challenge"] = 7, ["Level cap roulette"] = 8, ["Mentor roulette"] = 9,
        ["Alliance raid roulette"] = 15, ["Normal raid roulette"] = 17
    };
    internal static string Mode(string name) => name switch
    {
        "Wondrous Tails pickup" or "Weekly tomestone cap" or "Custom deliveries" or "Allied society quests" => "Game + manual",
        "Daily hunt bills" or "Weekly elite bills" => "Held bills + manual",
        _ => Roulettes.ContainsKey(name) ? "Game + manual" : "Manual"
    };
    internal bool Current(Cycle cycle, Region region, DateTimeOffset clock) =>
        At <= clock && clock - At < TimeSpan.FromSeconds(30)
        && Schedule.Next(cycle, region, At) == Schedule.Next(cycle, region, clock);

    internal void Tomes(int earned, int cap)
    {
        if (cap is > 0 and <= 10000 && earned >= 0 && earned <= cap)
            Tasks["Weekly tomestone cap"] = ($"{earned} / {cap} tomes", earned == cap);
    }

    internal void Tails(DateTimeOffset expires, int seals)
    {
        if (seals is < 0 or > 9 || expires <= At) return;
        // A journal can carry over once. Possession alone does not establish
        // pickup during this week and pickup does not mean it was handed in.
        var expected = Schedule.Next(Cycle.Weekly, default, At).AddDays(7);
        bool current = (expires - expected).Duration() < TimeSpan.FromMinutes(2);
        var detail = current ? $"{seals} / 9 seals" : $"Earlier journal · {seals} / 9";
        Tasks["Wondrous Tails pickup"] = (detail, current);
    }
    internal void Deliveries(int used, DateTimeOffset next)
    {
        if (used is >= 0 and <= 12 && (next - Schedule.Next(Cycle.Weekly, default, At)).Duration() < TimeSpan.FromMinutes(2))
            Tasks["Custom deliveries"] = ($"{used} / 12 deliveries", used == 12);
    }
    internal void Allied(int finished, uint remaining)
    {
        if (remaining <= 12 && finished >= 0 && finished <= 12 - (int)remaining)
            Tasks["Allied society quests"] = ($"{finished} done · {remaining} available", finished == 12 && remaining == 0);
    }
    internal void Balance(int value, DateTimeOffset next)
    {
        if (value is >= 0 and <= 100 && (next - Schedule.NextLeve(At)).Duration() < TimeSpan.FromMinutes(2))
            Leves = value;
    }
}

// Called on the framework thread while the player is stable. No hooks, packets,
// server requests, retained game pointers or localised text parsing.
internal sealed class ResetReader(IDataManager data)
{
    private (string Name, byte Id)[]? roulettes;
    private (int Index, byte Type)[]? hunts;
    private (string, byte)[] LoadRoulettes()
    {
        var sheet = data.GetExcelSheet<ContentRoulette>(ClientLanguage.English);
        return Reading.Roulettes.Where(item =>
            sheet.GetRowOrDefault(item.Value) is { IsInDutyFinder: true, CompletionArrayIndex: >= 0 })
            .Select(item => (item.Key, item.Value)).ToArray();
    }
    private (int, byte)[] LoadHunts() =>
        data.GetExcelSheet<MobHuntOrderType>()
            .Where(r => r.RowId < Native.MobHunt.MaxMarkIndex && r.Type is 1 or 2)
            .Select(r => ((int)r.RowId, r.Type)).ToArray();

    internal unsafe Reading? Read(ulong character, DateTimeOffset now)
    {
        var ps = Native.PlayerState.Instance();
        if (ps == null || !ps->IsLoaded || ps->ContentId != character || character == 0) return null;
        var sample = new Reading(now);
        // Each source can independently be unavailable on a game or API update.
        // Give the client time to roll flags forward at the daily/weekly boundary.
        var daily = Schedule.Next(Cycle.Daily, default, now) - now <= TimeSpan.FromDays(1).Subtract(TimeSpan.FromSeconds(30));
        var weekly = Schedule.Next(Cycle.Weekly, default, now) - now <= TimeSpan.FromDays(7).Subtract(TimeSpan.FromSeconds(30));
        if (daily)
        {
            try
            {
                var state = Native.InstanceContent.Instance();
                if (state != null)
                    foreach (var (name, id) in roulettes ??= LoadRoulettes())
                        if (state->IsRouletteComplete(id)) sample.Tasks[name] = ("Roulette complete", true);
            }
            catch (Exception) { }
            try
            {
                var quests = QuestManager.Instance();
                if (quests != null)
                {
                    int finished = 0;
                    foreach (var quest in quests->DailyQuests)
                        if (quest.QuestId != 0 && quest.IsCompleted) finished++;
                    sample.Allied(finished, quests->GetBeastTribeAllowance());
                }
            }
            catch (Exception) { }
        }
        if (weekly)
        {
            try
            {
                var manager = InventoryManager.Instance();
                if (manager != null)
                    sample.Tomes(manager->GetWeeklyAcquiredTomestoneCount(), InventoryManager.GetLimitedTomestoneWeeklyLimit());
            }
            catch (Exception) { }
            try
            {
                if (ps->HasWeeklyBingoJournal)
                    sample.Tails(DateTimeOffset.FromUnixTimeSeconds(ps->GetWeeklyBingoExpireUnixTimestamp()), ps->WeeklyBingoNumPlacedStickers);
            }
            catch (Exception) { }
            try
            {
                var deliveries = SatisfactionSupplyManager.Instance();
                if (deliveries != null)
                    sample.Deliveries(deliveries->GetUsedAllowances(), deliveries->GetResetDateTime());
            }
            catch (Exception) { }
        }
        try
        {
            var quests = QuestManager.Instance();
            if (quests != null)
                sample.Balance(quests->NumLeveAllowances, DateTimeOffset.FromUnixTimeSeconds(QuestManager.GetNextLeveAllowancesUnixTimestamp()));
        }
        catch (Exception) { }
        try
        {
            // A completed order can retain its kill counts. Held daily/weekly
            // bills are hints, never proof of this cycle's reward.
            var hunt = Native.MobHunt.Instance();
            if (hunt != null)
            {
                int regular = 0, elite = 0;
                foreach (var (index, type) in hunts ??= LoadHunts())
                {
                    if (!hunt->IsMarkBillObtained(index)) continue;
                    if (type == 1) regular++;
                    else elite++;
                }
                sample.Tasks["Daily hunt bills"] = ($"{regular} held", false);
                sample.Tasks["Weekly elite bills"] = ($"{elite} held", false);
            }
        }
        catch (Exception) { }
        return ps->IsLoaded && ps->ContentId == character ? sample : null;
    }
}
