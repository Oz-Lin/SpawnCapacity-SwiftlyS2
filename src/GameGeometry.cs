using System.Numerics;
using Vector = SwiftlyS2.Shared.Natives.Vector;
using SwiftlyS2.Shared.Natives;
using SwiftlyS2.Shared.Services;
using SwiftlyS2.Shared.Trace;

namespace SpawnCapacity;

internal sealed class GameGeometry(ITraceManager trace) : IGeometry
{
    private static readonly Vector3 Up = Vector3.UnitZ;
    // Conservative standing envelope: 36 units wide with 74 units of clearance.
    private static readonly BBox_t Standing = new() { Mins = new(-18,-18,0), Maxs = new(18,18,74) };
    private static readonly Vector2[] Footprint = [new(12,12), new(12,-12), new(-12,12), new(-12,-12)];
    private static readonly Vector3[] ExitDirections = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY];
    private readonly TraceParams solid = TraceParams.Builder()
        .WithObjectQuery(RnQueryObjectSet.All)
        .WithInteraction(MaskTrace.Solid | MaskTrace.WorldGeometry | MaskTrace.StaticLevel | MaskTrace.PlayerClip |
            MaskTrace.Window | MaskTrace.PhysicsProp | MaskTrace.CsgoMoveable | MaskTrace.CsgoTeam1 | MaskTrace.CsgoTeam2,
            MaskTrace.Empty, MaskTrace.Player)
        .WithCollisionGroup(CollisionGroup.PlayerMovement)
        .HitSolid(true).HitTrigger(false).WithIterateEntities(true)
        // Already-planned positions get their own non-overlap checks. Other solid entities still block.
        .WithShouldHitEntity(e => e.DesignerName is not ("player" or "cs_player" or "cs_player_pawn"))
        .Build();

    internal static Vector V(Vector3 p) => new(p.X,p.Y,p.Z);
    private bool Clear(Vector3 a, Vector3 b)
    {
        var hit=trace.TracePlayerBBox(V(a),V(b),Standing,solid);
        return !hit.StartInSolid && !hit.DidHit && hit.Fraction>=0.999f;
    }

    private bool Floor(Vector3 xyAndZ, float up, float down, out float z)
    {
        var hit=trace.TraceShapeLine(V(xyAndZ+Up*up),V(xyAndZ-Up*down),solid);
        z=hit.EndPos.Z;
        if (!hit.DidHit || hit.StartInSolid || hit.HitNormal.Z<0.8f || !float.IsFinite(z)) return false;
        var e=hit.Entity;
        // Don't use doors, physics props, elevators or breakables as support.
        return e is null || !e.IsValid || e.DesignerName=="worldspawn";
    }
    public bool IsClear(Vector3 feet) => Clear(feet,feet+Up*0.25f);
    public bool TryStanding(Vector3 approx, out Vector3 feet)
    {
        feet=default;
        if(!Floor(approx,12,28,out float z)) return false;
        foreach(var p in Footprint)
        {
            if (!Floor(new(approx.X+p.X,approx.Y+p.Y,z),10,10,out float support) ||
                MathF.Abs(support-z)>4) return false;
            z=MathF.Max(z,support);
        }
        feet=new(approx.X,approx.Y,z+1.5f);
        return Planner.Finite(feet) && IsClear(feet);
    }
    public bool Connected(Vector3 a, Vector3 b)
    {
        if (MathF.Abs(b.Z-a.Z)>16 || !Clear(a,b)) return false;
        int steps=Math.Max(1,(int)MathF.Ceiling(Vector3.Distance(a,b)/16f));
        for(int i=1;i<steps;i++)
        {
            var p=Vector3.Lerp(a,b,(float)i/steps);
            if(!Floor(p,8,9,out float z) || MathF.Abs(z+1.5f-p.Z)>4) return false;
        }
        return true;
    }
    public bool HasExit(Vector3 at)
    {
        foreach(var d in ExitDirections)
            if(TryStanding(at+d*48,out var end) && Connected(at,end)) return true;
        return false;
    }
}
