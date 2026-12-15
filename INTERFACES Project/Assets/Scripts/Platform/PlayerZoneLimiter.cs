using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Management;

/// <summary>
/// Contraint la tete du joueur (camera) a rester dans une zone definie et l'empeche
/// de traverser les colliders.
///
/// Pourquoi c'est necessaire : avec le XR Device Simulator, les touches ZQSD / WASD
/// deplacent la pose simulee du casque (comme si le joueur marchait physiquement
/// dans sa piece). Seule la camera bouge, a l'interieur du XR Origin : le
/// CharacterController reste sur place, donc aucun collider ne la bloque.
///
/// Fonctionnement : a chaque frame (apres le simulateur et la locomotion), le script
/// compare la position de la tete avec celle de la frame precedente.
///  1. Obstacles : un SphereCast suit le deplacement. S'il touche un collider, la
///     tete s'arrete devant et glisse le long de la surface.
///  2. Zone autorisee : si la tete sort de toutes les zones, elle est ramenee sur
///     le bord de la zone la plus proche.
///  3. Hauteur : limite optionnelle de la hauteur de la tete.
/// La correction est appliquee au XR Origin entier (tete et manettes suivent).
/// Les grands deplacements (teleportation) ne sont pas bloques par les obstacles,
/// mais restent limites a la zone.
///
/// Mise en place :
///  - Placer ce script sur le XR Origin (FPSPlayer).
///  - Creer un objet vide avec un BoxCollider en "Is Trigger" qui couvre la zone
///    jouable, et le glisser dans "Allowed Zones" (plusieurs boites possibles).
///  - Optionnel : mettre les murs / obstacles sur un layer dedie et le choisir
///    dans "Obstacle Layers".
/// </summary>
[DefaultExecutionOrder(2000)]
public class PlayerZoneLimiter : MonoBehaviour
{
    public enum Mode { SimulatorOnly, Always, Disabled }

    [Header("Mode")]
    [Tooltip("SimulatorOnly : actif uniquement sans casque XR (XR Simulator). Always : aussi avec casque.")]
    [SerializeField] private Mode mode = Mode.SimulatorOnly;

    [Header("References (auto si vide)")]
    [Tooltip("Racine du joueur deplacee pour corriger la position. Vide = cet objet.")]
    [SerializeField] private Transform xrOrigin;
    [Tooltip("Tete du joueur. Vide = Camera.main.")]
    [SerializeField] private Transform head;

    [Header("Zone autorisee")]
    [Tooltip("Colliders (BoxCollider en trigger conseille) qui definissent la zone jouable. Vide = pas de limite de zone.")]
    [SerializeField] private Collider[] allowedZones;
    [Tooltip("Teste la zone uniquement sur le plan horizontal (X/Z). La hauteur de la boite est alors ignoree.")]
    [SerializeField] private bool ignoreHeightForZone = true;

    [Header("Obstacles")]
    [Tooltip("Bloque la tete sur les colliders non trigger.")]
    [SerializeField] private bool blockOnColliders = true;
    [Tooltip("Layers consideres comme obstacles.")]
    [SerializeField] private LayerMask obstacleLayers = ~0;
    [Tooltip("Rayon de la sphere qui represente la tete.")]
    [SerializeField] private float headRadius = 0.2f;
    [Tooltip("Marge gardee entre la tete et l'obstacle.")]
    [SerializeField] private float skinWidth = 0.02f;
    [Tooltip("Au dela de cette distance en une frame, le deplacement est considere comme une teleportation (pas de test d'obstacle).")]
    [SerializeField] private float teleportThreshold = 1.5f;

    [Header("Hauteur de la tete (monde)")]
    [SerializeField] private bool clampHeight = false;
    [SerializeField] private float minHeight = 0.5f;
    [SerializeField] private float maxHeight = 3.0f;

    [Header("Debug")]
    [SerializeField] private bool logCorrections = false;

    private bool active;
    private bool hasLast;
    private Vector3 lastHeadPos;
    private CharacterController characterController;
    private readonly RaycastHit[] hits = new RaycastHit[16];
    private readonly HashSet<Collider> ownColliders = new HashSet<Collider>();

    // ############################################################

    private void Start()
    {
        active = ShouldRun();
        if (!active) return;

        if (xrOrigin == null) xrOrigin = transform;
        if (head == null && Camera.main != null) head = Camera.main.transform;

        characterController = xrOrigin.GetComponent<CharacterController>();
        RefreshOwnColliders();

        if (head == null)
            Debug.LogWarning("[PlayerZoneLimiter] Aucune camera trouvee, le script ne fera rien.");
        else
            Debug.Log($"[PlayerZoneLimiter] Actif ({allowedZones?.Length ?? 0} zone(s), obstacles : {blockOnColliders}).");
    }

    private bool ShouldRun()
    {
        switch (mode)
        {
            case Mode.Always: return true;
            case Mode.Disabled: return false;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        // Build Quest / Android : jamais de simulateur
        return false;
#else
        XRGeneralSettings settings = XRGeneralSettings.Instance;
        bool headsetActive = settings != null && settings.Manager != null && settings.Manager.activeLoader != null;
        return !headsetActive;
#endif
    }

    /// <summary>A appeler si des colliders sont ajoutes au joueur en cours de jeu.</summary>
    public void RefreshOwnColliders()
    {
        ownColliders.Clear();
        if (xrOrigin == null) return;
        foreach (Collider c in xrOrigin.GetComponentsInChildren<Collider>(true))
            ownColliders.Add(c);
    }

    /// <summary>Oublie la position precedente (a appeler apres un placement force du joueur).</summary>
    public void ResetTracking()
    {
        hasLast = false;
    }

    // ############################################################

    private void LateUpdate()
    {
        if (!active || head == null || xrOrigin == null) return;

        Vector3 current = head.position;
        if (!hasLast)
        {
            lastHeadPos = current;
            hasLast = true;
        }

        Vector3 target = current;
        Vector3 delta = current - lastHeadPos;
        float dist = delta.magnitude;

        // 1. Obstacles
        if (blockOnColliders && dist > 0.0001f && dist < teleportThreshold)
            target = Sweep(lastHeadPos, delta);

        // 2. Zone autorisee
        target = ClampToZones(target);

        // 3. Hauteur
        if (clampHeight)
            target.y = Mathf.Clamp(target.y, minHeight, maxHeight);

        Vector3 correction = target - current;
        if (correction.sqrMagnitude > 0.000001f)
        {
            MoveOrigin(correction);
            if (logCorrections)
                Debug.Log($"[PlayerZoneLimiter] Correction {correction}");
        }

        lastHeadPos = head.position;
    }

    // ############################################################
    // Obstacles

    private Vector3 Sweep(Vector3 start, Vector3 move)
    {
        Vector3 pos = start;

        // Deux passes : avancer jusqu'a l'obstacle, puis glisser le long de sa surface
        for (int i = 0; i < 2; i++)
        {
            float d = move.magnitude;
            if (d < 0.00001f) break;
            Vector3 dir = move / d;

            if (CastHead(pos, dir, d + skinWidth, out RaycastHit hit))
            {
                float allowed = Mathf.Max(0f, hit.distance - skinWidth);
                pos += dir * allowed;
                Vector3 remaining = dir * (d - allowed);
                move = Vector3.ProjectOnPlane(remaining, hit.normal);
            }
            else
            {
                pos += move;
                break;
            }
        }
        return pos;
    }

    private bool CastHead(Vector3 origin, Vector3 dir, float distance, out RaycastHit closest)
    {
        closest = default;
        int count = Physics.SphereCastNonAlloc(origin, headRadius, dir, hits, distance,
            obstacleLayers, QueryTriggerInteraction.Ignore);

        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit h = hits[i];
            if (h.collider == null || ownColliders.Contains(h.collider)) continue;

            // Collider deja en contact au depart : on le laisse pour pouvoir en sortir
            if (h.distance <= 0f && h.point == Vector3.zero) continue;

            if (h.distance < best)
            {
                best = h.distance;
                closest = h;
                found = true;
            }
        }
        return found;
    }

    // ############################################################
    // Zone

    private Vector3 ClampToZones(Vector3 p)
    {
        if (allowedZones == null || allowedZones.Length == 0) return p;

        Vector3 bestPoint = p;
        float bestDist = float.MaxValue;
        bool anyZone = false;

        foreach (Collider zone in allowedZones)
        {
            if (zone == null || !zone.enabled || !zone.gameObject.activeInHierarchy) continue;
            anyZone = true;

            Vector3 probe = p;
            if (ignoreHeightForZone) probe.y = zone.bounds.center.y;

            Vector3 closest = zone.ClosestPoint(probe);
            float d = (closest - probe).sqrMagnitude;

            // Point a l'interieur d'une zone : rien a corriger
            if (d < 0.000001f) return p;

            if (d < bestDist)
            {
                bestDist = d;
                bestPoint = ignoreHeightForZone ? new Vector3(closest.x, p.y, closest.z) : closest;
            }
        }

        return anyZone ? bestPoint : p;
    }

    // ############################################################

    private void MoveOrigin(Vector3 correction)
    {
        // Un CharacterController actif garde sa propre position : on le coupe le temps
        // du deplacement pour qu'il ne ramene pas le joueur a l'ancienne place.
        bool ccWasEnabled = characterController != null && characterController.enabled;
        if (ccWasEnabled) characterController.enabled = false;

        xrOrigin.position += correction;

        if (ccWasEnabled) characterController.enabled = true;
    }

    // ############################################################

    private void OnDrawGizmosSelected()
    {
        if (allowedZones == null) return;
        Gizmos.color = new Color(0.2f, 0.9f, 0.3f, 0.6f);
        foreach (Collider zone in allowedZones)
        {
            if (zone == null) continue;
            Bounds b = zone.bounds;
            Gizmos.DrawWireCube(b.center, b.size);
        }

        if (head != null)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(head.position, headRadius);
        }
    }
}
