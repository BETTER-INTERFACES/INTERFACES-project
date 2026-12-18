using System.Collections.Generic;
using TMPro;
using Unity.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

/// <summary>
/// Étiquette discrète qui indique ce que le rayon survole (média filtrant, noue, déchets...).
/// Elle remplace aussi l'ancien panneau TooltipManager : vie de la noue et messages d'information y sont regroupés.
///
/// Contenu, de haut en bas :
/// 1. Pastille de couleur + nom de la catégorie (« Noue », « Média filtrant »...).
/// 2. Vie de la noue (barre + pourcentage), seulement pour la noue et le média filtrant.
///    Lue en direct sur le SwaleController de la noue. Quand elle change pendant le survol,
///    la barre glisse vers la nouvelle valeur avec un bref flash (vert si elle monte, rouge si elle baisse).
/// 3. Scénario 1 : ce que fait le clic sur le média filtrant et les sédiments (« Clic : menu d'actions »...).
/// 4. Message d'information d'un VRHoverObjetSimple placé sur l'objet survolé (ex : panneau du scénario 0).
///    Un objet sans catégorie mais avec un VRHoverObjetSimple affiche seulement ce message.
///
/// Principe :
/// - Rien à brancher sur les objets : chaque frame, le script lit ce que survolent les NearFarInteractor
///   (interactablesHovered) et les PassThroughHoverZone, puis reconnaît la catégorie de l'objet
///   avec les mêmes règles que SimulationManagerInteraction (tags, SwaleController, WastePile, SedimentPile, RemoveObjects).
/// - L'étiquette se place juste à côté du point visé par le rayon, à droite du pointeur,
///   avec une taille apparente constante. Elle ne bloque aucun rayon (pas de GraphicRaycaster).
/// - Elle s'affiche pendant les scénarios 0 (tutoriel), 1 et 2, et s'efface quand le menu radial est ouvert.
/// - Le composant HoverLabel (optionnel) permet de changer le texte d'un objet ou de masquer l'indicateur.
///
/// Mise en place : ajouter ce script sur un GameObject vide de la scène, toujours actif. L'étiquette est créée au lancement.
/// </summary>
[DisallowMultipleComponent]
public class HoverIndicator : MonoBehaviour
{
    // Identifiants des catégories reconnues automatiquement
    public const string IdFilterMedia = "filter_media";
    public const string IdNbssArea = "nbss_area";
    public const string IdTrash = "trash";
    public const string IdWeeds = "weeds";
    public const string IdSediments = "sediments";

    [System.Serializable]
    public class Category
    {
        [Tooltip("Identifiant interne, ne pas modifier : filter_media, nbss_area, trash, weeds, sediments.")]
        public string id;
        [Tooltip("Texte affiché.")]
        public string label;
        [Tooltip("Clé du LocalizationManager. Prioritaire sur Label si renseignée.")]
        public string localizationKey;
        [Tooltip("Couleur de la pastille.")]
        public Color color = Color.white;
        [Tooltip("Décoché : pas d'indicateur pour cette catégorie.")]
        public bool enabled = true;

        // AJOUT : type reconnu affiché sous un nom personnalisé (HoverLabel), ex : « Média filtrant » sous « Noue d'infiltration »
        [System.NonSerialized] public string subtitle;

        public Category() { }

        public Category(string id, string label, Color color)
        {
            this.id = id;
            this.label = label;
            this.color = color;
        }
    }

    public static HoverIndicator Instance { get; private set; }

    // ------------------------------------------------------------------
    // Catégories
    // ------------------------------------------------------------------
    [Header("Catégories")]
    [SerializeField]
    private List<Category> categories = new List<Category>
    {
        new Category(IdFilterMedia, "Média filtrant", new Color(0.90f, 0.75f, 0.45f)),
        new Category(IdNbssArea, "Noue", new Color(0.45f, 0.80f, 0.55f)),
        new Category(IdTrash, "Déchets", new Color(0.95f, 0.50f, 0.40f)),
        new Category(IdWeeds, "Mauvaises herbes", new Color(0.65f, 0.85f, 0.30f)),
        new Category(IdSediments, "Sédiments", new Color(0.75f, 0.60f, 0.45f)),
    };

    // ------------------------------------------------------------------
    // AJOUT : Vie de la noue (remplace la barre de vie de TooltipManager)
    // ------------------------------------------------------------------
    [Header("Vie de la noue")]
    [Tooltip("Affiche la vie sous le nom quand on survole une noue ou un média filtrant.")]
    [SerializeField] private bool showHealth = true;

    [Tooltip("Valeur maximale de SwaleController.Health. 100 si Health va de 0 à 100, 1 si elle va de 0 à 1.")]
    [SerializeField, Min(0.0001f)] private float healthMax = 100f;

    [Tooltip("Largeur de la barre (unités du canvas, le nom fait 40 de haut).")]
    [SerializeField, Min(20f)] private float healthBarWidth = 200f;

    [Tooltip("Hauteur de la barre (unités du canvas).")]
    [SerializeField, Min(2f)] private float healthBarHeight = 12f;

    [Header("Vie : visuel de la barre")]
    [Tooltip("Sprite du fond de la barre. Vide = rectangle. Avec des bordures (Sprite Editor), il est découpé en 9-slice et ne se déforme pas.")]
    [SerializeField] private Sprite healthBarBackgroundSprite;

    [Tooltip("Sprite du remplissage. Vide = même sprite que le fond.")]
    [SerializeField] private Sprite healthBarFillSprite;

    [Tooltip("Stretch : le remplissage rétrécit (avec un sprite 9-slice, les bouts arrondis restent ronds).\nFilled : le remplissage garde sa taille et il est rogné (aucune déformation du sprite).")]
    [SerializeField] private HealthFillMode healthFillMode = HealthFillMode.Stretch;

    [Tooltip("Arrondi des sprites 9-slice : plus grand = coins plus petits.")]
    [SerializeField, Min(0.01f)] private float healthBarPixelsPerUnitMultiplier = 1f;

    [Tooltip("Marge intérieure entre le fond et le remplissage (unités du canvas). 0 = le remplissage touche les bords.")]
    [SerializeField, Min(0f)] private float healthBarInnerPadding = 0f;

    public enum HealthFillMode { Stretch, Filled }

    [SerializeField] private Color healthLowColor = new Color(0.90f, 0.30f, 0.25f);
    [SerializeField] private Color healthMidColor = new Color(0.95f, 0.75f, 0.25f);
    [SerializeField] private Color healthHighColor = new Color(0.40f, 0.85f, 0.45f);
    [SerializeField] private Color healthBackgroundColor = new Color(1f, 1f, 1f, 0.15f);

    [Header("Vie : retour visuel quand elle change")]
    [Tooltip("Durée (secondes) du glissement de la barre vers la nouvelle valeur.")]
    [SerializeField, Min(0.01f)] private float healthSlideTime = 0.35f;

    [Tooltip("Écart minimal (points sur 100) pour déclencher le flash.")]
    [SerializeField, Min(0f)] private float healthFlashThreshold = 1f;

    [Tooltip("Durée du flash (secondes).")]
    [SerializeField, Min(0.01f)] private float healthFlashDuration = 0.6f;

    [Tooltip("Agrandissement de la barre au début du flash (0.15 = +15 %).")]
    [SerializeField, Range(0f, 0.5f)] private float healthFlashPulse = 0.15f;

    [SerializeField] private Color healthUpFlashColor = new Color(0.75f, 1f, 0.75f);
    [SerializeField] private Color healthDownFlashColor = new Color(1f, 0.35f, 0.30f);

    // ------------------------------------------------------------------
    // Indication d'action (scénario 1 : curage)
    // ------------------------------------------------------------------
    [Header("Indication d'action (scénario 1)")]
    [Tooltip("Ajoute une ligne sous le média filtrant et les sédiments pour dire ce que fait le clic.")]
    [SerializeField] private bool showCurageHint = true;

    [Tooltip("Phase d'action, il reste des actions.")]
    [SerializeField] private string curageHint = "Clic : menu d'actions";

    [Tooltip("Phase d'observation. Vide = pas de ligne.")]
    [SerializeField] private string curageHintObservation = "Curage en phase d'action";

    [Tooltip("Phase d'action, plus d'action disponible. Vide = pas de ligne.")]
    [SerializeField] private string curageHintQuota = "Plus d'action disponible";

    [Tooltip("Couleur de l'indication quand le clic est possible (même orange que la phase d'action).")]
    [SerializeField] private Color curageHintColor = new Color(1f, 0.7f, 0.3f);

    [Tooltip("Couleur de l'indication quand le clic n'est pas possible.")]
    [SerializeField] private Color curageHintInactiveColor = new Color(0.78f, 0.78f, 0.78f, 0.85f);

    [Tooltip("Taille de l'indication par rapport au nom (pourcentage).")]
    [SerializeField, Range(40, 100)] private int curageHintSizePercent = 72;

    // ------------------------------------------------------------------
    // AJOUT : Messages d'information (VRHoverObjetSimple)
    // ------------------------------------------------------------------
    [Header("Messages d'information (VRHoverObjetSimple)")]
    [Tooltip("Affiche le message du VRHoverObjetSimple de l'objet survolé sous l'étiquette.")]
    [SerializeField] private bool showInfoMessages = true;

    [Tooltip("Largeur maximale du message (unités du canvas). Au delà, le texte passe à la ligne.")]
    [SerializeField, Min(100f)] private float infoMaxWidth = 560f;

    [Tooltip("Taille du message par rapport au nom (pourcentage).")]
    [SerializeField, Range(40, 100)] private int infoSizePercent = 72;

    [SerializeField] private Color infoColor = new Color(0.92f, 0.92f, 0.92f, 0.95f);

    // ------------------------------------------------------------------
    // Conditions d'affichage
    // ------------------------------------------------------------------
    [Header("Quand afficher")]
    [Tooltip("N'affiche l'indicateur que pendant les scénarios 0 (tutoriel), 1 et 2, comme le feedback de survol (SimulationManagerInteraction.SurvolActif).")]
    [SerializeField] private bool onlyDuringScenarios = true;

    [Tooltip("Masque l'indicateur tant que le menu radial est ouvert.")]
    [SerializeField] private bool hideWhenRadialMenuOpen = true;

    [Tooltip("Temps de survol (secondes) avant l'apparition. Évite le clignotement quand le rayon balaie la scène.")]
    [SerializeField, Min(0f)] private float showDelay = 0.12f;

    [Tooltip("Temps (secondes) pendant lequel l'étiquette reste après la fin du survol. Évite les coupures sur les bords des objets.")]
    [SerializeField, Min(0f)] private float hideGrace = 0.08f;

    [Tooltip("Durée du fondu en secondes.")]
    [SerializeField, Min(0f)] private float fadeDuration = 0.12f;

    // ------------------------------------------------------------------
    // Placement
    // ------------------------------------------------------------------
    [Header("Placement")]
    [Tooltip("Laisser vide pour utiliser Camera.main.")]
    [SerializeField] private Camera playerCamera;

    [Tooltip("Décalage angulaire (degrés) depuis le point visé : X vers la droite, Y vers le haut. L'étiquette ne couvre jamais le pointeur.")]
    [SerializeField] private Vector2 angularOffset = new Vector2(1.5f, 1.2f);

    [Tooltip("Part de la distance caméra / point visé dont l'étiquette est rapprochée de la caméra, pour ne pas rentrer dans l'objet.")]
    [SerializeField, Range(0f, 0.5f)] private float pullTowardCamera = 0.12f;

    [Tooltip("Distance minimale entre la caméra et l'étiquette (mètres).")]
    [SerializeField, Min(0.05f)] private float minDistance = 0.35f;

    [Tooltip("Lissage du déplacement en secondes. 0 = suit instantanément.")]
    [SerializeField, Min(0f)] private float followSmoothTime = 0.04f;

    // ------------------------------------------------------------------
    // Apparence
    // ------------------------------------------------------------------
    [Header("Apparence")]
    [Tooltip("Hauteur apparente du nom, en degrés de champ de vision. Constante quelle que soit la distance.")]
    [SerializeField, Range(0.3f, 5f)] private float textAngularHeight = 1.3f;

    [SerializeField] private Color textColor = new Color(1f, 1f, 1f, 0.95f);
    [SerializeField] private Color backgroundColor = new Color(0.06f, 0.08f, 0.10f, 0.70f);

    [Tooltip("Optionnel : sprite arrondi (9-slice) pour le fond et la barre de vie. Vide = rectangle.")]
    [SerializeField] private Sprite backgroundSprite;

    [Tooltip("Optionnel : sprite rond pour la pastille de couleur. Vide = petit carré.")]
    [SerializeField] private Sprite dotSprite;

    [Tooltip("Optionnel : police TMP. Vide = police par défaut de TMP.")]
    [SerializeField] private TMP_FontAsset font;

    [Tooltip("Affiche la pastille de couleur de la catégorie à gauche du nom.")]
    [SerializeField] private bool showColorDot = true;

    [Tooltip("Quand un HoverLabel donne un nom (ex : « Noue d'infiltration »), affiche aussi le type reconnu en dessous (« Noue » ou « Média filtrant »).")]
    [SerializeField] private bool showTypeUnderCustomLabel = true;

    [Tooltip("Taille du type par rapport au nom (pourcentage).")]
    [SerializeField, Range(40, 100)] private int typeSizePercent = 62;

    // ------------------------------------------------------------------
    // AJOUT : Rendu par dessus la scène
    // ------------------------------------------------------------------
    [Header("Rendu")]
    [Tooltip("Layer de l'étiquette et de tous ses éléments. Vide = layer de ce GameObject.")]
    [SerializeField] private string labelLayerName = "UI";

    [Tooltip("Dessine l'étiquette par dessus tout le reste (test de profondeur désactivé), même si elle rentre dans un objet.")]
    [SerializeField] private bool renderOnTop = true;

    [Tooltip("Render queue des matériaux quand Render On Top est coché (4000 = Overlay).")]
    [SerializeField] private int onTopRenderQueue = 4000;

    // ------------------------------------------------------------------
    // Divers
    // ------------------------------------------------------------------
    [Header("Divers")]
    [Tooltip("Délai (secondes) entre deux recherches des rayons et des zones dans la scène.")]
    [SerializeField, Min(0.1f)] private float refreshInterval = 1f;

    [SerializeField] private bool debug = false;

    // Taille du nom en unités du canvas (la taille réelle vient de l'échelle)
    private const float FontSize = 40f;

    // ------------------------------------------------------------------
    // État interne
    // ------------------------------------------------------------------
    private CurveInteractionCaster[] casters = new CurveInteractionCaster[0];
    private NearFarInteractor[] casterInteractors = new NearFarInteractor[0];
    private PassThroughHoverZone[] zones = new PassThroughHoverZone[0];
    private float nextRefreshTime;

    // Éléments de l'étiquette
    private GameObject labelRoot;
    private CanvasGroup group;
    private GameObject titleRow;
    private TextMeshProUGUI text;
    private TextMeshProUGUI typeText;
    private Image dot;
    private Material onTopImageMaterial;
    private readonly List<Material> createdMaterials = new List<Material>();
    private GameObject healthRow;
    private RectTransform healthBarRect;
    private RectTransform healthFillRect;
    private Image healthFill;
    private TextMeshProUGUI healthText;
    private TextMeshProUGUI hintText;
    private TextMeshProUGUI infoText;
    private LayoutElement infoLayout;

    private Camera cachedMain;
    private Transform shownTarget;      // objet dont l'étiquette est affichée
    private Transform pendingTarget;    // objet survolé, en attente du délai d'apparition
    private float pendingSince;
    private float lastSeenTime;
    private Vector3 lastHitPoint;
    private Vector3 velocity;
    private bool wantVisible;

    private readonly Category customCategory = new Category("custom", "", Color.white);

    // Contenu affiché
    private string shownLabel = "";
    private string shownCategoryId;
    private SedimentPile.EtatCurage shownEtat = SedimentPile.EtatCurage.Aucun;
    private VRHoverObjetSimple shownInfo;
    private string shownInfoMessage;
    private readonly List<Collider> colliderBuffer = new List<Collider>();

    // Vie
    private Transform healthSource;     // objet dont la vie est affichée (null = pas de vie)
    private SwaleController healthSwale;
    private int healthIndex = -1;
    private bool healthSnap;
    private float healthTarget;         // 0 à 1
    private float healthShown;          // 0 à 1, glisse vers healthTarget
    private float healthVelocity;
    private int healthShownPercent = -1;
    private float healthFlashStart = -100f;
    private bool healthFlashUp;
    private bool warnedHealthScale;

    // ------------------------------------------------------------------
    // Cycle de vie
    // ------------------------------------------------------------------
    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning($"[HoverIndicator] Doublon détecté : \"{name}\" est désactivé, \"{Instance.name}\" est conservé.", this);
            enabled = false;
            return;
        }

        Instance = this;
        BuildLabel();
        SetAlpha(0f);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (labelRoot != null) Destroy(labelRoot);
        foreach (Material m in createdMaterials) if (m != null) Destroy(m);
        createdMaterials.Clear();
    }

    private void OnDisable()
    {
        shownTarget = null;
        pendingTarget = null;
        wantVisible = false;
        SetAlpha(0f);
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime >= nextRefreshTime)
        {
            RefreshReferences();
            nextRefreshTime = Time.unscaledTime + refreshInterval;
        }

        Transform hovered = null;
        Category category = null;
        VRHoverObjetSimple info = null;
        Vector3 hitPoint = Vector3.zero;

        if (CanShow())
            FindHovered(out hovered, out category, out info, out hitPoint);

        float now = Time.unscaledTime;

        if (hovered != null)
        {
            lastSeenTime = now;
            lastHitPoint = hitPoint;

            if (hovered == shownTarget)
            {
                wantVisible = true;
                shownInfo = info;
            }
            else
            {
                if (hovered != pendingTarget)
                {
                    pendingTarget = hovered;
                    pendingSince = now;
                }

                if (now - pendingSince >= showDelay)
                {
                    bool snap = shownTarget == null || group.alpha <= 0.01f;
                    shownTarget = hovered;
                    pendingTarget = null;
                    ApplyContent(hovered, category, info);
                    wantVisible = true;
                    UpdatePlacement(snap);
                    Log($"Survol : {hovered.name} ({(category != null ? category.id : "info seule")})");
                }
            }
        }
        else
        {
            pendingTarget = null;
            if (shownTarget != null && now - lastSeenTime > hideGrace)
            {
                Log($"Fin du survol : {shownTarget.name}");
                shownTarget = null;
                wantVisible = false;
            }
        }

        if (shownTarget != null)
        {
            UpdatePlacement(false);
            RefreshActionHint(false); // la phase peut changer pendant le survol
            RefreshInfo(false);
            UpdateHealth();           // la vie peut changer pendant le survol
        }
        UpdateFade();
    }

    // ------------------------------------------------------------------
    // Détection
    // ------------------------------------------------------------------
    private bool CanShow()
    {
        if (onlyDuringScenarios && !SimulationManagerInteraction.SurvolActif)
            return false;

        if (hideWhenRadialMenuOpen)
        {
            if (UIManager.Instance != null && UIManager.Instance.IsRadialMenuOpen) return false;
            if (RadialMenuAnchor.Active != null && RadialMenuAnchor.Active.IsOpen) return false;
        }

        return true;
    }

    private void RefreshReferences()
    {
        casters = FindObjectsByType<CurveInteractionCaster>(FindObjectsSortMode.None);
        casterInteractors = new NearFarInteractor[casters.Length];
        for (int i = 0; i < casters.Length; i++)
            casterInteractors[i] = casters[i] != null ? casters[i].GetComponentInParent<NearFarInteractor>() : null;

        zones = FindObjectsByType<PassThroughHoverZone>(FindObjectsSortMode.None);
    }

    /// <summary>
    /// Cherche l'objet survolé qui a une catégorie ou un message d'information :
    /// interactables d'abord, zones pass-through ensuite.
    /// </summary>
    private bool FindHovered(out Transform hovered, out Category category, out VRHoverObjetSimple info, out Vector3 hitPoint)
    {
        hovered = null;
        category = null;
        info = null;
        hitPoint = Vector3.zero;

        // 1. Interactables survolés par un NearFarInteractor (filtre, déchets, sédiments, panneaux...)
        for (int i = 0; i < casters.Length; i++)
        {
            NearFarInteractor interactor = casterInteractors[i];
            if (interactor == null || !interactor.isActiveAndEnabled || !interactor.hasHover) continue;

            List<IXRHoverInteractable> list = interactor.interactablesHovered;
            for (int h = 0; h < list.Count; h++)
            {
                IXRHoverInteractable interactable = list[h];
                Object asObject = interactable as Object;
                if (interactable == null || asObject == null) continue;

                Transform t = interactable.transform;
                if (IsHidden(t.gameObject)) continue;

                Category c = Resolve(t.gameObject);
                VRHoverObjetSimple inf = showInfoMessages ? VRHoverObjetSimple.TrouverPour(asObject) : null;
                if (c == null && inf == null) continue;

                hovered = t;
                category = c;
                info = inf;
                hitPoint = ComputeHitPoint(casters[i], t, interactable as XRBaseInteractable);
                return true;
            }
        }

        // 2. Zones pass-through (nbss_area) : leur survol est calculé par la zone elle-même
        for (int z = 0; z < zones.Length; z++)
        {
            PassThroughHoverZone zone = zones[z];
            if (zone == null || !zone.isActiveAndEnabled || !zone.IsHovered) continue;
            if (IsHidden(zone.gameObject)) continue;

            Category c = Resolve(zone.gameObject);
            VRHoverObjetSimple inf = showInfoMessages ? VRHoverObjetSimple.TrouverPour(zone) : null;
            if (c == null && inf == null) continue;

            hovered = zone.transform;
            category = c;
            info = inf;
            hitPoint = ComputeZoneHitPoint(zone);
            return true;
        }

        return false;
    }

    /// <summary>Vrai si un HoverLabel demande de masquer l'indicateur sur cet objet (ni nom, ni vie, ni message).</summary>
    private static bool IsHidden(GameObject go)
    {
        HoverLabel custom = go.GetComponentInParent<HoverLabel>(true);
        return custom != null && custom.hideIndicator;
    }

    /// <summary>Catégorie d'un objet, avec les mêmes règles que SimulationManagerInteraction. Null = pas de nom à afficher.</summary>
    private Category Resolve(GameObject go)
    {
        HoverLabel custom = go.GetComponentInParent<HoverLabel>(true);
        Category auto = ResolveAuto(go);

        if (custom != null)
        {
            if (custom.hideIndicator) return null;

            bool hasText = !string.IsNullOrEmpty(custom.label) || !string.IsNullOrEmpty(custom.localizationKey);
            if (!hasText && auto == null) return null;

            customCategory.id = auto != null ? auto.id : "custom";
            customCategory.label = hasText ? custom.label : auto.label;
            customCategory.localizationKey = hasText ? custom.localizationKey : auto.localizationKey;
            customCategory.color = custom.overrideColor ? custom.color : (auto != null ? auto.color : Color.white);
            customCategory.enabled = true;
            // AJOUT : nom personnalisé + catégorie reconnue = on garde le type en sous-titre
            customCategory.subtitle = (hasText && auto != null) ? LabelOf(auto) : null;
            return customCategory;
        }

        return auto;
    }

    /// <summary>Texte d'une catégorie, traduit si une clé de localisation est renseignée.</summary>
    private static string LabelOf(Category category)
    {
        string label = category.label;
        if (!string.IsNullOrEmpty(category.localizationKey) && LocalizationManager.Instance != null)
            label = LocalizationManager.Instance.GetLocalizedValue(category.localizationKey);
        return label ?? "";
    }

    private Category ResolveAuto(GameObject go)
    {
        // Sédiments au fond d'une noue : à tester avant les noues (leur SwaleController parent est celui de la zone)
        if (go.GetComponentInParent<SedimentPile>(true) != null) return Get(IdSediments);

        if (go.CompareTag("weeds")) return Get(IdWeeds);
        if (go.CompareTag("trash")) return Get(IdTrash);
        if (go.GetComponentInParent<WastePile>(true) != null) return Get(IdTrash);
        if (go.GetComponentInParent<RemoveObjects>(true) != null) return Get(IdTrash); // déchet du tutoriel (scénario 0)

        if (go.CompareTag("filter_media")) return Get(IdFilterMedia);
        if (go.CompareTag("nbss_area")) return Get(IdNbssArea);

        SwaleController sc = go.GetComponentInParent<SwaleController>();
        if (sc != null && !string.IsNullOrEmpty(sc.swaleId))
        {
            string id = sc.swaleId.ToLowerInvariant();
            if (id.StartsWith("filter_media")) return Get(IdFilterMedia);
            if (id.StartsWith("nbss_area")) return Get(IdNbssArea);
        }

        return null;
    }

    private Category Get(string id)
    {
        for (int i = 0; i < categories.Count; i++)
        {
            Category c = categories[i];
            if (c != null && c.id == id) return c.enabled ? c : null;
        }
        return null;
    }

    // ------------------------------------------------------------------
    // Point visé
    // ------------------------------------------------------------------
    private Vector3 ComputeHitPoint(CurveInteractionCaster caster, Transform target, XRBaseInteractable interactable)
    {
        colliderBuffer.Clear();
        if (interactable != null && interactable.colliders != null && interactable.colliders.Count > 0)
            colliderBuffer.AddRange(interactable.colliders);
        else
            target.GetComponentsInChildren(false, colliderBuffer);

        if (TryRaycastCurve(caster, colliderBuffer, out Vector3 point)) return point;

        // Survol de près (main proche de l'objet) : point de l'objet le plus proche de la main
        Vector3 from = caster != null ? caster.transform.position : target.position;
        for (int i = 0; i < colliderBuffer.Count; i++)
        {
            Collider col = colliderBuffer[i];
            if (col != null && col.enabled && !(col is MeshCollider mc && !mc.convex))
                return col.ClosestPoint(from);
        }

        return colliderBuffer.Count > 0 && colliderBuffer[0] != null ? colliderBuffer[0].bounds.center : target.position;
    }

    private Vector3 ComputeZoneHitPoint(PassThroughHoverZone zone)
    {
        colliderBuffer.Clear();
        zone.GetComponents(colliderBuffer);

        for (int i = 0; i < casters.Length; i++)
        {
            if (TryRaycastCurve(casters[i], colliderBuffer, out Vector3 point)) return point;
        }

        return colliderBuffer.Count > 0 && colliderBuffer[0] != null ? colliderBuffer[0].bounds.center : zone.transform.position;
    }

    /// <summary>Premier point où la courbe du rayon touche un des colliders (fonctionne aussi sur les triggers).</summary>
    private static bool TryRaycastCurve(CurveInteractionCaster caster, List<Collider> colliders, out Vector3 point)
    {
        point = Vector3.zero;
        if (caster == null || !caster.isActiveAndEnabled || colliders.Count == 0) return false;

        NativeArray<Vector3> points = caster.samplePoints;
        if (!points.IsCreated || points.Length < 2) return false;

        for (int i = 0; i < points.Length - 1; i++)
        {
            Vector3 start = points[i];
            Vector3 dir = points[i + 1] - start;
            float length = dir.magnitude;
            if (length < 1e-5f) continue;

            Ray ray = new Ray(start, dir / length);
            float best = float.MaxValue;

            for (int c = 0; c < colliders.Count; c++)
            {
                Collider col = colliders[c];
                if (col == null || !col.enabled) continue;
                if (col.Raycast(ray, out RaycastHit hit, length) && hit.distance < best)
                {
                    best = hit.distance;
                    point = hit.point;
                }
            }

            if (best < float.MaxValue) return true;
        }

        return false;
    }

    // ------------------------------------------------------------------
    // Placement et affichage
    // ------------------------------------------------------------------
    private void UpdatePlacement(bool snap)
    {
        Camera cam = GetCamera();
        if (cam == null || labelRoot == null) return;

        Transform camT = cam.transform;
        Vector3 camPos = camT.position;

        // Rapproché de la caméra pour ne pas rentrer dans l'objet visé
        Vector3 toHit = lastHitPoint - camPos;
        float dist = toHit.magnitude;
        if (dist < 1e-4f) return;

        float d = Mathf.Max(minDistance, dist * (1f - pullTowardCamera));
        Vector3 wanted = camPos + toHit / dist * d;

        // A droite et un peu au dessus du pointeur, avec un décalage angulaire constant
        wanted += camT.right * (d * Mathf.Tan(angularOffset.x * Mathf.Deg2Rad))
                + camT.up * (d * Mathf.Tan(angularOffset.y * Mathf.Deg2Rad));

        if (snap || followSmoothTime <= 0f)
        {
            labelRoot.transform.position = wanted;
            velocity = Vector3.zero;
        }
        else
        {
            labelRoot.transform.position = Vector3.SmoothDamp(
                labelRoot.transform.position, wanted, ref velocity, followSmoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
        }

        // Face à la caméra, à l'horizontale
        Vector3 pos = labelRoot.transform.position;
        Vector3 look = pos - camPos;
        if (look.sqrMagnitude > 1e-6f)
            labelRoot.transform.rotation = Quaternion.LookRotation(look, Vector3.up);

        // Taille apparente constante
        float realDist = Mathf.Max(0.01f, look.magnitude);
        float worldTextHeight = realDist * Mathf.Tan(textAngularHeight * Mathf.Deg2Rad);
        labelRoot.transform.localScale = Vector3.one * (worldTextHeight / FontSize);
    }

    private void UpdateFade()
    {
        if (group == null) return;

        float targetAlpha = (wantVisible && shownTarget != null) ? 1f : 0f;
        float alpha = fadeDuration > 0f
            ? Mathf.MoveTowards(group.alpha, targetAlpha, Time.unscaledDeltaTime / fadeDuration)
            : targetAlpha;

        SetAlpha(alpha);
    }

    private void SetAlpha(float alpha)
    {
        if (group == null) return;
        group.alpha = alpha;

        bool active = alpha > 0.001f;
        if (labelRoot.activeSelf != active) labelRoot.SetActive(active);
    }

    // ------------------------------------------------------------------
    // Contenu
    // ------------------------------------------------------------------
    /// <summary>Remplit l'étiquette pour un nouvel objet survolé : nom, vie, indication de clic, message.</summary>
    private void ApplyContent(Transform hovered, Category category, VRHoverObjetSimple info)
    {
        // Nom + pastille
        string subtitle = null;
        if (category != null)
        {
            shownLabel = LabelOf(category);
            shownCategoryId = category.id;
            subtitle = category.subtitle;

            if (text != null) text.text = shownLabel;
            if (dot != null)
            {
                Color c = category.color;
                c.a = 1f;
                dot.color = c;
                SetActiveIfNeeded(dot.gameObject, showColorDot);
            }
        }
        else
        {
            shownLabel = "";
            shownCategoryId = null;
        }
        SetActiveIfNeeded(titleRow, category != null && !string.IsNullOrEmpty(shownLabel));

        // AJOUT : type reconnu sous le nom personnalisé (« Noue » ou « Média filtrant »), dans la couleur de la catégorie
        bool withType = showTypeUnderCustomLabel && category != null
            && !string.IsNullOrEmpty(subtitle) && subtitle != shownLabel;
        if (typeText != null)
        {
            if (withType)
            {
                Color c = category.color;
                c.a = 0.95f;
                typeText.color = c;
                typeText.fontSize = FontSize * typeSizePercent / 100f;
                typeText.text = subtitle;
            }
            SetActiveIfNeeded(typeText.gameObject, withType);
        }

        // Vie : seulement pour la noue et le média filtrant
        bool withHealth = showHealth && (shownCategoryId == IdNbssArea || shownCategoryId == IdFilterMedia);
        healthSource = withHealth ? hovered : null;
        healthSwale = withHealth ? SwaleController.TrouverPour(hovered) : null;
        healthIndex = withHealth ? SwaleController.IndexDe(hovered) : -1;
        healthSnap = true;
        UpdateHealth();

        // Indication de clic et message
        RefreshActionHint(true);
        shownInfo = info;
        RefreshInfo(true);
    }

    /// <summary>Met à jour l'indication de clic (scénario 1). Le texte n'est réécrit que si l'état change.</summary>
    private void RefreshActionHint(bool force)
    {
        if (hintText == null) return;

        bool concerne = showCurageHint && (shownCategoryId == IdFilterMedia || shownCategoryId == IdSediments);
        SedimentPile.EtatCurage etat = concerne ? SedimentPile.EtatActuel() : SedimentPile.EtatCurage.Aucun;
        if (!force && etat == shownEtat) return;
        shownEtat = etat;

        string hint;
        Color color;
        switch (etat)
        {
            case SedimentPile.EtatCurage.Possible:
                hint = curageHint; color = curageHintColor; break;
            case SedimentPile.EtatCurage.Observation:
                hint = curageHintObservation; color = curageHintInactiveColor; break;
            case SedimentPile.EtatCurage.QuotaAtteint:
                hint = curageHintQuota; color = curageHintInactiveColor; break;
            default:
                hint = null; color = Color.white; break;
        }

        if (string.IsNullOrEmpty(hint))
        {
            SetActiveIfNeeded(hintText.gameObject, false);
            return;
        }

        hintText.fontSize = FontSize * curageHintSizePercent / 100f;
        hintText.color = color;
        hintText.text = hint;
        SetActiveIfNeeded(hintText.gameObject, true);
    }

    /// <summary>Met à jour le message d'information. Le texte n'est réécrit que s'il change.</summary>
    private void RefreshInfo(bool force)
    {
        if (infoText == null) return;

        string message = (showInfoMessages && shownInfo != null) ? shownInfo.messageAAfficher : null;
        if (!force && string.Equals(message, shownInfoMessage)) return;
        shownInfoMessage = message;

        if (string.IsNullOrEmpty(message))
        {
            SetActiveIfNeeded(infoText.gameObject, false);
            return;
        }

        infoText.fontSize = FontSize * infoSizePercent / 100f;
        infoText.color = infoColor;
        infoText.text = message;

        // Largeur : celle du texte, limitée à infoMaxWidth (le texte passe alors à la ligne)
        float width = Mathf.Min(infoText.GetPreferredValues(message, Mathf.Infinity, Mathf.Infinity).x, infoMaxWidth);
        float height = infoText.GetPreferredValues(message, width, Mathf.Infinity).y;
        infoLayout.preferredWidth = width;
        infoLayout.preferredHeight = height;

        SetActiveIfNeeded(infoText.gameObject, true);
    }

    // ------------------------------------------------------------------
    // AJOUT : Vie de la noue
    // ------------------------------------------------------------------
    /// <summary>Lit la vie, fait glisser la barre vers la nouvelle valeur et gère le flash quand elle change.</summary>
    private void UpdateHealth()
    {
        if (healthRow == null) return;

        if (healthSource == null || !TryReadHealth(out float raw))
        {
            SetActiveIfNeeded(healthRow, false);
            return;
        }

        if (float.IsNaN(raw)) raw = 0f;
        if (raw > healthMax * 1.001f && !warnedHealthScale)
        {
            warnedHealthScale = true;
            Debug.LogWarning($"[HoverIndicator] Health = {raw} mais Health Max = {healthMax}. La barre sera pleine. Ajuste Health Max à l'échelle réelle de Health.", this);
        }

        float target = Mathf.Clamp01(raw / healthMax);
        float now = Time.unscaledTime;

        if (healthSnap || !healthRow.activeSelf)
        {
            // Nouvel objet survolé : la barre part directement de la bonne valeur, sans flash
            healthSnap = false;
            healthTarget = target;
            healthShown = target;
            healthVelocity = 0f;
            healthFlashStart = -100f;
            SetActiveIfNeeded(healthRow, true);
        }
        else if (!Mathf.Approximately(target, healthTarget))
        {
            if (Mathf.Abs(target - healthTarget) * 100f >= healthFlashThreshold)
            {
                healthFlashStart = now;
                healthFlashUp = target > healthTarget;
                Log($"Vie : {healthTarget * 100f:F0}% vers {target * 100f:F0}%");
            }
            healthTarget = target;
        }

        healthShown = Mathf.SmoothDamp(healthShown, healthTarget, ref healthVelocity, healthSlideTime, Mathf.Infinity, Time.unscaledDeltaTime);
        if (Mathf.Abs(healthShown - healthTarget) < 0.001f) { healthShown = healthTarget; healthVelocity = 0f; }

        // Remplissage : rétrécit (Stretch) ou rogné (Filled)
        if (healthFillMode == HealthFillMode.Filled)
        {
            healthFillRect.anchorMax = Vector2.one;
            healthFill.fillAmount = healthShown;
            healthFill.enabled = true;
        }
        else
        {
            healthFillRect.anchorMax = new Vector2(healthShown, 1f);
            // Avec un sprite 9-slice, en dessous de la taille des deux bouts le remplissage déborde : on le cache à 0
            healthFill.enabled = healthShown > 0.001f;
        }

        // Flash : intensité qui décroît sur healthFlashDuration
        float k = 1f - Mathf.Clamp01((now - healthFlashStart) / healthFlashDuration);
        k *= k;
        Color flash = healthFlashUp ? healthUpFlashColor : healthDownFlashColor;

        healthFill.color = Color.Lerp(HealthColor(healthShown), flash, k);
        healthText.color = Color.Lerp(textColor, flash, k);
        healthBarRect.localScale = new Vector3(1f, 1f + healthFlashPulse * 2f * k, 1f);
        healthText.transform.localScale = Vector3.one * (1f + healthFlashPulse * k);

        int percent = Mathf.RoundToInt(healthShown * 100f);
        if (percent != healthShownPercent)
        {
            healthShownPercent = percent;
            healthText.text = percent + " %";
        }
    }

    /// <summary>Vie de la noue : SwaleController numéroté, sinon dictionnaire du SimulationManager, sinon SwaleController quelconque.</summary>
    private bool TryReadHealth(out float value)
    {
        if (healthSwale != null && healthSwale.Index >= 0)
        {
            value = (float)healthSwale.Health;
            return true;
        }

        if (healthIndex >= 0 && SimulationManager.Instance != null
            && SimulationManager.Instance.healthDic.TryGetValue("nbss_area" + healthIndex, out value))
            return true;

        if (healthSwale != null)
        {
            value = (float)healthSwale.Health;
            return true;
        }

        value = 0f;
        return false;
    }

    private Color HealthColor(float t)
    {
        return t < 0.5f
            ? Color.Lerp(healthLowColor, healthMidColor, t * 2f)
            : Color.Lerp(healthMidColor, healthHighColor, (t - 0.5f) * 2f);
    }

    private static void SetActiveIfNeeded(GameObject go, bool active)
    {
        if (go != null && go.activeSelf != active) go.SetActive(active);
    }

    // ------------------------------------------------------------------
    // Construction de l'étiquette (aucun prefab nécessaire)
    // ------------------------------------------------------------------
    private void BuildLabel()
    {
        // AJOUT : layer dédiée (UI par défaut), pour que l'étiquette puisse être rendue par une caméra UI ou exclue des effets
        int layer = gameObject.layer;
        if (!string.IsNullOrEmpty(labelLayerName))
        {
            int l = LayerMask.NameToLayer(labelLayerName);
            if (l >= 0) layer = l;
            else Debug.LogWarning($"[HoverIndicator] Layer \"{labelLayerName}\" introuvable, l'étiquette garde la layer de ce GameObject.", this);
        }

        // AJOUT : matériau des images dessiné par dessus la scène (test de profondeur désactivé)
        if (renderOnTop)
        {
            onTopImageMaterial = new Material(Canvas.GetDefaultCanvasMaterial());
            onTopImageMaterial.name = "HoverIndicator_UI_OnTop";
            MakeOnTop(onTopImageMaterial);
            createdMaterials.Add(onTopImageMaterial);
        }

        labelRoot = new GameObject("HoverIndicator_Label", typeof(RectTransform));
        // Pas enfant de ce GameObject : le placement en world space reste indépendant de son transform
        labelRoot.layer = layer;

        Canvas canvas = labelRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 50;

        RectTransform rootRect = (RectTransform)labelRoot.transform;
        rootRect.sizeDelta = new Vector2(10f, 10f);
        rootRect.pivot = new Vector2(0.5f, 0.5f);

        group = labelRoot.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;

        // Fond : grandit vers la droite depuis le point d'ancrage, donc jamais sur le pointeur
        GameObject panel = CreateChild("Panel", rootRect, layer);
        RectTransform panelRect = (RectTransform)panel.transform;
        panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0f, 0.5f);
        panelRect.anchoredPosition = Vector2.zero;

        Image bg = CreateImage(panel, backgroundColor);
        if (backgroundSprite != null)
        {
            bg.sprite = backgroundSprite;
            bg.type = Image.Type.Sliced;
        }

        // Lignes empilées : nom, type, vie, indication de clic, message
        VerticalLayoutGroup column = panel.AddComponent<VerticalLayoutGroup>();
        column.padding = new RectOffset(16, 20, 8, 10);
        column.spacing = 6f;
        column.childAlignment = TextAnchor.UpperLeft;
        column.childControlWidth = true;
        column.childControlHeight = true;
        column.childForceExpandWidth = false;
        column.childForceExpandHeight = false;

        ContentSizeFitter fitter = panel.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // 1. Nom + pastille
        titleRow = CreateRow("Title", panelRect, layer, 12f);

        GameObject dotGO = CreateChild("Dot", titleRow.transform, layer);
        dot = CreateImage(dotGO, Color.white);
        if (dotSprite != null) dot.sprite = dotSprite;
        LayoutElement dotLayout = dotGO.AddComponent<LayoutElement>();
        dotLayout.preferredWidth = dotLayout.minWidth = 16f;
        dotLayout.preferredHeight = dotLayout.minHeight = 16f;
        dotGO.SetActive(showColorDot);

        text = CreateText("Text", titleRow.transform, layer, FontSize, FontStyles.Bold, false);

        // 1 bis. AJOUT : type reconnu sous un nom personnalisé (« Noue », « Média filtrant »)
        typeText = CreateText("Type", panelRect, layer, FontSize * typeSizePercent / 100f, FontStyles.Bold, false);
        typeText.gameObject.SetActive(false);

        // 2. Vie : barre + pourcentage
        healthRow = CreateRow("Health", panelRect, layer, 10f);

        GameObject barGO = CreateChild("Bar", healthRow.transform, layer);
        healthBarRect = (RectTransform)barGO.transform;
        healthBarRect.pivot = new Vector2(0.5f, 0.5f);
        Image barBg = CreateImage(barGO, healthBackgroundColor);
        ApplyBarSprite(barBg, healthBarBackgroundSprite, false);
        LayoutElement barLayout = barGO.AddComponent<LayoutElement>();
        barLayout.preferredWidth = barLayout.minWidth = healthBarWidth;
        barLayout.preferredHeight = barLayout.minHeight = healthBarHeight;

        GameObject fillGO = CreateChild("Fill", healthBarRect, layer);
        healthFillRect = (RectTransform)fillGO.transform;
        healthFillRect.anchorMin = Vector2.zero;
        healthFillRect.anchorMax = Vector2.one;
        healthFillRect.offsetMin = new Vector2(healthBarInnerPadding, healthBarInnerPadding);
        healthFillRect.offsetMax = new Vector2(-healthBarInnerPadding, -healthBarInnerPadding);
        healthFill = CreateImage(fillGO, Color.white);
        Sprite fillSprite = healthBarFillSprite != null ? healthBarFillSprite : healthBarBackgroundSprite;
        // Filled a besoin d'un sprite : sans sprite, on reste en Stretch
        if (healthFillMode == HealthFillMode.Filled && fillSprite == null)
        {
            Debug.LogWarning("[HoverIndicator] Health Fill Mode = Filled demande un sprite (Health Bar Fill Sprite ou Health Bar Background Sprite). Mode Stretch utilisé.", this);
            healthFillMode = HealthFillMode.Stretch;
        }
        ApplyBarSprite(healthFill, fillSprite, healthFillMode == HealthFillMode.Filled);

        healthText = CreateText("Percent", healthRow.transform, layer, FontSize * 0.7f, FontStyles.Bold, false);
        LayoutElement percentLayout = healthText.gameObject.AddComponent<LayoutElement>();
        percentLayout.minWidth = FontSize * 2.2f; // largeur fixe pour « 100 % », le texte ne fait pas bouger la barre
        healthRow.SetActive(false);

        // 3. Indication de clic (scénario 1)
        hintText = CreateText("Hint", panelRect, layer, FontSize * curageHintSizePercent / 100f, FontStyles.Bold, false);
        hintText.gameObject.SetActive(false);

        // 4. Message d'information (VRHoverObjetSimple), passe à la ligne au delà de infoMaxWidth
        infoText = CreateText("Info", panelRect, layer, FontSize * infoSizePercent / 100f, FontStyles.Normal, true);
        infoLayout = infoText.gameObject.AddComponent<LayoutElement>();
        infoText.gameObject.SetActive(false);

        labelRoot.SetActive(false);
    }

    /// <summary>Sprite et mode d'affichage d'une partie de la barre de vie : 9-slice si le sprite a des bordures, sinon simple.</summary>
    private void ApplyBarSprite(Image image, Sprite sprite, bool filled)
    {
        image.sprite = sprite;
        image.pixelsPerUnitMultiplier = healthBarPixelsPerUnitMultiplier;

        if (filled)
        {
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillOrigin = (int)Image.OriginHorizontal.Left;
            image.fillAmount = 1f;
        }
        else
        {
            image.type = (sprite != null && sprite.border != Vector4.zero) ? Image.Type.Sliced : Image.Type.Simple;
        }
    }

    private Image CreateImage(GameObject go, Color color)
    {
        Image image = go.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        if (onTopImageMaterial != null) image.material = onTopImageMaterial;
        return image;
    }

    /// <summary>Désactive le test de profondeur du matériau (shaders UI et TextMeshPro) et le dessine après la scène.</summary>
    private void MakeOnTop(Material m)
    {
        if (m == null) return;
        m.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);
        m.renderQueue = onTopRenderQueue;
    }

    private static GameObject CreateChild(string childName, Transform parent, int layer)
    {
        GameObject go = new GameObject(childName, typeof(RectTransform));
        go.layer = layer;
        go.transform.SetParent(parent, false);
        return go;
    }

    private static GameObject CreateRow(string rowName, Transform parent, int layer, float spacing)
    {
        GameObject row = CreateChild(rowName, parent, layer);
        HorizontalLayoutGroup layout = row.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = spacing;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        return row;
    }

    private TextMeshProUGUI CreateText(string textName, Transform parent, int layer, float size, FontStyles style, bool wrap)
    {
        GameObject go = CreateChild(textName, parent, layer);
        TextMeshProUGUI t = go.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.fontSize = size;
        t.color = textColor;
        t.fontStyle = style;
        t.alignment = TextAlignmentOptions.MidlineLeft;
#if UNITY_6000_0_OR_NEWER
        t.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
#else
        t.enableWordWrapping = wrap;
#endif
        t.raycastTarget = false;
        t.text = "";

        // AJOUT : copie du matériau de la police, dessinée par dessus la scène
        if (renderOnTop)
        {
            Material m = t.fontMaterial; // crée une instance propre à ce texte
            MakeOnTop(m);
            createdMaterials.Add(m);
        }
        return t;
    }

    // ------------------------------------------------------------------
    // Utilitaires
    // ------------------------------------------------------------------
    private Camera GetCamera()
    {
        if (playerCamera != null) return playerCamera;
        if (cachedMain == null) cachedMain = Camera.main;
        return cachedMain;
    }

    private void Log(string message)
    {
        if (debug) Debug.Log($"[HoverIndicator] {message}", this);
    }

    [ContextMenu("Debug: Afficher l'état")]
    private void DebugPrintState()
    {
        Debug.Log($"[HoverIndicator] casters={casters.Length} zones={zones.Length} cible={(shownTarget != null ? shownTarget.name : "aucune")} " +
                  $"catégorie={shownCategoryId ?? "aucune"} vie={(healthSource != null ? $"{healthTarget * 100f:F0}%" : "non")} " +
                  $"info={(shownInfo != null ? shownInfo.name : "aucune")} " +
                  $"alpha={(group != null ? group.alpha : 0f):F2} peutAfficher={CanShow()} camera={(GetCamera() != null)}", this);
    }
}
