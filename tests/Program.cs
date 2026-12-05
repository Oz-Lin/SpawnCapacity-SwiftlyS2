using System.Numerics;
using SpawnCapacity;
int checks=0;
void Check(bool condition,string check){ if(!condition)throw new Exception(check); ++checks; }
Spot S(Side t,float x,float y,float z=1.5f)=>new(t,new(x,y,z),90);
var t=Side.Terrorist; var ct=Side.CounterTerrorist;
var big=new TestWorld();
var b=new Settings();
var map=new[]{S(t,-280,0),S(ct,280,0)};
var plan=Planner.Create(b,map,big);
Check(plan.CountT==32 && plan.CountCT==32,"open ground reaches 32 per side");
Check(plan.Add.Count==62 && plan.ExistingT==1 && plan.ExistingCT==1,"original points count");
Check(plan.Add.All(s=>s.Yaw==90),"copies anchor orientation");
Check(plan.Add.All(s=>s.Side==t ? s.Position.X<0 : s.Position.X>0),"does not cross team anchor neighborhoods");
var again=Planner.Create(b,map.Reverse().ToArray(),big);
Check(plan.Add.SequenceEqual(again.Add),"deterministic across enumeration order");
var all=plan.Add.Concat(map).ToArray();
Check(all.SelectMany((a,i)=>all.Skip(i+1).Select(b=> (a,b))).All(x=>
    MathF.Abs(x.a.Position.X-x.b.Position.X)>=39.999f || MathF.Abs(x.a.Position.Y-x.b.Position.Y)>=39.999f),"spacing including cross-team");
var duplicate=Planner.Create(b with{AutoGenerate=false},[S(t,0,0),S(ct,0,0),S(t,5,0)],big);
Check(duplicate.ExistingT+duplicate.ExistingCT==1,"overlapping original entities don't count twice");
var padded=Planner.Create(b with{AutoGenerate=false},[S(t,0,0,17)],big);
Check(padded.ExistingT==1,"standing clearance checked at geometry and elevated map-authored origin");
var crowded=Planner.Create(b,map,new TestWorld { RoofFrom=1 });
Check(crowded.CountCT==0 && crowded.CountT==32,"low headroom excluded");
var wall=Planner.Create(b with{TargetCT=1,Radius=80},[S(t,-20,0),S(ct,-290,0)],new TestWorld {Wall=true});
Check(wall.Add.Count>0 && wall.Add.All(s=>s.Position.X<0),"reject disconnected path across wall");
var b2=b with{AutoGenerate=false,Points=[new("T",40,0,1.5f,5),new("CT",45,0,1.5f,25),new("CT",180,0,1.5f,15)]};
var qualified=Planner.Create(b2,[],big);
Check(qualified.CountT==1 && qualified.CountCT==1,"explicit positions don't override cross-team spacing");
var distinct=Planner.Create(b2,[],big,[S(t,40,0)]);
Check(distinct.CountT==0 && distinct.CountCT==1,"preserved disabled or otherwise unsuitable original reserves its space");
Check(qualified.Add[1].Yaw==15,"yaw preserved");
Check(Planner.Create(b2,[],new TestWorld{VoidFrom=35}).Add.Count==0,"unsupported floor rejected");
Check(Planner.Create(b2,[],new TestWorld{NoExit=true}).Add.Count==0,"blocked exit rejected");
Check(Planner.Create(b with{TargetT=1,TargetCT=1},map,big).Add.Count==0,"no additions when targets met");
Check(Planner.Create(b with{MaxProbes=16},map,new TestWorld { Narrow=true }).Probes==16,"bounded work in blocked geometry");
Check(Planner.Create(b,[S(t,0,0)],big).CountCT==0,"no CT synthesis from T seeds");
Check(Planner.Create(b2 with {Points=[new("CT",40,0,26,0)]},[],big).Add.Count==0,"manual point cannot snap down an entire ledge");
void Invalid(Settings settings){bool bad=false;try{settings.Validate();}catch(InvalidDataException){bad=true;}Check(bad,"strict invalid config validation");}
Invalid(b with {Spacing=16});
Invalid(b with {TargetT=0});
Invalid(b with {Points=[new("Spectator",0,0,0,0)]});
Invalid(b with {Points=[new("T",float.NaN,0,0,0)]});
Console.WriteLine($"Passed {checks} spawn capacity policy checks.");

sealed class TestWorld:IGeometry
{
    public float RoofFrom=float.PositiveInfinity;
    public float VoidFrom=float.PositiveInfinity;
    public bool Wall,NoExit,Narrow;
    public bool IsClear(Vector3 p)=>p.X<RoofFrom;
    public bool TryStanding(Vector3 p,out Vector3 ground)
    {
        ground=p with{Z=1.5f};
        return IsClear(p) && p.X<VoidFrom && (!Narrow || (p.Y==0 && (p.X==-280 || p.X==280)));
    }
    public bool Connected(Vector3 a,Vector3 b)=>!Wall || MathF.Sign(a.X)==MathF.Sign(b.X);
    public bool HasExit(Vector3 at)=>!NoExit;
}
