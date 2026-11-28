using System.Collections.Generic;
using ZombieTD.Maze;
using UnityEngine;

namespace ZombieTD.Towers
{
    /// <summary>
    /// A sandbag wall standing across the road. Zombies can't walk through it: they press against it and chew it
    /// down. It stands wherever the player puts it (not on a pad). Bullets fly over it.
    /// </summary>
    public class Barrier : MonoBehaviour
    {
        /// <summary>Every barrier standing right now (a handful, so zombies simply test each one).</summary>
        public static readonly List<Barrier> All = new List<Barrier>();

        [SerializeField, Tooltip("Length of the wall in world units (set by the setup tool from the sandbag model).")] float length = 10f;
        [SerializeField, Tooltip("Thickness of the wall in world units.")] float thickness = 1.2f;
        [SerializeField, Tooltip("Damage per second each zombie pressing on the wall deals to it.")] float zombieDps = 6f;

        float health, maxHealth, pending;
        int cost;
        float halfX, halfZ;
        UnitHealthBar bar;

        public float Length => length;
        public float Thickness => thickness;
        public int Cost => cost;
        public float HealthFraction => maxHealth > 0f ? health / maxHealth : 1f;
        /// <summary>Half size on the ground plane (world axes), for placement checks.</summary>
        public Vector2 HalfExtents => new Vector2(halfX, halfZ);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        void OnDisable() => All.Remove(this);

        /// <summary>Stands the wall at a spot. alongZ = the wall runs along the world Z axis (a road that runs along X).</summary>
        public void Init(Vector3 centre, bool alongZ, float hitPoints, int price)
        {
            transform.position = centre;
            transform.rotation = Quaternion.Euler(0f, alongZ ? 90f : 0f, 0f); // the model's length runs along its local X
            halfX = (alongZ ? thickness : length) * 0.5f;
            halfZ = (alongZ ? length : thickness) * 0.5f;
            health = maxHealth = Mathf.Max(1f, hitPoints);
            cost = price;
            pending = 0f;
        }

        /// <summary>Removes the soldiers standing on the pad behind this wall (called before the wall goes).</summary>
        public void ReleaseUnits()
        {
            foreach (WallSlot pad in GetComponentsInChildren<WallSlot>())
            {
                var list = new System.Collections.Generic.List<Tower>(pad.Units);
                foreach (Tower t in list) if (t != null) t.Remove();
            }
        }

        /// <summary>Half size of a wall of this shape on the ground plane, before it is placed.</summary>
        public Vector2 HalfExtentsFor(bool alongZ) => new Vector2((alongZ ? thickness : length) * 0.5f, (alongZ ? length : thickness) * 0.5f);

        bool Contains(Vector3 p, float radius) =>
            Mathf.Abs(p.x - transform.position.x) < halfX + radius && Mathf.Abs(p.z - transform.position.z) < halfZ + radius;

        /// <summary>True if the ground point lies on the wall itself.</summary>
        public bool ContainsPoint(Vector3 p) => Contains(p, 0f);

        /// <summary>
        /// Stops a zombie from walking through any wall: it slides along the face instead, and the wall takes damage
        /// while it presses. Called by each zombie after its normal movement.
        /// </summary>
        public static Vector3 Resolve(Vector3 from, Vector3 to, float radius, float dt)
        {
            for (int i = 0; i < All.Count; i++)
            {
                Barrier b = All[i];
                if (!b.Contains(to, radius) || b.Contains(from, radius)) continue; // already inside (it was built on top of him): let him walk out

                var slideX = new Vector3(to.x, to.y, from.z);
                var slideZ = new Vector3(from.x, to.y, to.z);
                if (!b.Contains(slideX, radius)) to = slideX;
                else if (!b.Contains(slideZ, radius)) to = slideZ;
                else to = from;
                b.pending += b.zombieDps * dt;
            }
            return to;
        }

        void Update()
        {
            if (pending <= 0f) return;
            health -= pending;
            pending = 0f;

            if (health <= 0f) { ReleaseUnits(); Destroy(gameObject); return; }
            if (bar == null) bar = UnitHealthBar.Create(transform, Mathf.Min(length, 4f), 1.8f);
            bar.Show(HealthFraction);
        }
    }
}
