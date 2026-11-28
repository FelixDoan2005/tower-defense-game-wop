using System.Collections.Generic;
using UnityEngine;
using ZombieTD.Enemies;

namespace ZombieTD.Towers
{
    /// <summary>
    /// The Captain. Carries no gun: every unit within his aura fires faster. Standing on the road his aura is much
    /// stronger (the same risk/reward as any soldier on the road), but zombies can reach him.
    /// </summary>
    public class CommanderTower : Tower
    {
        static readonly List<CommanderTower> Active = new List<CommanderTower>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active.Clear();

        void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
        void OnDisable() => Active.Remove(this);

        /// <summary>Fire-rate multiplier at a position: the best aura covering it (1 = none).</summary>
        public static float BuffAt(Vector3 p)
        {
            float best = 1f;
            for (int i = 0; i < Active.Count; i++)
            {
                CommanderTower c = Active[i];
                WeaponData w = c.Weapon;
                if (w == null || c.Slot == null) continue;
                float dx = p.x - c.transform.position.x, dz = p.z - c.transform.position.z;
                if (dx * dx + dz * dz > w.auraRadius * w.auraRadius) continue;
                float boost = c.Slot.IsGround ? w.auraFireRateOnGround : w.auraFireRate;
                if (boost > best) best = boost;
            }
            return best;
        }

        static Mesh diamondMesh;
        static Material diamondMaterial;
        Transform diamond;

        protected override void Awake()
        {
            base.Awake();
            // The old glowing gold disc under his feet is gone; a small red diamond floats over his head instead.
            Transform ring = transform.Find("CaptainRing");
            if (ring != null) Destroy(ring.gameObject);
            Transform oldMarker = transform.Find("CaptainMarker");
            if (oldMarker != null) Destroy(oldMarker.gameObject);
            diamond = BuildDiamond(transform);
        }

        static Transform BuildDiamond(Transform parent)
        {
            if (diamondMesh == null)
            {
                diamondMesh = new Mesh { name = "CaptainDiamond" }; // an octahedron: a diamond from any angle
                diamondMesh.vertices = new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
                diamondMesh.triangles = new[] { 0, 4, 3, 0, 3, 5, 0, 5, 2, 0, 2, 4, 1, 3, 4, 1, 5, 3, 1, 2, 5, 1, 4, 2 };
                diamondMesh.RecalculateNormals();
                diamondMesh.RecalculateBounds();
            }
            if (diamondMaterial == null)
            {
                diamondMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                diamondMaterial.SetColor("_BaseColor", new Color(0.9f, 0.06f, 0.06f)); // plain red, no glow
            }

            var go = new GameObject("CaptainDiamond");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 1.55f, 0f);
            go.transform.localScale = new Vector3(0.18f, 0.26f, 0.18f);
            go.AddComponent<MeshFilter>().sharedMesh = diamondMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = diamondMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        protected override void Update()
        {
            // nothing to aim or fire; the diamond bobs and turns slowly
            if (diamond != null)
            {
                float t = Time.time;
                diamond.localPosition = new Vector3(0f, 1.55f + Mathf.Sin(t * 2.2f) * 0.06f, 0f);
                diamond.localRotation = Quaternion.Euler(0f, t * 90f, 0f);
            }
        }

        protected override void Fire(Zombie target, Vector3 aimPoint) { }
    }
}
