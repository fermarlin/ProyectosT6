using System.Collections.Generic;
using UnityEngine;

public class KamikazeEnemy : MonoBehaviour
{
    [Header("Movimiento")]
    [SerializeField, Min(0f)] private float approachSpeed = 2.5f;
    [SerializeField, Min(0.1f)] private float detectionRange = 7f;
    [SerializeField, Min(0.1f)] private float chargeSpeed = 15f;
    [SerializeField] private bool trackDuringCharge = false;
    [SerializeField, Min(0f)] private float chargeTurnSpeed = 100f;
    [SerializeField, Min(0.1f)] private float lifeTime = 12f;

    [Header("Blindaje")]
    [SerializeField] private Transform nose;
    [SerializeField] private bool negativeZIsNose = true;
    [SerializeField, Range(0f, 90f)] private float frontHalfAngle = 55f;
    [SerializeField] private Transform armorCenter;
    [SerializeField] private AudioClip armorHitAudio;
    [SerializeField] private AudioSource armorAudioSource;
    [SerializeField, Min(0f)] private float armorSoundCooldown = 0.15f;

    [Header("Deteccion de disparos")]
    [SerializeField] private Collider projectileHitCollider;
    [SerializeField] private bool ignoreProjectileHeight = true;

    [Header("Contacto")]
    [SerializeField, Min(1)] private int collisionDamage = 2;
    [SerializeField] private AudioClip chargeAudio;
    [SerializeField] private AudioClip explosionAudio;
    [SerializeField] private Transform explosionPoint;

    [Header("Estado (Play Mode)")]
    [SerializeField] private bool charging;

    public bool IsCharging => charging;
    public bool HasArmorHitAudio => armorHitAudio != null;
    internal bool CanReceiveProjectile => isActiveAndEnabled && !exploded && life != null && !life.IsDead;
    internal static readonly List<KamikazeEnemy> ActiveTargets = new List<KamikazeEnemy>();

    private Rigidbody body;
    private Collider bodyCollider;
    private LifeSystem life;
    private Transform player;
    private Vector3 localNoseDirection;
    private Vector3 chargeDirection;
    private float elapsedLife;
    private float nextArmorSoundTime;
    private bool exploded;

    private Vector3 BodyCenter => bodyCollider != null
        ? bodyCollider.bounds.center : transform.position;
    private Vector3 ArmorCenter => armorCenter != null ? armorCenter.position : BodyCenter;
    public Vector3 ExplosionPosition => explosionPoint != null ? explosionPoint.position : BodyCenter;
    private bool Paused => GameOrchestrator.instance != null && GameOrchestrator.instance.gamePaused;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        life = GetComponent<LifeSystem>();
        bodyCollider = GetComponent<Collider>();
        if (bodyCollider == null)
            bodyCollider = GetComponentInChildren<Collider>();
        if (projectileHitCollider == null)
            projectileHitCollider = bodyCollider;

        if (armorHitAudio != null && armorAudioSource == null)
        {
            armorAudioSource = gameObject.AddComponent<AudioSource>();
            armorAudioSource.playOnAwake = false;
            armorAudioSource.spatialBlend = 0f;
        }



        body.useGravity = false;
        body.isKinematic = true;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        localNoseDirection = nose != null
            ? transform.InverseTransformDirection(nose.forward)
            : (negativeZIsNose ? Vector3.back : Vector3.forward);

        localNoseDirection.y = 0f;
        if (localNoseDirection.sqrMagnitude < 0.0001f)
            localNoseDirection = negativeZIsNose ? Vector3.back : Vector3.forward;
        localNoseDirection.Normalize();


        float initialYaw = Vector3.SignedAngle(CurrentNoseDirection(),
            Vector3.back, Vector3.up);
        body.rotation = Quaternion.AngleAxis(initialYaw, Vector3.up) * body.rotation;
    }

    private void OnEnable()
    {
        if (!ActiveTargets.Contains(this))
            ActiveTargets.Add(this);
    }

    private void OnDisable()
    {
        ActiveTargets.Remove(this);
    }


    internal bool TrySweptProjectileHit(Vector3 start, Vector3 end,
        out Vector3 impactPoint, out float distance)
    {
        impactPoint = default;
        distance = 0f;

        if (!CanReceiveProjectile || projectileHitCollider == null ||
            !projectileHitCollider.enabled || !projectileHitCollider.gameObject.activeInHierarchy)
            return false;

        Bounds bounds = projectileHitCollider.bounds;

        if (ignoreProjectileHeight)
        {
            start.y = bounds.center.y;
            end.y = bounds.center.y;
        }

        Vector3 segment = end - start;
        float length = segment.magnitude;


        bool canCheckInside = !(projectileHitCollider is MeshCollider mesh) || mesh.convex;
        if (canCheckInside && bounds.Contains(start))
        {
            if ((projectileHitCollider.ClosestPoint(start) - start).sqrMagnitude <= 0.000001f)
            {
                impactPoint = start;
                return true;
            }
        }

        if (length <= 0.00001f)
            return false;

        Ray ray = new Ray(start, segment / length);

        if (!bounds.IntersectRay(ray, out float boundsDistance) || boundsDistance > length)
            return false;

        if (projectileHitCollider.Raycast(ray, out RaycastHit hit, length))
        {
            impactPoint = hit.point;
            distance = hit.distance;
            return true;
        }

        return false;
    }

    internal Vector3 GetProjectileImpactPoint(Vector3 projectilePosition)
    {
        if (projectileHitCollider == null || !projectileHitCollider.enabled)
            return projectilePosition;

        if (ignoreProjectileHeight)
            projectilePosition.y = projectileHitCollider.bounds.center.y;

        if (projectileHitCollider is MeshCollider mesh && !mesh.convex)
            return projectilePosition;

        return projectileHitCollider.ClosestPoint(projectilePosition);
    }

    private void Start()
    {
        GameObject target = GameObject.FindGameObjectWithTag("Player");
        if (target != null)
            player = target.transform;
    }

    private void FixedUpdate()
    {
        if (exploded || life.IsDead || Paused)
            return;

        elapsedLife += Time.fixedDeltaTime;
        if (elapsedLife >= lifeTime)
        {
            Destroy(gameObject);
            return;
        }

        Vector3 position = body.position;
        Vector3 forward = CurrentNoseDirection();
        Vector3 movement = Vector3.back;
        float speed = approachSpeed;

        if (!charging && player != null)
        {
            Vector3 toPlayer = Flatten(player.position - position);
            if (toPlayer.sqrMagnitude <= detectionRange * detectionRange)
            {
                charging = true;
                chargeDirection = toPlayer.sqrMagnitude > 0.0001f
                    ? toPlayer.normalized : forward;
                PlaySound(chargeAudio);
            }
        }

        if (charging)
        {
            if (trackDuringCharge && player != null)
            {
                Vector3 toPlayer = Flatten(player.position - position);
                if (toPlayer.sqrMagnitude > 0.0001f)
                {
                    chargeDirection = Vector3.RotateTowards(
                        chargeDirection, toPlayer.normalized,
                        chargeTurnSpeed * Mathf.Deg2Rad * Time.fixedDeltaTime, 0f).normalized;
                }
            }

            movement = chargeDirection;
            speed = chargeSpeed;

        }

        float yaw = Vector3.SignedAngle(forward, movement, Vector3.up);
        body.MoveRotation(Quaternion.AngleAxis(yaw, Vector3.up) * body.rotation);

        Vector3 nextPosition = position + movement * speed * Time.fixedDeltaTime;
        nextPosition.y = position.y;
        body.MovePosition(nextPosition);
    }


    public bool ReceiveDirectionalHit(Vector3 impactPosition, Vector3 fallbackSourceDirection)
    {
        if (exploded || life.IsDead || Paused) return false;

        Vector3 fromCenter = Flatten(impactPosition - ArmorCenter);
        if (fromCenter.sqrMagnitude < 0.0001f)
            fromCenter = Flatten(fallbackSourceDirection);

        if (fromCenter.sqrMagnitude < 0.0001f)
            fromCenter = -CurrentNoseDirection();

        float dot = Vector3.Dot(CurrentNoseDirection(), fromCenter.normalized);
        float threshold = Mathf.Cos(frontHalfAngle * Mathf.Deg2Rad);

        bool frontal = dot >= threshold;


        if (frontal)
        {
            if (Time.time >= nextArmorSoundTime)
            {
                nextArmorSoundTime = Time.time + armorSoundCooldown;
                if (armorHitAudio != null)
                {
                    if (armorAudioSource != null)
                        armorAudioSource.PlayOneShot(armorHitAudio);
                    else
                        PlaySound(armorHitAudio);
                }
            }
            return false;
        }

        Explode(null);
        return true;
    }

    private void OnTriggerEnter(Collider other)
    {

        Proyectile projectile = other.GetComponentInParent<Proyectile>();
        if (projectile != null && projectile.TryHitKamikaze(this,
            GetProjectileImpactPoint(projectile.transform.position)))
            return;

        TryContact(other);
    }

    private void OnTriggerStay(Collider other)
    {
        TryContact(other);
    }

    private void TryContact(Collider other)
    {
        if (exploded || life.IsDead || Paused) return;


        if (!other.CompareTag("Player")) return;

        LifeSystem target = other.GetComponentInParent<LifeSystem>();
        if (target == null || target == life || target.IsDead)
            return;

        if (!target.IsPlayer && !target.CompareTag("Player"))
            return;

        Explode(target);
    }

    private void Explode(LifeSystem contactTarget)
    {
        if (exploded || life.IsDead) return;
        exploded = true;

        if (contactTarget != null)
            contactTarget.ChangeHealth(-Mathf.Max(1, collisionDamage));

        PlaySound(explosionAudio);

        life.ForceDeath();
    }

    private Vector3 CurrentNoseDirection()
    {
        Vector3 direction = Flatten(body.rotation * localNoseDirection);
        return direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.back;
    }

    private static Vector3 Flatten(Vector3 value)
    {
        value.y = 0f;
        return value;
    }

    private void PlaySound(AudioClip clip)
    {
        if (clip == null) return;
        if (SoundManager.instance != null)
            SoundManager.instance.PlayAudioClip(clip);
        else
            AudioSource.PlayClipAtPoint(clip, transform.position);
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 center = armorCenter != null ? armorCenter.position : transform.position;
        Vector3 direction = nose != null ? nose.forward
            : (negativeZIsNose ? -transform.forward : transform.forward);
        direction = Flatten(direction).normalized;
        if (direction.sqrMagnitude < 0.0001f) direction = Vector3.back;

        Gizmos.color = Color.yellow;
        const int steps = 32;
        Vector3 last = transform.position + Vector3.right * detectionRange;
        for (int i = 1; i <= steps; i++)
        {
            float angle = 2f * Mathf.PI * i / steps;
            Vector3 point = transform.position + new Vector3(Mathf.Cos(angle), 0f,
                Mathf.Sin(angle)) * detectionRange;
            Gizmos.DrawLine(last, point);
            last = point;
        }

        Gizmos.color = Color.cyan;
        Gizmos.DrawRay(center, direction * 2f);
        Gizmos.DrawRay(center, Quaternion.Euler(0f, -frontHalfAngle, 0f) * direction * 2f);
        Gizmos.DrawRay(center, Quaternion.Euler(0f, frontHalfAngle, 0f) * direction * 2f);
    }
}
