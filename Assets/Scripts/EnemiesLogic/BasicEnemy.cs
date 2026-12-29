using System.Collections.Generic;
using UnityEngine;


public class BasicEnemy : MonoBehaviour
{
    [Header("Movimiento")]
    [SerializeField, Min(0f)] private float approachSpeed = 8f;
    [SerializeField, Min(0f)] private float strafeSpeed = 4f;
    [SerializeField, Min(0f)] private float strafeWidth = 1.5f;
    [SerializeField, Min(0.1f)] private float preferredDistance = 3.5f;
    [SerializeField, Min(0f)] private float lifeTime = 20f;

    [Header("Retirada")]
    [SerializeField, Min(0.1f)] private float retreatSpeed = 8f;
    [SerializeField, Range(0f, 0.25f)] private float despawnMargin = 0.05f;

    [Header("Separacion entre enemigos basicos")]
    [SerializeField] private bool avoidOtherEnemies = true;
    [SerializeField, Min(0.1f)] private float separationDistance = 2.5f;
    [SerializeField, Min(0f)] private float separationStrength = 6f;
    [SerializeField] private bool useFormationSlots = true;
    [SerializeField, Min(1)] private int formationColumns = 3;

    [Header("Formacion de despliegue")]
    [SerializeField] private bool keepDeploymentFormation = true;

    public bool KeepDeploymentFormation => keepDeploymentFormation;
    public float MinimumFormationGap => avoidOtherEnemies ? separationDistance : 0f;

    [Header("Orientacion del modelo")]
    [SerializeField] private Transform nose;
    [SerializeField] private bool negativeZIsNose = true;
    [SerializeField] private bool aimAtPlayer = false;
    [SerializeField] private bool projectileUsesNegativeZ = false;

    [Header("Inclinacion lateral (Banking)")]
    [SerializeField] private bool enableBanking = true;
    [SerializeField, Range(0f, 60f)] private float bankAngle = 25f;
    [SerializeField, Min(0.1f)] private float bankResponse = 5f;
    [SerializeField] private bool invertBank = false;
    [SerializeField] private Transform bankVisualRoot;

    [Header("Armamento")]
    [SerializeField] private GameObject bulletPrefab;
    [SerializeField] private Transform leftMuzzle;
    [SerializeField] private Transform rightMuzzle;

    [SerializeField, Min(0.1f)] private float attackRange = 5.5f;
    [SerializeField, Min(0.05f)] private float fireInterval = 0.4f;
    [SerializeField, Min(1)] private int volleysBeforeReload = 5;
    [SerializeField, Min(0.05f)] private float reloadTime = 2.5f;
    [SerializeField] private AudioClip shootAudio;
    [SerializeField] private AudioClip reloadAudio;

    [Header("Estado (Play Mode)")]
    [SerializeField] private bool retreating;
    [SerializeField] private bool playerInRange;
    [SerializeField] private bool reloading;
    [SerializeField] private int volleysFired;
    [SerializeField] private float reloadRemaining;
    [SerializeField] private float cooldownRemaining;

    public bool IsRetreating => retreating;
    public bool PlayerInRange => playerInRange;
    public bool IsReloading => reloading;
    public int VolleysFired => volleysFired;

    private Rigidbody body;
    private LifeSystem life;
    private Transform player;
    private Vector3 localNoseDirection;
    private Quaternion facingRotation;
    private Quaternion bankVisualRestRotation;
    private float currentBank;
    private float elapsedLife;
    private float retreatElapsed;
    private float nextCameraSearch;
    private Camera gameplayCamera;
    private Renderer[] shipRenderers;
    private float strafePhase;
    private float nextPlayerSearch;

    private static readonly List<BasicEnemy> activeEnemies = new List<BasicEnemy>();
    private static float formationTime;
    private static float lastFormationTick = float.NegativeInfinity;

    private int formationSlot = -1;
    private Vector3 plannedPosition;
    private float plannedTick = float.NegativeInfinity;
    private bool engaged;
    private bool weaponsReady;

    private DeploymentFormation deploymentFormation;
    private Vector3 deploymentOffset;

    public sealed class DeploymentFormation
    {
        internal Vector3 Anchor;
        internal float LastTick = float.NegativeInfinity;
        internal float StrafePhase;
        internal float LateralSpeed;
        internal bool Engaged;
        internal bool Retreating;
        internal readonly List<BasicEnemy> Members = new List<BasicEnemy>();

        public DeploymentFormation(Vector3 anchor)
        {
            Anchor = anchor;
        }
    }

    public void AssignDeploymentFormation(DeploymentFormation formation, Vector3 offset)
    {
        LeaveDeploymentFormation();
        if (!keepDeploymentFormation || formation == null) return;

        deploymentFormation = formation;
        deploymentOffset = offset;
        formation.Members.Add(this);
        formationSlot = -1;
    }

    private void LeaveDeploymentFormation()
    {
        if (deploymentFormation != null)
            deploymentFormation.Members.Remove(this);

        deploymentFormation = null;
        deploymentOffset = Vector3.zero;
    }

    private bool Paused => GameOrchestrator.instance != null &&
        GameOrchestrator.instance.gamePaused;

    protected bool WeaponsReady => weaponsReady;
    protected bool CanFire => weaponsReady && playerInRange && player != null;
    protected float WeaponCooldown
    {
        get => cooldownRemaining;
        set => cooldownRemaining = Mathf.Max(0f, value);
    }

    protected void SetFlightDefaults(float approach, float strafe, float width,
        float distance, float range, float lifetime, float exitSpeed)
    {
        approachSpeed = approach;
        strafeSpeed = strafe;
        strafeWidth = width;
        preferredDistance = distance;
        attackRange = range;
        lifeTime = lifetime;
        retreatSpeed = exitSpeed;
        avoidOtherEnemies = true;
        keepDeploymentFormation = true;
        enableBanking = true;
    }

    protected virtual void Awake()
    {
        body = GetComponent<Rigidbody>();
        life = GetComponent<LifeSystem>();

        shipRenderers = GetComponentsInChildren<Renderer>(true);

        body.useGravity = false;
        body.isKinematic = true;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        localNoseDirection = nose != null
            ? transform.InverseTransformDirection(nose.forward)
            : (negativeZIsNose ? Vector3.back : Vector3.forward);

        localNoseDirection = Flatten(localNoseDirection);
        if (localNoseDirection.sqrMagnitude < 0.0001f)
            localNoseDirection = negativeZIsNose ? Vector3.back : Vector3.forward;
        localNoseDirection.Normalize();

        facingRotation = body.rotation;
        facingRotation = RotationTowards(Vector3.back);
        body.rotation = facingRotation;

        if (bankVisualRoot != null)
        {
            if (bankVisualRoot.parent != transform)
            {
                bankVisualRoot = null;
            }
            else
            {
                bankVisualRestRotation = bankVisualRoot.localRotation;
            }
        }

        weaponsReady = bulletPrefab != null && leftMuzzle != null && rightMuzzle != null;

    }

    protected virtual void OnEnable()
    {
        playerInRange = false;
        reloading = false;
        volleysFired = 0;
        reloadRemaining = 0f;
        cooldownRemaining = 0f;
        elapsedLife = 0f;
        retreating = false;
        retreatElapsed = 0f;
        nextCameraSearch = 0f;
        strafePhase = 0f;
        nextPlayerSearch = 0f;
        engaged = false;
        currentBank = 0f;
        body.rotation = facingRotation;
        if (bankVisualRoot != null)
            bankVisualRoot.localRotation = bankVisualRestRotation;
        plannedTick = float.NegativeInfinity;

        if (activeEnemies.Count == 0)
        {
            formationTime = 0f;
            lastFormationTick = float.NegativeInfinity;
        }

        formationSlot = FindFreeFormationSlot();
        if (!activeEnemies.Contains(this))
            activeEnemies.Add(this);
    }

    protected virtual void OnDisable()
    {
        LeaveDeploymentFormation();
        activeEnemies.Remove(this);
        formationSlot = -1;
        plannedTick = float.NegativeInfinity;
    }

    private int FindFreeFormationSlot()
    {
        int slot = 0;
        while (true)
        {
            bool occupied = false;
            for (int i = 0; i < activeEnemies.Count; i++)
            {
                BasicEnemy other = activeEnemies[i];
                if (other != null && other != this && other.formationSlot == slot)
                {
                    occupied = true;
                    break;
                }
            }

            if (!occupied) return slot;
            slot++;
        }
    }

    private static void AdvanceFormationClock(float dt)
    {

        if (lastFormationTick == Time.fixedTime) return;

        lastFormationTick = Time.fixedTime;
        formationTime += dt;
    }

    protected virtual void FixedUpdate()
    {
        if (Paused || life.IsDead) return;

        float dt = Time.fixedDeltaTime;
        AdvanceFormationClock(dt);
        elapsedLife += dt;

        bool lifetimeExpired = lifeTime > 0f && elapsedLife >= lifeTime;
        bool formationRetreating = deploymentFormation != null &&
            deploymentFormation.Retreating;
        if (retreating || lifetimeExpired || formationRetreating)
        {
            if (!retreating) BeginRetreat();
            MoveRetreat(dt);
            return;
        }

        FindPlayerIfNeeded(dt);

        if (deploymentFormation != null)
        {
            MoveInDeploymentFormation(dt);
            return;
        }

        if (player == null)
        {
            playerInRange = false;
            float lateralSpeed = MoveWithSeparation(
                body.position + Vector3.back * approachSpeed * dt, dt);
            UpdateFlightRotation(Vector3.back, lateralSpeed, dt);
            UpdateWeapon(dt, Vector3.back);
            return;
        }

        Vector3 position = body.position;
        Vector3 toPlayer = Flatten(player.position - position);

        playerInRange = toPlayer.sqrMagnitude <= attackRange * attackRange;
        if (playerInRange)
            engaged = true;

        float spacing = Mathf.Min(preferredDistance, attackRange * 0.85f);
        float maxWidth = Mathf.Sqrt(Mathf.Max(0f,
            attackRange * attackRange - spacing * spacing)) * 0.9f;
        float width = Mathf.Min(strafeWidth, maxWidth);

        float lateralOffset = 0f;
        if (engaged && width > 0.001f)
        {

            if (avoidOtherEnemies && useFormationSlots)
                strafePhase = Mathf.Repeat(formationTime * strafeSpeed, width * 4f);
            else
                strafePhase = Mathf.Repeat(strafePhase + strafeSpeed * dt, width * 4f);

            lateralOffset = Mathf.PingPong(strafePhase + width, width * 2f) - width;
        }

        Vector3 destination = player.position + Vector3.forward * spacing;
        destination.x += lateralOffset;

        if (avoidOtherEnemies && useFormationSlots)
            destination += GetFormationOffset();

        destination.y = position.y;
        float movementX = MoveWithSeparation(destination, dt);

        Vector3 aimDirection = Vector3.back;
        if (aimAtPlayer && toPlayer.sqrMagnitude > 0.0001f)
            aimDirection = toPlayer.normalized;

        UpdateFlightRotation(aimDirection, movementX, dt);

        UpdateWeapon(dt, aimDirection);
    }

    private void BeginRetreat()
    {
        retreating = true;
        playerInRange = false;
        reloading = false;
        reloadRemaining = 0f;
        cooldownRemaining = 0f;
        formationSlot = -1;

        if (deploymentFormation != null)
            deploymentFormation.Retreating = true;


        gameplayCamera = Camera.main;
        nextCameraSearch = 0.5f;
    }

    private void MoveRetreat(float dt)
    {
        retreatElapsed += dt;

        if (gameplayCamera == null || !gameplayCamera.isActiveAndEnabled)
        {
            nextCameraSearch -= dt;
            if (nextCameraSearch <= 0f)
            {
                gameplayCamera = Camera.main;
                nextCameraSearch = 0.5f;
            }
        }


        if (HasExitedScreen())
        {

            Destroy(gameObject);
            return;
        }

        float speed = Mathf.Max(0.1f, retreatSpeed);
        Vector3 candidate;

        if (deploymentFormation != null)
        {
            DeploymentFormation formation = deploymentFormation;
            if (formation.LastTick != Time.fixedTime)
            {
                formation.Anchor += Vector3.back * speed * dt;
                formation.LateralSpeed = 0f;
                formation.LastTick = Time.fixedTime;
            }
            candidate = formation.Anchor + deploymentOffset;
        }
        else
        {
            candidate = body.position + Vector3.back * speed * dt;
        }


        plannedPosition = candidate;
        plannedTick = Time.fixedTime;
        body.MovePosition(candidate);
        UpdateFlightRotation(Vector3.back, 0f, dt);
    }

    private bool HasExitedScreen()
    {
        if (gameplayCamera == null || !gameplayCamera.isActiveAndEnabled)
        {

            return retreatElapsed >= 12f;
        }

        float y = -despawnMargin;
        Ray left = gameplayCamera.ViewportPointToRay(new Vector3(0f, y, 0f));
        Ray right = gameplayCamera.ViewportPointToRay(new Vector3(1f, y, 0f));
        Plane bottom = new Plane(left.origin, right.origin, left.GetPoint(1f));

        Ray middle = gameplayCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        if (bottom.GetDistanceToPoint(middle.GetPoint(1f)) < 0f)
            bottom = new Plane(-bottom.normal, -bottom.distance);

        bool hasVisibleModel = false;
        Vector3 normal = bottom.normal;
        for (int i = 0; i < shipRenderers.Length; i++)
        {
            Renderer renderer = shipRenderers[i];
            if (renderer == null || !renderer.enabled ||
                !renderer.gameObject.activeInHierarchy ||
                renderer is ParticleSystemRenderer || renderer is TrailRenderer ||
                renderer is LineRenderer) continue;

            hasVisibleModel = true;
            Bounds bounds = renderer.bounds;
            Vector3 extents = bounds.extents;
            float radius = Mathf.Abs(normal.x) * extents.x +
                Mathf.Abs(normal.y) * extents.y +
                Mathf.Abs(normal.z) * extents.z;

            if (bottom.GetDistanceToPoint(bounds.center) + radius >= 0f)
                return false;
        }

        if (!hasVisibleModel)
            return bottom.GetDistanceToPoint(body.position) < 0f;

        return true;
    }

    private void MoveInDeploymentFormation(float dt)
    {
        DeploymentFormation formation = deploymentFormation;

        if (formation.LastTick != Time.fixedTime)
        {
            AdvanceDeploymentFormation(formation, dt);
            formation.LastTick = Time.fixedTime;
        }

        Vector3 candidate = formation.Anchor + deploymentOffset;
        plannedPosition = candidate;
        plannedTick = Time.fixedTime;
        body.MovePosition(candidate);

        Vector3 toPlayer = player != null
            ? Flatten(player.position - body.position) : Vector3.zero;
        playerInRange = player != null &&
            toPlayer.sqrMagnitude <= attackRange * attackRange;

        Vector3 aimDirection = Vector3.back;
        if (aimAtPlayer && player != null && toPlayer.sqrMagnitude > 0.0001f)
            aimDirection = toPlayer.normalized;

        UpdateFlightRotation(aimDirection, formation.LateralSpeed, dt);
        UpdateWeapon(dt, aimDirection);
    }

    private void AdvanceDeploymentFormation(DeploymentFormation formation, float dt)
    {
        Vector3 anchor = formation.Anchor;
        Vector3 destination = anchor + Vector3.back * approachSpeed * dt;

        if (player != null)
        {

            if (!formation.Engaged)
            {
                for (int i = 0; i < formation.Members.Count; i++)
                {
                    BasicEnemy member = formation.Members[i];
                    if (member == null || !member.isActiveAndEnabled ||
                        member.life == null || member.life.IsDead) continue;

                    Vector3 delta = Flatten(player.position -
                        (anchor + member.deploymentOffset));
                    if (delta.sqrMagnitude <= member.attackRange * member.attackRange)
                    {
                        formation.Engaged = true;
                        break;
                    }
                }
            }

            float spacing = Mathf.Min(preferredDistance, attackRange * 0.85f);
            float maxWidth = Mathf.Sqrt(Mathf.Max(0f,
                attackRange * attackRange - spacing * spacing)) * 0.9f;
            float width = Mathf.Min(strafeWidth, maxWidth);

            float lateralOffset = 0f;
            if (formation.Engaged && width > 0.001f)
            {
                formation.StrafePhase = Mathf.Repeat(
                    formation.StrafePhase + strafeSpeed * dt, width * 4f);
                lateralOffset = Mathf.PingPong(formation.StrafePhase + width,
                    width * 2f) - width;
            }

            destination = player.position + Vector3.forward * spacing;
            destination.x += lateralOffset;
            destination.y = anchor.y;
        }

        Vector3 candidate = Vector3.MoveTowards(anchor, destination, approachSpeed * dt);

        if (avoidOtherEnemies)
            candidate = SeparateDeploymentFormation(formation, candidate);

        formation.LateralSpeed = (candidate.x - anchor.x) / Mathf.Max(dt, 0.0001f);
        formation.Anchor = candidate;
    }

    private Vector3 SeparateDeploymentFormation(DeploymentFormation formation,
        Vector3 candidate)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            bool corrected = false;
            for (int m = 0; m < formation.Members.Count; m++)
            {
                BasicEnemy member = formation.Members[m];
                if (member == null || !member.isActiveAndEnabled ||
                    member.life == null || member.life.IsDead) continue;

                for (int i = 0; i < activeEnemies.Count; i++)
                {
                    BasicEnemy other = activeEnemies[i];
                    if (!IsValidNeighbor(other) ||
                        other.deploymentFormation == formation) continue;

                    float gap = Mathf.Max(member.separationDistance, other.separationDistance);
                    Vector3 memberPosition = candidate + member.deploymentOffset;
                    Vector3 difference = Flatten(memberPosition - NeighborPosition(other));
                    float distance = difference.magnitude;
                    if (distance >= gap) continue;

                    Vector3 direction = member.AwayFrom(other, difference);
                    candidate += direction * (gap - distance);
                    corrected = true;
                }
            }
            if (!corrected) break;
        }

        return candidate;
    }

    private Vector3 GetFormationOffset()
    {

        int columns = Mathf.Max(1, formationColumns);
        int slot = Mathf.Max(0, formationSlot);
        int row = slot / columns;
        int column = slot % columns;

        int lane = column == 0 ? 0
            : ((column + 1) / 2) * (column % 2 == 1 ? -1 : 1);

        float gap = Mathf.Max(0.1f, separationDistance) * 1.1f;
        return new Vector3(lane * gap, 0f, row * gap);
    }

    private bool IsValidNeighbor(BasicEnemy other)
    {
        return other != null && other != this && other.isActiveAndEnabled &&
            other.body != null && other.life != null && !other.life.IsDead;
    }

    private Vector3 NeighborPosition(BasicEnemy other)
    {

        if (other.deploymentFormation != null &&
            other.deploymentFormation.LastTick == Time.fixedTime)
            return other.deploymentFormation.Anchor + other.deploymentOffset;

        return other.plannedTick == Time.fixedTime
            ? other.plannedPosition : other.body.position;
    }

    private Vector3 AwayFrom(BasicEnemy other, Vector3 difference)
    {
        if (difference.sqrMagnitude > 0.000001f)
            return difference.normalized;

        return GetInstanceID() < other.GetInstanceID() ? Vector3.left : Vector3.right;
    }

    private float MoveWithSeparation(Vector3 destination, float dt)
    {
        Vector3 position = body.position;
        destination.y = position.y;
        Vector3 desiredDelta = Vector3.MoveTowards(position, destination,
            approachSpeed * dt) - position;

        Vector3 candidate = position + desiredDelta;

        if (avoidOtherEnemies && activeEnemies.Count > 1)
        {
            Vector3 push = Vector3.zero;


            for (int i = 0; i < activeEnemies.Count; i++)
            {
                BasicEnemy other = activeEnemies[i];
                if (!IsValidNeighbor(other)) continue;

                float minDistance = Mathf.Max(separationDistance, other.separationDistance);
                float softDistance = minDistance * 1.35f;
                Vector3 difference = Flatten(position - NeighborPosition(other));
                float distance = difference.magnitude;

                if (distance < softDistance)
                    push += AwayFrom(other, difference) * (1f - distance / softDistance);
            }

            Vector3 correction = Vector3.ClampMagnitude(push, 1f) *
                separationStrength * dt;

            candidate = position + Vector3.ClampMagnitude(desiredDelta + correction,
                Mathf.Max(approachSpeed, separationStrength) * dt);


            for (int pass = 0; pass < 3; pass++)
            {
                bool corrected = false;
                for (int i = 0; i < activeEnemies.Count; i++)
                {
                    BasicEnemy other = activeEnemies[i];
                    if (!IsValidNeighbor(other)) continue;

                    Vector3 otherPosition = NeighborPosition(other);
                    Vector3 difference = Flatten(candidate - otherPosition);
                    float minDistance = Mathf.Max(separationDistance, other.separationDistance);

                    if (difference.sqrMagnitude >= minDistance * minDistance)
                        continue;

                    Vector3 away = AwayFrom(other, difference);
                    candidate = otherPosition + away * minDistance;
                    candidate.y = position.y;
                    corrected = true;
                }

                if (!corrected) break;
            }
        }

        candidate.y = position.y;
        plannedPosition = candidate;
        plannedTick = Time.fixedTime;
        body.MovePosition(candidate);
        return (candidate.x - position.x) / Mathf.Max(dt, 0.0001f);
    }

    private void FindPlayerIfNeeded(float dt)
    {
        if (player != null && player.gameObject.activeInHierarchy)
            return;

        player = null;
        nextPlayerSearch -= dt;
        if (nextPlayerSearch > 0f) return;
        nextPlayerSearch = 0.5f;

        GameObject target = GameObject.FindGameObjectWithTag("Player");
        if (target != null)
            player = target.transform;
    }

    protected virtual void UpdateWeapon(float dt, Vector3 aimDirection)
    {
        if (!weaponsReady) return;

        if (reloading)
        {
            reloadRemaining = Mathf.Max(0f, reloadRemaining - dt);
            if (reloadRemaining > 0f) return;

            reloading = false;
            volleysFired = 0;
            cooldownRemaining = 0f;
        }

        cooldownRemaining = Mathf.Max(0f, cooldownRemaining - dt);
        if (!playerInRange || player == null || cooldownRemaining > 0f)
            return;

        FireVolley(aimDirection);
        volleysFired++;

        if (volleysFired >= Mathf.Max(1, volleysBeforeReload))
        {
            reloading = true;
            reloadRemaining = Mathf.Max(0.05f, reloadTime);
            cooldownRemaining = 0f;
            PlaySound(reloadAudio);
        }
        else
        {
            cooldownRemaining = Mathf.Max(0.05f, fireInterval);
        }
    }

    private Quaternion GetProjectileRotation(Vector3 aimDirection)
    {

        Vector3 projectileForward = projectileUsesNegativeZ
            ? -aimDirection : aimDirection;
        return Quaternion.LookRotation(projectileForward, Vector3.up);
    }

    protected void FireSingleShot(bool leftWing, Vector3 aimDirection)
    {
        if (!weaponsReady) return;
        Transform muzzle = leftWing ? leftMuzzle : rightMuzzle;
        ProjectileManager.Spawn(bulletPrefab, muzzle.position, GetProjectileRotation(aimDirection));
        PlaySound(shootAudio);
    }

    private void FireVolley(Vector3 aimDirection)
    {
        Quaternion bulletRotation = GetProjectileRotation(aimDirection);
        ProjectileManager.Spawn(bulletPrefab, leftMuzzle.position, bulletRotation);
        ProjectileManager.Spawn(bulletPrefab, rightMuzzle.position, bulletRotation);

        PlaySound(shootAudio);
    }

    private void UpdateFlightRotation(Vector3 aimDirection, float lateralSpeed, float dt)
    {

        facingRotation = RotationTowards(aimDirection);


        float normalizedX = Mathf.Clamp(lateralSpeed / Mathf.Max(0.1f, strafeSpeed),
            -1f, 1f);
        float targetBank = enableBanking ? -normalizedX * bankAngle : 0f;
        if (invertBank) targetBank = -targetBank;

        float blend = 1f - Mathf.Exp(-Mathf.Max(0.1f, bankResponse) * dt);
        currentBank = Mathf.Lerp(currentBank, targetBank, blend);

        if (bankVisualRoot != null)
        {
            body.MoveRotation(facingRotation);
            bankVisualRoot.localRotation =
                Quaternion.AngleAxis(currentBank, -localNoseDirection) * bankVisualRestRotation;
        }
        else
        {
            Quaternion bank = Quaternion.AngleAxis(currentBank, -aimDirection);
            body.MoveRotation(bank * facingRotation);
        }
    }

    private Quaternion RotationTowards(Vector3 direction)
    {
        Vector3 currentNose = Flatten(facingRotation * localNoseDirection);
        if (currentNose.sqrMagnitude < 0.0001f)
            return facingRotation;

        float yaw = Vector3.SignedAngle(currentNose.normalized,
            Flatten(direction).normalized, Vector3.up);

        return Quaternion.AngleAxis(yaw, Vector3.up) * facingRotation;
    }

    private static Vector3 Flatten(Vector3 value)
    {
        value.y = 0f;
        return value;
    }

    private static void PlaySound(AudioClip clip)
    {
        if (clip != null && SoundManager.instance != null)
            SoundManager.instance.PlayAudioClip(clip);
    }


}
