using System.Collections.Generic;
using TMPro;
using Unity.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

/// <summary>
/// Petite étiquette discrète qui indique ce que le rayon survole (média filtrant, noue, déchets...).
///
/// Principe :
/// - Rien à brancher sur les objets : chaque frame, le script lit ce que survolent les NearFarInteractor
///   (interactablesHovered) et les PassThroughHoverZone, puis reconnaît la catégorie de l'objet
///   avec les mêmes règles que SimulationManagerInteraction (tags, SwaleController, WastePile, SedimentPile, RemoveObjects).
/// - L'étiquette se place juste à côté du point visé par le rayon, à droite du pointeur,
///   avec une taille apparente constante. Elle ne bloque aucun rayon (pas de GraphicRaycaster).
/// - Elle s'affiche pendant les scénarios 0 (tutoriel), 1 et 2.
/// - Elle s'efface quand le menu radial est ouvert, et quand le tooltip principal est trop proche.
/// - Le composant HoverLabel (optionnel) permet de changer le texte d'un objet ou de masquer l'indicateur.
/// - Scénario 1 : sous « Média filtrant » (et « Sédiments »), une 2e ligne dit ce que fait le clic
///   (« Clic : menu d'actions » en phase d'action, le menu radial propose « Effectuer curage »). Elle suit la phase en direct, même pendant le survol.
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
    // Indication d'action (scénario 1 : curage)
    // ------------------------------------------------------------------
    [Header("Indication d'action (scénario 1)")]
    [Tooltip("Ajoute une 2e ligne sous l'étiquette du média filtrant et des sédiments pour dire ce que fait le clic.")]
    [SerializeField] private bool showCurageHint = true;

    [Tooltip("Phase d'action, il reste des actions.")]
    [SerializeField] private string curageHint = "Clic : menu d'actions";

    [Tooltip("Phase d'observation. Vide = pas de 2e ligne.")]
    [SerializeField] private string curageHintObservation = "Curage en phase d'action";

    [Tooltip("Phase d'action, plus d'action disponible. Vide = pas de 2e ligne.")]
    [SerializeField] private string curageHintQuota = "Plus d'action disponible";

    [Tooltip("Couleur de l'indication quand le clic est possible (même orange que la phase d'action).")]
    [SerializeField] private Color curageHintColor = new Color(1f, 0.7f, 0.3f);

    [Tooltip("Couleur de l'indication quand le clic n'est pas possible.")]
    [SerializeField] private Color curageHintInactiveColor = new Color(0.78f, 0.78f, 0.78f, 0.85f);

    [Tooltip("Taille de la 2e ligne par rapport au nom (pourcentage).")]
    [SerializeField, Range(40, 100)] private int curageHintSizePercent = 72;

    // ------------------------------------------------------------------
    // Conditions d'affichage
    // ------------------------------------------------------------------
    [Header("Quand afficher")]
    [Tooltip("N'affiche l'indicateur que pendant les scénarios 0 (tutoriel), 1 et 2, comme le feedback de survol (SimulationManagerInteraction.SurvolActif).")]
    [SerializeField] private bool onlyDuringScenarios = true;

    [Tooltip("Masque l'indicateur tant que le menu radial est ouvert.")]
    [SerializeField] private bool hideWhenRadialMenuOpen = true;

    [Tooltip("Masque l'indicateur quand le tooltip principal (TooltipManager) est à moins de cette distance (mètres). 0 = désactivé.")]
    [SerializeField, Min(0f)] private float tooltipClearance = 0.4f;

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
    [Tooltip("Hauteur apparente du texte, en degrés de champ de vision. Constante quelle que soit la distance.")]
    [SerializeField, Range(0.3f, 5f)] private float textAngularHeight = 1.3f;

    [SerializeField] private Color textColor = new Color(1f, 1f, 1f, 0.95f);
    [SerializeField] private Color backgroundColor = new Color(0.06f, 0.08f, 0.10f, 0.70f);

    [Tooltip("Optionnel : sprite arrondi (9-slice) pour le fond. Vide = rectangle.")]
    [SerializeField] private Sprite backgroundSprite;

    [Tooltip("Optionnel : sprite rond pour la pastille de couleur. Vide = petit carré.")]
    [SerializeField] private Sprite dotSprite;

    [Tooltip("Optionnel : police TMP. Vide = police par défaut de TMP.")]
    [SerializeField] private TMP_FontAsset font;

    [Tooltip("Affiche la pastille de couleur de la catégorie à gauche du texte.")]
    [SerializeField] private bool showColorDot = true;

    // ------------------------------------------------------------------
    // Divers
    // ------------------------------------------------------------------
    [Header("Divers")]
    [Tooltip("Délai (secondes) entre deux recherches des rayons et des zones dans la scène.")]
    [SerializeField, Min(0.1f)] private float refreshInterval = 1f;

    [SerializeField] private bool debug = false;

    // Taille du texte en unités du canvas (la taille réelle vient de l'échelle)
    private const float FontSize = 40f;

    // ------------------------------------------------------------------
    // État interne
    // ------------------------------------------------------------------
    private CurveInteractionCaster[] casters = new CurveInteractionCaster[0];
    private NearFarInteractor[] casterInteractors = new NearFarInteractor[0];
    private PassThroughHoverZone[] zones = new PassThroughHoverZone[0];
    private float nextRefreshTime;

    private GameObject labelRoot;
    private CanvasGroup group;
    private TextMeshProUGUI text;
    private Image dot;

    private Camera cachedMain;
    private Transform shownTarget;      // objet dont l'étiquette est affichée
    private Transform pendingTarget;    // objet survolé, en attente du délai d'apparition
    private float pendingSince;
    private float lastSeenTime;
    private Vector3 lastHitPoint;
    private Vector3 velocity;
    private bool wantVisible;

    private readonly Category customCategory = new Category("custom", "", Color.white);

    // Texte affiché : nom de la catégorie + indication d'action éventuelle
    private string shownLabel = "";
    private string shownCategoryId;
    private SedimentPile.EtatCurage shownEtat = SedimentPile.EtatCurage.Aucun;
    private readonly List<Collider> colliderBuffer = new List<Collider>();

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
        Vector3 hitPoint = Vector3.zero;

        if (CanShow())
            FindHovered(out hovered, out category, out hitPoint);

        float now = Time.unscaledTime;

        if (hovered != null)
        {
            lastSeenTime = now;
            lastHitPoint = hitPoint;

            if (hovered == shownTarget)
            {
                wantVisible = true;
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
                    ApplyCategory(category);
                    wantVisible = true;
                    UpdatePlacement(snap);
                    Log($"Survol : {hovered.name} ({category.id})");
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

    /// <summary>Cherche l'objet survolé qui a une catégorie : interactables d'abord, zones pass-through ensuite.</summary>
    private bool FindHovered(out Transform hovered, out Category category, out Vector3 hitPoint)
    {
        hovered = null;
        category = null;
        hitPoint = Vector3.zero;

        // 1. Interactables survolés par un NearFarInteractor (filtre, déchets, sédiments...)
        for (int i = 0; i < casters.Length; i++)
        {
            NearFarInteractor interactor = casterInteractors[i];
            if (interactor == null || !interactor.isActiveAndEnabled || !interactor.hasHover) continue;

            List<IXRHoverInteractable> list = interactor.interactablesHovered;
            for (int h = 0; h < list.Count; h++)
            {
                IXRHoverInteractable interactable = list[h];
                if (interactable == null || (interactable as Object) == null) continue;

                Transform t = interactable.transform;
                Category c = Resolve(t.gameObject);
                if (c == null) continue;

                hovered = t;
                category = c;
                hitPoint = ComputeHitPoint(casters[i], t, interactable as XRBaseInteractable);
                return true;
            }
        }

        // 2. Zones pass-through (nbss_area) : leur survol est calculé par la zone elle-même
        for (int z = 0; z < zones.Length; z++)
        {
            PassThroughHoverZone zone = zones[z];
            if (zone == null || !zone.isActiveAndEnabled || !zone.IsHovered) continue;

            Category c = Resolve(zone.gameObject);
            if (c == null) continue;

            hovered = zone.transform;
            category = c;
            hitPoint = ComputeZoneHitPoint(zone);
            return true;
        }

        return false;
    }

    /// <summary>Catégorie d'un objet, avec les mêmes règles que SimulationManagerInteraction. Null = pas d'indicateur.</summary>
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
            return customCategory;
        }

        return auto;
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

        bool blockedByTooltip = false;
        if (tooltipClearance > 0f && TooltipManager.Instance != null && TooltipManager.Instance.IsVisible && labelRoot != null)
        {
            float sqr = (TooltipManager.Instance.transform.position - labelRoot.transform.position).sqrMagnitude;
            blockedByTooltip = sqr < tooltipClearance * tooltipClearance;
        }

        float targetAlpha = (wantVisible && shownTarget != null && !blockedByTooltip) ? 1f : 0f;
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

    private void ApplyCategory(Category category)
    {
        string label = category.label;
        if (!string.IsNullOrEmpty(category.localizationKey) && LocalizationManager.Instance != null)
            label = LocalizationManager.Instance.GetLocalizedValue(category.localizationKey);

        shownLabel = label ?? "";
        shownCategoryId = category.id;
        RefreshActionHint(true);

        if (dot != null)
        {
            Color c = category.color;
            c.a = 1f;
            dot.color = c;
            if (dot.gameObject.activeSelf != showColorDot) dot.gameObject.SetActive(showColorDot);
        }
    }

    /// <summary>
    /// Met à jour la 2e ligne (ce que fait le clic). Le texte n'est réécrit que si l'état change.
    /// </summary>
    private void RefreshActionHint(bool force)
    {
        if (text == null) return;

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

        text.text = string.IsNullOrEmpty(hint)
            ? shownLabel
            : $"{shownLabel}\n<size={curageHintSizePercent}%><color=#{ColorUtility.ToHtmlStringRGBA(color)}>{hint}</color></size>";
    }

    // ------------------------------------------------------------------
    // Construction de l'étiquette (aucun prefab nécessaire)
    // ------------------------------------------------------------------
    private void BuildLabel()
    {
        int layer = gameObject.layer;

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
        GameObject panel = new GameObject("Panel", typeof(RectTransform));
        panel.layer = layer;
        RectTransform panelRect = (RectTransform)panel.transform;
        panelRect.SetParent(rootRect, false);
        panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0f, 0.5f);
        panelRect.anchoredPosition = Vector2.zero;

        Image bg = panel.AddComponent<Image>();
        bg.color = backgroundColor;
        bg.raycastTarget = false;
        if (backgroundSprite != null)
        {
            bg.sprite = backgroundSprite;
            bg.type = Image.Type.Sliced;
        }

        HorizontalLayoutGroup layout = panel.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(16, 20, 8, 8);
        layout.spacing = 12f;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        ContentSizeFitter fitter = panel.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Pastille de couleur
        GameObject dotGO = new GameObject("Dot", typeof(RectTransform));
        dotGO.layer = layer;
        dotGO.transform.SetParent(panelRect, false);
        dot = dotGO.AddComponent<Image>();
        dot.raycastTarget = false;
        if (dotSprite != null) dot.sprite = dotSprite;
        LayoutElement dotLayout = dotGO.AddComponent<LayoutElement>();
        dotLayout.preferredWidth = dotLayout.minWidth = 16f;
        dotLayout.preferredHeight = dotLayout.minHeight = 16f;
        dotGO.SetActive(showColorDot);

        // Texte
        GameObject textGO = new GameObject("Text", typeof(RectTransform));
        textGO.layer = layer;
        textGO.transform.SetParent(panelRect, false);
        text = textGO.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.fontSize = FontSize;
        text.color = textColor;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.MidlineLeft;
#if UNITY_6000_0_OR_NEWER
        text.textWrappingMode = TextWrappingModes.NoWrap;
#else
        text.enableWordWrapping = false;
#endif
        text.raycastTarget = false;
        text.text = "";

        labelRoot.SetActive(false);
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
                  $"alpha={(group != null ? group.alpha : 0f):F2} peutAfficher={CanShow()} camera={(GetCamera() != null)}", this);
    }
}
