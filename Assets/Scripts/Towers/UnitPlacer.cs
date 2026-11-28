using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using ZombieTD.Core;
using ZombieTD.Enemies;
using ZombieTD.Maze;

namespace ZombieTD.Towers
{
    /// <summary>
    /// Click-to-build placement. Click a pad to select it (it lights up), then click a unit card in the tray: each
    /// click adds one of that unit to the pad (click a cop twice for two cops). Clear empties the selected pad and
    /// refunds everything on it, before a wave starts. Click empty ground or right-click to deselect.
    /// Barriers (sandbags) don't use pads: click their card, then click the road to stand a wall there (green =
    /// allowed, red = too close to the cars, walls or other barriers). Right-click stops placing.
    /// </summary>
    public class UnitPlacer : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        const float Clearance = 3f;       // how far a barrier keeps from the cars and the pads on the road
        const float BarrierGap = -0.02f;  // walls may touch end to end (a tiny negative so a flush wall still counts as not overlapping)
        const float SnapDistance = 4f;    // how close the cursor must be for a wall to snap flush to the road edge or another wall

        [SerializeField] Camera cam;
        [SerializeField] LevelGenerator level;
        [SerializeField, Tooltip("The 'Units' folder in the Hierarchy. When set, the tray shows its enabled units in Hierarchy order.")]
        UnitRoster roster;
        [SerializeField, Tooltip("Used only when there is no Units folder.")] WeaponData[] buildable;
        [SerializeField, Tooltip("Colour of the selected pad's highlight.")] Color selectedColor = new Color(0.4f, 1.8f, 2.2f);
        [SerializeField] Color validColor = new Color(0.25f, 1.6f, 0.5f);
        [SerializeField] Color invalidColor = new Color(1.7f, 0.25f, 0.2f);

        WaveSpawner spawner;
        Renderer marker;
        MaterialPropertyBlock block;
        Color shownColor;
        readonly List<Tower> scratch = new List<Tower>(32);

        // Barrier placement
        readonly List<Bounds> carBounds = new List<Bounds>();
        readonly List<WallSlot> roadPads = new List<WallSlot>();

        public WeaponData[] Buildable => roster != null ? roster.Collect() : buildable;
        /// <summary>The tray's screen area (clicks over it never change the selection).</summary>
        public RectTransform TrayRect { get; set; }
        /// <summary>The pad clicked last (null when nothing is selected).</summary>
        public WallSlot Selected { get; private set; }
        /// <summary>The sandbag wall clicked last (null when none).</summary>
        public Barrier SelectedBarrier { get; private set; }
        /// <summary>The barrier type being placed right now (null when not placing).</summary>
        public WeaponData ArmedBarrier { get; private set; }

        void Awake()
        {
            if (cam == null) cam = Camera.main;
            block = new MaterialPropertyBlock();
            CreateMarker();
        }

        void Start()
        {
            spawner = FindAnyObjectByType<WaveSpawner>(); // one-time lookup
        }

        void CreateMarker()
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "PadHighlight";
            Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(transform, false);
            marker = q.GetComponent<Renderer>();
            marker.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            marker.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            marker.receiveShadows = false;
            SetMarkerColor(selectedColor);
            q.SetActive(false);
        }

        void SetMarkerColor(Color c)
        {
            if (c == shownColor && marker.HasPropertyBlock()) return;
            shownColor = c;
            block.SetColor(BaseColorId, c);
            marker.SetPropertyBlock(block);
        }

        void Update()
        {
            GameManager gm = GameManager.Instance;
            if (gm == null || gm.State != GameState.Playing) { Select(null); ArmedBarrier = null; return; }
            if (spawner != null && spawner.IsWaveActive) { Select(null); ArmedBarrier = null; return; } // no building during a wave

            Mouse mouse = Mouse.current;
            if (mouse == null) return;
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            if (mouse.rightButton.wasPressedThisFrame || (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame))
            {
                if (ArmedBarrier != null) ArmedBarrier = null; else Select(null);
                marker.gameObject.SetActive(false);
            }

            if (ArmedBarrier != null)
            {
                UpdateBarrierPlacement(mouse, overUi, gm);
                return;
            }

            if (mouse.leftButton.wasPressedThisFrame && !overUi)
            {
                Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
                Barrier hit = BarrierUnderRay(ray);
                if (hit != null) SelectBarrier(hit);
                else
                {
                    level.TryGetSlotFromRay(ray, out WallSlot slot);
                    Select(slot);
                }
            }

            if (Selected != null) ShowPadMarker(Selected);
            else if (SelectedBarrier != null) ShowBarrierMarker(SelectedBarrier.transform.position, SelectedBarrier.HalfExtents, selectedColor);
            else marker.gameObject.SetActive(false);
        }

        void Select(WallSlot slot)
        {
            Selected = slot;
            SelectedBarrier = null;
            if (slot == null && marker != null) marker.gameObject.SetActive(false);
        }

        void SelectBarrier(Barrier b)
        {
            Selected = null;
            SelectedBarrier = b;
        }

        // ---------------------------------------------------------------- build / clear

        /// <summary>True if this card can be used right now: a unit that fits on the selected pad, or a barrier you can afford.</summary>
        public bool CanUse(WeaponData data)
        {
            GameManager gm = GameManager.Instance;
            if (data == null || gm == null || gm.State != GameState.Playing) return false;
            if (data.padKind == PadKind.Barrier) return data.barrierPrefab != null && gm.CanAfford(data.cost);
            return CanAddToSelected(data);
        }

        /// <summary>True if one more of this unit fits on the selected pad and can be paid for.</summary>
        public bool CanAddToSelected(WeaponData data)
        {
            GameManager gm = GameManager.Instance;
            return Selected != null && gm != null && gm.State == GameState.Playing && data != null && data.unitPrefab != null
                   && Selected.CanAdd(data) && gm.CanAfford(data.cost);
        }

        /// <summary>Adds one unit to the selected pad (spends its cost). Returns true if it was added.</summary>
        public bool TryAddToSelected(WeaponData data)
        {
            if (!CanAddToSelected(data) || !GameManager.Instance.TrySpend(data.cost)) return false;
            Tower unit = PoolManager.Instance.Spawn(data.unitPrefab, Selected.MountPoint, Quaternion.identity);
            unit.BeginCarry(data);
            unit.Place(Selected);
            return true;
        }

        /// <summary>Starts or stops placing a barrier (clicking its card again cancels).</summary>
        public void ToggleBarrier(WeaponData data)
        {
            if (data == null || data.barrierPrefab == null) return;
            if (ArmedBarrier == data) { ArmedBarrier = null; marker.gameObject.SetActive(false); return; }
            Select(null);
            ArmedBarrier = data;
            CollectObstacles();
        }

        /// <summary>Can the selection be emptied right now? Only before a wave starts, and only if something is there.</summary>
        public bool CanClearSelected =>
            ((Selected != null && Selected.Count > 0) || SelectedBarrier != null) && (spawner == null || !spawner.IsWaveActive);

        /// <summary>Removes the selected pad's units (or the selected barrier) and gives the money back.</summary>
        public void ClearSelected()
        {
            if (!CanClearSelected) return;

            if (SelectedBarrier != null)
            {
                GameManager.Instance.Refund(SelectedBarrier.Cost);
                foreach (WallSlot pad in SelectedBarrier.GetComponentsInChildren<WallSlot>())
                    foreach (Tower t in new List<Tower>(pad.Units)) { if (t.Weapon != null) GameManager.Instance.Refund(t.Weapon.cost); }
                SelectedBarrier.ReleaseUnits();
                Destroy(SelectedBarrier.gameObject);
                Select(null);
                return;
            }

            scratch.Clear();
            scratch.AddRange(Selected.Units);
            foreach (Tower t in scratch)
            {
                if (t == null) continue;
                if (t.Weapon != null) GameManager.Instance.Refund(t.Weapon.cost);
                t.Remove();
            }
            scratch.Clear();
        }

        // ---------------------------------------------------------------- barrier placement

        void UpdateBarrierPlacement(Mouse mouse, bool overUi, GameManager gm)
        {
            Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
            if (!GroundPoint(ray, out Vector3 p) || overUi) { marker.gameObject.SetActive(false); return; }

            bool alongZ = RoadRunsAlongX();
            Vector2 half = ArmedBarrier.barrierPrefab.HalfExtentsFor(alongZ);
            p.x = Mathf.Round(p.x * 2f) * 0.5f;
            p.z = Mathf.Round(p.z * 2f) * 0.5f;
            SnapBarrier(ref p, half, alongZ);

            bool valid = gm.CanAfford(ArmedBarrier.cost) && IsValidBarrierSpot(p, half);
            ShowBarrierMarker(p, half, valid ? validColor : invalidColor);

            if (valid && mouse.leftButton.wasPressedThisFrame && gm.TrySpend(ArmedBarrier.cost))
            {
                Barrier b = Instantiate(ArmedBarrier.barrierPrefab);
                b.Init(p, alongZ, ArmedBarrier.health, ArmedBarrier.cost);
                AddPadBehind(b, alongZ, half);
            }
        }

        // A squad pad on the road just behind the wall (the side away from the zombies), for flamethrowers and other ground units.
        // Direction from the gate toward the spawn, along the road (the side zombies come from).
        Vector3 ToSpawn(bool alongZ)
        {
            MazeGrid g = level.Grid;
            Vector2 spawn = Vector2.zero, goal = Vector2.zero;
            foreach (Vector2Int c in g.SpawnCells) spawn += c;
            foreach (Vector2Int c in g.GoalCells) goal += c;
            Vector2 d = (g.SpawnCells.Count > 0 ? spawn / g.SpawnCells.Count : spawn) - (g.GoalCells.Count > 0 ? goal / g.GoalCells.Count : goal);
            return alongZ ? new Vector3(d.x >= 0f ? 1f : -1f, 0f, 0f) : new Vector3(0f, 0f, d.y >= 0f ? 1f : -1f);
        }

        const float PadDepth = 2.4f;

        // Where the pad behind a wall at 'centre' stands, and its half size on the ground.
        void PadRect(Vector3 centre, bool alongZ, Vector2 half, out Vector3 padCentre, out Vector2 padHalf, out float width)
        {
            Vector3 toSpawn = ToSpawn(alongZ);
            float thick = alongZ ? half.x * 2f : half.y * 2f;
            float length = alongZ ? half.y * 2f : half.x * 2f;
            width = length - 1f;
            padCentre = centre - toSpawn * (thick * 0.5f + 1.3f);
            padHalf = alongZ ? new Vector2(PadDepth * 0.5f, width * 0.5f) : new Vector2(width * 0.5f, PadDepth * 0.5f);
        }

        void AddPadBehind(Barrier wall, bool alongZ, Vector2 half)
        {
            Vector3 toSpawn = ToSpawn(alongZ);
            PadRect(wall.transform.position, alongZ, half, out Vector3 padCentre, out _, out float padWidth);
            float length = alongZ ? half.y * 2f : half.x * 2f;

            var go = new GameObject("SandbagPad");
            go.transform.SetParent(wall.transform, true);
            go.transform.position = padCentre + Vector3.up * 0.08f;
            go.transform.rotation = Quaternion.LookRotation(toSpawn);

            var plate = new GameObject("Plate").transform;
            plate.SetParent(go.transform, false);
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(plate, false);
            quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var r = quad.GetComponent<Renderer>();
            r.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = new Color(0.1f, 0.6f, 0.7f) };
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;

            WallSlot slot = go.AddComponent<WallSlot>();
            slot.Configure(0.6f, true, Mathf.Min(length * 0.5f, 4f), padWidth, plate);
            // 20 soldiers: the first 10 line up along the wall, the next 10 form a second line behind them.
            slot.SetSquad(20, 10, PadDepth, Mathf.Clamp((length - 1f) / 10f, 0.5f, 0.9f), 0.8f, 2);
            slot.SetShielded(true);
            level.AddSlot(slot);
        }

        // Snaps the wall flush against the road's edge or the end of another wall (and lines it up with that wall), so two
        // walls placed side by side close the whole road with no gap.
        void SnapBarrier(ref Vector3 p, Vector2 half, bool alongZ)
        {
            float halfLen = alongZ ? half.y : half.x;     // along the wall
            float cross = alongZ ? p.z : p.x;              // the wall's position across the road
            float along = alongZ ? p.x : p.z;              // its position along the road

            RoadCross(alongZ, p, out float roadMin, out float roadMax);
            float bestDist = SnapDistance;
            float snappedCross = cross, snappedAlong = along;

            void Try(float candidate, float alongValue, bool useAlong)
            {
                float d = Mathf.Abs(candidate - cross);
                if (d >= bestDist) return;
                bestDist = d;
                snappedCross = candidate;
                snappedAlong = useAlong ? alongValue : along;
            }

            Try(roadMin + halfLen, along, false);   // flush with one edge of the road
            Try(roadMax - halfLen, along, false);   // flush with the other

            foreach (Barrier b in Barrier.All)
            {
                Vector3 bc = b.transform.position;
                Vector2 bh = b.HalfExtents;
                float bCross = alongZ ? bc.z : bc.x, bAlong = alongZ ? bc.x : bc.z;
                float bHalfLen = alongZ ? bh.y : bh.x, bHalfThick = alongZ ? bh.x : bh.y;
                if (Mathf.Abs(bHalfThick - (alongZ ? half.x : half.y)) > 0.01f) continue;          // not the same kind of wall
                if (Mathf.Abs(along - bAlong) > bHalfThick * 2f + 1f) continue;                    // not next to it
                Try(bCross + bHalfLen + halfLen, bAlong, true);   // flush on one side of it
                Try(bCross - bHalfLen - halfLen, bAlong, true);   // flush on the other
            }

            if (alongZ) { p.z = snappedCross; p.x = snappedAlong; }
            else { p.x = snappedCross; p.z = snappedAlong; }
        }

        // The road's edges across, found by walking out from the cursor over walkable tiles, in world units.
        void RoadCross(bool alongZ, Vector3 at, out float min, out float max)
        {
            MazeGrid g = level.Grid;
            float origin = alongZ ? g.Origin.z : g.Origin.x;
            min = max = alongZ ? at.z : at.x;
            if (!g.WorldToCell(at, out int cx, out int cz) || !g.IsWalkable(cx, cz)) return;
            int lo = alongZ ? cz : cx, hi = lo;
            while (Walk(g, alongZ, cx, cz, lo - 1)) lo--;
            while (Walk(g, alongZ, cx, cz, hi + 1)) hi++;
            min = origin + lo * g.CellSize;
            max = origin + (hi + 1) * g.CellSize;
        }

        static bool Walk(MazeGrid g, bool alongZ, int cx, int cz, int v) =>
            alongZ ? g.IsWalkable(cx, v) : g.IsWalkable(v, cz);

        // The wall runs across the road, so it lies along Z when the road runs along X (and the other way round).
        bool RoadRunsAlongX()
        {
            MazeGrid g = level.Grid;
            Vector2 spawn = Vector2.zero, goal = Vector2.zero;
            foreach (Vector2Int c in g.SpawnCells) spawn += c;
            foreach (Vector2Int c in g.GoalCells) goal += c;
            if (g.SpawnCells.Count == 0 || g.GoalCells.Count == 0) return true;
            Vector2 d = spawn / g.SpawnCells.Count - goal / g.GoalCells.Count;
            return Mathf.Abs(d.x) >= Mathf.Abs(d.y);
        }

        bool GroundPoint(Ray ray, out Vector3 point)
        {
            point = default;
            if (ray.direction.y > -0.0001f) return false;
            float y = level.transform.position.y;
            float t = (y - ray.origin.y) / ray.direction.y;
            if (t < 0f) return false;
            point = ray.origin + ray.direction * t;
            return true;
        }

        // Road tiles only (never the spawn or the gate), and clear of the police cars, the pads on the road and other barriers.
        bool IsValidBarrierSpot(Vector3 c, Vector2 half)
        {
            string why = WhyInvalid(c, half);
            if (why != null && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) Debug.Log($"[ZombieTD] Sandbag refused at {c}: {why}");
            return why == null;
        }

        string WhyInvalid(Vector3 c, Vector2 half)
        {
            MazeGrid g = level.Grid;
            // Sample the footprint on a grid, pulled in a hair so a wall flush with the road's edge isn't judged by the building next to it.
            int nx = Mathf.Max(1, Mathf.CeilToInt(half.x * 2f)), nz = Mathf.Max(1, Mathf.CeilToInt(half.y * 2f));
            for (int ix = 0; ix <= nx; ix++)
            for (int iz = 0; iz <= nz; iz++)
            {
                float x = Mathf.Lerp(-half.x + 0.05f, half.x - 0.05f, ix / (float)nx);
                float z = Mathf.Lerp(-half.y + 0.05f, half.y - 0.05f, iz / (float)nz);
                if (!g.WorldToCell(new Vector3(c.x + x, c.y, c.z + z), out int cx, out int cz) || !g.IsWalkable(cx, cz)) return $"tile not walkable at offset ({x:0.0},{z:0.0})";
                var cell = new Vector2Int(cx, cz);
                if (g.SpawnCells.Contains(cell) || g.GoalCells.Contains(cell)) return "spawn/goal tile";
            }

            foreach (Bounds b in carBounds)
                if (Overlaps(c, half, b.center, new Vector2(b.extents.x, b.extents.z), Clearance)) return "too close to a police car";
            foreach (WallSlot s in roadPads)
            {
                Vector3 f = s.Forward, side = new Vector3(f.z, 0f, -f.x);
                var padHalf = new Vector2(Mathf.Abs(f.x) * s.PlateDepth * 0.5f + Mathf.Abs(side.x) * s.PlateSize * 0.5f,
                                          Mathf.Abs(f.z) * s.PlateDepth * 0.5f + Mathf.Abs(side.z) * s.PlateSize * 0.5f);
                if (Overlaps(c, half, s.MountPoint, padHalf, Clearance)) return $"too close to pad {s.name}";
            }
            bool alongZ = RoadRunsAlongX();
            PadRect(c, alongZ, half, out Vector3 myPad, out Vector2 myPadHalf, out _);
            foreach (Barrier other in Barrier.All)
            {
                Vector3 oc = other.transform.position;
                Vector2 oh = other.HalfExtents;
                if (Overlaps(c, half, oc, oh, BarrierGap)) return "overlaps another wall";
                PadRect(oc, alongZ, oh, out Vector3 otherPad, out Vector2 otherPadHalf, out _);
                if (Overlaps(c, half, otherPad, otherPadHalf, 0.3f)) return "on another wall's pad";           // my wall on its pad
                if (Overlaps(myPad, myPadHalf, oc, oh, 0.3f)) return "my pad would sit on another wall";       // its wall on my pad
                if (Overlaps(myPad, myPadHalf, otherPad, otherPadHalf, 0.3f)) return "my pad would overlap another pad";
            }
            // The pad behind the wall must also stand on the road.
            Vector3[] probes = { myPad, myPad + new Vector3(myPadHalf.x - 0.1f, 0f, myPadHalf.y - 0.1f), myPad - new Vector3(myPadHalf.x - 0.1f, 0f, myPadHalf.y - 0.1f),
                                 myPad + new Vector3(myPadHalf.x - 0.1f, 0f, -myPadHalf.y + 0.1f), myPad + new Vector3(-myPadHalf.x + 0.1f, 0f, myPadHalf.y - 0.1f) };
            foreach (Vector3 q in probes)
                if (!g.WorldToCell(q, out int px, out int pz) || !g.IsWalkable(px, pz)) return "no room for the pad behind it";
            foreach (Bounds b in carBounds)
                if (Overlaps(myPad, myPadHalf, b.center, new Vector2(b.extents.x, b.extents.z), 0.5f)) return "pad would sit on a police car";
            return null;
        }

        static bool Overlaps(Vector3 a, Vector2 aHalf, Vector3 b, Vector2 bHalf, float gap) =>
            Mathf.Abs(a.x - b.x) < aHalf.x + bHalf.x + gap && Mathf.Abs(a.z - b.z) < aHalf.y + bHalf.y + gap;

        // The police cars and the pads standing on the road, gathered when placing starts.
        void CollectObstacles()
        {
            carBounds.Clear();
            roadPads.Clear();

            var barricade = FindAnyObjectByType<PoliceBarricade>();
            if (barricade != null)
                foreach (Transform car in barricade.transform)
                {
                    if (!car.gameObject.activeInHierarchy) continue;
                    Renderer[] rs = car.GetComponentsInChildren<Renderer>();
                    if (rs.Length == 0) { carBounds.Add(new Bounds(car.position, new Vector3(2f, 2f, 4.5f))); continue; }
                    Bounds b = rs[0].bounds;
                    for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
                    carBounds.Add(b);
                }

            foreach (WallSlot s in FindObjectsByType<WallSlot>(FindObjectsSortMode.None))
                if (s.IsGround && s.GetComponentInParent<Barrier>() == null) roadPads.Add(s);
        }

        Barrier BarrierUnderRay(Ray ray)
        {
            if (Barrier.All.Count == 0 || !GroundPoint(ray, out Vector3 p)) return null;
            foreach (Barrier b in Barrier.All) if (b.ContainsPoint(p)) return b;
            return null;
        }

        // ---------------------------------------------------------------- highlight

        void ShowPadMarker(WallSlot slot)
        {
            SetMarkerColor(selectedColor);
            Transform t = marker.transform;
            Vector3 f = slot.Forward;
            t.position = slot.MountPoint + Vector3.up * 0.06f;
            t.rotation = Quaternion.Euler(0f, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 0f) * Quaternion.Euler(90f, 0f, 0f); // flat, facing up, aligned to the pad
            t.localScale = new Vector3(slot.PlateSize + 0.5f, slot.PlateDepth + 0.5f, 1f);
            marker.gameObject.SetActive(true);
        }

        void ShowBarrierMarker(Vector3 centre, Vector2 half, Color color)
        {
            SetMarkerColor(color);
            Transform t = marker.transform;
            t.position = new Vector3(centre.x, level.transform.position.y + 0.06f, centre.z);
            t.rotation = Quaternion.Euler(90f, 0f, 0f); // axis-aligned, flat
            t.localScale = new Vector3(half.x * 2f + 0.4f, half.y * 2f + 0.4f, 1f);
            marker.gameObject.SetActive(true);
        }
    }
}
