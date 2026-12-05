using System.Numerics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.EntitySystem;
using SwiftlyS2.Shared.Events;
using SwiftlyS2.Shared.GameEventDefinitions;
using SwiftlyS2.Shared.Misc;
using SwiftlyS2.Shared.Natives;
using SwiftlyS2.Shared.Plugins;
using SwiftlyS2.Shared.SchemaDefinitions;

namespace SpawnCapacity;

[PluginMetadata(Id="SpawnCapacity",Version="0.1.0",Name="Spawn Capacity",Author="OZLIN",
    Description="Add validated native T and CT spawn points on opted-in maps.")]
public sealed class Plugin(ISwiftlyCore core) : BasePlugin(core)
{
    private const string T="info_player_terrorist", CT="info_player_counterterrorist";
    private readonly Dictionary<Spot,CHandle<SpawnPoint>> made = [];
    private string map="";
    private Settings? settings;
    private Plan? plan;
    private int ticks;
    private bool waiting;
    private Guid prestart,status;

    public override void Load(bool hotReload)
    {
        Core.Event.OnMapLoad+=MapLoad;
        Core.Event.OnMapUnload+=MapUnload;
        Core.Event.OnTick+=Tick;
        prestart=Core.GameEvent.HookPost<EventRoundPrestart>(_=>{
            if (settings is not null) Attempt(true);
            return HookResult.Continue;
        });
        status=Core.Command.RegisterCommand("spawncapacity_status",ctx=>{
            if(ctx.IsSentByPlayer) return;
            var p=plan;
            var net=made.Where(x=>Usable(x.Value.Value)).ToArray();
            int t=net.Count(x=>x.Key.Side==Side.Terrorist), ct=net.Length-t;
            ctx.Reply(p is null ? $"Spawn Capacity: {map} {(waiting?"waiting":"inactive; starts on configured map load")}" :
                $"Spawn Capacity: {map}: T {p.ExistingT}+{t}/{settings?.TargetT} CT {p.ExistingCT}+{ct}/{settings?.TargetCT}; probes={p.Probes}");
        });
        // Don't backfill mid-round on a hot load. The next configured map load arms it.
    }

    public override void Unload()
    {
        Core.Event.OnMapLoad-=MapLoad;
        Core.Event.OnMapUnload-=MapUnload;
        Core.Event.OnTick-=Tick;
        Core.GameEvent.Unhook(prestart);
        Core.Command.UnregisterCommand(status);
        // Leave spawned points until map change rather than stranding players in a live round.
        Reset();
    }

    private void Reset()
    {
        made.Clear();
        settings=null; plan=null; waiting=false; ticks=0; map="";
    }
    private void MapUnload(IOnMapUnloadEvent _) => Reset();
    private void MapLoad(IOnMapLoadEvent e)
    {
        Reset();
        string name=e.MapName.Replace('\\','/').Split('/').Last();
        if(name.Length is <1 or >120 || name.Any(ch=>!char.IsAsciiLetterOrDigit(ch)&&ch!='_'&&ch!='-')) return;
        map=name;
        try
        {
            var file=Path.Combine(Core.PluginPath,"maps",map+".json");
            if(!File.Exists(file)) return;
            if(new FileInfo(file).Length>65536) throw new InvalidDataException("Map settings exceed 64 KiB.");
            settings=JsonSerializer.Deserialize<Settings>(File.ReadAllText(file),
                new JsonSerializerOptions { PropertyNameCaseInsensitive=true, AllowTrailingCommas=true,
                    ReadCommentHandling=JsonCommentHandling.Skip,
                    UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow })
                ?? throw new InvalidDataException("Empty configuration.");
            settings.Validate();
            waiting=true;
        }
        catch(Exception ex)
        {
            settings=null;
            Core.Logger.LogWarning("Spawn Capacity disabled for {Map}: {Reason}",map,ex.Message);
        }
    }
    private void Tick()
    {
        if (!waiting) return;
        ticks++;
        if (ticks==1 || ticks%8==0) Attempt(ticks>=128);
    }
    private static bool Usable(SpawnPoint? ent) => ent is { IsValid:true, Enabled:true };
    private IEnumerable<Spot> Existing(string classname, Side side, bool enabledOnly)
    {
        foreach(var s in Core.EntitySystem.GetAllEntitiesByDesignerName<SpawnPoint>(classname))
        {
            if(!s.IsValid || (enabledOnly&&!s.Enabled) || s.AbsOrigin is not {} v) continue;
            if(made.Values.Any(h=>h.Value is {} own && own.IsValid && own.Index==s.Index)) continue;
            yield return new(side,new(v.X,v.Y,v.Z),s.AbsRotation?.Y??0);
        }
    }
    private void Attempt(bool last)
    {
        if(settings is null) return;
        try
        {
            if(plan is null)
            {
                var t=Existing(T,Side.Terrorist,true).ToArray();
                var ct=Existing(CT,Side.CounterTerrorist,true).ToArray();
                if(!last && (t.Length==0 || ct.Length==0)) return;
                var occupied=Existing(T,Side.Terrorist,false).Concat(Existing(CT,Side.CounterTerrorist,false)).ToArray();
                plan=Planner.Create(settings,t.Concat(ct).ToArray(),new GameGeometry(Core.Trace),occupied);
                waiting=false;
                Restore();
                int ctMade=made.Keys.Count(s=>s.Side==Side.CounterTerrorist);
                Core.Logger.LogInformation("Spawn Capacity {Map}: validated T {T}/{GoalT}, CT {CT}/{GoalCT}; {New} registered, {Trials} probes.",
                    map,plan.ExistingT+made.Count-ctMade,settings.TargetT,plan.ExistingCT+ctMade,settings.TargetCT,made.Count,plan.Probes);
            }
            else Restore();
        }
        catch(Exception ex)
        {
            // Don't repeatedly retry an engine failure. Successfully registered points remain tracked.
            waiting=false;
            settings=null;
            Core.Logger.LogError(ex,"Spawn Capacity stopped on {Map}; no further points will be created.",map);
        }
    }
    private void Restore()
    {
        if(plan is null) return;
        GameGeometry? geometry=null;
        foreach(var spot in plan.Add)
        {
            if(made.TryGetValue(spot,out var h) && Usable(h.Value)) continue;
            geometry??=new(Core.Trace);
            if(!geometry.TryStanding(spot.Position,out var feet) || Vector3.DistanceSquared(feet,spot.Position)>4 ||
                !geometry.HasExit(spot.Position)) continue;
            // A disabled entity is still present: don't create a duplicate on it.
            if(made.TryGetValue(spot,out h) && h.Value is { IsValid:true }) continue;
            var entity=Core.EntitySystem.CreateEntityByDesignerName<SpawnPoint>(spot.Side==Side.Terrorist?T:CT);
            if(entity is null || !entity.IsValid) continue;
            using var keys=new CEntityKeyValues();
            // Set origin before DispatchSpawn, so engine registration sees the intended position.
            keys.SetVector("origin",GameGeometry.V(spot.Position));
            keys.SetQAngle("angles",new(0,spot.Yaw,0));
            keys.SetBool("enabled",true);
            entity.DispatchSpawn(keys);
            if(!Usable(entity) || entity.AbsOrigin is not {} pos ||
                Vector3.DistanceSquared(new(pos.X,pos.Y,pos.Z),spot.Position)>4)
            {
                if(entity.IsValid) entity.Despawn();
                continue;
            }
            made[spot]=Core.EntitySystem.GetRefEHandle(entity);
        }
    }
}
