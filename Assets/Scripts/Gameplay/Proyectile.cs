using UnityEngine;

public class Proyectile : MonoBehaviour
{
    [SerializeField] private float speed = 5;
    [SerializeField] private float lifeTime = 2;
    [SerializeField] private int healthMod = 0;
    [SerializeField] private string objetiveTag = null;
    [SerializeField] private AudioClip collisionAudio;
    [SerializeField] private ParticleSystem deathParticle;

    private ProjectileManager poolOwner;
    private GameObject poolPrefab;
    private float remainingLife;
    private bool despawning;
    private Rigidbody cachedBody;
    private TrailRenderer[] trails;
    private Collider pausedImpact;

    internal ParticleSystem ImpactEffect => deathParticle;

    protected bool IsDespawning => despawning;
    protected float ProjectileSpeed => speed;

    protected void SetProjectileDefaults(float moveSpeed, int damage)
    {
        speed = moveSpeed;
        healthMod = -Mathf.Max(1, damage);
        objetiveTag = null;
    }

    protected void ResolveSweptImpact(Collider other, Vector3 position, bool applyDamage)
    {
        if (despawning || other == null) return;

        transform.position = position;
        if (applyDamage)
        {
            ProcessImpact(other);
            return;
        }

        despawning = true;
        if (collisionAudio != null && SoundManager.instance != null)
            SoundManager.instance.PlayAudioClip(collisionAudio);
        PlayImpact();
        ReturnOrDestroy();
    }

    protected virtual void Awake()
    {
        cachedBody = GetComponent<Rigidbody>();
        trails = GetComponentsInChildren<TrailRenderer>(true);

        if (deathParticle != null && deathParticle.transform != transform &&
            deathParticle.transform.IsChildOf(transform))
        {
            foreach (ParticleSystem ps in deathParticle.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = ps.main;
                main.stopAction = ParticleSystemStopAction.None;
                main.playOnAwake = false;
            }
        }
    }

    internal void SetPoolOwner(ProjectileManager owner, GameObject prefab)
    {
        poolOwner = owner;
        poolPrefab = prefab;
    }

    protected virtual void OnEnable()
    {
        remainingLife = Mathf.Max(0f, lifeTime);
        despawning = false;
        pausedImpact = null;

        if (cachedBody != null && !cachedBody.isKinematic)
        {
            cachedBody.linearVelocity = Vector3.zero;

        }

        if (trails != null)
        {
            foreach (TrailRenderer trail in trails)
                if (trail != null) trail.Clear();
        }

        if (deathParticle != null && deathParticle.transform != transform &&
            deathParticle.transform.IsChildOf(transform))
        {
            deathParticle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }

    protected virtual void Update()
    {
        if (despawning || (GameOrchestrator.instance != null && GameOrchestrator.instance.gamePaused))
            return;


        if (pausedImpact != null)
        {
            Collider contact = pausedImpact;
            pausedImpact = null;
            if (contact.enabled && contact.gameObject.activeInHierarchy)
            {
                ProcessImpact(contact);
                return;
            }
        }

        float dt = Time.deltaTime;
        remainingLife -= dt;

        if (remainingLife <= 0f)
        {
            Despawn();
            return;
        }

        Vector3 start = transform.position;
        Vector3 end = start + transform.forward * speed * dt;


        if (TrySweepKamikazes(start, end))
            return;

        transform.position = end;
    }

    private bool CanHitKamikaze(KamikazeEnemy target)
    {
        if (despawning || !gameObject.activeInHierarchy || healthMod >= 0 ||
            target == null || !target.CanReceiveProjectile)
            return false;

        if (objetiveTag == "Player") return false;

        return string.IsNullOrEmpty(objetiveTag) || objetiveTag == "Enemy" ||
            target.CompareTag(objetiveTag);
    }

    private bool TrySweepKamikazes(Vector3 start, Vector3 end)
    {
        if (KamikazeEnemy.ActiveTargets.Count == 0 || healthMod >= 0 || objetiveTag == "Player")
            return false;

        KamikazeEnemy nearest = null;
        Vector3 nearestPoint = default;
        float nearestDistance = float.PositiveInfinity;

        for (int i = 0; i < KamikazeEnemy.ActiveTargets.Count; i++)
        {
            KamikazeEnemy enemy = KamikazeEnemy.ActiveTargets[i];
            if (!CanHitKamikaze(enemy)) continue;

            if (enemy.TrySweptProjectileHit(start, end, out Vector3 point, out float distance) &&
                distance < nearestDistance)
            {
                nearest = enemy;
                nearestPoint = point;
                nearestDistance = distance;
            }
        }

        if (nearest == null) return false;

        return TryHitKamikaze(nearest, nearestPoint);
    }

    internal bool TryHitKamikaze(KamikazeEnemy enemy, Vector3 impactPosition)
    {
        if (!CanHitKamikaze(enemy) ||
            (GameOrchestrator.instance != null && GameOrchestrator.instance.gamePaused))
            return false;

        despawning = true;

        Vector3 sourceDirection = -transform.forward * Mathf.Sign(speed);
        transform.position = impactPosition;
        bool accepted = enemy.ReceiveDirectionalHit(impactPosition, sourceDirection);

        if ((accepted || !enemy.HasArmorHitAudio) && collisionAudio != null &&
            SoundManager.instance != null)
            SoundManager.instance.PlayAudioClip(collisionAudio);

        PlayImpact();
        ReturnOrDestroy();
        return true;
    }

    protected virtual void OnTriggerEnter(Collider other)
    {
        if (despawning || !gameObject.activeInHierarchy)
            return;

        KamikazeEnemy kamikaze = other.GetComponentInParent<KamikazeEnemy>();
        if (kamikaze != null && CanHitKamikaze(kamikaze))
        {
            if (GameOrchestrator.instance != null && GameOrchestrator.instance.gamePaused)
            {
                pausedImpact = other;
                return;
            }

            TryHitKamikaze(kamikaze, kamikaze.GetProjectileImpactPoint(transform.position));
            return;
        }

        if (!MatchesTarget(other))
            return;

        if (GameOrchestrator.instance != null && GameOrchestrator.instance.gamePaused)
        {
            pausedImpact = other;
            return;
        }

        ProcessImpact(other);
    }

    private bool MatchesTarget(Collider other)
    {
        if (string.IsNullOrEmpty(objetiveTag) || other.CompareTag(objetiveTag))
            return true;

        if (objetiveTag == "Player") return false;

        LifeSystem target = other.GetComponentInParent<LifeSystem>();
        return target != null && !target.IsPlayer && !target.CompareTag("Player")
            && target.CompareTag(objetiveTag);
    }

    private void ProcessImpact(Collider other)
    {
        if (despawning)
            return;

        KamikazeEnemy kamikaze = other.GetComponentInParent<KamikazeEnemy>();
        if (kamikaze != null && TryHitKamikaze(kamikaze,
            kamikaze.GetProjectileImpactPoint(transform.position)))
            return;

        despawning = true;

        LifeSystem lifeObjective = other.GetComponent<LifeSystem>();
        if (lifeObjective == null)
            lifeObjective = other.GetComponentInParent<LifeSystem>();

        bool accepted = true;

        if (lifeObjective != null)
        {

            Vector3 impactPosition = lifeObjective.UsesDirectionalArmor
                ? other.ClosestPoint(transform.position) : transform.position;
            Vector3 sourceDirection = -transform.forward * Mathf.Sign(speed);
            accepted = lifeObjective.ReceiveAttack(healthMod, impactPosition, sourceDirection);
        }

        if (accepted && collisionAudio != null && SoundManager.instance != null)
            SoundManager.instance.PlayAudioClip(collisionAudio);

        PlayImpact();
        ReturnOrDestroy();
    }

    protected virtual void OnTriggerExit(Collider other)
    {
        if (pausedImpact == other)
            pausedImpact = null;
    }

    private void PlayImpact()
    {
        if (deathParticle == null || deathParticle.transform == transform)
            return;

        bool attached = deathParticle.transform.IsChildOf(transform);
        Vector3 position = attached ? deathParticle.transform.position : transform.position;
        Quaternion rotation = attached ? deathParticle.transform.rotation : transform.rotation;
        Vector3 scale = deathParticle.transform.lossyScale;

        if (poolOwner != null)
        {
            poolOwner.PlayImpact(poolPrefab, position, rotation, scale);
            return;
        }

        ParticleSystem effect = attached
            ? deathParticle
            : Instantiate(deathParticle, position, rotation);

        effect.transform.SetParent(null, true);
        if (!ProjectileManager.PlayStandaloneImpact(effect, position, rotation, scale))
        {
            ParticleSystem.MainModule main = effect.main;
            main.loop = false;
            main.stopAction = ParticleSystemStopAction.Destroy;
            effect.gameObject.SetActive(true);
            effect.Play(true);
        }
    }

    public void Despawn()
    {
        if (despawning)
            return;

        despawning = true;
        ReturnOrDestroy();
    }

    private void ReturnOrDestroy()
    {
        if (poolOwner != null)
            poolOwner.Release(this, poolPrefab);
        else
            Destroy(gameObject);
    }

    protected virtual void OnDisable()
    {
        despawning = true;
    }

    protected virtual void OnDestroy()
    {
        if (poolOwner != null)
            poolOwner.NotifyDestroyed(this, poolPrefab);
    }
}
