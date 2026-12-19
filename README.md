# Sentinel Reset

Open `/sreset`. Daily and weekly tasks are stored per character. Under **Customize**, select your region for the Jumbo Cactpot draw. The default is North America. Display times use the device clock and time zone.

## Use the checklist

- Select **Done**, **Undo** or the count controls. A star pins a task to the overview. **Show overlay** or `/sreset overlay` toggles a movable panel showing up to four pending pins. Drag the header to move it.
- Under **Customize**, hide activities you do not track. Choose an optional reminder interval for any task, from 15 minutes to one day before reset. Pending tasks appear together in a local Dalamud notification. Alerts start off, fire once per cycle and wait through combat, duty, transitions, fishing, gathering and crafting. A reminder can appear when you sign in during its window. A missed cycle sends no late alert.
- Add personal tasks with a daily or weekly target. Duty ID 0 is manual. For a custom duty counter, use the Content Finder Condition row ID or **Use this duty** in an applicable instance. An observed completion advances that counter only. A direct duty clear does not establish a roulette bonus or weekly loot eligibility.
- `/sreset refresh` requests another sample when the character is ready. **Customize → Game readings** controls automatic client readings per character. User-configured duty counters operate separately. A manual correction, including **Undo**, takes priority over a game reading for the rest of its cycle. Select its green **Manual** status to resume automatic detection sooner.
- **Allowances** projects grants from the last known balance. **Record** saves a manual value and pauses automatic balances. **Use game balance** resumes them. If you spend while relying on manual balances, record the new balance. An unsampled balance remains unknown.

## How confirmation works

**Game** records a positive observation. **Duty** marks progress from a matching clear and **Manual** records your own input. **Unconfirmed** means the current cycle still needs evidence. It can also mean the content is locked or the game has no current data. A timer rollover clears that cycle's confirmations even when you were offline. It cannot grant a reward.

| Activity | Evidence |
| --- | --- |
| Daily roulettes | Reads the client's completion flag for eleven recognized Duty Finder entries, including the Frontline daily challenge. A specific duty name alone never grants credit. |
| Wondrous Tails | Uses the held journal's expiry to identify this week's pickup. An older journal can still have seals and remains unconfirmed this week. A recorded pickup survives handing in the journal. Hand-in and rewards are separate. |
| Weekly tomestones | Reads the game's weekly earned amount and active limit. Credit requires reaching a valid limit. |
| Custom deliveries | Shows used allowances when the client reset matches the current week. All twelve confirm the task. |
| Allied society quests | Shows completed daily quest records and unused allowances. All twelve completed with none remaining confirm the task. |
| Hunts | Shows held bill counts by category. Old kill records can persist, so confirm daily and elite goals manually. |
| Leve allowances | Reads a valid game balance and next grant time. In the absence of a fresh reading the displayed value is a projection. |
| Other built-in tasks | Manually confirm raid rewards, Grand Company supply, Mini Cactpot, Jumbo tickets and Fashion Report judging. The draw region sets the ticket boundary. Judging unlocks on Friday. |

Client observations run on the framework thread about every 15 seconds outside combat, PvP and area transitions. They use local game data and make no server requests. Each source can be unavailable independently. The plugin briefly waits at daily and weekly resets to allow the client to refresh flags. Check the game when a boundary occurs during a duty or when a value looks stale. An absent observation never removes a previously recorded completion in the same cycle.

Profiles are selected by a one-way digest of the character content ID. Task names, reminder settings and corrections stay in local configuration. Custom task names can appear in your own notifications. Hub receives aggregate counts and a countdown.

## In-game checks

1. Compare **Daily** to Duty Finder before and after a roulette, then complete the same duty directly. Test an ordinary custom duty counter separately.
2. Compare **Weekly** with the currency window, current journal and delivery allowances. Test a journal held over from last week. Compare the leve projection before and after spending.
3. Undo an automatic completion and refresh. Confirm the override persists, then select the manual status to resume automatic readings.
4. Set a reminder, hide a task, move the overlay, reload and switch characters. Verify settings restore independently. Confirm a new cycle across an offline reset.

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

The pinned package digests are checked against the embedded libraries. Test data is excluded from the release assembly. The plugin includes its Core libraries. The main command, plugin installer controls and appearance panel use the shared companion host. Modern 3 Obsidian is the default and Modern 2 is selectable. The local summary endpoint is `Sentinel.SentinelReset.Summary.v1`.
