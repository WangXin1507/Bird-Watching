using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tears a painting rectangle into jigsaw-like pieces and builds a mesh per piece.
///
/// Pieces come from a jittered grid. Every inner edge is a midpoint-displaced line that is
/// shared by both neighbours, so pieces fit together exactly. Each mesh has:
///  - UV0: position inside the painting (0..1), used to sample the painting texture.
///  - UV1.x: distance from the torn edge in metres (0 at a tear, edgeBand inside). The
///    TornPaper shader uses this for the bare-paper rim, fibres and edge burn.
/// Mesh space: X = painting right, Z = painting up, Y = up off the desk, origin = painting centre.
/// </summary>
public static class TornPaintingGenerator
{
    public struct Settings
    {
        public Vector2 size;          // painting width / height in metres
        public int columns, rows;
        public int seed;
        public float roughness;       // 0..1, how jagged the tears are
        public float cornerJitter;    // 0..0.5 of a cell
        public int subdivisions;      // midpoint displacement depth, 5 = 32 segments per edge
        public float edgeBand;        // metres, width of the edge-distance ramp (must exceed the rim)
    }

    public class PieceShape
    {
        public Vector2Int cell;
        public List<Vector2> outline = new List<Vector2>();   // painting space, origin bottom-left
        public List<bool> torn = new List<bool>();            // true if the point sits on a torn edge
        public Vector2 centroid;                               // centred painting space
    }

    public static List<PieceShape> Tear(Settings s)
    {
        var rng = new System.Random(s.seed);
        float Rand() => (float)rng.NextDouble();

        int cols = Mathf.Max(1, s.columns), rows = Mathf.Max(1, s.rows);
        float cw = s.size.x / cols, ch = s.size.y / rows;

        // Corner grid, inner corners jittered.
        var corners = new Vector2[cols + 1, rows + 1];
        for (int y = 0; y <= rows; y++)
        for (int x = 0; x <= cols; x++)
        {
            bool innerX = x > 0 && x < cols, innerY = y > 0 && y < rows;
            corners[x, y] = new Vector2(
                x * cw + (innerX ? (Rand() - 0.5f) * cw * s.cornerJitter * 2f : 0f),
                y * ch + (innerY ? (Rand() - 0.5f) * ch * s.cornerJitter * 2f : 0f));
        }

        float tornAmp = 0.08f + Mathf.Clamp01(s.roughness) * 0.32f;
        const float borderAmp = 0.012f;
        int depth = Mathf.Clamp(s.subdivisions, 1, 7);

        // Horizontal edges h[x, y] run from corner (x, y) to (x + 1, y).
        var h = new List<Vector2>[cols, rows + 1];
        var hBorder = new bool[cols, rows + 1];
        for (int y = 0; y <= rows; y++)
        for (int x = 0; x < cols; x++)
        {
            bool border = y == 0 || y == rows;
            hBorder[x, y] = border;
            h[x, y] = Displace(corners[x, y], corners[x + 1, y], border ? borderAmp : tornAmp, depth, rng);
        }

        // Vertical edges v[x, y] run from corner (x, y) to (x, y + 1).
        var v = new List<Vector2>[cols + 1, rows];
        var vBorder = new bool[cols + 1, rows];
        for (int y = 0; y < rows; y++)
        for (int x = 0; x <= cols; x++)
        {
            bool border = x == 0 || x == cols;
            vBorder[x, y] = border;
            v[x, y] = Displace(corners[x, y], corners[x, y + 1], border ? borderAmp : tornAmp, depth, rng);
        }

        var pieces = new List<PieceShape>();
        Vector2 half = s.size * 0.5f;
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < cols; x++)
        {
            var piece = new PieceShape { cell = new Vector2Int(x, y) };
            // Counter-clockwise: bottom (left to right), right (up), top (right to left), left (down).
            Append(piece, h[x, y], false, !hBorder[x, y]);
            Append(piece, v[x + 1, y], false, !vBorder[x + 1, y]);
            Append(piece, h[x, y + 1], true, !hBorder[x, y + 1]);
            Append(piece, v[x, y], true, !vBorder[x, y]);

            Vector2 sum = Vector2.zero;
            foreach (Vector2 p in piece.outline) sum += p;
            piece.centroid = sum / piece.outline.Count - half;
            pieces.Add(piece);
        }

        return pieces;
    }

    static void Append(PieceShape piece, List<Vector2> edge, bool reverse, bool torn)
    {
        // Skip each edge's last point; the next edge starts there.
        for (int i = 0; i < edge.Count - 1; i++)
        {
            piece.outline.Add(reverse ? edge[edge.Count - 1 - i] : edge[i]);
            piece.torn.Add(torn);
        }
    }

    static List<Vector2> Displace(Vector2 a, Vector2 b, float amp, int depth, System.Random rng)
    {
        var pts = new List<Vector2> { a, b };
        for (int d = 0; d < depth; d++)
        {
            var next = new List<Vector2>(pts.Count * 2) { pts[0] };
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vector2 p = pts[i], q = pts[i + 1];
                Vector2 dir = q - p;
                float len = dir.magnitude;
                Vector2 normal = len > 0f ? new Vector2(-dir.y, dir.x) / len : Vector2.zero;
                float offset = ((float)rng.NextDouble() - 0.5f) * amp * len * (d < 2 ? 1f : 0.75f);
                next.Add((p + q) * 0.5f + normal * offset);
                next.Add(q);
            }
            pts = next;
        }
        return pts;
    }

    /// <summary>Builds the piece mesh: a ramp ring along the outline plus a triangulated interior.</summary>
    public static Mesh BuildMesh(PieceShape piece, Settings s)
    {
        List<Vector2> outer = piece.outline;
        int n = outer.Count;
        Vector2 half = s.size * 0.5f;

        // Inward normals, smoothed over a few neighbours so the inset ring stays tidy on jagged tears.
        float area = SignedArea(outer);
        float side = area >= 0f ? 1f : -1f; // CCW: inside is to the left of travel
        var inner = new List<Vector2>(n);
        for (int i = 0; i < n; i++)
        {
            Vector2 nrm = Vector2.zero;
            for (int k = -2; k <= 2; k++)
            {
                Vector2 a = outer[(i + k - 1 + n * 2) % n], b = outer[(i + k + 1 + n * 2) % n];
                Vector2 d = (b - a).normalized;
                nrm += new Vector2(-d.y, d.x) * side;
            }
            nrm = nrm.sqrMagnitude > 1e-12f ? nrm.normalized : Vector2.zero;
            inner.Add(outer[i] + nrm * s.edgeBand);
        }

        var verts = new List<Vector3>(n * 2);
        var uv0 = new List<Vector2>(n * 2);
        var uv1 = new List<Vector2>(n * 2);
        for (int i = 0; i < n; i++) AddVertex(outer[i], piece.torn[i] ? 0f : s.edgeBand);
        for (int i = 0; i < n; i++) AddVertex(inner[i], s.edgeBand);

        void AddVertex(Vector2 p, float edge)
        {
            verts.Add(new Vector3(p.x - half.x, 0f, p.y - half.y));
            uv0.Add(new Vector2(p.x / s.size.x, p.y / s.size.y));
            uv1.Add(new Vector2(edge, 0f));
        }

        var tris = new List<int>(n * 9);
        // Ring between outline (0..n-1) and inset (n..2n-1).
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            AddTri(i, j, n + j);
            AddTri(i, n + j, n + i);
        }
        // Interior.
        foreach (int[] t in Triangulate(inner)) AddTri(n + t[0], n + t[1], n + t[2]);

        void AddTri(int a, int b, int c)
        {
            // Unity front faces point along Cross(b - a, c - a); keep every face pointing up.
            Vector3 cross = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
            if (cross.y < 0f) { tris.Add(a); tris.Add(c); tris.Add(b); }
            else { tris.Add(a); tris.Add(b); tris.Add(c); }
        }

        var mesh = new Mesh { name = $"TornPiece_{piece.cell.x}_{piece.cell.y}" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uv0);
        mesh.SetUVs(1, uv1);
        mesh.SetTriangles(tris, 0);
        var normals = new Vector3[verts.Count];
        var tangents = new Vector4[verts.Count];
        for (int i = 0; i < normals.Length; i++) { normals[i] = Vector3.up; tangents[i] = new Vector4(1f, 0f, 0f, 1f); }
        mesh.normals = normals;
        mesh.tangents = tangents;
        mesh.RecalculateBounds();
        return mesh;
    }

    static float SignedArea(List<Vector2> poly)
    {
        float a = 0f;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            a += poly[j].x * poly[i].y - poly[i].x * poly[j].y;
        return a * 0.5f;
    }

    /// <summary>Ear clipping. Falls back to clipping any corner if the polygon is not simple.</summary>
    static List<int[]> Triangulate(List<Vector2> poly)
    {
        var result = new List<int[]>();
        var idx = new List<int>(poly.Count);
        for (int i = 0; i < poly.Count; i++) idx.Add(i);
        if (SignedArea(poly) < 0f) idx.Reverse();

        int guard = poly.Count * poly.Count;
        while (idx.Count > 3 && guard-- > 0)
        {
            bool clipped = false;
            for (int i = 0; i < idx.Count; i++)
            {
                int ip = idx[(i - 1 + idx.Count) % idx.Count], ic = idx[i], inx = idx[(i + 1) % idx.Count];
                Vector2 a = poly[ip], b = poly[ic], c = poly[inx];
                if (Cross(b - a, c - b) <= 0f) continue; // reflex or flat
                bool inside = false;
                for (int k = 0; k < idx.Count && !inside; k++)
                {
                    int ik = idx[k];
                    if (ik == ip || ik == ic || ik == inx) continue;
                    inside = PointInTriangle(poly[ik], a, b, c);
                }
                if (inside) continue;
                result.Add(new[] { ip, ic, inx });
                idx.RemoveAt(i);
                clipped = true;
                break;
            }
            if (!clipped)
            {
                // Self-intersecting inset on a very jagged tear: clip the first corner anyway.
                result.Add(new[] { idx[idx.Count - 1], idx[0], idx[1] });
                idx.RemoveAt(0);
            }
        }
        if (idx.Count == 3) result.Add(new[] { idx[0], idx[1], idx[2] });
        return result;
    }

    static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
        bool neg = d1 < 0f || d2 < 0f || d3 < 0f, pos = d1 > 0f || d2 > 0f || d3 > 0f;
        return !(neg && pos);
    }
}
