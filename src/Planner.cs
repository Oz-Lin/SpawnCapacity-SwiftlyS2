using System.Numerics;

namespace SpawnCapacity;

public enum Side { Terrorist, CounterTerrorist }
public readonly record struct Spot(Side Side, Vector3 Position, float Yaw);
public abstract record SpawnPolicy
{
    public int TargetT { get; init; } = 32;
    public int TargetCT { get; init; } = 32;
    public int Radius { get; init; } = 224;
    public int Spacing { get; init; } = 40;
    public int MaxProbes { get; init; } = 360;
    public bool AutoGenerate { get; init; } = true;
}
public sealed record Settings : SpawnPolicy
{
    public bool Enabled { get; init; } = true;
    public List<ExplicitSpot> Points { get; init; } = [];
    public int Target(Side side) => side == Side.Terrorist ? TargetT : TargetCT;
    public void Validate()
    {
        if (TargetT is < 1 or > 64 || TargetCT is < 1 or > 64 ||
            Radius is < 40 or > 320 || Spacing is < 40 or > 96 ||
            MaxProbes is < 16 or > 800 || Points is null || Points.Count > 128)
            throw new InvalidDataException("Check target, radius, spacing, probe budget or point count.");
        if (Points.Any(p => p is null || (p.Team != "T" && p.Team != "CT") ||
            !Planner.Finite(new(p.X, p.Y, p.Z)) || !float.IsFinite(p.Yaw)))
            throw new InvalidDataException("Points require team T/CT and finite X, Y, Z and yaw.");
    }
}
public sealed record ExplicitSpot(string Team, float X, float Y, float Z, float Yaw)
{
    public Spot Spot => new(Team == "T" ? Side.Terrorist : Side.CounterTerrorist, new(X,Y,Z), Yaw);
}
public interface IGeometry
{
    bool TryStanding(Vector3 approximate, out Vector3 feet);
    bool IsClear(Vector3 feet);
    bool Connected(Vector3 a, Vector3 b);
    bool HasExit(Vector3 at);
}
public sealed record Plan(IReadOnlyList<Spot> Add, int ExistingT, int ExistingCT, int CountT, int CountCT, int Probes);
public static class Planner
{
    public static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)
        && MathF.Abs(p.X) <= 32768 && MathF.Abs(p.Y) <= 32768 && MathF.Abs(p.Z) <= 32768;
    private static bool Overlaps(Vector3 a, Vector3 b, int spacing) =>
        MathF.Abs(a.Z - b.Z) < 76 && MathF.Abs(a.X - b.X) < spacing && MathF.Abs(a.Y - b.Y) < spacing;

    public static Plan Create(Settings cfg, IReadOnlyList<Spot> originals, IGeometry geo, IReadOnlyList<Spot>? blockers = null)
    {
        cfg.Validate();
        var existing = new List<Spot>();
        foreach (var s in originals.OrderBy(s=>s.Side).ThenBy(s=>s.Position.X).ThenBy(s=>s.Position.Y).ThenBy(s=>s.Position.Z).Take(256))
            if (Finite(s.Position) && float.IsFinite(s.Yaw) && geo.TryStanding(s.Position, out var p) &&
                MathF.Abs(p.Z - s.Position.Z) <= 24 && geo.IsClear(s.Position) && geo.HasExit(p) &&
                !existing.Any(e=>Overlaps(p,e.Position,34)))
                existing.Add(s with { Position = p });
        int oldT = existing.Count(s=>s.Side==Side.Terrorist), oldCt = existing.Count-oldT;
        var placed = new List<Spot>();
        var reserved = originals.Concat(blockers ?? []).Where(s=>Finite(s.Position)).Select(s=>s.Position).ToList();
        var seen = new HashSet<(Side,int,int,int)>();
        int probes = 0;
        int Count(Side side) => (side==Side.Terrorist ? oldT : oldCt) + placed.Count(s=>s.Side==side);
        void Try(Spot s, Vector3? anchor)
        {
            if (Count(s.Side) >= cfg.Target(s.Side) || probes >= cfg.MaxProbes ||
                !Finite(s.Position) || !seen.Add((s.Side,(int)MathF.Round(s.Position.X/4),(int)MathF.Round(s.Position.Y/4),(int)MathF.Round(s.Position.Z/4)))) return;
            // An offset must not land on, or too close to, any existing point on either team.
            if (reserved.Any(p=>Overlaps(p,s.Position,cfg.Spacing))) return;
            probes++;
            if (!geo.TryStanding(s.Position,out var feet) ||
                (anchor is null && MathF.Abs(feet.Z-s.Position.Z)>12) ||
                reserved.Any(p=>Overlaps(p,feet,cfg.Spacing)) ||
                (anchor is { } a && !geo.Connected(a,feet)) || !geo.HasExit(feet)) return;
            reserved.Add(feet);
            placed.Add(s with {Position=feet});
        }
        foreach (var e in cfg.Points) Try(e.Spot,null);
        if (cfg.AutoGenerate)
        {
            var t=existing.Where(s=>s.Side==Side.Terrorist).ToArray();
            var ct=existing.Where(s=>s.Side==Side.CounterTerrorist).ToArray();
            // Expand concentric shells, alternating teams; never extrapolate across a wall or gap.
            for (int r=cfg.Spacing; r<=cfg.Radius && probes<cfg.MaxProbes; r+=cfg.Spacing)
            {
                if (Count(Side.Terrorist)>=cfg.TargetT && Count(Side.CounterTerrorist)>=cfg.TargetCT) break;
                int ring=Math.Max(8,(int)MathF.Ceiling(2*MathF.PI*r/cfg.Spacing));
                int anchors=Math.Max(Math.Min(t.Length,24),Math.Min(ct.Length,24));
                for (int i=0;i<ring && probes<cfg.MaxProbes;i++)
                {
                    float a=2*MathF.PI*i/ring;
                    var offset=new Vector3(MathF.Cos(a)*r,MathF.Sin(a)*r,0);
                    for(int j=0;j<anchors && probes<cfg.MaxProbes;j++)
                    {
                        if(j<t.Length) Try(t[j] with {Position=t[j].Position+offset},t[j].Position);
                        if(j<ct.Length) Try(ct[j] with {Position=ct[j].Position+offset},ct[j].Position);
                    }
                }
            }
        }
        return new(placed,oldT,oldCt,Count(Side.Terrorist),Count(Side.CounterTerrorist),probes);
    }
}
