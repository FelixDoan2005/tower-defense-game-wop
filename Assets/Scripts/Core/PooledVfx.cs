using UnityEngine;

namespace ZombieTD.Core
{
    /// <summary>Plays all child particle systems on enable and returns itself to the pool after a lifetime.</summary>
    public class PooledVfx : MonoBehaviour
    {
        [SerializeField] float lifetime = 1f;
        [SerializeField, Range(0.05f, 1f), Tooltip("Dims the effect once, when it is first created: scales its particle colours and lights. Muzzle flashes use less than 1 so a crowd of shooters doesn't blind the screen.")]
        float brightness = 1f;

        /// <summary>
        /// Most effect lights (muzzle flashes, hits) allowed on at once. URP can only handle 256 visible lights; the
        /// level already uses ~130, and hundreds of guns each lighting a flash pushed it over the limit, which
        /// glitches the screen black and white. Effects beyond the budget still play, just without their light.
        /// </summary>
        public const int MaxEffectLights = 40;
        static int activeEffectLights;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => activeEffectLights = 0;

        ParticleSystem[] systems;
        Light[] lights;
        bool holdsLight;
        PooledObject pooled;
        float timer;

        void Awake()
        {
            systems = GetComponentsInChildren<ParticleSystem>(true);
            lights = GetComponentsInChildren<Light>(true);
            pooled = GetComponent<PooledObject>();
            if (brightness < 0.999f) Dim(brightness);
        }

        void Dim(float k)
        {
            foreach (Light l in GetComponentsInChildren<Light>(true)) l.intensity *= k;
            for (int i = 0; i < systems.Length; i++)
            {
                ParticleSystem.MainModule m = systems[i].main;
                m.startColor = Scale(m.startColor, k);
                ParticleSystem.ColorOverLifetimeModule col = systems[i].colorOverLifetime;
                if (col.enabled) col.color = Scale(col.color, k);
            }
        }

        // Multiplies the alpha (and colour, for plain colours) of a particle colour setting, whatever shape it takes.
        static ParticleSystem.MinMaxGradient Scale(ParticleSystem.MinMaxGradient g, float k)
        {
            switch (g.mode)
            {
                case ParticleSystemGradientMode.Color:
                    g.color = Mul(g.color, k);
                    break;
                case ParticleSystemGradientMode.TwoColors:
                    g.colorMin = Mul(g.colorMin, k);
                    g.colorMax = Mul(g.colorMax, k);
                    break;
                case ParticleSystemGradientMode.Gradient:
                    g.gradient = ScaleGradient(g.gradient, k);
                    break;
                case ParticleSystemGradientMode.TwoGradients:
                    g.gradientMin = ScaleGradient(g.gradientMin, k);
                    g.gradientMax = ScaleGradient(g.gradientMax, k);
                    break;
            }
            return g;
        }

        static Color Mul(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a * k);

        static Gradient ScaleGradient(Gradient src, float k)
        {
            var g = new Gradient();
            GradientColorKey[] colors = src.colorKeys;
            for (int i = 0; i < colors.Length; i++) colors[i].color *= k;
            GradientAlphaKey[] alphas = src.alphaKeys;
            for (int i = 0; i < alphas.Length; i++) alphas[i].alpha *= k;
            g.SetKeys(colors, alphas);
            g.mode = src.mode;
            return g;
        }

        void OnEnable()
        {
            timer = lifetime;
            if (lights != null && lights.Length > 0)
            {
                holdsLight = activeEffectLights < MaxEffectLights;
                if (holdsLight) activeEffectLights++;
                for (int i = 0; i < lights.Length; i++) lights[i].enabled = holdsLight;
            }
            for (int i = 0; i < systems.Length; i++)
            {
                systems[i].Clear(false);
                systems[i].Play(false);
            }
        }

        void OnDisable()
        {
            if (!holdsLight) return;
            holdsLight = false;
            activeEffectLights = Mathf.Max(0, activeEffectLights - 1);
        }

        void Update()
        {
            timer -= Time.deltaTime;
            if (timer > 0f) return;
            if (pooled != null) pooled.Release();
            else gameObject.SetActive(false);
        }

        /// <summary>Null-safe helper: spawns a pooled effect if a prefab is assigned.</summary>
        public static void Spawn(GameObject prefab, Vector3 position, Quaternion rotation)
        {
            if (prefab == null) return;
            PoolManager pm = PoolManager.Instance;
            if (pm != null) pm.Spawn(prefab, position, rotation);
        }
    }
}
