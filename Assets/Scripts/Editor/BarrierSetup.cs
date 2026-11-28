using UnityEditor;
using UnityEngine;
using ZombieTD.Maze;
using ZombieTD.Towers;

namespace ZombieTD.EditorTools
{
    /// <summary>
    /// Builds the sandbag barrier from the Sandbags pack the first time it runs: a straight wall made of a row of
    /// sandbag line pieces (Assets/Prefabs/Barrier/SandbagWall.prefab) and its stats asset (Assets/Settings/Units/Sandbags.asset).
    /// Assets are only created when missing, so your tweaks to them are kept.
    /// </summary>
    static class BarrierSetup
    {
        const string Pack = "Assets/Sandbags";
        const string ModelPath = Pack + "/Sandbags_Line_01.FBX";
        const string PrefabDir = "Assets/Prefabs/Barrier";
        const string PrefabPath = PrefabDir + "/SandbagWall.prefab";
        const string AssetPath = SoldierSetup.UnitsDir + "/Sandbags.asset";

        const float WallLength = 10f;     // half the corridor, like the Shotgun Wall
        const float WallHeight = 1.1f;    // a soldier is 1.0 tall: the wall comes up to about his chest-to-head
        const int Cost = 80;
        const float Health = 8000f;

        [MenuItem("Tools/Units/Rebuild Sandbag Barrier")]
        static void Rebuild()
        {
            AssetDatabase.DeleteAsset(PrefabPath);
            EnsureBarrier();
        }

        public static void EnsureBarrier()
        {
            var data = AssetDatabase.LoadAssetAtPath<WeaponData>(AssetPath);
            // Version 2: the wall is exactly 10 long (so two fill the road). An older prefab is rebuilt once; your stats are kept.
            string key = "ZombieTD.SandbagWallVersion." + Application.dataPath;
            bool rebuild = EditorPrefs.GetInt(key, 0) < 2 && AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null;
            if (data != null && data.barrierPrefab != null && !rebuild) return;
            if (rebuild) AssetDatabase.DeleteAsset(PrefabPath);
            EditorPrefs.SetInt(key, 2);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (model == null) return; // Sandbags pack not imported

            Debug.Log($"[ZombieTD] Sandbag materials: {KitMaterialConverter.ConvertFolder(Pack)}"); // Standard -> URP Lit
            SoldierSetup.EnsureFolder("Assets/Prefabs", "Barrier");

            Barrier prefab = BuildPrefab(model);
            if (prefab == null) return;

            if (data == null)
            {
                data = ScriptableObject.CreateInstance<WeaponData>();
                AssetDatabase.CreateAsset(data, AssetPath);
                data.displayName = "Sandbags";
                data.cost = Cost;
                data.health = Health;
                data.slotCapacity = 1;
            }
            data.padKind = PadKind.Barrier;
            data.barrierPrefab = prefab;
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            Debug.Log("[ZombieTD] Sandbag barrier created (Assets/Settings/Units/Sandbags.asset). Click its card, then click the road.");
        }

        // A row of the sandbag line model, standing on the ground, its length along the wall's local X.
        static Barrier BuildPrefab(GameObject model)
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null) return existing.GetComponent<Barrier>();

            // Measure one piece to scale it to the wall height and find which way its length runs.
            GameObject probe = Object.Instantiate(model);
            probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            probe.transform.localScale = Vector3.one;
            Bounds raw = SoldierSetup.MeasureRenderers(probe);
            Object.DestroyImmediate(probe);

            if (raw.size.y < 0.0001f) { Debug.LogError("[ZombieTD] Couldn't measure the sandbag model."); return null; }
            float scale = WallHeight / raw.size.y;
            bool lengthAlongX = raw.size.x >= raw.size.z;
            float pieceLength = (lengthAlongX ? raw.size.x : raw.size.z) * scale;
            float pieceThick = (lengthAlongX ? raw.size.z : raw.size.x) * scale;

            // Pieces overlap a little (no gaps), and the row is exactly WallLength long, so two walls fill a 20-wide road exactly.
            int pieces = Mathf.Max(2, Mathf.CeilToInt((WallLength - pieceLength) / (pieceLength * 0.9f)) + 1);
            float step = (WallLength - pieceLength) / (pieces - 1);
            float total = WallLength;

            var root = new GameObject("SandbagWall");
            for (int i = 0; i < pieces; i++)
            {
                var piece = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
                piece.name = $"Sandbags_{i + 1}";
                piece.transform.localScale = Vector3.one * scale;
                piece.transform.localRotation = lengthAlongX ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
                piece.transform.localPosition = Vector3.zero;

                Bounds b = SoldierSetup.MeasureRenderers(piece); // world bounds (the root sits at the origin)
                float x = (i - (pieces - 1) * 0.5f) * step;
                piece.transform.localPosition = new Vector3(x - b.center.x, -b.min.y, -b.center.z);
            }

            var barrier = root.AddComponent<Barrier>();
            var so = new SerializedObject(barrier);
            so.FindProperty("length").floatValue = total;
            so.FindProperty("thickness").floatValue = Mathf.Max(0.8f, pieceThick);
            so.ApplyModifiedPropertiesWithoutUndo();

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            Debug.Log($"[ZombieTD] Sandbag wall built: {pieces} pieces, {total:0.0} long, {pieceThick:0.0} thick.");
            return saved.GetComponent<Barrier>();
        }
    }
}
