using System.Collections.Generic;
using UnityEngine;

public class LazyBombEnemy : MonoBehaviour
{
    [Header("Patrulla")]
    [SerializeField, Min(0.1f)] private float moveSpeed = 3f;
    [SerializeField, Range(0.01f, 0.4f)] private float screenMargin = 0.1f;
    [SerializeField, Min(2)] private int patrolRows = 3;
    [SerializeField, Min(0)] private int patrolPasses = 1;
    [SerializeField, Min(0f)] private float lifeTime = 0f;

    [Header("Separacion entre LazyBombEnemy")]
    [SerializeField] private bool avoidOtherBombers = true;
    [SerializeField, Min(0.1f)] private float separationDistance = 3f;
    [SerializeField, Min(0f)] private float routeCatchUpSpeed = 2f;
    [SerializeField] private bool avoidPointBlankFriendlyFire = true;
    [SerializeField, Min(0f)] private float friendlyClearance = 1f;

    [Header("Retirada")]
    [SerializeField, Min(0.1f)] private float retreatSpeed = 5f;
    [SerializeField, Range(0f, 0.25f)] private float despawnMargin = 0.05f;

    [Header("Orientacion y banking")]
    [SerializeField] private Transform nose;
    [SerializeField] private bool negativeZIsNose = true;
    [SerializeField] private Transform bankVisualRoot;
    [SerializeField, Range(0f, 60f)] private float bankAngle = 20f;
    [SerializeField, Min(0.1f)] private float bankResponse = 5f;
    [SerializeField] private bool invertBank;

    [Header("Ataque")]
    [SerializeField] private GameObject bombPrefab;
    [SerializeField] private Transform dropPoint;
    [SerializeField, Min(1)] private int bombsPerBurst = 4;
    [SerializeField, Min(0.02f)] private float bombInterval = 0.15f;
    [SerializeField, Min(0f)] private float burstInterval = 1.1f;
    [SerializeField, Min(0f)] private float burstWidth = 0.8f;
    [SerializeField, Min(0f)] private float releaseOffset = 0.7f;
    [SerializeField] private AudioClip dropAudio;

    private enum PatrolPhase { Entering, Horizontal, Vertical, Retreating }

    [Header("Estado (Play Mode)")]
    [SerializeField] private PatrolPhase phase;
    [SerializeField] private int currentRow;
    [SerializeField] private int completedPasses;
    [SerializeField] private int bombsDroppedInBurst;

    private Rigidbody body;
    private LifeSystem life;
    private Camera gameplayCamera;
    private LazyBombProjectile bombTemplate;
    private Renderer[] shipRenderers;
    private float flightHeight;
    private float targetX;
    private int rowDirection;
    private float elapsedLife;
    private float retreatElapsed;
    private float cooldown;
    private Quaternion facingRotation;
    private Quaternion bankRestRotation;
    private Vector3 localNoseDirection;
    private float currentBank;
    private bool routeReady;

    private static readonly List<LazyBombEnemy> activeBombers = new List<LazyBombEnemy>();
    private static float lastSimulationTick = float.NegativeInfinity;
    private Vector3 routePosition;
    private Vector3 previousPosition;
    private Vector3 plannedPosition;
    private bool hasPlan;

    private bool Paused => GameOrchestrator.instance != null &&
        GameOrchestrator.instance.gamePaused;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        life = GetComponent<LifeSystem>();
        shipRenderers = GetComponentsInChildren<Renderer>(true);

        body.isKinematic = true;
        body.useGravity = false;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        Vector3 localNose = nose != null
            ? transform.InverseTransformDirection(nose.forward)
            : (negativeZIsNose ? Vector3.back : Vector3.forward);
        localNose.y = 0f;
        localNoseDirection = localNose.sqrMagnitude > 0.0001f
            ? localNose.normalized : Vector3.back;

        Vector3 worldNose = body.rotation * localNoseDirection;
        worldNose.y = 0f;
        float yaw = worldNose.sqrMagnitude > 0.0001f
            ? Vector3.SignedAngle(worldNose.normalized, Vector3.back, Vector3.up) : 0f;
        facingRotation = Quaternion.AngleAxis(yaw, Vector3.up) * body.rotation;
        body.rotation = facingRotation;

        if (bankVisualRoot != null)
        {
            if (bankVisualRoot.parent != transform)
            {
                bankVisualRoot = null;
            }
            else
                bankRestRotation = bankVisualRoot.localRotation;
        }

        if (bombPrefab != null)
            bombTemplate = bombPrefab.GetComponent<LazyBombProjectile>();

    }

    private void OnEnable()
    {
        phase = PatrolPhase.Entering;
        currentRow = 0;
        completedPasses = 0;
        rowDirection = 1;
        elapsedLife = 0f;
        retreatElapsed = 0f;
        cooldown = 0f;
        bombsDroppedInBurst = 0;
        currentBank = 0f;
        routeReady = false;
        flightHeight = body.position.y;
        body.rotation = facingRotation;
        if (bankVisualRoot != null)
            bankVisualRoot.localRotation = bankRestRotation;
        gameplayCamera = Camera.main;
        routePosition = body.position;
        plannedPosition = body.position;
        hasPlan = false;

        if (activeBombers.Count == 0)
            lastSimulationTick = float.NegativeInfinity;
        if (!activeBombers.Contains(this))
            activeBombers.Add(this);
    }

    private void OnDisable()
    {
        hasPlan = false;
        activeBombers.Remove(this);
    }

    private void FixedUpdate()
    {
        if (Paused || lastSimulationTick == Time.fixedTime) return;
        lastSimulationTick = Time.fixedTime;

        float dt = Time.fixedDeltaTime;

        for (int i = 0; i < activeBombers.Count; i++)
        {
            LazyBombEnemy bomber = activeBombers[i];
            if (bomber != null) bomber.PlanMovement(dt);
        }

        ResolveBomberSeparation();

        for (int i = 0; i < activeBombers.Count; i++)
        {
            LazyBombEnemy bomber = activeBombers[i];
            if (bomber != null && bomber.hasPlan)
                bomber.CommitMovement(dt);
        }
    }

    private void PlanMovement(float dt)
    {
        hasPlan = false;
        if (!isActiveAndEnabled || life == null || life.IsDead) return;

        previousPosition = body.position;
        elapsedLife += dt;

        if (phase != PatrolPhase.Retreating && lifeTime > 0f && elapsedLife >= lifeTime)
            BeginRetreat();

        if (phase == PatrolPhase.Retreating)
        {
            PlanRetreat(dt);
            return;
        }

        if (gameplayCamera == null || !gameplayCamera.isActiveAndEnabled)
            gameplayCamera = Camera.main;

        if (gameplayCamera == null)
        {
            BeginRetreat();
            PlanRetreat(dt);
            return;
        }

        if (!routeReady)
        {
            Vector3 viewport = gameplayCamera.WorldToViewportPoint(body.position);
            targetX = viewport.x <= 0.5f ? screenMargin : 1f - screenMargin;
            routeReady = true;
        }

        int rows = Mathf.Max(2, patrolRows);
        currentRow = Mathf.Clamp(currentRow, 0, rows - 1);
        float viewportY = Mathf.Lerp(1f - screenMargin, screenMargin,
            (float)currentRow / (rows - 1));

        if (!TryViewportToFlightPlane(targetX, viewportY, out Vector3 destination))
        {
            BeginRetreat();
            PlanRetreat(dt);
            return;
        }


        routePosition = Vector3.MoveTowards(routePosition, destination, moveSpeed * dt);
        routePosition.y = flightHeight;

        float followSpeed = moveSpeed + Mathf.Max(0f, routeCatchUpSpeed);
        plannedPosition = Vector3.MoveTowards(previousPosition, routePosition, followSpeed * dt);
        plannedPosition.y = flightHeight;
        hasPlan = true;

        if ((routePosition - destination).sqrMagnitude <= 0.00001f)
            AdvanceWaypoint(rows);
    }

    private static void ResolveBomberSeparation()
    {

        for (int i = 1; i < activeBombers.Count; i++)
        {
            LazyBombEnemy a = activeBombers[i];
            if (a == null || !a.hasPlan || !a.avoidOtherBombers) continue;

            for (int j = 0; j < i; j++)
            {
                LazyBombEnemy b = activeBombers[j];
                if (b == null || !b.hasPlan) continue;
                Vector3 delta = a.plannedPosition - b.plannedPosition;
                delta.y = 0f;
                if (delta.sqrMagnitude >= 0.00000001f) continue;

                float angle = i * 2.39996323f;
                Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                a.plannedPosition += direction * (Mathf.Max(0.1f, a.separationDistance) * 0.02f);
                break;
            }
        }

        const int maxPasses = 12;
        for (int pass = 0; pass < maxPasses; pass++)
        {
            bool corrected = false;
            for (int i = 0; i < activeBombers.Count; i++)
            {
                LazyBombEnemy a = activeBombers[i];
                if (a == null || !a.hasPlan) continue;

                for (int j = i + 1; j < activeBombers.Count; j++)
                {
                    LazyBombEnemy b = activeBombers[j];
                    if (b == null || !b.hasPlan ||
                        (!a.avoidOtherBombers && !b.avoidOtherBombers)) continue;

                    Vector3 delta = a.plannedPosition - b.plannedPosition;
                    delta.y = 0f;
                    float gap = Mathf.Max(0.1f, Mathf.Max(a.separationDistance, b.separationDistance));
                    float distance = delta.magnitude;
                    if (distance >= gap) continue;


                    Vector3 direction = distance > 0.0001f ? delta / distance : Vector3.left;
                    float push = gap * 1.02f - distance;
                    float weightA = a.avoidOtherBombers ? 1f : 0f;
                    float weightB = b.avoidOtherBombers ? 1f : 0f;
                    float sum = weightA + weightB;

                    a.plannedPosition += direction * (push * weightA / sum);
                    b.plannedPosition -= direction * (push * weightB / sum);
                    corrected = true;
                }
            }

            if (!corrected) break;
        }
    }

    private void CommitMovement(float dt)
    {
        body.MovePosition(plannedPosition);
        UpdateBank((plannedPosition.x - previousPosition.x) / Mathf.Max(dt, 0.0001f), dt);

        if (phase != PatrolPhase.Retreating)
            UpdateAttack(dt, plannedPosition);
    }

    private bool TryViewportToFlightPlane(float x, float y, out Vector3 result)
    {
        Plane plane = new Plane(Vector3.up, new Vector3(0f, flightHeight, 0f));
        Ray ray = gameplayCamera.ViewportPointToRay(new Vector3(x, y, 0f));
        if (plane.Raycast(ray, out float distance))
        {
            result = ray.GetPoint(distance);
            result.y = flightHeight;
            return true;
        }

        result = body.position;
        return false;
    }

    private void AdvanceWaypoint(int rows)
    {
        if (phase == PatrolPhase.Entering || phase == PatrolPhase.Vertical)
        {
            targetX = 1f - targetX;
            phase = PatrolPhase.Horizontal;
            return;
        }

        if (phase != PatrolPhase.Horizontal) return;

        int nextRow = currentRow + rowDirection;
        if (nextRow >= rows || nextRow < 0)
        {
            completedPasses++;
            if (patrolPasses > 0 && completedPasses >= patrolPasses)
            {
                BeginRetreat();
                return;
            }

            rowDirection = -rowDirection;
            nextRow = currentRow + rowDirection;
        }

        currentRow = nextRow;
        phase = PatrolPhase.Vertical;
    }

    private void UpdateAttack(float dt, Vector3 currentPosition)
    {
        if (bombTemplate == null) return;

        cooldown = Mathf.Max(0f, cooldown - dt);
        Vector3 viewport = gameplayCamera.WorldToViewportPoint(currentPosition);
        if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f ||
            viewport.y < 0f || viewport.y > 1f || cooldown > 0f)
            return;

        int count = Mathf.Max(1, bombsPerBurst);
        float offset = count == 1 ? 0f : Mathf.Lerp(-burstWidth * 0.5f,
            burstWidth * 0.5f, (float)bombsDroppedInBurst / (count - 1));

        Vector3 localDropOffset = dropPoint != null
            ? dropPoint.position - transform.position : Vector3.zero;
        Vector3 spawn = currentPosition + localDropOffset;
        spawn += Vector3.right * offset + Vector3.back * releaseOffset;


        spawn.y = flightHeight;


        if (avoidPointBlankFriendlyFire && HasBomberAtRelease(spawn))
            return;

        GameObject instance = ProjectileManager.Spawn(bombPrefab, spawn, bombTemplate.DropRotation);
        if (instance != null && instance.TryGetComponent(out LazyBombProjectile bomb))
            bomb.SetSource(transform);

        if (dropAudio != null && SoundManager.instance != null)
            SoundManager.instance.PlayAudioClip(dropAudio);

        bombsDroppedInBurst++;
        if (bombsDroppedInBurst >= count)
        {
            bombsDroppedInBurst = 0;
            cooldown = Mathf.Max(0f, burstInterval);
        }
        else
            cooldown = Mathf.Max(0.02f, bombInterval);
    }

    private bool HasBomberAtRelease(Vector3 spawn)
    {
        for (int i = 0; i < activeBombers.Count; i++)
        {
            LazyBombEnemy other = activeBombers[i];
            if (other == null || other == this || !other.hasPlan) continue;

            Vector3 delta = other.plannedPosition - spawn;
            float radius = Mathf.Max(0.1f, other.separationDistance * 0.5f);
            float forward = -delta.z;

            if (Mathf.Abs(delta.x) <= radius && Mathf.Abs(delta.y) <= radius &&
                forward >= -radius && forward <= friendlyClearance + radius)
                return true;
        }

        return false;
    }

    private void UpdateBank(float lateralSpeed, float dt)
    {
        float normalized = Mathf.Clamp(lateralSpeed / Mathf.Max(0.1f, moveSpeed), -1f, 1f);
        float targetBank = -normalized * bankAngle;
        if (invertBank) targetBank = -targetBank;

        float blend = 1f - Mathf.Exp(-Mathf.Max(0.1f, bankResponse) * dt);
        currentBank = Mathf.Lerp(currentBank, targetBank, blend);

        if (bankVisualRoot != null)
        {
            body.MoveRotation(facingRotation);
            bankVisualRoot.localRotation = Quaternion.AngleAxis(currentBank,
                -localNoseDirection) * bankRestRotation;
        }
        else
            body.MoveRotation(Quaternion.AngleAxis(currentBank, Vector3.forward) * facingRotation);
    }

    private void BeginRetreat()
    {
        phase = PatrolPhase.Retreating;
        retreatElapsed = 0f;
        bombsDroppedInBurst = 0;
    }

    private void PlanRetreat(float dt)
    {
        retreatElapsed += dt;
        if (gameplayCamera == null || !gameplayCamera.isActiveAndEnabled)
            gameplayCamera = Camera.main;

        if (HasExitedScreen())
        {
            Destroy(gameObject);
            return;
        }

        plannedPosition = previousPosition + Vector3.back * Mathf.Max(0.1f, retreatSpeed) * dt;
        hasPlan = true;
    }

    private bool HasExitedScreen()
    {
        if (gameplayCamera == null)
            return retreatElapsed >= 15f;

        float y = -despawnMargin;
        Ray left = gameplayCamera.ViewportPointToRay(new Vector3(0f, y, 0f));
        Ray right = gameplayCamera.ViewportPointToRay(new Vector3(1f, y, 0f));
        Ray middle = gameplayCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        Plane bottom = new Plane(left.origin, right.origin, left.GetPoint(1f));
        if (bottom.GetDistanceToPoint(middle.GetPoint(1f)) < 0f)
            bottom = new Plane(-bottom.normal, -bottom.distance);

        bool anyMesh = false;
        Vector3 normal = bottom.normal;
        foreach (Renderer renderer in shipRenderers)
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                renderer is ParticleSystemRenderer || renderer is TrailRenderer ||
                renderer is LineRenderer) continue;

            anyMesh = true;
            Bounds bounds = renderer.bounds;
            Vector3 extents = bounds.extents;
            float radius = Mathf.Abs(normal.x) * extents.x + Mathf.Abs(normal.y) * extents.y +
                Mathf.Abs(normal.z) * extents.z;
            if (bottom.GetDistanceToPoint(bounds.center) + radius >= 0f)
                return false;
        }

        return anyMesh || bottom.GetDistanceToPoint(body.position) < 0f;
    }
}
