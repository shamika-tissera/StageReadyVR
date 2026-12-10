// Stage Ready - small procedural mesh builder used by the scene builders.
// Builds low-poly boxes, quads, cylinders, cones, spheres and prisms into one mesh,
// with optional submeshes (one per material) and world-scaled or fixed UVs.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace StageReady.EditorTools
{
    public class SRMeshBuilder
    {
        readonly List<Vector3> m_V = new List<Vector3>();
        readonly List<Vector3> m_N = new List<Vector3>();
        readonly List<Vector2> m_UV = new List<Vector2>();
        readonly List<List<int>> m_Tris = new List<List<int>> { new List<int>() };
        int m_Sub;

        /// <summary>Metres per texture repeat for world-scaled UVs (0 = 0..1 per face).</summary>
        public float uvMeters = 0f;
        /// <summary>When set, every vertex gets this UV (used for palette colouring).</summary>
        public Vector2? fixedUV;
        /// <summary>Transform applied to everything added (local placement inside the mesh).</summary>
        public Matrix4x4 matrix = Matrix4x4.identity;

        public int VertexCount => m_V.Count;

        public SRMeshBuilder Sub(int index)
        {
            while (m_Tris.Count <= index) m_Tris.Add(new List<int>());
            m_Sub = index;
            return this;
        }

        public void PushMatrix(Vector3 pos, Quaternion rot, Vector3 scale, out Matrix4x4 previous)
        {
            previous = matrix;
            matrix = matrix * Matrix4x4.TRS(pos, rot, scale);
        }

        int AddVertex(Vector3 p, Vector3 n, Vector2 uv)
        {
            m_V.Add(matrix.MultiplyPoint3x4(p));
            m_N.Add(matrix.MultiplyVector(n).normalized);
            m_UV.Add(fixedUV ?? uv);
            return m_V.Count - 1;
        }

        /// <summary>Quad centred at c with outward normal n and up vector u (front face = n side).</summary>
        public void Quad(Vector3 c, Vector3 n, Vector3 u, float w, float h, Rect? uvRect = null)
        {
            n.Normalize(); u.Normalize();
            Vector3 r = Vector3.Cross(n, u).normalized;
            Vector3 bl = c - r * w * 0.5f - u * h * 0.5f;
            Vector3 tl = c - r * w * 0.5f + u * h * 0.5f;
            Vector3 tr = c + r * w * 0.5f + u * h * 0.5f;
            Vector3 br = c + r * w * 0.5f - u * h * 0.5f;
            Vector2 a, b, cc, d;
            if (uvRect.HasValue)
            {
                var R = uvRect.Value;
                a = new Vector2(R.xMin, R.yMin); b = new Vector2(R.xMin, R.yMax); cc = new Vector2(R.xMax, R.yMax); d = new Vector2(R.xMax, R.yMin);
            }
            else if (uvMeters > 0f)
            {
                // World-scaled, continuous across neighbouring faces.
                Vector3 wbl = matrix.MultiplyPoint3x4(bl), wtl = matrix.MultiplyPoint3x4(tl), wtr = matrix.MultiplyPoint3x4(tr), wbr = matrix.MultiplyPoint3x4(br);
                Vector3 wr = matrix.MultiplyVector(r).normalized, wu = matrix.MultiplyVector(u).normalized;
                a = new Vector2(Vector3.Dot(wbl, wr), Vector3.Dot(wbl, wu)) / uvMeters;
                b = new Vector2(Vector3.Dot(wtl, wr), Vector3.Dot(wtl, wu)) / uvMeters;
                cc = new Vector2(Vector3.Dot(wtr, wr), Vector3.Dot(wtr, wu)) / uvMeters;
                d = new Vector2(Vector3.Dot(wbr, wr), Vector3.Dot(wbr, wu)) / uvMeters;
            }
            else { a = new Vector2(0, 0); b = new Vector2(0, 1); cc = new Vector2(1, 1); d = new Vector2(1, 0); }

            int i0 = AddVertex(bl, n, a), i1 = AddVertex(tl, n, b), i2 = AddVertex(tr, n, cc), i3 = AddVertex(br, n, d);
            var t = m_Tris[m_Sub];
            t.Add(i0); t.Add(i1); t.Add(i2); t.Add(i0); t.Add(i2); t.Add(i3);
        }

        /// <summary>Quad from four explicit corners (bl, tl, tr, br as seen from the front) with explicit UVs.</summary>
        public void RawQuad(Vector3 bl, Vector3 tl, Vector3 tr, Vector3 br, Vector2 uvBL, Vector2 uvTL, Vector2 uvTR, Vector2 uvBR)
        {
            Vector3 n = Vector3.Cross(tl - bl, br - bl).normalized;
            int i0 = AddVertex(bl, n, uvBL), i1 = AddVertex(tl, n, uvTL), i2 = AddVertex(tr, n, uvTR), i3 = AddVertex(br, n, uvBR);
            var t = m_Tris[m_Sub];
            t.Add(i0); t.Add(i1); t.Add(i2); t.Add(i0); t.Add(i2); t.Add(i3);
        }

        /// <summary>Axis-aligned box (before matrix) centred at c. Faces can be skipped with the mask.</summary>
        public void Box(Vector3 c, Vector3 size, Quaternion? rotation = null, Faces faces = Faces.All, Rect? frontUV = null)
        {
            Matrix4x4 prev = matrix;
            if (rotation.HasValue)
            {
                matrix = matrix * Matrix4x4.TRS(c, rotation.Value, Vector3.one);
                c = Vector3.zero;
            }
            Vector3 h = size * 0.5f;
            if ((faces & Faces.PosX) != 0) Quad(c + new Vector3(h.x, 0, 0), Vector3.right, Vector3.up, size.z, size.y);
            if ((faces & Faces.NegX) != 0) Quad(c - new Vector3(h.x, 0, 0), Vector3.left, Vector3.up, size.z, size.y);
            if ((faces & Faces.PosY) != 0) Quad(c + new Vector3(0, h.y, 0), Vector3.up, Vector3.forward, size.x, size.z);
            if ((faces & Faces.NegY) != 0) Quad(c - new Vector3(0, h.y, 0), Vector3.down, Vector3.forward, size.x, size.z);
            if ((faces & Faces.PosZ) != 0) Quad(c + new Vector3(0, 0, h.z), Vector3.forward, Vector3.up, size.x, size.y, frontUV);
            if ((faces & Faces.NegZ) != 0) Quad(c - new Vector3(0, 0, h.z), Vector3.back, Vector3.up, size.x, size.y);
            matrix = prev;
        }

        /// <summary>Box given by min/max corners.</summary>
        public void BoxMinMax(Vector3 min, Vector3 max, Faces faces = Faces.All)
        {
            Box((min + max) * 0.5f, max - min, null, faces);
        }

        /// <summary>Cylinder along local Y from base centre b with height h.</summary>
        public void Cylinder(Vector3 b, float radius, float h, int segments = 12, bool caps = true, float topRadius = -1f, Quaternion? rotation = null)
        {
            Matrix4x4 prev = matrix;
            if (rotation.HasValue) { matrix = matrix * Matrix4x4.TRS(b, rotation.Value, Vector3.one); b = Vector3.zero; }
            if (topRadius < 0f) topRadius = radius;
            var t = m_Tris[m_Sub];
            float slope = (radius - topRadius) / Mathf.Max(h, 1e-4f);
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * Mathf.PI * 2f / segments, a1 = (i + 1) * Mathf.PI * 2f / segments;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                Vector3 n0 = (d0 + Vector3.up * slope).normalized, n1 = (d1 + Vector3.up * slope).normalized;
                float u0 = (float)i / segments, u1 = (float)(i + 1) / segments;
                int i0 = AddVertex(b + d0 * radius, n0, new Vector2(u0, 0));
                int i1 = AddVertex(b + d0 * topRadius + Vector3.up * h, n0, new Vector2(u0, 1));
                int i2 = AddVertex(b + d1 * topRadius + Vector3.up * h, n1, new Vector2(u1, 1));
                int i3 = AddVertex(b + d1 * radius, n1, new Vector2(u1, 0));
                // outward winding (clockwise seen from outside)
                t.Add(i0); t.Add(i1); t.Add(i2); t.Add(i0); t.Add(i2); t.Add(i3);
                if (caps)
                {
                    int c0 = AddVertex(b + Vector3.up * h, Vector3.up, new Vector2(0.5f, 0.5f));
                    int c1 = AddVertex(b + d0 * topRadius + Vector3.up * h, Vector3.up, new Vector2(0.5f + d0.x * 0.5f, 0.5f + d0.z * 0.5f));
                    int c2 = AddVertex(b + d1 * topRadius + Vector3.up * h, Vector3.up, new Vector2(0.5f + d1.x * 0.5f, 0.5f + d1.z * 0.5f));
                    t.Add(c0); t.Add(c2); t.Add(c1);
                    int e0 = AddVertex(b, Vector3.down, new Vector2(0.5f, 0.5f));
                    int e1 = AddVertex(b + d0 * radius, Vector3.down, new Vector2(0.5f + d0.x * 0.5f, 0.5f + d0.z * 0.5f));
                    int e2 = AddVertex(b + d1 * radius, Vector3.down, new Vector2(0.5f + d1.x * 0.5f, 0.5f + d1.z * 0.5f));
                    t.Add(e0); t.Add(e1); t.Add(e2);
                }
            }
            matrix = prev;
        }

        /// <summary>Open cone/frustum along local +Z (for light beams). UV.y = 0 at the start, 1 at the end.</summary>
        public void BeamCone(float startRadius, float endRadius, float length, int segments = 16)
        {
            var t = m_Tris[m_Sub];
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * Mathf.PI * 2f / segments, a1 = (i + 1) * Mathf.PI * 2f / segments;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), Mathf.Sin(a0), 0), d1 = new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0);
                int i0 = AddVertex(d0 * startRadius, d0, new Vector2((float)i / segments, 0));
                int i1 = AddVertex(d0 * endRadius + Vector3.forward * length, d0, new Vector2((float)i / segments, 1));
                int i2 = AddVertex(d1 * endRadius + Vector3.forward * length, d1, new Vector2((float)(i + 1) / segments, 1));
                int i3 = AddVertex(d1 * startRadius, d1, new Vector2((float)(i + 1) / segments, 0));
                t.Add(i0); t.Add(i1); t.Add(i2); t.Add(i0); t.Add(i2); t.Add(i3);
            }
        }

        /// <summary>Low-poly UV sphere (or ellipsoid via scale) centred at c.</summary>
        public void Sphere(Vector3 c, Vector3 radii, int lon = 8, int lat = 6)
        {
            var t = m_Tris[m_Sub];
            int start = m_V.Count;
            for (int y = 0; y <= lat; y++)
            {
                float v = (float)y / lat; float th = v * Mathf.PI;
                for (int x = 0; x <= lon; x++)
                {
                    float u = (float)x / lon; float ph = u * Mathf.PI * 2f;
                    Vector3 n = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                    AddVertex(c + Vector3.Scale(n, radii), new Vector3(n.x / radii.x, n.y / radii.y, n.z / radii.z).normalized, new Vector2(u, 1 - v));
                }
            }
            for (int y = 0; y < lat; y++)
                for (int x = 0; x < lon; x++)
                {
                    int a = start + y * (lon + 1) + x, b = a + 1, cI = a + lon + 1, d = cI + 1;
                    t.Add(a); t.Add(b); t.Add(d); t.Add(a); t.Add(d); t.Add(cI);
                }
        }

        /// <summary>Prism from a 2D profile in the YZ plane, extruded along X (width). Profile is clockwise seen from +X.</summary>
        public void ProfileExtrude(Vector2[] profileYZ, float xMin, float xMax)
        {
            var t = m_Tris[m_Sub];
            int n = profileYZ.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 p0 = profileYZ[i], p1 = profileYZ[(i + 1) % n];
                Vector3 a = new Vector3(xMin, p0.x, p0.y), b = new Vector3(xMin, p1.x, p1.y);
                Vector3 cc = new Vector3(xMax, p1.x, p1.y), d = new Vector3(xMax, p0.x, p0.y);
                Vector3 edge = b - a;
                Vector3 nrm = Vector3.Cross(edge, Vector3.right).normalized;
                Vector3 mid = (a + cc) * 0.5f;
                Vector3 centre = new Vector3((xMin + xMax) * 0.5f, 0, 0);
                foreach (var pp in profileYZ) centre += new Vector3(0, pp.x, pp.y) / n;
                if (Vector3.Dot(nrm, mid - centre) < 0) nrm = -nrm;
                int i0 = AddVertex(a, nrm, new Vector2(0, 0)), i1 = AddVertex(b, nrm, new Vector2(0, 1)), i2 = AddVertex(cc, nrm, new Vector2(1, 1)), i3 = AddVertex(d, nrm, new Vector2(1, 0));
                AddTriFacing(t, i0, i1, i2, nrm); AddTriFacing(t, i0, i2, i3, nrm);
            }
            // end caps (fan; profile must be convex)
            foreach (float x in new[] { xMin, xMax })
            {
                Vector3 nrm = x == xMin ? Vector3.left : Vector3.right;
                int first = m_V.Count;
                foreach (var p in profileYZ) AddVertex(new Vector3(x, p.x, p.y), nrm, new Vector2(p.y, p.x));
                for (int i = 1; i < n - 1; i++) AddTriFacing(t, first, first + i, first + i + 1, nrm);
            }
        }

        void AddTriFacing(List<int> t, int a, int b, int c, Vector3 wantNormal)
        {
            Vector3 pa = m_V[a], pb = m_V[b], pc = m_V[c];
            Vector3 n = Vector3.Cross(pb - pa, pc - pa);
            Vector3 w = matrix.MultiplyVector(wantNormal);
            if (Vector3.Dot(n, w) >= 0) { t.Add(a); t.Add(b); t.Add(c); }
            else { t.Add(a); t.Add(c); t.Add(b); }
        }

        /// <summary>Pleated curtain: width along local X, height along Y, folds in Z. Double sided.</summary>
        public void Curtain(Vector3 bottomLeft, float width, float height, float foldDepth, float foldWidth, int rows = 4)
        {
            int cols = Mathf.Max(4, Mathf.CeilToInt(width / foldWidth * 6f));
            for (int side = 0; side < 2; side++)
            {
                var t = m_Tris[m_Sub];
                int start = m_V.Count;
                for (int y = 0; y <= rows; y++)
                    for (int x = 0; x <= cols; x++)
                    {
                        float fx = (float)x / cols, fy = (float)y / rows;
                        float px = fx * width;
                        float ph = px / foldWidth * Mathf.PI * 2f;
                        float depth = foldDepth * (0.75f + 0.25f * fy); // folds a bit deeper at the top rail
                        float z = Mathf.Sin(ph) * depth;
                        float dz = Mathf.Cos(ph) * depth * Mathf.PI * 2f / foldWidth;
                        // surface z = f(x): normal is (f', 0, -1) on the front (-Z) side, (-f', 0, 1) on the back
                        Vector3 n = side == 0 ? new Vector3(dz, 0, -1f) : new Vector3(-dz, 0, 1f);
                        AddVertex(bottomLeft + new Vector3(px, fy * height, z), n.normalized, new Vector2(px / 1f, fy * height / 1f));
                    }
                for (int y = 0; y < rows; y++)
                    for (int x = 0; x < cols; x++)
                    {
                        int a = start + y * (cols + 1) + x, b = a + 1, c = a + cols + 1, d = c + 1;
                        if (side == 0) { t.Add(a); t.Add(c); t.Add(d); t.Add(a); t.Add(d); t.Add(b); }
                        else { t.Add(a); t.Add(d); t.Add(c); t.Add(a); t.Add(b); t.Add(d); }
                    }
            }
        }

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            if (m_V.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(m_V);
            mesh.SetNormals(m_N);
            mesh.SetUVs(0, m_UV);
            int used = m_Tris.Count;
            while (used > 1 && m_Tris[used - 1].Count == 0) used--;
            mesh.subMeshCount = used;
            for (int i = 0; i < used; i++) mesh.SetTriangles(m_Tris[i], i);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        [System.Flags]
        public enum Faces { None = 0, PosX = 1, NegX = 2, PosY = 4, NegY = 8, PosZ = 16, NegZ = 32, All = 63, NoBottom = All & ~NegY }
    }
}
