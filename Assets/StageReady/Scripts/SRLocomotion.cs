using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace StageReady
{
    /// <summary>
    /// Moving around with the Touch controllers (on the OVRCameraRig):
    ///   left stick         walk where you look (smooth, with a light comfort vignette),
    ///   right stick L / R  snap turn 45 degrees,
    ///   right stick up     aim a teleport arc with the right controller, let go to jump there.
    /// You can't walk through walls, seats or people, you go up and down stairs and the stage steps, and you
    /// can't step off a ledge (use the stairs). Physical walking in your play area also follows the floor height.
    /// Replaces the Meta Interaction SDK's controller locomotion in the practice scenes (that one is switched off
    /// here so the sticks don't do two things at once). Editor: WASD walk, Q / E turn.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class SRLocomotion : MonoBehaviour
    {
        [Header("Walk")]
        public float walkSpeed = 1.6f;
        public float acceleration = 7f;
        [Tooltip("Highest step you walk up without stairs (the stage steps are about 0.22 m).")]
        public float stepHeight = 0.36f;
        public float bodyRadius = 0.2f;
        [Header("Turn")]
        public float snapAngle = 45f;
        [Header("Teleport")]
        public float arcSpeed = 8.5f;
        public float maxTeleport = 14f;
        [Header("Comfort")]
        [Range(0f, 1f)] public float vignette = 0.75f;

        /// <summary>Simulated sticks for automated tests (used instead of the controllers while SimActive).</summary>
        public static bool SimActive;
        public static Vector2 SimLeft, SimRight;
        public static SRLocomotion Instance { get; private set; }

        public Vector3 Feet => m_Head ? new Vector3(m_Head.position.x, transform.position.y, m_Head.position.z) : transform.position;
        public bool TeleportValid => m_TeleportValid;
        public Vector3 TeleportTarget => m_Target;

        OVRCameraRig m_Rig;
        Transform m_Head, m_Aim;
        Vector3 m_Vel;
        bool m_TurnArmed = true, m_Aiming, m_TeleportValid;
        Vector3 m_Target;
        LineRenderer m_Arc;
        Transform m_Reticle;
        Material m_ArcMat, m_RetMat;
        Image m_Vignette, m_Blink;
        float m_BlinkT = -1f;
        readonly RaycastHit[] m_Hits = new RaycastHit[24];
        readonly Collider[] m_Overlap = new Collider[16];
        readonly List<Vector3> m_Points = new List<Vector3>(64);
        static readonly Color k_Valid = new Color(0.35f, 0.85f, 1f), k_Invalid = new Color(1f, 0.35f, 0.3f);

        void Awake()
        {
            Instance = this;
            m_Rig = GetComponent<OVRCameraRig>();
        }

        void OnDestroy() { if (Instance == this) Instance = null; SimActive = false; }

        void Start()
        {
            m_Head = m_Rig && m_Rig.centerEyeAnchor ? m_Rig.centerEyeAnchor : (Camera.main ? Camera.main.transform : transform);
            m_Aim = m_Rig ? m_Rig.rightControllerAnchor : null;
            DisableSdkLocomotion();
            BuildVisuals();
        }

        /// <summary>The Meta comprehensive rig also binds the sticks to its own teleport / turn / slide: switch it off.</summary>
        void DisableSdkLocomotion()
        {
            int n = 0;
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "Locomotor" || t.name == "LocomotionControllerInteractorGroup" || t.name == "MicroGesturesLocomotionHandInteractorGroup")
                {
                    if (t.gameObject.activeSelf) { t.gameObject.SetActive(false); n++; }
                }
            }
            Debug.Log($"[StageReady] Locomotion: Stage Ready walking on, Meta SDK locomotion parts switched off: {n}");
        }

        // ------------------------------------------------------------------ input
        Vector2 LeftStick()
        {
            if (SimActive) return SimLeft;
            Vector2 v = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch);
#if UNITY_EDITOR
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed) v.y += 1; if (kb.sKey.isPressed) v.y -= 1;
                if (kb.dKey.isPressed) v.x += 1; if (kb.aKey.isPressed) v.x -= 1;
            }
#endif
            return Vector2.ClampMagnitude(v, 1f);
        }

        Vector2 RightStick()
        {
            if (SimActive) return SimRight;
            Vector2 v = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch);
#if UNITY_EDITOR
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null) { if (kb.eKey.isPressed) v.x += 1; if (kb.qKey.isPressed) v.x -= 1; }
#endif
            return v;
        }

        static Vector2 Dead(Vector2 v, float d)
        {
            float m = v.magnitude;
            return m < d ? Vector2.zero : v / m * Mathf.InverseLerp(d, 1f, Mathf.Min(1f, m));
        }

        // ------------------------------------------------------------------ main
        void Update()
        {
            if (!m_Head) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            bool menu = SRSession.Current && SRSession.Current.MenuOpen;

            Vector2 l = menu ? Vector2.zero : Dead(LeftStick(), 0.18f);
            Vector2 r = menu ? Vector2.zero : RightStick();

            // ---- walk
            Vector3 fwd = m_Head.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = m_Head.up; fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 want = (fwd * l.y + right * l.x) * walkSpeed;
            m_Vel = Vector3.MoveTowards(m_Vel, want, acceleration * dt);
            if (m_Vel.sqrMagnitude > 1e-6f) Walk(m_Vel * dt);
            else FollowFloor(dt);

            // ---- turn / teleport (right stick)
            if (!m_Aiming)
            {
                if (Mathf.Abs(r.x) < 0.35f) m_TurnArmed = true;
                if (m_TurnArmed && Mathf.Abs(r.x) > 0.75f && Mathf.Abs(r.y) < 0.6f)
                {
                    m_TurnArmed = false;
                    transform.RotateAround(m_Head.position, Vector3.up, Mathf.Sign(r.x) * snapAngle);
                    m_Vel = Quaternion.Euler(0f, Mathf.Sign(r.x) * snapAngle, 0f) * m_Vel;
                }
                if (r.y > 0.72f && Mathf.Abs(r.x) < 0.6f && m_Aim) m_Aiming = true;
            }
            if (m_Aiming)
            {
                AimArc();
                if (r.y < 0.35f && Mathf.Abs(r.x) < 0.6f)
                {
                    m_Aiming = false;
                    if (m_TeleportValid) StartTeleport();
                    m_TeleportValid = false;
                }
                if (r.y < -0.5f) { m_Aiming = false; m_TeleportValid = false; }   // pulled back: cancel
            }
            ShowArc(m_Aiming);
            UpdateBlink();

            // ---- comfort vignette while gliding
            if (m_Vignette)
            {
                float a = vignette * Mathf.Clamp01(m_Vel.magnitude / Mathf.Max(0.1f, walkSpeed));
                var c = m_Vignette.color;
                c.a = Mathf.MoveTowards(c.a, a, dt * 3f);
                m_Vignette.color = c;
                m_Vignette.enabled = c.a > 0.01f;
            }
        }

        // ------------------------------------------------------------------ walking with collisions
        bool Blocks(Collider c)
        {
            if (!c || c.isTrigger) return false;
            if (c.attachedRigidbody && !c.attachedRigidbody.isKinematic) return false;   // props you can pick up
            if (c.transform.IsChildOf(transform)) return false;                          // our own hands / controllers
            if (c.attachedRigidbody && c.attachedRigidbody.GetComponent<Oculus.Interaction.Grabbable>()) return false;
            return true;
        }

        float HeadHeight => Mathf.Clamp(m_Head.position.y - transform.position.y, 1.0f, 2.0f);

        /// <summary>Nearest blocking hit of the body capsule moving along dir.</summary>
        bool CastBody(Vector3 feet, Vector3 dir, float dist, out RaycastHit best)
        {
            best = default;
            Vector3 p1 = feet + Vector3.up * (stepHeight + bodyRadius);
            Vector3 p2 = feet + Vector3.up * Mathf.Max(stepHeight + bodyRadius + 0.01f, HeadHeight - 0.1f);
            int n = Physics.CapsuleCastNonAlloc(p1, p2, bodyRadius, dir, m_Hits, dist, ~0, QueryTriggerInteraction.Ignore);
            float bestD = float.MaxValue; bool any = false;
            for (int i = 0; i < n; i++)
            {
                var h = m_Hits[i];
                if (!Blocks(h.collider) || h.distance <= 0f) continue;   // distance 0 = we started inside it: let us walk out
                if (h.distance < bestD) { bestD = h.distance; best = h; any = true; }
            }
            return any;
        }

        static readonly Vector2[] k_Probe = { Vector2.zero, new Vector2(0.14f, 0f), new Vector2(-0.14f, 0f), new Vector2(0f, 0.14f), new Vector2(0f, -0.14f) };

        /// <summary>Highest walkable floor under the feet (five rays, so thresholds and gaps between floor pieces don't stop you).</summary>
        bool Ground(Vector3 feet, float up, float down, out float y)
        {
            y = feet.y;
            bool any = false; float best = float.MinValue;
            foreach (var o in k_Probe)
            {
                Vector3 from = feet + new Vector3(o.x, up, o.y);
                int n = Physics.RaycastNonAlloc(from, Vector3.down, m_Hits, up + down, ~0, QueryTriggerInteraction.Ignore);
                float nearest = float.MaxValue; float hy = 0f; bool hit = false;
                for (int i = 0; i < n; i++)
                {
                    var h = m_Hits[i];
                    if (!Blocks(h.collider) || h.normal.y < 0.6f) continue;
                    if (h.distance < nearest) { nearest = h.distance; hy = h.point.y; hit = true; }
                }
                if (hit && hy > best) { best = hy; any = true; }
            }
            if (any) y = best;
            return any;
        }

        void Walk(Vector3 delta)
        {
            Vector3 feet = Feet, pos = feet;
            Vector3 remaining = delta;
            const float skin = 0.03f;
            for (int i = 0; i < 3 && remaining.sqrMagnitude > 1e-8f; i++)
            {
                float d = remaining.magnitude;
                Vector3 dir = remaining / d;
                if (CastBody(pos, dir, d + skin, out var hit))
                {
                    float move = Mathf.Max(0f, hit.distance - skin);
                    pos += dir * move;
                    Vector3 n = hit.normal; n.y = 0f;
                    if (n.sqrMagnitude < 1e-6f) break;
                    n.Normalize();
                    remaining = Vector3.ProjectOnPlane(remaining - dir * move, n);   // slide along the wall
                    m_Vel = Vector3.ProjectOnPlane(m_Vel, n);
                }
                else { pos += remaining; break; }
            }
            // floor under the new spot: step up / down at most stepHeight, never off a ledge
            if (!Ground(pos, stepHeight + 0.05f, stepHeight + 0.05f, out float y)) { m_Vel = Vector3.zero; return; }
            pos.y = y;
            Vector3 move3 = pos - feet;
            // stairs: smooth the height change a little
            float dy = move3.y;
            move3.y = Mathf.Abs(dy) > 0.002f ? Mathf.Sign(dy) * Mathf.Min(Mathf.Abs(dy), Mathf.Max(0.02f, Time.deltaTime * 3.5f)) : 0f;
            transform.position += move3;
        }

        /// <summary>Standing still / walking in your room: keep your feet on the floor under your head.</summary>
        void FollowFloor(float dt)
        {
            if (!Ground(Feet, stepHeight + 0.05f, stepHeight + 0.05f, out float y)) return;
            float dy = y - transform.position.y;
            if (Mathf.Abs(dy) < 0.002f) return;
            transform.position += Vector3.up * Mathf.Sign(dy) * Mathf.Min(Mathf.Abs(dy), Mathf.Max(0.01f, dt * 3.5f));
        }

        // ------------------------------------------------------------------ teleport
        void AimArc()
        {
            m_Points.Clear();
            m_TeleportValid = false;
            Vector3 p = m_Aim.position, v = m_Aim.forward * arcSpeed;
            m_Points.Add(p);
            const float step = 0.025f;
            for (int i = 0; i < 80; i++)
            {
                Vector3 next = p + v * step;
                v += Physics.gravity * step;
                Vector3 seg = next - p;
                float len = seg.magnitude;
                if (len > 1e-5f)
                {
                    int n = Physics.RaycastNonAlloc(p, seg / len, m_Hits, len, ~0, QueryTriggerInteraction.Ignore);
                    float bestD = float.MaxValue; RaycastHit best = default; bool any = false;
                    for (int k = 0; k < n; k++)
                        if (Blocks(m_Hits[k].collider) && m_Hits[k].distance < bestD) { bestD = m_Hits[k].distance; best = m_Hits[k]; any = true; }
                    if (any)
                    {
                        m_Points.Add(best.point);
                        m_Target = best.point;
                        m_TeleportValid = best.normal.y > 0.8f && Walkable(best.collider) && Clear(best.point)
                                          && (best.point - Feet).sqrMagnitude < maxTeleport * maxTeleport;
                        return;
                    }
                }
                m_Points.Add(next);
                p = next;
                if (p.y < transform.position.y - 6f) break;
            }
        }

        static bool Walkable(Collider c)
        {
            if (c.GetComponentInChildren<Oculus.Interaction.Locomotion.TeleportInteractable>(true)) return true;
            string n = c.name;
            return n.Contains("Floor") || n.Contains("Deck") || n.Contains("Step") || n.Contains("Riser") || n.Contains("Stair") || n.Contains("Carpet") || n.Contains("Aisle");
        }

        bool Clear(Vector3 point)
        {
            Vector3 p1 = point + Vector3.up * (stepHeight + bodyRadius + 0.02f), p2 = point + Vector3.up * 1.6f;
            int n = Physics.OverlapCapsuleNonAlloc(p1, p2, bodyRadius, m_Overlap, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (Blocks(m_Overlap[i])) return false;
            return true;
        }

        void StartTeleport() { m_BlinkT = 0f; }

        void UpdateBlink()
        {
            if (m_BlinkT < 0f) { if (m_Blink && m_Blink.enabled) m_Blink.enabled = false; return; }
            float before = m_BlinkT;
            m_BlinkT += Time.unscaledDeltaTime;
            const float half = 0.09f;
            if (before < half && m_BlinkT >= half)
            {
                Vector3 offset = m_Target - Feet;
                transform.position += offset;
                m_Vel = Vector3.zero;
            }
            float a = m_BlinkT < half ? m_BlinkT / half : 1f - (m_BlinkT - half) / half;
            if (m_Blink) { m_Blink.enabled = true; m_Blink.color = new Color(0, 0, 0, Mathf.Clamp01(a)); }
            if (m_BlinkT > half * 2f) m_BlinkT = -1f;
        }

        /// <summary>Test hook: teleport straight to a floor point.</summary>
        public void TeleportTo(Vector3 floorPoint) { m_Target = floorPoint; transform.position += floorPoint - Feet; }

        // ------------------------------------------------------------------ visuals
        void BuildVisuals()
        {
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            m_ArcMat = new Material(unlit); m_ArcMat.SetColor("_BaseColor", k_Valid);
            m_RetMat = new Material(unlit); m_RetMat.SetColor("_BaseColor", k_Valid);

            var arcGo = new GameObject("SR_TeleportArc");
            arcGo.transform.SetParent(transform, false);
            m_Arc = arcGo.AddComponent<LineRenderer>();
            m_Arc.useWorldSpace = true;
            m_Arc.sharedMaterial = m_ArcMat;
            m_Arc.widthMultiplier = 0.012f;
            m_Arc.numCapVertices = 2;
            m_Arc.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Arc.receiveShadows = false;
            m_Arc.enabled = false;

            var ret = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ret.name = "SR_TeleportTarget";
            Destroy(ret.GetComponent<Collider>());
            ret.transform.SetParent(transform, false);
            ret.transform.localScale = new Vector3(0.5f, 0.004f, 0.5f);
            var rr = ret.GetComponent<Renderer>();
            rr.sharedMaterial = m_RetMat;
            rr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Reticle = ret.transform;
            ret.SetActive(false);

            // comfort vignette + teleport blink, just in front of the eyes
            var cam = m_Head;
            var go = new GameObject("SR_ComfortVignette", typeof(RectTransform));
            go.transform.SetParent(cam, false);
            go.transform.localPosition = new Vector3(0f, 0f, 0.25f);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 90;
            ((RectTransform)go.transform).sizeDelta = new Vector2(1000, 1000);
            go.transform.localScale = Vector3.one * 0.0012f;
            m_Vignette = Img(go.transform, "Vignette", VignetteSprite(), new Color(0, 0, 0, 0));
            m_Blink = Img(go.transform, "Blink", null, new Color(0, 0, 0, 0));
            m_Vignette.enabled = m_Blink.enabled = false;
        }

        static Image Img(Transform parent, string name, Sprite sprite, Color c)
        {
            var g = new GameObject(name, typeof(RectTransform));
            g.transform.SetParent(parent, false);
            var rt = (RectTransform)g.transform; rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
            var img = g.AddComponent<Image>();
            img.sprite = sprite; img.color = c; img.raycastTarget = false;
            return img;
        }

        static Sprite VignetteSprite()
        {
            const int s = 128;
            var tex = new Texture2D(s, s, TextureFormat.Alpha8, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float dx = (x + 0.5f) / s * 2f - 1f, dy = (y + 0.5f) / s * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    px[y * s + x] = new Color32(0, 0, 0, (byte)(255 * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.38f, 0.8f, r))));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f));
        }

        void ShowArc(bool on)
        {
            if (!m_Arc) return;
            m_Arc.enabled = on && m_Points.Count > 1;
            m_Reticle.gameObject.SetActive(on && m_TeleportValid);
            if (!on) return;
            m_Arc.positionCount = m_Points.Count;
            for (int i = 0; i < m_Points.Count; i++) m_Arc.SetPosition(i, m_Points[i]);
            Color c = m_TeleportValid ? k_Valid : k_Invalid;
            m_ArcMat.SetColor("_BaseColor", c);
            if (m_TeleportValid) m_Reticle.position = m_Target + Vector3.up * 0.01f;
        }
    }
}
