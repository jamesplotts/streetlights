using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using Map.Runtime.MaskComponents;
using Track;
using UnityEngine;

namespace Streetlights
{
    internal enum LampKind
    {
        Corner,
        Crossing
    }

    internal readonly struct LampPlacement
    {
        public readonly Vector3 Pos;      // game coordinates (Y = road/crossing elevation; grounded on terrain when spawned)
        public readonly Vector3 AimDir;   // horizontal unit vector the gooseneck mast arm points along
        public readonly LampKind Kind;

        public LampPlacement(Vector3 pos, Vector3 aimDir, LampKind kind)
        {
            Pos = pos;
            AimDir = aimDir;
            Kind = kind;
        }
    }

    internal sealed class RoadEdge
    {
        public int Id;
        public List<Vector3> P = new List<Vector3>();
        public List<float> HalfW = new List<float>();
        public float[] S;
        public RoadNode A, B;
        public float Length;
        public List<GradeCrossing> Crossings = new List<GradeCrossing>();

        public void Finish()
        {
            S = new float[P.Count];
            for (int i = 1; i < P.Count; i++)
                S[i] = S[i - 1] + Flat(P[i - 1], P[i]);
            Length = S[S.Length - 1];
        }

        public Vector3 At(float s, out Vector3 dir, out float halfW)
        {
            s = Mathf.Clamp(s, 0f, Length);
            int i = Array.BinarySearch(S, s);
            if (i < 0)
                i = ~i;
            i = Mathf.Clamp(i, 1, P.Count - 1);
            float span = S[i] - S[i - 1];
            float t = span > 1e-4f ? (s - S[i - 1]) / span : 0f;
            dir = P[i] - P[i - 1];
            dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            halfW = Mathf.Lerp(HalfW[i - 1], HalfW[i], t);
            return Vector3.Lerp(P[i - 1], P[i], t);
        }

        internal static float Flat(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }

    internal sealed class RoadNode
    {
        public int Id;
        public Vector3 Pos;
        public float HalfW = 3.5f;
        public List<RoadEdge> Edges = new List<RoadEdge>();
        public bool DeadEnd => Edges.Count == 1;
    }

    internal sealed class GradeCrossing
    {
        public Vector3 Pos;
        public Vector3 RoadDir;
        public float Half;
        public float RoadHalfW;
    }

    // Reads the map's roads (RiverPath with style Road) and railroad tracks (Track.Graph),
    // identifies every street corner and railroad grade crossing, and computes clear,
    // realistic roadside pole placements aimed inward over the corner or crossing.
    internal sealed class RoadNet
    {
        private const float Step = 2.5f;
        private const float JoinDist = 12f;
        private const float Cell = 25f;

        public readonly List<RoadEdge> Edges = new List<RoadEdge>();
        public readonly List<RoadNode> Nodes = new List<RoadNode>();
        public int SourceCount;

        private readonly Dictionary<(int, int), List<(Vector3 pos, float halfW)>> _roadGrid =
            new Dictionary<(int, int), List<(Vector3, float)>>();
        private readonly Dictionary<(int, int), List<Vector3>> _trackGrid =
            new Dictionary<(int, int), List<Vector3>>();

        internal static List<RiverPath> RoadPaths() =>
            UnityEngine.Object.FindObjectsByType<RiverPath>(FindObjectsSortMode.None)
                .Where(p => p != null && p.style == RiverPath.RiverPathStyle.Road && p.points != null && p.points.Count >= 2)
                .ToList();

        public static RoadNet Build(int pathCount)
        {
            var net = new RoadNet { SourceCount = pathCount };
            List<(List<Vector3> pts, List<float> hw)> roads = ReadRoads();
            if (roads.Count == 0)
                return net;

            // Spatial grid of every road sample for junction snapping and roadside clearance checks.
            var grid = new Dictionary<(int, int), List<(int road, int idx)>>();
            for (int r = 0; r < roads.Count; r++)
            {
                var (pts, hw) = roads[r];
                for (int i = 0; i < pts.Count; i++)
                {
                    var key = CellOf(pts[i]);
                    if (!grid.TryGetValue(key, out var list))
                        grid[key] = list = new List<(int, int)>();
                    list.Add((r, i));

                    if (!net._roadGrid.TryGetValue(key, out var rlist))
                        net._roadGrid[key] = rlist = new List<(Vector3, float)>();
                    rlist.Add((pts[i], hw[i]));
                }
            }

            // Union-find over (road, index) break points.
            var parent = new Dictionary<(int, int), (int, int)>();
            (int, int) Find((int, int) k)
            {
                if (!parent.TryGetValue(k, out var p))
                {
                    parent[k] = k;
                    return k;
                }
                if (p.Equals(k))
                    return k;
                var root = Find(p);
                parent[k] = root;
                return root;
            }
            void Union((int, int) a, (int, int) b) => parent[Find(a)] = Find(b);

            var breaks = new List<SortedSet<int>>();
            for (int r = 0; r < roads.Count; r++)
                breaks.Add(new SortedSet<int> { 0, roads[r].pts.Count - 1 });

            for (int r = 0; r < roads.Count; r++)
            {
                var pts = roads[r].pts;
                foreach (int end in new[] { 0, pts.Count - 1 })
                {
                    Vector3 p = pts[end];
                    var (cx, cz) = CellOf(p);
                    (int road, int idx) best = (-1, -1);
                    float bestD = JoinDist;
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            if (!grid.TryGetValue((cx + dx, cz + dz), out var list))
                                continue;
                            foreach (var (road, idx) in list)
                            {
                                if (road == r && Math.Abs(idx - end) * Step < 40f)
                                    continue;
                                Vector3 q = roads[road].pts[idx];
                                float d = RoadEdge.Flat(p, q);
                                if (d < bestD && Mathf.Abs(p.y - q.y) < 4f)
                                {
                                    bestD = d;
                                    best = (road, idx);
                                }
                            }
                        }
                    if (best.road < 0)
                        continue;
                    int n = roads[best.road].pts.Count;
                    int at = best.idx <= 2 ? 0 : best.idx >= n - 3 ? n - 1 : best.idx;
                    breaks[best.road].Add(at);
                    Union((r, end), (best.road, at));
                }
            }

            // Build nodes from union-find roots.
            var nodeOf = new Dictionary<(int, int), RoadNode>();
            var members = new Dictionary<RoadNode, List<Vector3>>();
            var memberWidths = new Dictionary<RoadNode, float>();
            for (int r = 0; r < roads.Count; r++)
                foreach (int b in breaks[r])
                {
                    var root = Find((r, b));
                    if (!nodeOf.TryGetValue(root, out RoadNode node))
                    {
                        node = new RoadNode { Id = net.Nodes.Count };
                        net.Nodes.Add(node);
                        nodeOf[root] = node;
                        members[node] = new List<Vector3>();
                        memberWidths[node] = 0f;
                    }
                    nodeOf[(r, b)] = node;
                    members[node].Add(roads[r].pts[b]);
                    memberWidths[node] = Mathf.Max(memberWidths[node], roads[r].hw[b]);
                }

            var interior = new Dictionary<RoadNode, List<Vector3>>();
            for (int r = 0; r < roads.Count; r++)
                foreach (int b in breaks[r])
                    if (b != 0 && b != roads[r].pts.Count - 1)
                    {
                        RoadNode node = nodeOf[(r, b)];
                        if (!interior.TryGetValue(node, out var list))
                            interior[node] = list = new List<Vector3>();
                        list.Add(roads[r].pts[b]);
                    }

            foreach (RoadNode node in net.Nodes)
            {
                node.HalfW = memberWidths[node] > 0.5f ? memberWidths[node] : 3.5f;
                List<Vector3> pts = interior.TryGetValue(node, out var on) ? on : members[node];
                if (pts == members[node] && pts.Count >= 3)
                {
                    node.Pos = pts.OrderBy(p => pts.Sum(q => RoadEdge.Flat(p, q))).First();
                    continue;
                }
                Vector3 sum = Vector3.zero;
                foreach (Vector3 v in pts)
                    sum += v;
                node.Pos = sum / pts.Count;
            }

            // Build edges between consecutive break points.
            for (int r = 0; r < roads.Count; r++)
            {
                int[] bs = breaks[r].ToArray();
                var (pts, hw) = roads[r];
                for (int k = 0; k + 1 < bs.Length; k++)
                {
                    RoadNode a = nodeOf[(r, bs[k])], b = nodeOf[(r, bs[k + 1])];
                    var e = new RoadEdge { Id = net.Edges.Count, A = a, B = b };
                    e.P.Add(a.Pos);
                    e.HalfW.Add(hw[bs[k]]);
                    for (int i = bs[k] + 1; i < bs[k + 1]; i++)
                    {
                        e.P.Add(pts[i]);
                        e.HalfW.Add(hw[i]);
                    }
                    e.P.Add(b.Pos);
                    e.HalfW.Add(hw[bs[k + 1]]);
                    e.Finish();
                    if (e.Length < 2f)
                        continue;
                    net.Edges.Add(e);
                    a.Edges.Add(e);
                    b.Edges.Add(e);
                }
            }

            net.JoinGaps();
            net.SampleTracksAndFindCrossings();
            return net;
        }

        private static (int, int) CellOf(Vector3 p) => (Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.z / Cell));

        private static List<(List<Vector3> pts, List<float> hw)> ReadRoads()
        {
            var roads = new List<(List<Vector3>, List<float>)>();
            foreach (RiverPath path in RoadPaths())
            {
                try
                {
                    var pts = new List<Vector3>();
                    var hw = new List<float>();
                    float y = path.yOffset;
                    for (int i = 1; i < path.points.Count; i++)
                    {
                        Core.BezierCurve c = path.MakeCurve(i);
                        float len = c.CalculateLength();
                        int n = Mathf.Max(1, Mathf.CeilToInt(len / Step));
                        float w0 = path.points[i - 1].width;
                        float w1 = path.points[i].width;
                        for (int k = i == 1 ? 0 : 1; k <= n; k++)
                        {
                            float frac = (float)k / n;
                            float t = c.ParameterForDistance(len * frac, 0.05f);
                            Vector3 w = c.GetPoint(t) + Vector3.up * y;
                            pts.Add(WorldTransformer.WorldToGame(w));
                            float width = Mathf.Lerp(w0, w1, frac);
                            hw.Add(Mathf.Clamp(width > 1f ? width * 0.5f : 3.5f, 2.5f, 7.0f));
                        }
                    }
                    if (pts.Count >= 2)
                        roads.Add((pts, hw));
                }
                catch (Exception e)
                {
                    ModEntry.Log?.Warning("Streetlights: skipped a road: " + e.Message);
                }
            }
            return roads;
        }

        private void JoinGaps()
        {
            const float reach = 80f, maxAngle = 20f;
            var ends = Nodes.Where(n => n.DeadEnd).ToList();
            var used = new HashSet<RoadNode>();
            foreach (RoadNode a in ends)
            {
                if (used.Contains(a))
                    continue;
                Vector3 outA = Outward(a);
                RoadNode best = null;
                float bestD = reach;
                foreach (RoadNode b in ends)
                {
                    if (b == a || used.Contains(b) || b.Edges[0] == a.Edges[0])
                        continue;
                    Vector3 ab = b.Pos - a.Pos;
                    ab.y = 0f;
                    float d = ab.magnitude;
                    if (d < 1f || d >= bestD || Mathf.Abs(b.Pos.y - a.Pos.y) > 6f)
                        continue;
                    Vector3 dir = ab / d;
                    if (Vector3.Angle(outA, dir) > maxAngle || Vector3.Angle(Outward(b), -dir) > maxAngle)
                        continue;
                    best = b;
                    bestD = d;
                }
                if (best == null)
                    continue;
                var e = new RoadEdge { Id = Edges.Count, A = a, B = best };
                int steps = Mathf.Max(1, Mathf.CeilToInt(bestD / Step));
                float hw = Mathf.Max(a.HalfW, best.HalfW);
                for (int i = 0; i <= steps; i++)
                {
                    Vector3 p = Vector3.Lerp(a.Pos, best.Pos, i / (float)steps);
                    e.P.Add(p);
                    e.HalfW.Add(hw);
                    var key = CellOf(p);
                    if (!_roadGrid.TryGetValue(key, out var rlist))
                        _roadGrid[key] = rlist = new List<(Vector3, float)>();
                    rlist.Add((p, hw));
                }
                e.Finish();
                Edges.Add(e);
                a.Edges.Add(e);
                best.Edges.Add(e);
                used.Add(a);
                used.Add(best);
            }
        }

        private static Vector3 Outward(RoadNode n)
        {
            RoadEdge e = n.Edges[0];
            bool atA = e.A == n;
            Vector3 end = atA ? e.P[0] : e.P[e.P.Count - 1];
            Vector3 back = atA ? e.At(Mathf.Min(10f, e.Length), out _, out _) : e.At(Mathf.Max(0f, e.Length - 10f), out _, out _);
            Vector3 v = end - back;
            v.y = 0f;
            return v.sqrMagnitude > 1e-4f ? v.normalized : Vector3.forward;
        }

        private void SampleTracksAndFindCrossings()
        {
            Graph graph = Graph.Shared;
            if (graph == null)
                return;
            foreach (TrackSegment seg in graph.Segments)
            {
                float len = seg.GetLength();
                for (float d = 0f; d <= len; d += 2.5f)
                {
                    seg.GetPositionRotationAtDistance(d, TrackSegment.End.A, PositionAccuracy.Standard, out Vector3 pos, out _);
                    var key = CellOf(pos);
                    if (!_trackGrid.TryGetValue(key, out var list))
                        _trackGrid[key] = list = new List<Vector3>();
                    list.Add(pos);
                }
            }

            const float At = 3.5f, Fouls = 5.5f;
            foreach (RoadEdge e in Edges)
            {
                var dist = new float[e.P.Count];
                for (int i = 0; i < e.P.Count; i++)
                    dist[i] = MinTrackDist(e.P[i], 3f);

                int k = 0;
                while (k < e.P.Count)
                {
                    if (dist[k] >= At)
                    {
                        k++;
                        continue;
                    }
                    int a0 = k, a1 = k;
                    while (a1 + 1 < e.P.Count && dist[a1 + 1] < At)
                        a1++;
                    int f0 = a0, f1 = a1;
                    while (f0 > 0 && dist[f0 - 1] < Fouls)
                        f0--;
                    while (f1 + 1 < e.P.Count && dist[f1 + 1] < Fouls)
                        f1++;
                    float from = e.S[f0], to = e.S[f1];
                    float mid = (from + to) * 0.5f;
                    Vector3 pos = e.At(mid, out Vector3 dir, out float hw);
                    e.Crossings.Add(new GradeCrossing
                    {
                        Pos = pos,
                        RoadDir = dir,
                        Half = (to - from) * 0.5f + 2f,
                        RoadHalfW = hw
                    });
                    k = f1 + 1;
                }
            }
        }

        // Distance from pos to the nearest road EDGE (centerline distance minus road half-width).
        // Positive means outside the road surface; negative means on the road.
        public float MinRoadClearance(Vector3 pos)
        {
            float best = float.PositiveInfinity;
            var (cx, cz) = CellOf(pos);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (_roadGrid.TryGetValue((cx + dx, cz + dz), out var list))
                        for (int i = 0; i < list.Count; i++)
                        {
                            var (rp, hw) = list[i];
                            if (Mathf.Abs(rp.y - pos.y) > 5f)
                                continue;
                            float clearance = RoadEdge.Flat(rp, pos) - hw;
                            if (clearance < best)
                                best = clearance;
                        }
            return best;
        }

        // Flat distance from pos to the nearest track centerline (within maxDy vertically).
        public float MinTrackDist(Vector3 pos, float maxDy = 4.5f)
        {
            float best = float.PositiveInfinity;
            var (cx, cz) = CellOf(pos);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (_trackGrid.TryGetValue((cx + dx, cz + dz), out var list))
                        for (int i = 0; i < list.Count; i++)
                        {
                            Vector3 tp = list[i];
                            if (Mathf.Abs(tp.y - pos.y) > maxDy)
                                continue;
                            float d = RoadEdge.Flat(tp, pos);
                            if (d < best)
                                best = d;
                        }
            return best;
        }

        // Computes all streetlight placements for street corners and railroad crossings.
        public List<LampPlacement> ComputePlacements(bool includeCorners, bool includeCrossings,
            out int crossingCount, out int cornerCount)
        {
            var result = new List<LampPlacement>();
            crossingCount = 0;
            cornerCount = 0;

            bool TooClose(Vector3 p, float minDist)
            {
                for (int i = 0; i < result.Count; i++)
                    if (RoadEdge.Flat(result[i].Pos, p) < minDist && Mathf.Abs(result[i].Pos.y - p.y) < 5f)
                        return true;
                return false;
            }

            // 1. Railroad grade crossings (placed first so crossings always get top priority)
            if (includeCrossings)
            {
                var crossingCenters = new List<Vector3>();
                foreach (RoadEdge e in Edges)
                {
                    foreach (GradeCrossing c in e.Crossings)
                    {
                        if (crossingCenters.Any(p => RoadEdge.Flat(p, c.Pos) < 11f && Mathf.Abs(p.y - c.Pos.y) < 4f))
                            continue;
                        crossingCenters.Add(c.Pos);

                        Vector3 roadDir = c.RoadDir;
                        Vector3 roadRight = new Vector3(roadDir.z, 0f, -roadDir.x);

                        // Try the 4 quadrants around the crossing at increasing setbacks if needed.
                        int[] alongSigns = { 1, -1, 1, -1 };
                        int[] sideSigns = { 1, -1, -1, 1 };
                        var chosen = new List<(Vector3 pos, Vector3 aim, int quad)>();

                        for (int pass = 0; pass < 2; pass++)
                        {
                            // Pass 0: primary crossing lamp. Pass 1: second lamp on opposite quadrant for wide multi-track crossings.
                            if (pass == 1 && c.Half <= 9.5f)
                                break;

                            Vector3 bestPos = Vector3.zero;
                            Vector3 bestAim = Vector3.forward;
                            float bestScore = float.PositiveInfinity;
                            int bestQuad = -1;

                            for (int q = 0; q < 4; q++)
                            {
                                if (pass == 1 && chosen.Count > 0 && (alongSigns[q] == alongSigns[chosen[0].quad] || sideSigns[q] == sideSigns[chosen[0].quad]))
                                    continue;

                                float baseAlong = Mathf.Clamp(c.Half, 4.5f, 9.0f);
                                float baseSide = c.RoadHalfW + 1.3f;

                                for (int step = 0; step < 3; step++)
                                {
                                    float along = baseAlong + step * 1.6f;
                                    float side = baseSide + step * 0.9f;
                                    Vector3 cand = c.Pos
                                        + roadDir * (alongSigns[q] * along)
                                        + roadRight * (sideSigns[q] * side);

                                    float trackDist = MinTrackDist(cand);
                                    float roadClear = MinRoadClearance(cand);
                                    if (trackDist < 4.2f || roadClear < 0.65f)
                                        continue;
                                    if (TooClose(cand, 10f))
                                        continue;

                                    float distToCenter = RoadEdge.Flat(cand, c.Pos);
                                    if (distToCenter < bestScore)
                                    {
                                        bestScore = distToCenter;
                                        bestPos = cand;
                                        Vector3 toCenter = c.Pos - cand;
                                        toCenter.y = 0f;
                                        bestAim = toCenter.sqrMagnitude > 1e-4f ? toCenter.normalized : -roadRight * sideSigns[q];
                                        bestQuad = q;
                                    }
                                    break;
                                }
                            }

                            if (bestQuad >= 0)
                            {
                                chosen.Add((bestPos, bestAim, bestQuad));
                                result.Add(new LampPlacement(bestPos, bestAim, LampKind.Crossing));
                                crossingCount++;
                            }
                        }
                    }
                }
            }

            // 2. Street corners (all 3+ way intersections, plus sharp 2-road corners >= 55 deg turn)
            if (includeCorners)
            {
                foreach (RoadNode node in Nodes)
                {
                    if (node.Edges.Count < 2)
                        continue;

                    // Compute outward direction of each road leaving this node (measured ~8 m out).
                    var dirs = new List<Vector3>();
                    foreach (RoadEdge e in node.Edges)
                    {
                        bool atA = e.A == node;
                        float sampleS = atA ? Mathf.Min(8f, e.Length) : Mathf.Max(0f, e.Length - 8f);
                        Vector3 p = e.At(sampleS, out _, out _);
                        Vector3 v = p - node.Pos;
                        v.y = 0f;
                        if (v.sqrMagnitude > 0.25f)
                            dirs.Add(v.normalized);
                    }
                    if (dirs.Count < 2)
                        continue;

                    // For a 2-edge node, only treat it as a street corner if it turns sharply (>= 55 deg).
                    if (dirs.Count == 2)
                    {
                        float between = Vector3.Angle(dirs[0], dirs[1]);
                        if (between > 125f)
                            continue;
                    }

                    // Skip if a streetlight is already right at this junction (e.g. a crossing right beside it).
                    if (TooClose(node.Pos, 14f))
                        continue;

                    // Sort outgoing directions by azimuth angle around +Y.
                    dirs.Sort((a, b) => Mathf.Atan2(a.z, a.x).CompareTo(Mathf.Atan2(b.z, b.x)));

                    Vector3 bestPos = Vector3.zero;
                    Vector3 bestAim = Vector3.forward;
                    float bestScore = float.PositiveInfinity;

                    for (int i = 0; i < dirs.Count; i++)
                    {
                        Vector3 d0 = dirs[i];
                        Vector3 d1 = dirs[(i + 1) % dirs.Count];
                        float a0 = Mathf.Atan2(d0.z, d0.x);
                        float a1 = Mathf.Atan2(d1.z, d1.x);
                        float span = a1 - a0;
                        if (span <= 0f)
                            span += Mathf.PI * 2f;
                        float deg = span * Mathf.Rad2Deg;
                        if (deg < 35f || deg > 175f)
                            continue;

                        float midAng = a0 + span * 0.5f;
                        Vector3 bisector = new Vector3(Mathf.Cos(midAng), 0f, Mathf.Sin(midAng));

                        // Geometric curb distance at the corner of two roads meeting at `span`.
                        float sinHalf = Mathf.Max(0.35f, Mathf.Sin(span * 0.5f));
                        float baseDist = Mathf.Clamp((node.HalfW + 0.9f) / sinHalf, 4.8f, 9.5f);

                        for (int step = 0; step < 3; step++)
                        {
                            float dist = baseDist + step * 1.4f;
                            Vector3 cand = node.Pos + bisector * dist;

                            float roadClear = MinRoadClearance(cand);
                            float trackDist = MinTrackDist(cand);
                            if (roadClear < 0.65f || trackDist < 4.2f)
                                continue;
                            if (TooClose(cand, 12f))
                                continue;

                            // Prefer corners closest to 90 degrees and closest to the intersection center.
                            float score = Mathf.Abs(deg - 90f) * 0.15f + dist;
                            if (score < bestScore)
                            {
                                bestScore = score;
                                bestPos = cand;
                                bestAim = -bisector;
                            }
                            break;
                        }
                    }

                    if (bestScore < float.PositiveInfinity)
                    {
                        result.Add(new LampPlacement(bestPos, bestAim, LampKind.Corner));
                        cornerCount++;
                    }
                }
            }

            return result;
        }
    }
}
