using UnityEngine;

namespace ZombieTD.Towers
{
    /// <summary>
    /// A small health bar floating over a unit on the road. Hidden until the unit is hurt; always faces the camera.
    /// Created on demand by Tower the first time the unit takes damage.
    /// </summary>
    public class UnitHealthBar : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static Material material;

        Transform fill;
        Renderer fillRenderer, backRenderer;
        MaterialPropertyBlock block;
        float width;
        Camera cam;

        public static UnitHealthBar Create(Transform owner, float barWidth, float height)
        {
            var go = new GameObject("HealthBar");
            go.transform.SetParent(owner, false);
            go.transform.localPosition = new Vector3(0f, height, 0f);
            var bar = go.AddComponent<UnitHealthBar>();
            bar.Build(barWidth);
            bar.Hide();
            return bar;
        }

        void Build(float barWidth)
        {
            width = barWidth;
            block = new MaterialPropertyBlock();
            if (material == null) material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));

            Renderer back = Quad("Back", new Vector3(width + 0.1f, 0.2f, 1f), 0f);
            back.SetPropertyBlock(Colored(new Color(0.05f, 0.05f, 0.05f)));
            backRenderer = back;

            Renderer front = Quad("Fill", new Vector3(width, 0.12f, 1f), -0.01f); // a hair closer to the camera
            fill = front.transform;
            fillRenderer = front;
        }

        Renderer Quad(string name, Vector3 scale, float z)
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = name;
            Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(transform, false);
            q.transform.localPosition = new Vector3(0f, 0f, z);
            q.transform.localScale = scale;
            Renderer r = q.GetComponent<Renderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        MaterialPropertyBlock Colored(Color c)
        {
            block.SetColor(BaseColorId, c);
            return block;
        }

        /// <summary>Shows the bar at the given fraction (1 = full).</summary>
        public void Show(float fraction)
        {
            fraction = Mathf.Clamp01(fraction);
            gameObject.SetActive(true);
            fill.localScale = new Vector3(Mathf.Max(0.001f, width * fraction), fill.localScale.y, 1f);
            fill.localPosition = new Vector3(-width * (1f - fraction) * 0.5f, 0f, fill.localPosition.z);
            fillRenderer.SetPropertyBlock(Colored(Color.Lerp(new Color(0.95f, 0.15f, 0.1f), new Color(0.3f, 1f, 0.35f), fraction)));
        }

        public void Hide() => gameObject.SetActive(false);

        void LateUpdate()
        {
            if (cam == null) cam = Camera.main;
            if (cam != null) transform.rotation = cam.transform.rotation; // billboard
        }
    }
}
