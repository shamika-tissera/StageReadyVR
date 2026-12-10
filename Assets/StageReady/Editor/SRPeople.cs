// Stage Ready - low-poly people (seated audience / board members, standing stage manager).
// All people share one material whose texture is a 16x16 colour palette; each body part's UVs
// point at one palette colour, so the whole crowd renders with a single material.
using UnityEngine;

namespace StageReady.EditorTools
{
    public static class SRPeople
    {
        public const int Shirt0 = 0, NShirts = 10, Skin0 = 10, NSkins = 5, Pants0 = 15, NPants = 5, Hair0 = 20, NHair = 6;
        public const int Shoe = 26, Eye = 27, White = 28, Headset = 29, SuitDark = 30, SuitGrey = 31, Tie = 32, Clipboard = 33;

        public static readonly Color[] Palette =
        {
            // shirts 0-9
            new Color(0.12f, 0.16f, 0.32f), new Color(0.45f, 0.10f, 0.12f), new Color(0.45f, 0.45f, 0.48f), new Color(0.86f, 0.86f, 0.83f),
            new Color(0.15f, 0.32f, 0.20f), new Color(0.75f, 0.55f, 0.15f), new Color(0.08f, 0.08f, 0.09f), new Color(0.40f, 0.60f, 0.80f),
            new Color(0.38f, 0.20f, 0.40f), new Color(0.10f, 0.42f, 0.44f),
            // skin 10-14
            new Color(0.96f, 0.80f, 0.69f), new Color(0.87f, 0.67f, 0.52f), new Color(0.73f, 0.52f, 0.36f), new Color(0.55f, 0.37f, 0.24f), new Color(0.36f, 0.23f, 0.15f),
            // pants 15-19
            new Color(0.12f, 0.13f, 0.18f), new Color(0.20f, 0.20f, 0.22f), new Color(0.36f, 0.31f, 0.24f), new Color(0.07f, 0.07f, 0.08f), new Color(0.25f, 0.29f, 0.40f),
            // hair 20-25
            new Color(0.05f, 0.04f, 0.04f), new Color(0.18f, 0.11f, 0.07f), new Color(0.35f, 0.22f, 0.12f), new Color(0.76f, 0.61f, 0.36f), new Color(0.62f, 0.62f, 0.62f), new Color(0.45f, 0.18f, 0.08f),
            // misc 26-33
            new Color(0.06f, 0.05f, 0.05f), new Color(0.05f, 0.05f, 0.06f), new Color(0.95f, 0.95f, 0.95f), new Color(0.03f, 0.03f, 0.03f),
            new Color(0.10f, 0.11f, 0.15f), new Color(0.32f, 0.33f, 0.36f), new Color(0.55f, 0.12f, 0.15f), new Color(0.75f, 0.65f, 0.45f),
        };

        public struct Look
        {
            public int shirt, skin, pants, hair, hairStyle;
            public bool shortSleeve, suit;
            public string Key => $"{shirt}_{skin}_{pants}_{hair}_{hairStyle}_{(shortSleeve ? 1 : 0)}_{(suit ? 1 : 0)}";
        }

        public static Look RandomLook(System.Random r, bool business = false)
        {
            var l = new Look
            {
                shirt = Shirt0 + r.Next(NShirts),
                skin = Skin0 + r.Next(NSkins),
                pants = Pants0 + r.Next(NPants),
                hair = Hair0 + r.Next(NHair),
                hairStyle = r.Next(5),
                shortSleeve = r.NextDouble() < 0.25,
                suit = business
            };
            if (business)
            {
                l.shirt = r.NextDouble() < 0.5 ? SuitDark : (r.NextDouble() < 0.5 ? SuitGrey : Shirt0);
                l.pants = l.shirt == SuitGrey ? SuitGrey : SuitDark;
                l.shortSleeve = false;
            }
            return l;
        }

        static void P(SRMeshBuilder b, int colour) => b.fixedUV = SRKit.PaletteUV(colour);

        // ---------------------------------------------------------------- seated (facing local +Z)
        public const float TorsoBackOffset = -0.08f;   // torso pivot sits towards the seat back
        public const float HeadPivotY = 0.53f;         // neck height inside the torso

        /// <summary>Adds seated legs to a combined builder. 'place' = person root (seat position, facing +Z).</summary>
        public static void AddSeatedLegs(SRMeshBuilder b, Matrix4x4 place, Look l, float seatTop)
        {
            var prev = b.matrix; b.matrix = place;
            foreach (float sx in new[] { -0.1f, 0.1f })
            {
                P(b, l.pants);
                b.Box(new Vector3(sx, seatTop + 0.07f, 0.12f), new Vector3(0.15f, 0.14f, 0.46f));
                b.Box(new Vector3(sx, seatTop * 0.5f, 0.36f), new Vector3(0.12f, seatTop, 0.12f));
                P(b, Shoe);
                b.Box(new Vector3(sx, 0.04f, 0.42f), new Vector3(0.11f, 0.08f, 0.25f));
            }
            b.matrix = prev; b.fixedUV = null;
        }

        public static Mesh TorsoMesh(Look l)
        {
            return SRKit.CachedMesh("Torso_" + l.Key, b =>
            {
                P(b, l.pants); b.Box(new Vector3(0, 0.05f, 0), new Vector3(0.36f, 0.16f, 0.26f));
                P(b, l.shirt); b.Box(new Vector3(0, 0.32f, 0), new Vector3(0.38f, 0.40f, 0.22f));
                b.Box(new Vector3(0, 0.49f, 0), new Vector3(0.42f, 0.08f, 0.21f));
                if (l.suit)
                {
                    P(b, White); b.Box(new Vector3(0, 0.40f, 0.106f), new Vector3(0.1f, 0.16f, 0.012f));
                    P(b, Tie); b.Box(new Vector3(0, 0.36f, 0.114f), new Vector3(0.04f, 0.2f, 0.01f));
                }
                foreach (float sx in new[] { -1f, 1f })
                {
                    P(b, l.shirt); b.Box(new Vector3(sx * 0.235f, 0.34f, 0.02f), new Vector3(0.09f, 0.3f, 0.1f));
                    P(b, l.shortSleeve ? l.skin : l.shirt); b.Box(new Vector3(sx * 0.21f, 0.16f, 0.17f), new Vector3(0.08f, 0.08f, 0.3f));
                    P(b, l.skin); b.Box(new Vector3(sx * 0.19f, 0.15f, 0.34f), new Vector3(0.08f, 0.05f, 0.1f));
                }
                b.fixedUV = null;
                return b;
            });
        }

        public static Mesh HeadMesh(Look l, bool headset = false)
        {
            return SRKit.CachedMesh($"Head_{l.skin}_{l.hair}_{l.hairStyle}_{(headset ? 1 : 0)}", b =>
            {
                AddHead(b, Vector3.zero, l, headset);
                b.fixedUV = null;
                return b;
            });
        }

        static void AddHead(SRMeshBuilder b, Vector3 o, Look l, bool headset)
        {
            P(b, l.skin);
            b.Cylinder(o + new Vector3(0, -0.01f, 0), 0.05f, 0.08f, 8, false);
            b.Sphere(o + new Vector3(0, 0.16f, 0.01f), new Vector3(0.095f, 0.115f, 0.105f), 10, 7);
            b.Box(o + new Vector3(0, 0.15f, 0.115f), new Vector3(0.03f, 0.045f, 0.03f));
            P(b, Eye);
            b.Box(o + new Vector3(-0.035f, 0.185f, 0.106f), new Vector3(0.024f, 0.014f, 0.012f));
            b.Box(o + new Vector3(0.035f, 0.185f, 0.106f), new Vector3(0.024f, 0.014f, 0.012f));
            P(b, l.hair);
            switch (l.hairStyle)
            {
                case 0: break; // very short / bald
                case 1: b.Sphere(o + new Vector3(0, 0.19f, -0.012f), new Vector3(0.1f, 0.1f, 0.106f), 10, 6); break;
                case 2:
                    b.Sphere(o + new Vector3(0, 0.19f, -0.012f), new Vector3(0.1f, 0.1f, 0.106f), 10, 6);
                    b.Box(o + new Vector3(0, 0.08f, -0.07f), new Vector3(0.21f, 0.26f, 0.08f));
                    break;
                case 3:
                    b.Sphere(o + new Vector3(0, 0.19f, -0.012f), new Vector3(0.1f, 0.1f, 0.106f), 10, 6);
                    b.Sphere(o + new Vector3(0, 0.25f, -0.09f), new Vector3(0.05f, 0.05f, 0.05f), 8, 5);
                    break;
                default: b.Sphere(o + new Vector3(0, 0.2f, -0.02f), new Vector3(0.12f, 0.11f, 0.11f), 10, 6); break;
            }
            if (headset)
            {
                P(b, Headset);
                b.Box(o + new Vector3(0, 0.29f, 0f), new Vector3(0.2f, 0.02f, 0.03f));
                b.Box(o + new Vector3(-0.1f, 0.2f, 0f), new Vector3(0.02f, 0.18f, 0.03f));
                b.Box(o + new Vector3(0.1f, 0.2f, 0f), new Vector3(0.02f, 0.18f, 0.03f));
                b.Box(o + new Vector3(-0.112f, 0.15f, 0.01f), new Vector3(0.03f, 0.08f, 0.07f));
                b.Box(o + new Vector3(0.112f, 0.15f, 0.01f), new Vector3(0.03f, 0.08f, 0.07f));
                b.Box(o + new Vector3(-0.1f, 0.1f, 0.07f), new Vector3(0.012f, 0.012f, 0.12f), Quaternion.Euler(0, 25f, 0));
            }
        }

        /// <summary>Creates "name" with children Torso > Head, ready for AudienceIdle. Root faces local +Z.</summary>
        public static GameObject SeatedPerson(string name, Transform parent, Vector3 pos, Quaternion rot, Look l, Material mat, float seatTop)
        {
            var person = new GameObject(name);
            person.transform.SetParent(parent, false);
            person.transform.localPosition = pos;
            person.transform.localRotation = rot;
            var torso = SRKit.MeshObject("Torso", person.transform, TorsoMesh(l), mat, new Vector3(0, seatTop + 0.045f, TorsoBackOffset), Quaternion.identity, false, Col.None);
            SRKit.MeshObject("Head", torso.transform, HeadMesh(l), mat, new Vector3(0, HeadPivotY, 0), Quaternion.identity, false, Col.None);
            return person;
        }


        // ---------------------------------------------------------------- Sam (MakeHuman) people
        /// <summary>Person built from a baked Sam variant: root > Torso (pivot at pelvis) > Head (pivot at neck).</summary>
        public static GameObject SamPerson(string name, Transform parent, Vector3 pos, Quaternion rot, SRSamCrowd.Baked b, float scale)
        {
            var person = new GameObject(name);
            person.transform.SetParent(parent, false);
            person.transform.localPosition = pos;
            person.transform.localRotation = rot;
            person.transform.localScale = Vector3.one * scale;
            var torso = SRKit.MeshObject("Torso", person.transform, b.body, b.Materials(b.body), b.pelvis, Quaternion.identity, false, Col.None);
            var head = SRKit.MeshObject("Head", torso.transform, b.head, b.Materials(b.head), b.neck - b.pelvis, Quaternion.identity, false, Col.None);
            if (b.bodyLods != null && b.headLods != null)
            {
                // fallback LODs: lighter copies under the same pivots, switched by a LOD Group
                var lods = new LOD[b.bodyLods.Length + 1];
                lods[0] = new LOD(0.14f, new Renderer[] { torso.GetComponent<Renderer>(), head.GetComponent<Renderer>() });
                float[] heights = { 0.055f, 0.006f };
                for (int i = 0; i < b.bodyLods.Length; i++)
                {
                    var t = SRKit.MeshObject($"Torso_LOD{i + 1}", torso.transform, b.bodyLods[i], b.Materials(b.bodyLods[i]), Vector3.zero, Quaternion.identity, false, Col.None);
                    var h = SRKit.MeshObject($"Head_LOD{i + 1}", head.transform, b.headLods[i], b.Materials(b.headLods[i]), Vector3.zero, Quaternion.identity, false, Col.None);
                    lods[i + 1] = new LOD(heights[Mathf.Min(i, heights.Length - 1)], new Renderer[] { t.GetComponent<Renderer>(), h.GetComponent<Renderer>() });
                }
                var group = person.AddComponent<LODGroup>();
                group.SetLODs(lods);
                group.RecalculateBounds();
            }
            return person;
        }

        /// <summary>Standing Sam variant with an optional stage-manager headset. Static, with a capsule collider.</summary>
        public static GameObject SamStanding(string name, Transform parent, Vector3 pos, Quaternion rot, SRSamCrowd.Baked b, Material headsetMat, bool headset)
        {
            var person = SamPerson(name, parent, pos, rot, b, 1f);
            var col = person.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0, 0.9f, 0); col.height = 1.8f; col.radius = 0.25f;
            if (headset)
            {
                var head = person.transform.Find("Torso/Head");
                // sized for an adult head; positions are relative to the neck pivot (head faces +Z)
                SRKit.Built("Headset", head, Vector3.zero, Quaternion.identity, new[] { headsetMat }, mb =>
                {
                    // anchored to the top of this person's head (the head pivot sits at the skull base)
                    var o = new Vector3(0f, b.headBounds.max.y - b.neck.y - 0.306f, 0f);
                    mb.Box(o + new Vector3(0f, 0.262f, -0.005f), new Vector3(0.17f, 0.012f, 0.022f));
                    mb.Box(o + new Vector3(-0.083f, 0.205f, -0.005f), new Vector3(0.012f, 0.11f, 0.022f), Quaternion.Euler(0, 0, -12f));
                    mb.Box(o + new Vector3(0.083f, 0.205f, -0.005f), new Vector3(0.012f, 0.11f, 0.022f), Quaternion.Euler(0, 0, 12f));
                    mb.Box(o + new Vector3(-0.088f, 0.145f, 0.0f), new Vector3(0.025f, 0.06f, 0.055f));
                    mb.Box(o + new Vector3(0.088f, 0.145f, 0.0f), new Vector3(0.025f, 0.06f, 0.055f));
                    mb.Box(o + new Vector3(-0.06f, 0.11f, 0.06f), new Vector3(0.008f, 0.008f, 0.1f), Quaternion.Euler(0, 35f, 0));
                    return mb;
                }, false, Col.None, "SamHeadset");
            }
            SRKit.MakeStatic(person);
            return person;
        }

        /// <summary>Standing person as one static mesh (e.g. the stage manager with a headset).</summary>
        public static GameObject StandingPerson(string name, Transform parent, Vector3 pos, Quaternion rot, Look l, Material mat, bool headset)
        {
            var mesh = SRKit.CachedMesh("Standing_" + l.Key + (headset ? "_hs" : ""), b =>
            {
                foreach (float sx in new[] { -0.1f, 0.1f })
                {
                    P(b, l.pants); b.Box(new Vector3(sx, 0.47f, 0), new Vector3(0.14f, 0.86f, 0.15f));
                    P(b, Shoe); b.Box(new Vector3(sx, 0.04f, 0.04f), new Vector3(0.11f, 0.08f, 0.26f));
                }
                P(b, l.pants); b.Box(new Vector3(0, 0.96f, 0), new Vector3(0.36f, 0.16f, 0.24f));
                P(b, l.shirt); b.Box(new Vector3(0, 1.24f, 0), new Vector3(0.4f, 0.42f, 0.23f));
                b.Box(new Vector3(0, 1.41f, 0), new Vector3(0.44f, 0.08f, 0.22f));
                foreach (float sx in new[] { -1f, 1f })
                {
                    P(b, l.shirt); b.Box(new Vector3(sx * 0.25f, 1.25f, 0), new Vector3(0.09f, 0.32f, 0.1f));
                    P(b, l.shortSleeve ? l.skin : l.shirt); b.Box(new Vector3(sx * 0.26f, 0.97f, 0.03f), new Vector3(0.08f, 0.28f, 0.09f));
                    P(b, l.skin); b.Box(new Vector3(sx * 0.26f, 0.79f, 0.04f), new Vector3(0.07f, 0.1f, 0.05f));
                }
                P(b, Clipboard); b.Box(new Vector3(0.24f, 0.86f, 0.12f), new Vector3(0.02f, 0.3f, 0.22f));
                AddHead(b, new Vector3(0, 1.45f, 0), l, headset);
                b.fixedUV = null;
                return b;
            });
            return SRKit.MeshObject(name, parent, mesh, mat, pos, rot, true, Col.Capsule);
        }
    }
}
