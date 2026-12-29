using System;
using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(-100)]
public class ProjectileManager : MonoBehaviour
{
    [Serializable]
    public class PoolConfig
    {
        public GameObject prefab;
        [Min(0)] public int prewarm = 32;
        [Min(0)] public int prewarmImpacts = 8;
    }

    [Header("Pools por prefab")]
    [SerializeField] private PoolConfig[] pools = new PoolConfig[0];
    [SerializeField, Min(0)] private int defaultPrewarm = 16;

    [Header("Estadisticas en Play Mode")]
    [SerializeField] private int projectilesCreated;
    [SerializeField] private int activeProjectiles;
    [SerializeField] private int impactsCreated;

    private static ProjectileManager instance;
    private static bool warnedMissingManager;
    private readonly Dictionary<GameObject, Pool> prefabPools = new Dictionary<GameObject, Pool>();
    private readonly HashSet<GameObject> invalidPrefabs = new HashSet<GameObject>();
    private readonly List<ActiveImpact> activeImpacts = new List<ActiveImpact>();
    private Transform inactiveRoot;
    private Transform activeRoot;
    private Transform effectsRoot;

    private sealed class Pool
    {
        public GameObject Prefab;
        public ParticleSystem ImpactTemplate;
        public readonly Stack<Proyectile> Free = new Stack<Proyectile>();
        public readonly HashSet<Proyectile> Active = new HashSet<Proyectile>();
        public readonly Stack<ParticleSystem> FreeImpacts = new Stack<ParticleSystem>();
    }

    private struct ActiveImpact
    {
        public Pool Owner;
        public ParticleSystem Effect;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Debug.LogError("Ya existe un ProjectileManager en la escena.", this);
            Destroy(gameObject);
            return;
        }

        instance = this;
        warnedMissingManager = false;

        inactiveRoot = CreateRoot("Inactive Pool", false);
        activeRoot = CreateRoot("Active Projectiles", true);
        effectsRoot = CreateRoot("Active Impact Effects", true);

        foreach (PoolConfig config in pools)
        {
            if (config != null && config.prefab != null)
                GetOrCreatePool(config.prefab, config.prewarm, config.prewarmImpacts);
        }
    }

    private Transform CreateRoot(string rootName, bool active)
    {
        GameObject root = new GameObject(rootName);
        root.transform.SetParent(transform, false);
        root.SetActive(active);
        return root.transform;
    }

    private Pool GetOrCreatePool(GameObject prefab, int prewarm, int prewarmImpacts)
    {
        if (prefabPools.TryGetValue(prefab, out Pool existing))
            return existing;

        if (invalidPrefabs.Contains(prefab))
            return null;

        Proyectile template = prefab.GetComponent<Proyectile>();
        if (template == null)
        {
            invalidPrefabs.Add(prefab);
            return null;
        }

        Pool pool = new Pool { Prefab = prefab, ImpactTemplate = template.ImpactEffect };
        if (pool.ImpactTemplate != null &&
            pool.ImpactTemplate.gameObject == prefab)
        {
            pool.ImpactTemplate = null;
        }

        prefabPools.Add(prefab, pool);
        for (int i = 0; i < Mathf.Max(0, prewarm); i++)
            pool.Free.Push(CreateProjectile(pool));

        if (pool.ImpactTemplate != null)
        {
            for (int i = 0; i < Mathf.Max(0, prewarmImpacts); i++)
                pool.FreeImpacts.Push(CreateImpact(pool));
        }

        return pool;
    }

    private Proyectile CreateProjectile(Pool pool)
    {
        GameObject clone = Instantiate(pool.Prefab, inactiveRoot);
        clone.SetActive(false);

        Proyectile projectile = clone.GetComponent<Proyectile>();
        projectile.SetPoolOwner(this, pool.Prefab);
        projectilesCreated++;
        return projectile;
    }

    public static GameObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        if (prefab == null)
            return null;

        if (instance == null)
        {
            if (!warnedMissingManager)
            {
                Debug.LogWarning("No hay ProjectileManager. Los proyectiles se instanciaran sin pool.");
                warnedMissingManager = true;
            }
            return Instantiate(prefab, position, rotation);
        }

        return instance.SpawnInternal(prefab, position, rotation);
    }

    private GameObject SpawnInternal(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        Pool pool = GetOrCreatePool(prefab, defaultPrewarm, 0);
        if (pool == null)
            return Instantiate(prefab, position, rotation);

        Proyectile projectile = null;
        while (pool.Free.Count > 0 && projectile == null)
            projectile = pool.Free.Pop();

        if (projectile == null)
            projectile = CreateProjectile(pool);

        Transform t = projectile.transform;
        t.SetParent(activeRoot, false);
        t.SetPositionAndRotation(position, rotation);
        t.localScale = prefab.transform.localScale;
        pool.Active.Add(projectile);
        activeProjectiles++;
        projectile.gameObject.SetActive(true);
        return projectile.gameObject;
    }

    internal void Release(Proyectile projectile, GameObject prefab)
    {
        if (projectile == null || !prefabPools.TryGetValue(prefab, out Pool pool))
            return;

        if (!pool.Active.Remove(projectile))
            return;

        activeProjectiles--;
        projectile.gameObject.SetActive(false);
        projectile.transform.SetParent(inactiveRoot, false);
        pool.Free.Push(projectile);
    }

    internal void NotifyDestroyed(Proyectile projectile, GameObject prefab)
    {
        if (prefab != null && prefabPools.TryGetValue(prefab, out Pool pool) &&
            pool.Active.Remove(projectile))
            activeProjectiles--;
    }

    private ParticleSystem CreateImpact(Pool pool)
    {
        ParticleSystem effect = Instantiate(pool.ImpactTemplate, inactiveRoot);
        effect.gameObject.SetActive(false);
        PrepareImpact(effect);
        impactsCreated++;
        return effect;
    }

    private static void PrepareImpact(ParticleSystem effect)
    {
        foreach (ParticleSystem ps in effect.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = ps.main;
            main.stopAction = ParticleSystemStopAction.None;
            main.loop = false;
        }
    }

    internal void PlayImpact(GameObject prefab, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        if (!prefabPools.TryGetValue(prefab, out Pool pool) || pool.ImpactTemplate == null)
            return;

        ParticleSystem effect = null;
        while (pool.FreeImpacts.Count > 0 && effect == null)
            effect = pool.FreeImpacts.Pop();

        if (effect == null)
            effect = CreateImpact(pool);

        ActivateImpact(effect, pool, position, rotation, scale);
    }

    internal static bool PlayStandaloneImpact(ParticleSystem effect, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        if (instance == null || effect == null)
            return false;

        PrepareImpact(effect);
        instance.ActivateImpact(effect, null, position, rotation, scale);
        return true;
    }

    private void ActivateImpact(ParticleSystem effect, Pool pool, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        effect.transform.SetParent(effectsRoot, false);
        effect.transform.SetPositionAndRotation(position, rotation);
        effect.transform.localScale = scale;
        effect.gameObject.SetActive(true);
        effect.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        effect.Play(true);
        activeImpacts.Add(new ActiveImpact { Owner = pool, Effect = effect });
    }

    private void LateUpdate()
    {
        for (int i = activeImpacts.Count - 1; i >= 0; i--)
        {
            ActiveImpact item = activeImpacts[i];
            if (item.Effect != null && item.Effect.IsAlive(true))
                continue;

            if (item.Effect != null)
            {
                if (item.Owner != null)
                {
                    item.Effect.gameObject.SetActive(false);
                    item.Effect.transform.SetParent(inactiveRoot, false);
                    item.Owner.FreeImpacts.Push(item.Effect);
                }
                else
                {
                    Destroy(item.Effect.gameObject);
                }
            }

            int last = activeImpacts.Count - 1;
            activeImpacts[i] = activeImpacts[last];
            activeImpacts.RemoveAt(last);
        }
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }
}
