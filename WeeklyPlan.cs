using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Bindings.ImGui;
using SentinelCore.Ipc;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelReset;

public sealed record AtRisk(Guid Task, DateTimeOffset End, DateTimeOffset Sampled, bool Confirmed=false);
internal sealed record Suggested(Entry Row, DateTimeOffset Deadline, int Duration, bool Fits);

public sealed partial class Journal
{
    public int Budget {get;set;}=60;
    public List<AtRisk> Expiring {get;set;}=[];
    internal bool ObserveDeadlines(DateTimeOffset now,Reading current)
    {
        if(!ReadGame || current.At>now || now-current.At>=TimeSpan.FromSeconds(30))return false;
        bool changed=false;
        foreach(var e in Active())
        {
            if(e.Custom || e.Duty!=0)continue;
            var end=Schedule.Next(e.Cycle,Region,now);
            if(end-now>TimeSpan.FromMinutes(2))continue;
            if(e.Complete(now,Region) || e.HasManualOverride(now,Region))
            {
                changed|=Expiring.RemoveAll(x=>x.Task==e.Id&&x.End==end)>0;continue;
            }
            if(current.Status(e,Region,now)?.State!=Evidence.Incomplete)continue;
            var row=Expiring.FindIndex(x=>x.Task==e.Id&&x.End==end);
            var sample=new AtRisk(e.Id,end,current.At);
            if(row>=0)Expiring[row]=sample;else Expiring.Add(sample);
            changed=true;
        }
        if(Expiring.Count>256)Expiring.RemoveRange(0,Expiring.Count-256);
        return changed;
    }
    internal int Streak(Entry row,DateTimeOffset now)
    {
        var end=Schedule.Next(row.Cycle,Region,now);
        int count=row.Complete(now,Region)?1:0;
        int days=row.Cycle is Cycle.Daily or Cycle.Supply?1:7;
        var cycles=History.Where(x=>x.Id==row.Id).Select(x=>x.End).ToHashSet();
        while(cycles.Contains(end=end.AddDays(-days)))count++;
        return count;
    }
    internal Suggested[] Recommend(DateTimeOffset now,Func<Entry,bool> eligible)
    {
        int available=Math.Clamp(Budget,1,1440),elapsed=0;
        var rows=Upcoming(now).Where(x=>!x.Locked(now)&&eligible(x))
            .Select(x=>new Suggested(x,Schedule.Next(x.Cycle,Region,now),Math.Clamp(x.Minutes,1,720),false))
            .OrderBy(x=>x.Deadline-now<=TimeSpan.FromHours(2)?0:1)
            .ThenBy(x=>x.Row.PlannedFor is {} t&&t>now&&t<x.Deadline?1:0)
            .ThenByDescending(x=>x.Row.Pinned).ThenBy(x=>x.Deadline).ThenBy(x=>x.Duration).ToArray();
        for(int i=0;i<rows.Length;i++)
        {
            var item=rows[i];
            if(item.Row.PlannedFor is {} t && t>now && t<item.Deadline || elapsed+item.Duration>available ||
                now.AddMinutes(elapsed+item.Duration)>item.Deadline)continue;
            elapsed+=item.Duration;
            rows[i]=item with {Fits=true};
        }
        return rows;
    }
}

internal sealed partial class Feature
{
    internal static bool Counts(string? s)=>s=="Unconfirmed" || s is {Length:>0 and <=20} && s.All(c=>char.IsAsciiDigit(c)||c is ' ' or '/' or '—' or '-');
    private PlanningPort? planning;
    private IDalamudPluginInterface? plannerApi;
    private ICommandManager? commands;
    private int planOffset,planMode;
    private ulong sendFor;
    private (Guid Id,int Minutes)[]? requested;
    private bool goalsRequested,compareRoster;
    private string[] rosterOverview=[];
    private sealed record Account(int Slot,string Daily,string Weekly,long ObservedUnix);
    internal void Planning(IDalamudPluginInterface pi,ICommandManager manager)
    {
        plannerApi=pi;commands=manager;
        planning=new(pi,"SentinelReset",Offers,snapshot:()=>Book is {} j && Live?JsonSerializer.Serialize(new{j.Budget}):"",
            restore:(json,apply)=>
            {
                if(Book is not {} current || !Live)return false;
                using var doc=JsonDocument.Parse(json);var obj=doc.RootElement;
                if(obj.EnumerateObject().Count()!=1 || !obj.GetProperty("Budget").TryGetInt32(out var budget) || budget is <1 or >1440)return false;
                if(apply){current.Budget=budget;Changed();}
                return true;
            });
    }
    private IEnumerable<ActivityOffer> Offers()
    {
        if(!Live || Book is not {} j || framework?.IsInFrameworkUpdateThread!=true)return [];
        var now=Clock();
        return j.Recommend(now,e=>!Unavailable(e,j,now)&& !e.Custom)
            .Where(x=>x.Deadline>=now.AddMinutes(x.Duration)).Select(x=>new ActivityOffer("Daily",
                x.Row.Name,LiveStatus(x.Row,j,now)?.State==Evidence.Incomplete?"Observed incomplete before reset":"Selected checklist task · completion unconfirmed",
                "Checklist progress",x.Duration,x.Deadline-now<=TimeSpan.FromHours(2)?95:x.Row.Pinned?65:25,
                x.Row.Pinned?70:40,DeadlineUtc:x.Deadline.ToUnixTimeSeconds()));
    }

    private void DispatchPlans()
    {
        if(!Live || Book==null || plannerApi==null || character!=sendFor)return;
        if(goalsRequested)
        {
            goalsRequested=false;
            try{if(commands?.ProcessCommand("/sgoals achievements")!=true)Tell("Goals unavailable.");}
            catch{Tell("Goals unavailable.");}
        }
        if(compareRoster)
        {
            compareRoster=false;
            rosterOverview=[];
            try
            {
                var ipc=plannerApi.GetIpcSubscriber<string>("SentinelRoster.Resets.v1");
                if(ipc.HasFunction && ipc.InvokeFunc() is {Length:>0 and <=8192} json)
                {
                    var time=Clock().ToUnixTimeSeconds();
                    rosterOverview=(JsonSerializer.Deserialize<Account[]>(json)??[]).Where(x=>x is {Slot:>=0,ObservedUnix:>0} &&
                        x.ObservedUnix<=time && Counts(x.Daily) && Counts(x.Weekly)).Take(16)
                        .Select(x=>$"Slot {x.Slot} · roulettes {x.Daily} · weekly tomes {x.Weekly} · {(time-x.ObservedUnix)/60} min ago").ToArray();
                }
            }catch{}
            if(rosterOverview.Length==0)Tell("No local Roster totals available.");
        }
        if(requested is not {} intent)return;
        requested=null;
        try
        {
            var now=Clock();
            var rows=Book.Recommend(now,e=>!Unavailable(e,Book,now)).Where(x=>x.Fits).Take(24).ToArray();
            if(!intent.SequenceEqual(rows.Select(x=>(x.Row.Id,x.Duration)))){Tell("Schedule changed. Review the revised list.");return;}
            var api=plannerApi.GetIpcSubscriber<string,bool>("Sentinel.SentinelScheduler.Plan.v1");
            // Never pass custom titles or persistent task IDs between plugins.
            string json=JsonSerializer.Serialize(rows.Select(x=>new {Plugin="SentinelReset",Minutes=x.Duration,RowId=x.Row.Duty}));
            Tell(api.HasFunction && api.InvokeFunc(json)?"Reminders added. Review Calendar in Scheduler.":"Scheduler unavailable, full or already scheduled.");
        }
        catch{Tell("Scheduler unavailable.");}
    }

    private void WeeklyPlan(ObsidianCanvas c, Journal j,DateTimeOffset now)
    {
        Heading(c,"Weekly planner","Estimates exclude travel. A pending task can still need an unlock or game reading.",165);
        float y=108,w=c.Width;
        if(c.Button("issuePlanner","Report Issue",w-157,8,151,42) && plannerApi!=null)
            Tell(PlanningPort.Report(plannerApi,"SentinelReset")?"Opened Rewind.":"Rewind unavailable.");
        c.Cursor(5,y);ImGui.SetNextItemWidth((w-10)*c.Scale);
        if(ImGui.Combo("##planner",ref planMode,new[]{"Available playtime","Reset calendar and streaks","Missed rewards and weekly history","Other local clients"},4))planOffset=0;
        y+=53;
        void Info(string label,uint tone=Silver){c.Text(label,5,y+20,21,w-12,tone);y+=42;}
        if(planMode==0)
        {
            int budget=Math.Clamp(j.Budget,1,1440);
            Field(c,y,"Available minutes",()=>{if(ImGui.InputInt("##minutes",ref budget)){j.Budget=Math.Clamp(budget,1,1440);Changed();}});
            y+=53;
            var rows=j.Recommend(now,e=>!Unavailable(e,j,now));
            var fits=rows.Where(x=>x.Fits).Take(24).ToArray();
            Info($"{fits.Length} fit now · {fits.Sum(x=>x.Duration)} of {j.Budget} min · {rows.Sum(x=>x.Duration)} min outstanding",Mint);
            if(fits.Length>0 && c.Button("sendPlanner","Schedule reminders",5,y,222,40))
            {requested=fits.Select(x=>(x.Row.Id,x.Duration)).ToArray();sendFor=character;}
            if(c.Button("openPlanner","Open Goals",235,y,151,40)){goalsRequested=true;sendFor=character;}
            y+=48;
            Info("Review entries first. Sends up to 24 timed reminders without labels.");
            foreach(var s in rows.OrderByDescending(x=>x.Fits).Skip(planOffset).Take(5))
            {
                var e=s.Row;
                var planned=e.PlannedFor is {} t && t>now && t<s.Deadline;
                Info($"{(s.Fits?"Now":planned?"Later":"Outside budget")} · {e.Name} · {s.Duration} min",s.Fits?Mint:Silver);
                Info($"Resets {s.Deadline.LocalDateTime:ddd HH:mm} · {(planned?$"planned {e.PlannedFor!.Value.LocalDateTime:g}":"no later time")}");
                if(c.Button("less"+e.Id,"−5 min",5,y,113,39)){e.Minutes=Math.Max(1,s.Duration-5);Changed();}
                if(c.Button("more"+e.Id,"+5 min",126,y,113,39)){e.Minutes=Math.Min(720,s.Duration+5);Changed();}
                if(c.Button("postpone"+e.Id,"+1 hour",247,y,117,39))
                {
                    var when=(planned?e.PlannedFor!.Value:now).AddHours(1);
                    if(when.AddMinutes(s.Duration)<=s.Deadline){e.PlannedFor=when;Changed();}else Tell("Not enough time before reset.");
                }
                y+=43;
                if(c.Button("planDay"+e.Id,"Next day",5,y,122,39))
                {
                    var when=(planned?e.PlannedFor!.Value:now).AddDays(1);
                    if(when.AddMinutes(s.Duration)<=s.Deadline){e.PlannedFor=when;Changed();}else Tell("Not enough time before reset.");
                }
                if(planned&&c.Button("clearPlan"+e.Id,"Clear time",135,y,140,39)){e.PlannedFor=null;Changed();}
                y+=56;
            }
            Pager(c,y,ref planOffset,rows.Length,5);y+=60;
        }
        else if(planMode==1)
        {
            foreach(var group in j.Active().GroupBy(e=>Schedule.Next(e.Cycle,j.Region,now)).OrderBy(g=>g.Key))
            {
                Info($"{group.Key.LocalDateTime:f} · {Schedule.Remaining(group.Key-now)}",Gold);
                foreach(var e in group.OrderByDescending(x=>x.Pinned))
                    Info($"{e.Name} · {j.Streak(e,now)} recorded cycles · {(e.Complete(now,j.Region)?"done":"pending")}");
            }
        }
        else if(planMode==2)
        {
            Info("Weekly activity history · observed or manually recorded",Mint);
            foreach(var period in j.History.Where(x=>x.Cycle is not (Cycle.Daily or Cycle.Supply)).GroupBy(x=>x.End).OrderByDescending(x=>x.Key).Take(8))
                Info($"Ended {period.Key.LocalDateTime:g} · {period.Count()} completed");
            Info("Unclaimed at last reading · confirm misses manually",Gold);
            var list=j.Expiring.Where(x=>x.End<=now).OrderByDescending(x=>x.End).ToArray();
            if(list.Length==0)Info("No eligible readings in the final two minutes of a cycle.");
            foreach(var obs in list.Skip(planOffset).Take(6))
            {
                Info($"{j.Items.Find(e=>e.Id==obs.Task)?.Name??"Removed task"} · {obs.Sampled.LocalDateTime:g}");
                if(c.Button("miss"+obs.Task+obs.End.Ticks,obs.Confirmed?"Miss confirmed · undo":"Confirm missed reward",4,y,285,39))
                {j.Expiring[j.Expiring.IndexOf(obs)]=obs with {Confirmed=!obs.Confirmed};Changed();}
                y+=49;
            }
            Pager(c,y,ref planOffset,list.Length,6);y+=60;
        }
        else
        {
            if(c.Button("rosterComparison","Refresh from Roster",4,y,237,41)){compareRoster=true;sendFor=character;}
            y+=53;
            Info("Last observed counts by local slot · refresh for current readings.");
            foreach(var line in rosterOverview)Info(line);
        }
        End(c,y);
    }
}
