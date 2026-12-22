# Sentinel Reset

## Install or update

In **Dalamud Settings → Experimental → Custom Plugin Repositories**, add `https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json` once and save. Open `/xlplugins`, search for **Sentinel Reset** and choose **Install** or **Update**. The package includes its SentinelCore libraries.

To rebuild an installed version, open the [release tags](https://github.com/MarshalTitan/SentinelReset/tags) and check out `v` followed by the four-part version shown in Dalamud. Use the dependency files and [validation workflow](.github/workflows/release.yml) from that tag.

Open `/sreset`. Daily and weekly tasks are stored per character. Under **Customize**, select your region for the Jumbo Cactpot draw. The default is North America. Display times use the device clock and time zone.

## Use the checklist

- Select **Done**, **Undo** or the count controls. A star pins a task to the overview. **Show overlay** or `/sreset overlay` toggles a movable panel with four pending pins visible by default. Scroll to see more. Drag the header to move it or drag the bottom corner to resize. Its opacity slider, minimize and close buttons are independent of the main window. A double-click on the title collapses or restores the panel. Position, expanded dimensions, opacity and minimized state are saved per character. Tracking continues while hidden.
- Under **Customize**, hide activities you do not track. Choose an optional reminder interval for any task, from 15 minutes to one day before reset. Pending tasks appear together in a local Dalamud notification. Alerts start off, fire once per cycle and wait through combat, duty, transitions, fishing, gathering and crafting. A reminder can appear when you sign in during its window. A missed cycle sends no late alert.
- Add personal tasks with a daily or weekly target. Duty ID 0 is manual. For a custom duty counter, use the Content Finder Condition row ID or **Use this duty** in an applicable instance. An observed completion advances that counter only. A direct duty clear does not establish a roulette bonus or weekly loot eligibility.
- `/sreset refresh` requests another sample when the character is ready. **Customize → Game readings** controls automatic client readings per character. User-configured duty counters operate separately. A manual correction, including **Undo**, takes priority over a game reading for the rest of its cycle. Select its green **Manual** status to resume automatic detection sooner.
- **Allowances** projects grants from the last known balance. **Record** saves a manual value and pauses automatic balances. **Use game balance** resumes them. If you spend while relying on manual balances, record the new balance. An unsampled balance remains unknown.

- Select **Confirmed** or **History** to see exactly which active tasks contribute to the total. Each shows its source, time and reset. The last 512 completed activities from prior cycles are kept separately. History starts with records still present at the time of the upgrade.
- **Challenge log** shows individual weekly game flags. Open the game's Timers and Challenge Log if this week's data has not loaded. These flags stay separate from the checklist total.
- To make progress available to Sentinel Duo, turn on **Customize → Share counts with Duo** on this character. The local endpoint supplies four numbers only. Choose which friends can see those numbers in Duo. Sharing starts off.

## Masked Carnivale with Sentinel Azure

Under **Customize**, show the Novice, Moderate or Advanced Masked Carnivale activities you want on **Weekly**. Each starts hidden and can be checked manually. To use automatic confirmation, enable game readings and load Sentinel Azure. Open the in-game Masked Carnivale briefing for at least three seconds, then reopen it after a challenge to refresh reward credit. Use `/sreset refresh` to check immediately.

Reset reads `Sentinel.SentinelAzure.Progress.v1` locally only for characters tracking these activities. It checks the current character, Tuesday 08:00 UTC reset, observation age and three distinct challenge stages. Each verified weekly reward counts once. An unknown flag stays unconfirmed. Lifetime stage clears never grant weekly credit. Only checklist completions are saved, and the existing manual override and sharing settings still apply.

## How confirmation works

**Complete** or **Game** identifies a positive reading. **Incomplete** means the observed game flag or count is still short of the target. **Locked** indicates a known level, quest or timing restriction. Unverified unlock conditions may still exist. **Unconfirmed** means there is insufficient evidence. **Duty** marks a matching clear. **Manual** marks a player correction, including Undo.

Each visible task contributes at most once for its own cycle. A daily reset leaves weekly tasks alone. Separate Grand Company and Jumbo Cactpot boundaries apply even after an offline reset. Two confirmations can reflect a roulette and a weekly activity. Check **History** to see both.

| Activity | Evidence |
| --- | --- |
| Daily roulettes | Reads the client's completion flag for eleven recognized Duty Finder entries, including the Frontline daily challenge. A specific duty name alone never grants credit. |
| Wondrous Tails | Uses the held journal's expiry to identify this week's pickup. An older journal can still have seals and remains unconfirmed this week. A recorded pickup survives handing in the journal. Hand-in and rewards are separate. |
| Weekly tomestones | Reads the game's weekly earned amount and active limit. Credit requires reaching a valid limit. |
| Custom deliveries | Shows used allowances when the client reset matches the current week. All twelve confirm the task. |
| Allied society quests | Shows completed daily quest records and unused allowances. All twelve completed with none remaining confirm the task. |
| Hunts | Shows held bill counts by category. Old kill records can persist, so confirm daily and elite goals manually. |
| Leve allowances | Reads a valid game balance and next grant time. In the absence of a fresh reading the displayed value is a projection. |
| Challenge Log | The game must have loaded the weekly flags and a matching reset timestamp. Opening the native log and Timers can populate these. |
| Mini Cactpot | Observes play and result transitions for three distinct games in the same day. Earlier games before loading Reset need manual confirmation. |
| Fashion Report | Reads a live result with a valid score during judging. An earlier high score or a preview alone cannot confirm this week. |
| Raid and alliance raid rewards | Confirm manually. Lifetime clear flags and a loot roll do not establish weekly reward eligibility. Show **Alliance raid rewards** under **Customize** for a separate counter. |
| Grand Company supply and Jumbo tickets | Confirm manually. The client bindings do not expose reliable cycle-specific completion for these activities. The selected region sets the Jumbo draw boundary. |

Reset checks on login, initialization, duty completion, return from an instance and relevant native window updates. A 15-second fallback runs outside combat, PvP and transitions. While a Mini Cactpot board is active, its state is also checked once a second. They use local game data and make no server requests. Each source can be unavailable independently. The plugin briefly waits at daily and weekly resets to allow the client to refresh flags. A roulette still flagged complete across a live reset waits for the flag to clear or a matching duty followed by fresh game evidence. Check Duty Finder or reconnect if a stale flag persists. An absent observation never removes a previously recorded completion in the same cycle.

Profiles are selected by a one-way digest of the character content ID. Task names, reminder settings and corrections stay in local configuration. Custom task names can appear in your own notifications. Hub receives aggregate counts and a countdown.

## In-game checks

1. Compare **Daily** to Duty Finder before and after a roulette, then complete the same duty directly. Test an ordinary custom duty counter separately.
2. Compare **Weekly** with the currency window, current journal and delivery allowances. Test a journal held over from last week. Compare the leve projection before and after spending.
3. Undo an automatic completion and refresh. Confirm the override persists, then select the manual status to resume automatic readings.
4. Set a reminder, hide a task, resize and minimize the overlay, reload and switch characters. Verify each setting independently.
5. Complete Frontline as the only active confirmation. Check for 1 of 22, then 0 of 22 at daily reset, then 1 of 22 after the next completion. Verify the archived entry and repeat with a weekly completion still in force.
6. Check three Mini Cactpot boards, a Fashion Report result and a weekly Challenge Log refresh. Compare against the native game windows. Verify the four totals available to Duo and turn sharing back off.

## Timing references

| Rule | UTC schedule |
| --- | --- |
| Daily and weekly | 15:00 daily and Tuesday 08:00 weekly |
| Grand Company supply | 20:00 daily |
| Fashion Report | Tuesday reset with Friday 08:00 judging |
| Jumbo draw | Saturday 09:00 Oceania, 12:00 Japan, 19:00 Europe and Sunday 02:00 North America |
| Leves | Three at 00:00 and 12:00, capped at 100 |

See [Wondrous Tails](https://na.finalfantasyxiv.com/lodestone/topics/detail/159309cb1ef0706cf37a9a91e3e18865b70097a6), [the Lodestone draw schedule](https://na.finalfantasyxiv.com/lodestone/playguide/contentsguide/goldsaucer/cactpot/), [Fashion Report](https://na.finalfantasyxiv.com/lodestone/playguide/contentsguide/goldsaucer/fashionreport/), [reset schedules](https://ffxiv.consolegameswiki.com/wiki/Timers) and [FFXIV Watch](https://ffxiv.watch/).

## Build and verification

Use .NET 10, Dalamud API 15 and the pinned SentinelCore packages. Set `DALAMUD_HOME` if the Dalamud dev libraries are outside the default Windows directory. Run these commands from this project on a Windows build host.

```sh
python .github/package.py prepare
dotnet restore tests/Tests.csproj --locked-mode
dotnet build tests/Tests.csproj -c Release --no-restore
dotnet run --project tests/Tests.csproj -c Release --no-build
python .github/package.py check
```

The pinned package digests are checked against the embedded libraries. Test data is excluded from the release assembly. The plugin includes its Core libraries. The main command, plugin installer controls and appearance panel use the shared companion host. Modern 3 Obsidian is the default and Modern 2 is selectable. The local summary endpoint is `Sentinel.SentinelReset.Summary.v1`. The optional `Sentinel.SentinelReset.Duo.v1` returns `dailyDone|dailyTotal|weeklyDone|weeklyTotal` on the game thread, or an empty string when unavailable or disabled.

## Local dashboard and diagnostics

Hub shows pending daily and weekly activities using the same grouping as the checklists. Disabled activities are excluded. Entries currently known to be unavailable appear separately. Remaining counts include entries waiting for confirmation. Rewind can record typed duty credits, new readings, rollover and save failures. Task names and personal notes stay local to Reset.

## Weekly planner · 0.2.1.0

Set your playtime and adjust each task estimate. Every entry starts at 20 minutes. Tasks with less than two hours left come first, with pins, earlier deadlines and shorter sessions breaking ties. The planner leaves deferred and locked tasks out of the current time budget. Review the list and use Schedule reminders to send up to 24 generic timed appointments to Scheduler. This action never queues content. Hub can read eligible built-in recommendations. Custom task names stay local.

The calendar groups resets by deadline and shows consecutive recorded cycles. Gaps in the recorded history break a streak. Weekly history groups completions by their actual reset boundary. Only explicit incomplete readings in the final two minutes are retained as unclaimed candidates. A late recorded completion supersedes those observations. Confirm a miss yourself if the reward was actually lost. Roster comparisons use anonymous, timestamped local slots when that provider is available.
