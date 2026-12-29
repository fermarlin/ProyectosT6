using System;
using UnityEngine;


[AddComponentMenu("Enemies/Lazy Bomb Projectile")]
public class LazyBombProjectile : Proyectile
{
    [Header("Impacto y salida de pantalla")]
    [SerializeField] private LayerMask damageableLayers = ~0;
    [SerializeField] private LayerMask coverLayers;
    [SerializeField, Min(0.01f)] private float hitRadius = 0.12f;
    [SerializeField, Range(0f, 0.25f)] private float despawnMargin = 0.07f;

    private Transform source;
    private Camera gameplayCamera;
    private float missingCameraTime;
    private float cameraSearchCooldown;

    private RaycastHit[] sweepHits = new RaycastHit[16];
    private Collider[] overlapHits = new Collider[16];

    public Quaternion DropRotation => Quaternion.LookRotation(
        ProjectileSpeed < 0f ? Vector3.forward : Vector3.back, Vector3.up);

    private void Reset()
    {
        SetProjectileDefaults(7f, 1);
    }

    protected override void Awake()
    {
        base.Awake();

        foreach (Collider own in GetComponentsInChildren<Collider>(true))
            own.enabled = false;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        source = null;
        gameplayCamera = Camera.main;
        missingCameraTime = 0f;
        cameraSearchCooldown = 0.5f;
    }

    public void SetSource(Transform shooter)
    {
        source = shooter;
    }

    protected override void Update()
    {
        if (IsDespawning ||
            (GameOrchestrator.instance != null && GameOrchestrator.instance.gamePaused))
            return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        if (gameplayCamera == null || !gameplayCamera.isActiveAndEnabled)
        {
            missingCameraTime += dt;
            cameraSearchCooldown -= dt;
            if (cameraSearchCooldown <= 0f)
            {
                gameplayCamera = Camera.main;
                cameraSearchCooldown = 0.5f;
            }

            if (missingCameraTime >= 15f && gameplayCamera == null)
            {
                Despawn();
                return;
            }
        }
        else
        {
            missingCameraTime = 0f;
            Vector3 viewport = gameplayCamera.WorldToViewportPoint(transform.position);
            if (viewport.y < -despawnMargin || viewport.z < 0f ||
                viewport.x < -despawnMargin || viewport.x > 1f + despawnMargin)
            {
                Despawn();
                return;
            }
        }

        float distance = Mathf.Max(0.1f, Mathf.Abs(ProjectileSpeed)) * dt;
        Vector3 start = transform.position;
        Vector3 direction = Vector3.back;


        if (TryOverlap(start) || TrySweep(start, direction, distance))
            return;

        transform.position = start + direction * distance;
    }

    protected override void OnTriggerEnter(Collider other) { }
    protected override void OnTriggerExit(Collider other) { }

    private bool IsValidImpact(Collider other, out bool applyDamage)
    {
        applyDamage = false;
        if (other == null || !other.enabled || !other.gameObject.activeInHierarchy)
            return false;

        Transform target = other.transform;
        if (target == transform || target.IsChildOf(transform))
            return false;
        if (source != null && (target == source || target.IsChildOf(source)))
            return false;

        if (other.GetComponentInParent<Proyectile>() != null)
            return false;

        int layerBit = 1 << other.gameObject.layer;
        LifeSystem targetLife = other.GetComponentInParent<LifeSystem>();

        if (targetLife != null && targetLife.IsDead) return false;

        if (targetLife != null && (damageableLayers.value & layerBit) != 0)
        {
            applyDamage = true;
            return true;
        }

        return (coverLayers.value & layerBit) != 0;
    }

    private bool TryOverlap(Vector3 start)
    {
        int mask = damageableLayers.value | coverLayers.value;
        int count;
        do
        {
            count = Physics.OverlapSphereNonAlloc(start, hitRadius, overlapHits,
                mask, QueryTriggerInteraction.Collide);
            if (count < overlapHits.Length) break;
            Array.Resize(ref overlapHits, overlapHits.Length * 2);
        } while (true);

        Collider closest = null;
        Vector3 closestPoint = start;
        float bestDistance = float.PositiveInfinity;
        bool bestDamage = false;

        for (int i = 0; i < count; i++)
        {
            Collider other = overlapHits[i];
            if (!IsValidImpact(other, out bool damage)) continue;

            Vector3 point = other.ClosestPoint(start);
            float distance = (point - start).sqrMagnitude;
            if (distance > bestDistance ||
                (Mathf.Approximately(distance, bestDistance) && (damage || !bestDamage)))
                continue;

            closest = other;
            closestPoint = point;
            bestDistance = distance;
            bestDamage = damage;
        }

        if (closest == null) return false;

        ResolveSweptImpact(closest, closestPoint, bestDamage);
        return true;
    }

    private bool TrySweep(Vector3 start, Vector3 direction, float distance)
    {
        int mask = damageableLayers.value | coverLayers.value;
        int count;
        do
        {
            count = Physics.SphereCastNonAlloc(start, hitRadius, direction, sweepHits,
                distance, mask, QueryTriggerInteraction.Collide);
            if (count < sweepHits.Length) break;

            Array.Resize(ref sweepHits, sweepHits.Length * 2);
        } while (true);

        Collider closest = null;
        Vector3 closestPoint = start;
        float bestDistance = float.PositiveInfinity;
        bool bestDamage = false;

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = sweepHits[i];
            if (!IsValidImpact(hit.collider, out bool damage)) continue;
            if (hit.distance > bestDistance ||
                (Mathf.Approximately(hit.distance, bestDistance) && (damage || !bestDamage)))
                continue;

            closest = hit.collider;
            closestPoint = hit.point;
            bestDistance = hit.distance;
            bestDamage = damage;
        }

        if (closest == null) return false;

        ResolveSweptImpact(closest, closestPoint, bestDamage);
        return true;
    }
}
