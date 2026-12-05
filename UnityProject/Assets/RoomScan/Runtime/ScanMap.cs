using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace RoomScan
{
    [Serializable]
    public struct SurfacePoint
    {
        public Vector3 position, normal;
        public Color color;
        public float radius;
        public int observations;
    }

    // A bounded surface map. Separate surfaces can occupy the same spatial cell.
    public sealed class ScanMap
    {
        public readonly List<SurfacePoint> Points = new List<SurfacePoint>();
        readonly Dictionary<Vector3Int, List<int>> cells = new Dictionary<Vector3Int, List<int>>();
        public float CellSize { get; }
        public int Capacity { get; }
        public int Merged { get; private set; }
        public int Rejected { get; private set; }
        public int DroppedAtCapacity { get; private set; }
        public int Revision { get; private set; }
        public StereoFusionRule StereoRule;
        public Pose CapturePose;

        public ScanMap(float cellSize, int capacity)
        {
            if (cellSize <= 0 || capacity < 1) throw new ArgumentOutOfRangeException();
            CellSize = cellSize;
            Capacity = capacity;
        }

        Vector3Int Cell(Vector3 p) => new Vector3Int(
            Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.y / CellSize), Mathf.FloorToInt(p.z / CellSize));
        static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        static bool Finite(Vector3 p) => Finite(p.x) && Finite(p.y) && Finite(p.z);

        public bool Integrate(Vector3 position, Vector3 normal, Color color, float radius)
        {
            if (!Finite(position) || !Finite(normal) || normal.sqrMagnitude < .1f ||
                !Finite(color.r) || !Finite(color.g) || !Finite(color.b) || !Finite(radius) || radius <= 0)
            { Rejected++; return false; }
            normal.Normalize();
            Vector3Int key = Cell(position);
            int best = -1;
            float bestDistance = CellSize * CellSize * .64f;
            for (int z = -1; z <= 1; z++)
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (!cells.TryGetValue(key + new Vector3Int(x,y,z), out var list)) continue;
                foreach (int index in list)
                {
                    var p = Points[index];
                    Vector3 delta = position - p.position;
                    float distance = delta.sqrMagnitude;
                    if (distance >= bestDistance || Vector3.Dot(normal, p.normal) < .866f ||
                        Mathf.Abs(Vector3.Dot(delta, p.normal)) > CellSize * .25f) continue;
                    Vector3 dc = new Vector3(color.r-p.color.r, color.g-p.color.g, color.b-p.color.b);
                    if (dc.sqrMagnitude > .30f) continue;
                    if(StereoRule!=null && !StereoRule.Accept(position,p,CapturePose)) continue;
                    best = index;
                    bestDistance = distance;
                }
            }
            if (best >= 0)
            {
                var p = Points[best];
                Vector3Int oldKey = Cell(p.position);
                float a = 1f / (Mathf.Min(p.observations, 31) + 1f);
                p.position = Vector3.Lerp(p.position, position, a);
                p.normal = Vector3.Lerp(p.normal, normal, a).normalized;
                p.color = Color.Lerp(p.color, color, a);
                p.radius = Mathf.Lerp(p.radius, radius, a);
                p.observations = Math.Min(p.observations + 1, 1000000);
                Points[best] = p;
                Vector3Int newKey = Cell(p.position);
                if (oldKey != newKey)
                {
                    var list = cells[oldKey]; list.Remove(best);
                    if (list.Count == 0) cells.Remove(oldKey);
                    AddIndex(newKey, best);
                }
                Merged++; Revision++; return true;
            }
            if (Points.Count >= Capacity) { DroppedAtCapacity++; return false; }
            AddIndex(key, Points.Count);
            Points.Add(new SurfacePoint { position=position, normal=normal, color=color,
                radius=radius, observations=1 });
            Revision++; return true;
        }

        void AddIndex(Vector3Int key, int index)
        {
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>(2);
            list.Add(index);
        }

        public void Clear()
        {
            cells.Clear(); Points.Clear(); Merged = Rejected = DroppedAtCapacity = 0; Revision++;
        }

        public void Restore(SurfacePoint[] saved,bool indexPoints=true)
        {
            Clear();
            foreach(var point in saved)
            {
                if(Points.Count>=Capacity) { DroppedAtCapacity++; continue; }
                if(!Finite(point.position) || !Finite(point.normal) || point.normal.sqrMagnitude<.1f ||
                    !Finite(point.radius) || point.radius<=0 || !Finite(point.color.r) ||
                    !Finite(point.color.g) || !Finite(point.color.b)) { Rejected++; continue; }
                var p=point; p.normal.Normalize(); p.observations=Mathf.Clamp(p.observations,1,1000000);
                if(indexPoints) AddIndex(Cell(p.position),Points.Count);
                Points.Add(p);
            }
            Revision++;
        }

        // PLY keeps Unity's x-right/y-up/z-forward axes; metadata declares handedness.
        public void WritePly(string path) => WritePly(path,Points);

        public static void WritePly(string path,IReadOnlyList<SurfacePoint> points)
        {
            using (var writer = new StreamWriter(path))
            {
                writer.WriteLine("ply\nformat ascii 1.0\ncomment RoomScan surface points; Unity left-handed metres");
                writer.WriteLine("element vertex " + points.Count);
                writer.WriteLine("property float x\nproperty float y\nproperty float z\nproperty float nx\nproperty float ny\nproperty float nz\nproperty uchar red\nproperty uchar green\nproperty uchar blue\nend_header");
                foreach (var p in points)
                {
                    Color32 c = p.color;
                    writer.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "{0:R} {1:R} {2:R} {3:R} {4:R} {5:R} {6} {7} {8}",
                        p.position.x,p.position.y,p.position.z,p.normal.x,p.normal.y,p.normal.z,c.r,c.g,c.b));
                }
            }
        }
    }
}
