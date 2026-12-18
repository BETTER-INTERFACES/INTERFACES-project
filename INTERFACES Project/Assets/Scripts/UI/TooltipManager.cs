using TMPro;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// Tooltip en world space : s'affiche près d'un objet, suit la caméra et reste lisible.
/// Usage simple :  TooltipManager.Instance.Show("Texte", cible);  puis  TooltipManager.Instance.Hide();
/// L'ancienne API AfficherTooltip / MasquerTooltip est conservée.
/// Zone d'infos : ShowInfo / HideInfo ajoutent une zone de texte dans le même panneau (utilisée par VRHoverObjetSimple).
///
/// Discrétion en VR (section "Discrétion") :
/// - délai de survol avant apparition, pour que le rayon qui balaie le sol ne fasse pas surgir le panneau ;
/// - masquage automatique après quelques secondes, il revient si la santé change ou au survol suivant ;
/// - masqué quand le joueur se tient au dessus de la noue (le panneau se retrouvait collé devant les yeux) ;
/// - taille réduite quand le panneau est proche, pour qu'il n'occupe pas tout le champ de vision.
/// </summary>
[DisallowMultipleComponent]
public class TooltipManager : MonoBehaviour
{
    public enum AnchorMode
    {
        /// <summary>Point de l'objet le plus proche de la caméra (comportement d'origine).</summary>
        ClosestPointToCamera,
        /// <summary>Dessus de l'objet, stable quand le joueur bouge.</summary>
        TopOfBounds
    }

    public static TooltipManager Instance { get; private set; }

    // ------------------------------------------------------------------
    // Références (auto-détectées si vides)
    // ------------------------------------------------------------------
    [Header("UI (auto si vides)")]
    [Tooltip("GameObject du Canvas world space, enfant de ce manager. Il est activé/désactivé à l'affichage.")]
    [SerializeField] private GameObject canvas;

    [FormerlySerializedAs("texteAffichage")]
    [SerializeField] private TMP_Text messageText;

    [SerializeField] private ProgressBar healthBar;

    [Tooltip("Valeur maximale envoyée à SetHealth / AfficherTooltip. 100 si Health va de 0 à 100, 1 si Health va de 0 à 1. La ProgressBar attend toujours 0 à 100, la conversion est faite ici.")]
    [SerializeField, Min(0.0001f)] private float healthInputMax = 100f;

    [Tooltip("Utilisé pour le fondu. Ajouté automatiquement si besoin.")]
    [SerializeField] private CanvasGroup canvasGroup;

    [Tooltip("Laisser vide pour utiliser Camera.main.")]
    [SerializeField] private Camera playerCamera;

    [Header("Zone d'infos (texte supplémentaire dans le même panneau)")]
    [Tooltip("Conteneur de la zone d'infos dans le prefab. Il est activé seulement quand une info est demandée. Si vide, le GameObject de Info Text est utilisé.")]
    [SerializeField] private GameObject infoZone;

    [Tooltip("Texte de la zone d'infos. Détecté automatiquement dans Info Zone si vide.")]
    [SerializeField] private TMP_Text infoText;

    // ------------------------------------------------------------------
    // Placement
    // ------------------------------------------------------------------
    [Header("Placement")]
    [SerializeField] private AnchorMode anchorMode = AnchorMode.ClosestPointToCamera;

    [Tooltip("Décalage en world space ajouté au point d'ancrage.")]
    [SerializeField] private Vector3 offset = new Vector3(0f, 0.5f, 0f);

    [Tooltip("Décalage horizontal depuis le point d'ancrage, dans la direction opposée à la caméra. Positif = vers l'intérieur de l'objet.")]
    [FormerlySerializedAs("reculCamera")]
    [SerializeField] private float pushAway = 0.6f;

    [Tooltip("Lissage du déplacement en secondes. 0 = suit instantanément.")]
    [SerializeField, Min(0f)] private float followSmoothTime = 0.05f;

    [Tooltip("Distance horizontale minimale entre la caméra et le tooltip. Il recule quand le joueur s'approche. 0 = désactivé.")]
    [SerializeField, Min(0f)] private float minDistanceFromCamera = 1f;

    [Tooltip("Angle maximal (degrés) au dessus du regard. Si le tooltip est plus haut, il recule au lieu de monter dans le champ de vision. 0 = désactivé.")]
    [SerializeField, Range(0f, 80f)] private float maxElevationAngle = 30f;

    [Tooltip("Distance maximale du recul par rapport à la caméra. 0 = illimité.")]
    [SerializeField, Min(0f)] private float maxDistanceFromCamera = 4f;

    [Header("Menu radial")]
    [Tooltip("Masque le tooltip (avec fondu) quand il se trouverait sur le menu radial ouvert. Il réapparaît à la fermeture du menu.")]
    [SerializeField] private bool hideWhenOverlappingRadialMenu = true;

    [Tooltip("Distance (en mètres) sous laquelle le tooltip et le menu radial sont considérés comme superposés.")]
    [SerializeField, Min(0f)] private float radialMenuClearance = 1.2f;

    // ------------------------------------------------------------------
    // AJOUT : Discrétion (tooltip principal = nom + barre de vie de la noue)
    // ------------------------------------------------------------------
    [Header("Discrétion (tooltip principal)")]
    [Tooltip("Temps de survol continu (secondes) avant l'apparition du nom et de la vie. Évite que le panneau surgisse quand le rayon balaie la noue. 0 = immédiat.")]
    [SerializeField, Min(0f)] private float showDelay = 0.6f;

    [Tooltip("Le panneau se masque (fondu) après ce temps d'affichage, même si la noue est encore survolée. Il revient au survol suivant ou si la vie change. 0 = jamais.")]
    [SerializeField, Min(0f)] private float autoHideAfter = 5f;

    [Tooltip("Après un masquage automatique, le panneau réapparaît si la vie change d'au moins ce nombre de points (sur 100). 0 = ne réapparaît pas sur changement de vie.")]
    [SerializeField, Min(0f)] private float reshowOnHealthChange = 5f;

    [Tooltip("Masque le panneau quand le joueur se tient au dessus de la noue (le point d'ancrage est presque sous ses pieds). C'est le cas où il se retrouvait collé devant les yeux.")]
    [SerializeField] private bool hideWhenPlayerAboveTarget = true;

    [Tooltip("Distance horizontale (mètres) entre la tête et le point d'ancrage sous laquelle le joueur est considéré au dessus de la noue.")]
    [SerializeField, Min(0f)] private float playerAboveRadius = 0.4f;

    // ------------------------------------------------------------------
    // Taille
    // ------------------------------------------------------------------
    [Header("Taille")]
    [Tooltip("Garde une taille apparente à peu près constante selon la distance à la caméra.")]
    [SerializeField] private bool scaleWithDistance = false;

    [Tooltip("AJOUT : réduit le panneau quand il est plus proche que Reference Distance (jamais agrandi). Ignoré si Scale With Distance est coché.")]
    [SerializeField] private bool shrinkWhenClose = true;

    [SerializeField, Min(0.1f)] private float referenceDistance = 2f;
    [SerializeField, Min(0.01f)] private float minScale = 0.5f;
    [SerializeField, Min(0.01f)] private float maxScale = 2f;

    // ------------------------------------------------------------------
    // Affichage
    // ------------------------------------------------------------------
    [Header("Affichage")]
    [Tooltip("Durée du fondu en secondes. 0 = apparition instantanée.")]
    [SerializeField, Min(0f)] private float fadeDuration = 0.1f;

    // ------------------------------------------------------------------
    // Debug
    // ------------------------------------------------------------------
    [Header("Debug")]
    [Tooltip("Logs dans la console et gizmos dans la Scene view (en Play mode).")]
    [SerializeField] private bool debug = false;

    [Tooltip("Objet utilisé par les tests du clic droit sur le composant.")]
    [SerializeField] private Transform debugTarget;

    // ------------------------------------------------------------------
    // État interne
    // ------------------------------------------------------------------
    private Transform target;
    private Collider targetCollider;
    private Renderer targetRenderer;
    private Vector3 activeOffset;
    private float activePush;
    private Vector3 velocity;
    private Vector3 baseScale = Vector3.one;
    private Vector3 lastAnchor;
    private string lastMessage;
    private bool mainActive;   // survol principal : message + barre de vie
    private bool infoActive;   // zone d'infos
    private bool visible => mainActive || infoActive;
    private Transform infoTarget;
    private Collider infoCollider;
    private Renderer infoRenderer;
    private Vector3 infoActiveOffset;
    private float infoActivePush;
    private string lastInfoMessage;
    private bool placedOnMain = true;
    private bool warnedNoInfoText;
    private bool hiddenByRadialMenu;
    private Camera cachedMain;
    private float lastHealthPercent = -1f;
    private SwaleController targetSwale;
    private bool healthFromTarget;
    private bool hasLegacyHealth;   // valeur passée par l'ancienne API, utilisée seulement si aucun SwaleController n'est trouvé
    private float legacyHealth;

    // AJOUT : discrétion
    private float mainStartTime;          // début du survol courant (sert au délai et au masquage auto)
    private bool autoHidden;              // masqué après autoHideAfter secondes
    private float healthAtAutoHide = -1f; // vie au moment du masquage auto, pour réapparaître si elle change
    private bool playerAboveTarget;       // joueur au dessus du point d'ancrage

    // ------------------------------------------------------------------
    // API publique
    // ------------------------------------------------------------------
    /// <summary>Vrai seulement si le panneau est réellement visible (pas en attente du délai, ni masqué par la discrétion ou le menu radial).</summary>
    public bool IsVisible => visible && !IsSuppressed() && !hiddenByRadialMenu;
    public Transform Target => target;
    public Transform InfoTarget => infoTarget;

    /// <summary>
    /// Affiche un tooltip sur une cible. Si la cible a un SwaleController (sur l'objet ou un parent, sinon un enfant),
    /// la barre de vie affiche sa valeur Health en direct. Sans SwaleController, la barre est masquée.
    /// </summary>
    public void Show(string message, Transform targetObject, Vector3? customOffset = null, float? customPush = null)
    {
        hasLegacyHealth = false;
        ShowCore(message, targetObject, customOffset, customPush, true);
    }

    private void ShowCore(string message, Transform targetObject, Vector3? customOffset, float? customPush, bool healthFromSwale)
    {
        if (canvas == null) return;

        if (targetObject == null)
        {
            Log("Show ignoré : cible nulle");
            Hide();
            return;
        }

        bool targetChanged = targetObject != target;
        bool newHover = targetChanged || !mainActive;
        if (targetChanged) SetTarget(targetObject);

        healthFromTarget = healthFromSwale;
        if (healthFromTarget) SyncHealthFromTarget();

        activeOffset = customOffset ?? offset;
        activePush = customPush ?? pushAway;

        // On ne réécrit le texte que s'il change (évite de reconstruire le mesh TMP à chaque frame)
        if (messageText != null && !string.Equals(message, lastMessage))
        {
            lastMessage = message;
            messageText.text = message;
        }

        // AJOUT : nouveau survol = délai et masquage auto repartent de zéro
        if (newHover)
        {
            mainStartTime = Time.unscaledTime;
            autoHidden = false;
            healthAtAutoHide = -1f;
        }

        bool snap = targetChanged || !visible || !canvas.activeSelf;

        mainActive = true;
        ApplyZones();
        EnsureCanvasActive();

        UpdatePlacement(snap);
        if (snap) Log($"Affiché sur {target.name}");
    }

    /// <summary>Ancienne API, conservée pour compatibilité. Affiche le tooltip avec une barre de vie optionnelle.</summary>
    public void AfficherTooltip(string message, float health, bool isSwale, Transform positionObjet,
        Vector3? customOffset = null, float? customReculCamera = null)
    {
        // Si la cible a un SwaleController, sa santé est lue en direct (valeur écrite par le SimulationManager).
        // Le paramètre health ne sert que de secours quand aucun SwaleController n'est trouvé.
        hasLegacyHealth = isSwale;
        legacyHealth = health;

        if (!isSwale) SetHealth(false, health);
        ShowCore(message, positionObjet, customOffset, customReculCamera, isSwale);
    }

    /// <summary>
    /// Affiche ou masque la barre de vie et met à jour sa valeur.
    /// value est exprimée sur l'échelle healthInputMax (100 par défaut), puis convertie en 0 à 100 pour la ProgressBar.
    /// </summary>
    public void SetHealth(bool show, float value)
    {
        if (healthBar == null) return;

        if (show)
        {
            if (float.IsNaN(value)) value = 0f;

            // Une valeur au dessus du max est écrêtée à 100% : c'est le signe d'une mauvaise échelle
            if (value > healthInputMax * 1.001f)
                Debug.LogWarning($"[TooltipManager] Health reçue = {value} mais Health Input Max = {healthInputMax}. La barre sera à 100%. Ajuste Health Input Max à l'échelle réelle de Health.", this);

            float percent = Mathf.Clamp01(value / healthInputMax) * 100f;

            // Valeur d'abord, activation ensuite : la barre ne repasse jamais par l'ancienne valeur
            if (!Mathf.Approximately(percent, lastHealthPercent) || !healthBar.gameObject.activeSelf)
            {
                lastHealthPercent = percent;
                healthBar.Value = percent;
                Log($"Health reçue = {value}, envoyée à la barre = {percent:F1}%");
            }
        }

        if (healthBar.gameObject.activeSelf != show) healthBar.gameObject.SetActive(show);
    }

    /// <summary>Masque la barre de vie pour qu'elle ne garde pas l'état de la cible précédente.</summary>
    private void ResetHealthBar()
    {
        if (healthBar != null && healthBar.gameObject.activeSelf) healthBar.gameObject.SetActive(false);
        lastHealthPercent = -1f;
    }

    /// <summary>Lit la santé du SwaleController de la cible courante et met la barre à jour. Sans SwaleController, la barre est masquée.</summary>
    private void SyncHealthFromTarget()
    {
        if (targetSwale != null) SetHealth(true, (float)targetSwale.Health);
        else if (hasLegacyHealth) SetHealth(true, legacyHealth);
        else SetHealth(false, 0f);
    }

    /// <summary>Masque le tooltip principal (avec fondu si activé). La zone d'infos reste affichée si elle est active.</summary>
    public void Hide()
    {
        if (!mainActive) return;

        mainActive = false;
        target = null;
        autoHidden = false;
        Log("Masqué");

        if (canvas == null) return;
        FinishSlotChange();
    }

    /// <summary>
    /// Masque le tooltip principal seulement si c'est bien cette cible qui l'affiche.
    /// Évite qu'un hoverExited tardif d'un objet masque le tooltip qu'un autre objet vient d'afficher.
    /// </summary>
    public void Hide(Transform onlyIfTarget)
    {
        if (onlyIfTarget != null && target != onlyIfTarget) return;
        Hide();
    }

    /// <summary>Ancienne API, conservée pour compatibilité.</summary>
    public void MasquerTooltip() => Hide();

    /// <summary>Ancienne API avec garde sur la cible (voir Hide(Transform)).</summary>
    public void MasquerTooltip(Transform onlyIfTarget) => Hide(onlyIfTarget);

    /// <summary>
    /// Affiche la zone d'infos dans le même panneau que le tooltip principal.
    /// Si le tooltip principal est actif, le panneau reste ancré sur sa cible.
    /// Sinon le panneau s'ancre sur la cible de l'info, avec l'offset et le recul donnés.
    /// </summary>
    public void ShowInfo(string message, Transform targetObject, Vector3? customOffset = null, float? customPush = null)
    {
        if (canvas == null) return;

        if (targetObject == null)
        {
            Log("ShowInfo ignoré : cible nulle");
            HideInfo();
            return;
        }

        if (infoText == null && !warnedNoInfoText)
        {
            warnedNoInfoText = true;
            Debug.LogWarning("[TooltipManager] Aucune zone d'infos assignée. Ajoute une zone de texte dans le prefab et assigne Info Text.", this);
        }

        bool wasVisible = visible;

        if (targetObject != infoTarget) SetInfoTarget(targetObject);

        infoActiveOffset = customOffset ?? offset;
        infoActivePush = customPush ?? pushAway;

        if (infoText != null && !string.Equals(message, lastInfoMessage))
        {
            lastInfoMessage = message;
            infoText.text = message;
        }

        bool snap = !wasVisible || !canvas.activeSelf;

        infoActive = true;
        ApplyZones();
        EnsureCanvasActive();

        Log($"ShowInfo sur {targetObject.name} : texte={(string.IsNullOrEmpty(message) ? "VIDE" : message)}, " +
            $"infoText={(infoText != null ? infoText.name : "NON ASSIGNE")}, " +
            $"zone active={(infoZone != null && infoZone.activeInHierarchy)}, manager={name}");

        UpdatePlacement(snap);
        if (snap) Log($"Infos affichées sur {infoTarget.name}");
    }

    /// <summary>Masque la zone d'infos. Si onlyIfTarget est donné, ne masque que si c'est cette cible qui l'affiche.</summary>
    public void HideInfo(Transform onlyIfTarget = null)
    {
        if (!infoActive) return;
        if (onlyIfTarget != null && infoTarget != onlyIfTarget) return;

        infoActive = false;
        infoTarget = null;
        Log("Infos masquées");

        if (canvas == null) return;
        FinishSlotChange();
    }

    private void EnsureCanvasActive()
    {
        if (canvas.activeSelf) return;

        // MODIFIE : reste à 0 tant que le délai de survol n'est pas écoulé (sinon flash d'une frame sans fondu)
        if (canvasGroup != null) canvasGroup.alpha = (fadeDuration > 0f || IsSuppressed()) ? 0f : 1f;
        canvas.SetActive(true);
    }

    /// <summary>
    /// Active ou désactive les zones selon les sources actives.
    /// Une zone n'est retirée que si le panneau reste affiché pour l'autre source : pendant un fondu de sortie, le contenu ne change pas.
    /// </summary>
    private void ApplyZones()
    {
        if (!visible) return;

        if (messageText != null) SetActiveIfNeeded(messageText.gameObject, mainActive);
        if (infoZone != null) SetActiveIfNeeded(infoZone, infoActive);
        if (!mainActive) ResetHealthBar();
    }

    private static void SetActiveIfNeeded(GameObject go, bool active)
    {
        if (go.activeSelf != active) go.SetActive(active);
    }

    /// <summary>Appelé après le retrait d'une source : met les zones à jour, ou masque le panneau si plus rien n'est actif.</summary>
    private void FinishSlotChange()
    {
        ApplyZones();

        if (!visible && (canvasGroup == null || fadeDuration <= 0f))
        {
            ResetHealthBar();
            canvas.SetActive(false);
        }
    }

    private Transform GetPlacementTarget()
    {
        return (mainActive && target != null) ? target : infoTarget;
    }

    // ------------------------------------------------------------------
    // AJOUT : Discrétion
    // ------------------------------------------------------------------
    /// <summary>
    /// Vrai quand le tooltip principal est actif mais ne doit pas être montré :
    /// délai de survol pas encore écoulé, masquage automatique, ou joueur au dessus de la noue.
    /// La zone d'infos (VRHoverObjetSimple) n'est jamais concernée : si elle est active, le panneau reste visible.
    /// </summary>
    private bool IsSuppressed()
    {
        if (!mainActive || infoActive) return false;
        if (showDelay > 0f && Time.unscaledTime - mainStartTime < showDelay) return true;
        if (autoHidden) return true;
        if (hideWhenPlayerAboveTarget && playerAboveTarget) return true;
        return false;
    }

    /// <summary>Gère le masquage automatique et la réapparition quand la vie change.</summary>
    private void UpdateAutoHide()
    {
        if (!mainActive || autoHideAfter <= 0f) return;

        if (!autoHidden)
        {
            if (Time.unscaledTime - mainStartTime >= showDelay + autoHideAfter)
            {
                autoHidden = true;
                healthAtAutoHide = lastHealthPercent;
                Log("Masquage automatique");
            }
            return;
        }

        // Réapparition immédiate (sans délai) si la vie a assez changé depuis le masquage
        if (reshowOnHealthChange > 0f && healthAtAutoHide >= 0f && lastHealthPercent >= 0f
            && Mathf.Abs(lastHealthPercent - healthAtAutoHide) >= reshowOnHealthChange)
        {
            autoHidden = false;
            healthAtAutoHide = -1f;
            mainStartTime = Time.unscaledTime - showDelay;
            Log($"Réaffiché : la vie a changé ({lastHealthPercent:F0}%)");
        }
    }

    // ------------------------------------------------------------------
    // Cycle de vie Unity
    // ------------------------------------------------------------------
    private void Reset()
    {
        FindReferences();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning($"[TooltipManager] Doublon détecté : \"{name}\" est détruit, le manager conservé est \"{Instance.name}\". Vérifie que Info Text est assigné sur celui qui est conservé.", this);
            Destroy(gameObject);
            return;
        }

        Instance = this;
        baseScale = transform.localScale;

        FindReferences();
        SetupFade();
        HideImmediate();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // LateUpdate : après les mouvements du joueur et de la caméra, donc pas de décalage visuel
    private void LateUpdate()
    {
        if (canvas == null || !canvas.activeSelf) return;

        // Cibles détruites entre-temps
        if (mainActive && target == null) Hide();
        if (infoActive && infoTarget == null) HideInfo();

        if (visible)
        {
            UpdatePlacement(false);
            if (mainActive && healthFromTarget) SyncHealthFromTarget();
            UpdateAutoHide();
        }

        UpdateFade();
    }

    // ------------------------------------------------------------------
    // Placement
    // ------------------------------------------------------------------
    private void UpdatePlacement(bool snap)
    {
        Camera cam = GetCamera();
        bool useMain = mainActive && target != null;
        Transform placed = useMain ? target : infoTarget;
        if (cam == null || placed == null) return;

        // Quand la source d'ancrage change (info seule vers tooltip principal ou l'inverse), on saute à la nouvelle position
        if (useMain != placedOnMain)
        {
            snap = true;
            placedOnMain = useMain;
        }

        Vector3 camPos = cam.transform.position;
        Vector3 anchor = useMain
            ? ComputeAnchor(target, targetCollider, targetRenderer, camPos)
            : ComputeAnchor(infoTarget, infoCollider, infoRenderer, camPos);
        lastAnchor = anchor;

        // AJOUT : joueur au dessus de la noue = point d'ancrage presque à la verticale de la tête
        Vector3 flatToAnchor = anchor - camPos;
        flatToAnchor.y = 0f;
        playerAboveTarget = flatToAnchor.sqrMagnitude < playerAboveRadius * playerAboveRadius;

        Vector3 wanted = WorldPanelPlacement.OffsetFromAnchor(
            anchor, useMain ? activeOffset : infoActiveOffset, useMain ? activePush : infoActivePush, camPos, cam.transform.forward);

        // Le tooltip recule (sans monter) si le joueur est trop près ou si le tooltip est trop haut
        wanted = WorldPanelPlacement.KeepComfortable(
            wanted, camPos, cam.transform.forward,
            minDistanceFromCamera, maxElevationAngle, maxDistanceFromCamera);

        if (snap || followSmoothTime <= 0f)
        {
            transform.position = wanted;
            velocity = Vector3.zero;
        }
        else
        {
            transform.position = Vector3.SmoothDamp(
                transform.position, wanted, ref velocity, followSmoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
        }

        // Le panneau regarde la caméra, rotation limitée à l'axe Y
        Vector3 look = transform.position - camPos;
        look.y = 0f;
        if (look.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(look);

        // Masqué tant qu'il est superposé au menu radial ouvert
        hiddenByRadialMenu = hideWhenOverlappingRadialMenu
            && RadialMenuAnchor.OverlapsOpenMenu(transform.position, radialMenuClearance);

        float dist = Vector3.Distance(camPos, transform.position);
        if (scaleWithDistance)
        {
            float k = Mathf.Clamp(dist / referenceDistance, minScale, maxScale);
            transform.localScale = baseScale * k;
        }
        else if (shrinkWhenClose)
        {
            // AJOUT : plus petit quand il est proche, jamais plus grand que la taille du prefab
            float k = Mathf.Clamp(dist / referenceDistance, Mathf.Min(minScale, 1f), 1f);
            transform.localScale = baseScale * k;
        }
    }

    private Vector3 ComputeAnchor(Transform t, Collider col, Renderer rend, Vector3 camPos)
    {
        return WorldPanelPlacement.ComputeAnchor(
            t, col, rend, camPos, anchorMode == AnchorMode.TopOfBounds);
    }

    private void SetTarget(Transform newTarget)
    {
        target = newTarget;
        targetCollider = newTarget.GetComponentInChildren<Collider>();
        targetRenderer = targetCollider == null ? newTarget.GetComponentInChildren<Renderer>() : null;
        velocity = Vector3.zero;

        // SwaleController de la noue (sur l'objet visé, un parent ou un enfant).
        // Priorité à celui qui a un swaleId numéroté (nbss_areaN / filter_mediaN) : c'est lui que GAMA met à jour.
        targetSwale = SwaleController.TrouverPour(newTarget);
        Log(targetSwale != null
            ? $"SwaleController trouvé : {targetSwale.swaleId} sur \"{targetSwale.name}\" (Health = {targetSwale.Health})"
            : $"Pas de SwaleController sur {newTarget.name}");
    }

    private void SetInfoTarget(Transform newTarget)
    {
        infoTarget = newTarget;
        infoCollider = newTarget.GetComponentInChildren<Collider>();
        infoRenderer = infoCollider == null ? newTarget.GetComponentInChildren<Renderer>() : null;
        velocity = Vector3.zero;
    }

    // ------------------------------------------------------------------
    // Fondu
    // ------------------------------------------------------------------
    private void SetupFade()
    {
        // Le CanvasGroup est toujours créé, il sert aussi à masquer le tooltip sans désactiver le canvas
        if (canvas == null || canvasGroup != null) return;

        canvasGroup = canvas.AddComponent<CanvasGroup>();
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false; // le tooltip ne bloque jamais les clics
    }

    private void UpdateFade()
    {
        if (canvasGroup == null) return;

        // MODIFIE : invisible aussi pendant le délai de survol, après le masquage auto, et quand le joueur est au dessus de la noue
        float targetAlpha = (visible && !hiddenByRadialMenu && !IsSuppressed()) ? 1f : 0f;

        if (Mathf.Approximately(canvasGroup.alpha, targetAlpha))
        {
            if (!visible)
            {
                ResetHealthBar();
                canvas.SetActive(false);
            }
            return;
        }

        canvasGroup.alpha = fadeDuration > 0f
            ? Mathf.MoveTowards(canvasGroup.alpha, targetAlpha, Time.unscaledDeltaTime / fadeDuration)
            : targetAlpha;
    }

    private void HideImmediate()
    {
        mainActive = false;
        infoActive = false;
        target = null;
        infoTarget = null;
        autoHidden = false;
        ResetHealthBar();
        if (canvas != null) canvas.SetActive(false);
    }

    // ------------------------------------------------------------------
    // Utilitaires
    // ------------------------------------------------------------------
    private Camera GetCamera()
    {
        if (playerCamera != null) return playerCamera;

        if (cachedMain == null) cachedMain = Camera.main;
        if (cachedMain == null) Log("Aucune caméra trouvée (assigne Player Camera ou tague une caméra MainCamera)");
        return cachedMain;
    }

    private void FindReferences()
    {
        if (canvas == null)
        {
            Canvas c = GetComponentInChildren<Canvas>(true);
            if (c != null) canvas = c.gameObject;
        }

        if (infoZone == null && infoText != null) infoZone = infoText.gameObject;
        if (infoText == null && infoZone != null) infoText = infoZone.GetComponentInChildren<TMP_Text>(true);

        // Le texte principal est le premier TMP_Text qui n'est pas dans la zone d'infos
        if (messageText == null && canvas != null)
        {
            foreach (TMP_Text t in canvas.GetComponentsInChildren<TMP_Text>(true))
            {
                if (infoZone != null && t.transform.IsChildOf(infoZone.transform)) continue;
                messageText = t;
                break;
            }
        }
        if (healthBar == null) healthBar = GetComponentInChildren<ProgressBar>(true);
        if (canvasGroup == null && canvas != null) canvasGroup = canvas.GetComponent<CanvasGroup>();

        if (canvas == null)
            Debug.LogWarning("[TooltipManager] Canvas introuvable. Assigne-le ou crée un Canvas enfant.", this);
        if (messageText == null)
            Debug.LogWarning("[TooltipManager] Texte TMP introuvable. Assigne-le dans l'inspecteur.", this);
    }

    private void Log(string message)
    {
        if (debug) Debug.Log($"[TooltipManager] {message}", this);
    }

    // ------------------------------------------------------------------
    // Debug
    // ------------------------------------------------------------------
    private void OnDrawGizmos()
    {
        if (!debug || !Application.isPlaying || !visible || GetPlacementTarget() == null) return;

        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(lastAnchor, 0.05f);   // point d'ancrage sur l'objet

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, 0.05f); // position du tooltip
        Gizmos.DrawLine(lastAnchor, transform.position);
    }

    [ContextMenu("Debug: Afficher sur la cible de test")]
    private void DebugShow()
    {
        if (!Application.isPlaying) { Debug.Log("[TooltipManager] Disponible uniquement en Play mode.", this); return; }
        if (debugTarget == null) { Debug.LogWarning("[TooltipManager] Assigne Debug Target.", this); return; }
        Show("Tooltip de test", debugTarget);
    }

    [ContextMenu("Debug: Masquer")]
    private void DebugHide() => Hide();

    [ContextMenu("Debug: Afficher l'état")]
    private void DebugPrintState()
    {
        Debug.Log(
            $"[TooltipManager] visible={visible} affiché={IsVisible} cible={(target != null ? target.name : "aucune")} " +
            $"délai={(mainActive && Time.unscaledTime - mainStartTime < showDelay)} masquéAuto={autoHidden} joueurAuDessus={playerAboveTarget} " +
            $"canvas={(canvas != null)} texte={(messageText != null)} barre={(healthBar != null)} " +
            $"fondu={(canvasGroup != null)} camera={(GetCamera() != null)} " +
            $"infoText={(infoText != null)} infoActif={infoActive} infoCible={(infoTarget != null ? infoTarget.name : "aucune")}", this);
    }
}
