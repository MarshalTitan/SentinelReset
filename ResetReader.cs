using Dalamud.Game;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using ContentRoulette = Lumina.Excel.Sheets.ContentRoulette;
using MobHuntOrderType = Lumina.Excel.Sheets.MobHuntOrderType;
using ContentsNote = Lumina.Excel.Sheets.ContentsNote;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Native = FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace SentinelReset;

internal enum Evidence { Unknown, Hint, Locked, Incomplete, Complete }
internal readonly record struct Observation(string Detail, Evidence State, long? ObservedUnix = null)
{
    internal bool Confirmed => State == Evidence.Complete;
    public static implicit operator Observation((string Detail, bool Confirmed) tuple)
        => new(tuple.Detail, tuple.Confirmed ? Evidence.Complete : Evidence.Hint);
}
internal readonly record struct Challenge(string Name, Evidence State);

// Live details are deliberately transient. Only completed tasks and the last
// validated leve sample are journaled. Readings never contain a character ID.
internal sealed class Reading(DateTimeOffset now)
{
    internal readonly Dictionary<string, Observation> Tasks = new();
    internal readonly DateTimeOffset At = now;
    internal int? Leves;
    internal List<Challenge>? Challenges;
    internal bool ChallengeLocked;
    // A positive flag observed on both sides of a live reset can be an old
    // client cache. Wait for a cleared flag or a new duty followed by a sample.
    internal void CheckTransition(HashSet<string> pending)
    {
        if (pending.Count == 0) return;
        foreach (var name in pending.ToArray())
        {
            if (!Tasks.TryGetValue(name, out var flag)) continue;
            if (flag.State == Evidence.Incomplete) pending.Remove(name);
            else if (flag.Confirmed) Tasks[name] = new("Waiting for refreshed bonus", Evidence.Unknown);
        }
    }
    // A clear may allow a fresh sample of this duty's bonus. It never grants
    // credit itself or releases stale daily flags belonging to unrelated duties.
    internal static void DutyReturned(HashSet<string> pending, Func<byte, bool> eligible) =>
        pending.RemoveWhere(name => Roulettes.TryGetValue(name, out var id) && eligible(id));
    internal void Progress(string name, string detail, bool done) =>
        Tasks[name] = new(detail, done ? Evidence.Complete : Evidence.Incomplete);
    internal void Locked(string name, string detail) => Tasks[name] = new(detail, Evidence.Locked);
    internal void Roulette(string name, bool complete, int highest, int required)
    {
        if (highest is > 0 and <= 255 && highest < required) Locked(name, $"Requires level {required}");
        else Progress(name, complete ? "Roulette bonus earned" : "Daily bonus not earned", complete);
    }
    internal void Fashion(bool result, int score, int theme)
    {
        if (result && score is >= 1 and <= 100 && theme > 0 && At >= Schedule.Judge(At))
            Tasks["Fashion Report judging"] = ($"Judged · {score} points", true);
    }
    internal static readonly Dictionary<string, byte> Roulettes = new()
    {
        ["Leveling roulette"] = 1, ["High-level roulette"] = 2, ["Main scenario roulette"] = 3,
        ["Guildhest roulette"] = 4, ["Expert roulette"] = 5, ["Trials roulette"] = 6,
        ["Frontline daily challenge"] = 7, ["Level cap roulette"] = 8, ["Mentor roulette"] = 9,
        ["Alliance raid roulette"] = 15, ["Normal raid roulette"] = 17
    };
    internal static string Mode(string name) => name switch
    {
        "Wondrous Tails pickup" or "Weekly tomestone cap" or "Custom deliveries" or "Allied society quests" or
        "Mini Cactpot" or "Fashion Report judging" => "Game + manual",
        _ when Carnivale.Tasks.Contains(name) => "Azure + manual",
        "Daily hunt bills" or "Weekly elite bills" => "Held bills + manual",
        _ => Roulettes.ContainsKey(name) ? "Game + manual" : "Manual"
    };
    internal bool Current(Cycle cycle, Region region, DateTimeOffset clock) =>
        At <= clock && clock - At < TimeSpan.FromSeconds(30)
        && Schedule.Next(cycle, region, At) == Schedule.Next(cycle, region, clock);

    internal Observation? Status(Entry row, Region region, DateTimeOffset clock)
    {
        if (!Current(row.Cycle, region, clock) || !Tasks.TryGetValue(row.Name, out var status)) return null;
        if (status.ObservedUnix is long at && (!Carnivale.Matches(row) || at <= clock.ToUnixTimeSeconds() - 30)) return null;
        return status;
    }

    internal void Tomes(int earned, int cap)
    {
        if (cap is > 0 and <= 10000 && earned >= 0 && earned <= cap)
            Progress("Weekly tomestone cap", $"{earned} / {cap} tomes", earned == cap);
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
            Progress("Custom deliveries", $"{used} / 12 deliveries", used == 12);
    }
    internal void Allied(int finished, uint remaining)
    {
        if (remaining <= 12 && finished >= 0 && finished <= 12 - (int)remaining)
            Progress("Allied society quests", $"{finished} done · {remaining} available", finished == 12 && remaining == 0);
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
    private (string Name, byte Id, byte Required)[]? roulettes;
    private (int Id, string Name, uint Unlock, ushort Level)[]? challengeRows;
    private (int Index, byte Type)[]? hunts;
    private (string, byte, byte)[] LoadRoulettes()
    {
        var sheet = data.GetExcelSheet<ContentRoulette>(ClientLanguage.English);
        // The native helper expects a roulette row ID. Duplicate completion slots
        // or missing rows after a game update must not grant multiple credits.
        return sheet.Where(r => r.IsInDutyFinder && r.CompletionArrayIndex >= 0)
            .GroupBy(r => r.CompletionArrayIndex).Where(g => g.Count() == 1)
            .Select(g => g.First()).Join(Reading.Roulettes, r => r.RowId, pair => (uint)pair.Value,
                (r, pair) => (pair.Key, pair.Value, r.RequiredLevel)).ToArray();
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
        int highest = 0;
        foreach (var level in ps->ClassJobLevels) highest = Math.Max(highest, (int)level);
        // Each source can independently be unavailable on a game or API update.
        // Give the client time to roll flags forward at the daily/weekly boundary.
        var daily = Schedule.Next(Cycle.Daily, default, now) - now <= TimeSpan.FromDays(1).Subtract(TimeSpan.FromSeconds(30));
        var weekly = Schedule.Next(Cycle.Weekly, default, now) - now <= TimeSpan.FromDays(7).Subtract(TimeSpan.FromSeconds(30));
        if (daily)
        {
            try
            {
                var state = Native.InstanceContent.Instance();
                if (state != null && highest > 0)
                    foreach (var (name, id, required) in roulettes ??= LoadRoulettes())
                    {
                        if (id == 7 && !QuestManager.IsQuestComplete(67063u) && !QuestManager.IsQuestComplete(67064u)
                            && !QuestManager.IsQuestComplete(67065u))
                            sample.Locked(name, "Unlock Frontline");
                        else if (id == 9 && !ps->IsBattleMentor()) sample.Locked(name, "Battle mentor required");
                        else sample.Roulette(name, state->IsRouletteComplete(id), highest, required);
                    }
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
                if (!QuestManager.IsQuestComplete(67928u)) sample.Locked("Wondrous Tails pickup", "Unlock Wondrous Tails");
                else if (ps->HasWeeklyBingoJournal)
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
            if (!QuestManager.IsQuestComplete(66024u)) sample.Locked("Mini Cactpot", "Unlock Mini Cactpot");
            if (!QuestManager.IsQuestComplete(66025u)) sample.Locked("Jumbo Cactpot tickets", "Unlock Jumbo Cactpot");
            if (!QuestManager.IsQuestComplete(68617u)) sample.Locked("Fashion Report judging", "Unlock Fashion Report");
            else if (weekly && now >= Schedule.Judge(now))
            {
                var fashion = AgentFashion.Instance();
                if (fashion != null && fashion->IsAgentActive())
                    sample.Fashion(fashion->OpenType == AgentFashionOpenType.Result,
                        fashion->FashionCheckData.Score, fashion->FashionCheckData.WeeklyTheme);
            }
        }
        catch (Exception) { }
        if (weekly)
        {
            try { ReadChallenges(sample, highest); }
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

    private unsafe void ReadChallenges(Reading sample, int highest)
    {
        if (!QuestManager.IsQuestComplete(66967u)) { sample.ChallengeLocked = true; return; }
        var ui = Native.UIState.Instance();
        var note = Native.ContentsNote.Instance();
        if (ui == null || note == null || note->State != Native.ContentsNote.ContentsNoteState.Loaded ||
            ui->NextChallengeLogResetTimestamp != Schedule.Next(Cycle.Weekly, default, sample.At).ToUnixTimeSeconds()) return;
        var flags = note->CompletionFlags.Length * 8;
        challengeRows ??= data.GetExcelSheet<ContentsNote>()
            .Where(r => r.RowId > 0 && r.RowId <= flags && r.RequiredAmount > 0 && !r.Name.IsEmpty)
            .Select(r => ((int)r.RowId, r.Name.ExtractText(), r.ReqUnlock.RowId, r.LevelUnlock)).ToArray();
        var rows = new List<Challenge>(challengeRows.Length);
        foreach (var (id, name, unlock, required) in challengeRows)
        {
            if (id > flags) continue;
            var locked = (highest > 0 && highest < required) ||
                (unlock != 0 && !ui->IsUnlockLinkUnlockedOrQuestCompleted(unlock));
            var status = note->IsContentNoteComplete(id) ? Evidence.Complete :
                locked ? Evidence.Locked : Evidence.Incomplete;
            rows.Add(new(name, status));
        }
        if (rows.Count > 0) sample.Challenges = rows;
    }

    internal static unsafe int LotteryStatus(ulong character)
    {
        var ps = Native.PlayerState.Instance();
        if (ps == null || !ps->IsLoaded || ps->ContentId != character || character == 0) return 0;
        var agent = AgentLotteryDaily.Instance();
        return agent == null ? 0 : agent->Status;
    }
}
