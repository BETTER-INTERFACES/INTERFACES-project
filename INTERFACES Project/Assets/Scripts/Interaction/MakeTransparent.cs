using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

/// <summary>
/// Rend le sol transparent pendant une duree donnee.
///
/// Pour eviter les activations par erreur, il faut MAINTENIR la gachette sur le sol pendant
/// "Duree Maintien" secondes. Un indicateur en remplissage radial suit le bout du rayon et se
/// remplit pendant le maintien. Relacher la gachette avant la fin annule l'action.
///
/// Le maintien est detecte en lisant la gachette (selectInput) de l'interacteur qui survole le sol.
/// La "Select" XR du sol est bloquee par un filtre : sinon le rayon se colle au pivot du sol
/// (souvent l'origine du monde) pendant toute la duree du maintien.
///
/// Indicateur : renseigner "Prefab Indicateur" (Canvas World Space + Image en Filled / Radial 360).
/// Si le champ est vide, un anneau simple est genere automatiquement pour pouvoir tester.
/// </summary>
[DisallowMultipleComponent]
public class MakeTransparent : MonoBehaviour
{
    [Header("Parametres de transparence")]
    [Tooltip("Nom exact de la propriete booleenne dans le shader (ex: _IsTransparent ou _Transparent)")]
    [SerializeField] private string transparencyBoolProperty = "_Transparent";
    [SerializeField] private float disableDuration = 20f;
    [Tooltip("Si coche, applique la propriete a tous les materiaux du Renderer ; sinon uniquement au premier.")]
    [SerializeField] private bool applyToAllMaterials = true;

    [Header("Maintien pour activer")]
    [Tooltip("Temps (s) pendant lequel la gachette doit rester enfoncee sur le sol pour activer la transparence. 0 = activation immediate.")]
    [SerializeField] private float dureeMaintien = 1f;
    [Tooltip("Temps (s) avant d'afficher l'indicateur, pour qu'un clic bref ne fasse pas clignoter le cercle.")]
    [SerializeField] private float delaiAvantAffichage = 0.15f;
    [Tooltip("Annule le maintien si le rayon quitte le sol pendant qu'on maintient la gachette.")]
    [SerializeField] private bool annulerSiRayonQuitteLeSol = false;
    [Tooltip("Bloque la Select XR sur le sol (recommande) : le rayon reste sur le point vise au lieu de se coller au pivot du sol.")]
    [SerializeField] private bool bloquerSelectionXR = true;

    [Header("Indicateur radial")]
    [Tooltip("Prefab de l'indicateur : Canvas en World Space contenant une Image Type = Filled, Fill Method = Radial 360. Si vide, un anneau est genere.")]
    [SerializeField] private GameObject prefabIndicateur;
    [Tooltip("Image a remplir dans le prefab. Si vide, la premiere Image en mode Filled trouvee dans le prefab est utilisee.")]
    [SerializeField] private string nomImageRemplissage = "";
    [Tooltip("Distance (m) dont l'indicateur est rapproche de la camera depuis le bout du rayon, pour ne pas etre cache par le sol.")]
    [SerializeField] private float decalageVersCamera = 0.05f;
    [Tooltip("Garde la meme taille a l'ecran quelle que soit la distance (l'echelle du prefab est celle vue a 1 m).")]
    [SerializeField] private bool tailleConstanteALEcran = true;
    [Tooltip("Courbe de remplissage (0 a 1). Lineaire par defaut.")]
    [SerializeField] private AnimationCurve courbeRemplissage = AnimationCurve.Linear(0f, 0f, 1f, 1f);

    [Header("Retour haptique")]
    [SerializeField] private bool vibrationALaFin = true;
    [Range(0f, 1f)] [SerializeField] private float amplitudeVibration = 0.4f;
    [SerializeField] private float dureeVibration = 0.1f;

    [Header("Composants")]
    [SerializeField] private Renderer rend;
    [SerializeField] private XRSimpleInteractable simpleInteractable;
    [SerializeField] private Behaviour xrTintScript;

    [Header("Debug")]
    [SerializeField] private bool logs = false;

    private int transparencyPropertyId;
    private Material[] runtimeMaterials;
    private WaitForSeconds waitDuration;
    private Coroutine activeRoutine;
    private bool isTransparent;

    // Maintien en cours
    private XRBaseInputInteractor interacteurMaintien;
    private float debutMaintien;
    private bool maintienEnCours;

    // Indicateur
    private GameObject indicateur;
    private Image imageRemplissage;
    private Vector3 echelleIndicateur = Vector3.one;
    private Camera cam;
    private BloqueurSelection bloqueur;

    // Filtre qui refuse toute Select XR sur le sol
    private class BloqueurSelection : IXRSelectFilter
    {
        public bool canProcess => true;
        public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable) => false;
    }

    private void Awake()
    {
        if (rend == null) rend = GetComponent<Renderer>();
        if (simpleInteractable == null) simpleInteractable = GetComponent<XRSimpleInteractable>();
        if (xrTintScript == null) xrTintScript = GetComponent("XRTintInteractableVisual") as Behaviour;

        transparencyPropertyId = Shader.PropertyToID(transparencyBoolProperty);
        waitDuration = new WaitForSeconds(Mathf.Max(0f, disableDuration));

        if (rend != null)
        {
            // Instancie une seule fois les materiaux propres a ce Renderer
            runtimeMaterials = rend.materials;
            SetTransparencyState(false);
        }

        CreerIndicateur();
    }

    private void OnEnable()
    {
        if (simpleInteractable != null && bloquerSelectionXR)
        {
            if (bloqueur == null) bloqueur = new BloqueurSelection();
            simpleInteractable.selectFilters.Add(bloqueur);
        }
    }

    private void OnDisable()
    {
        if (simpleInteractable != null && bloqueur != null)
            simpleInteractable.selectFilters.Remove(bloqueur);

        AnnulerMaintien();

        if (activeRoutine != null)
        {
            StopCoroutine(activeRoutine);
            activeRoutine = null;
        }

        // Restaure l'etat normal si desactive en cours de route
        if (isTransparent)
        {
            RestoreState();
        }
    }

    private void OnDestroy()
    {
        if (indicateur != null) Destroy(indicateur);
    }

    // ---------------------------------------------------------------- Maintien

    private void Update()
    {
        if (isTransparent || simpleInteractable == null || !simpleInteractable.isActiveAndEnabled)
        {
            if (maintienEnCours) AnnulerMaintien();
            return;
        }

        if (!maintienEnCours)
        {
            ChercherDebutMaintien();
            return;
        }

        // Interacteur detruit ou desactive
        if (interacteurMaintien == null || !interacteurMaintien.isActiveAndEnabled)
        {
            AnnulerMaintien();
            return;
        }

        // Gachette relachee avant la fin : annulation
        if (!interacteurMaintien.selectInput.ReadIsPerformed())
        {
            if (logs) Debug.Log("[MakeTransparent] Maintien annule (gachette relachee) sur " + gameObject.name);
            AnnulerMaintien();
            return;
        }

        if (annulerSiRayonQuitteLeSol && !simpleInteractable.IsHovered(interacteurMaintien))
        {
            if (logs) Debug.Log("[MakeTransparent] Maintien annule (rayon hors du sol) sur " + gameObject.name);
            AnnulerMaintien();
            return;
        }

        float ecoule = Time.time - debutMaintien;
        float progression = dureeMaintien > 0f ? Mathf.Clamp01(ecoule / dureeMaintien) : 1f;

        if (ecoule >= delaiAvantAffichage)
            AfficherIndicateur(progression);

        if (progression >= 1f)
        {
            XRBaseInputInteractor interacteur = interacteurMaintien;
            AnnulerMaintien();
            Activer(interacteur);
        }
    }

    // Le maintien commence quand la gachette est pressee pendant que le rayon survole le sol
    private void ChercherDebutMaintien()
    {
        if (!simpleInteractable.isHovered) return;

        var survols = simpleInteractable.interactorsHovering;
        for (int i = 0; i < survols.Count; i++)
        {
            if (!(survols[i] is XRBaseInputInteractor interacteur) || !interacteur.isActiveAndEnabled) continue;
            if (!interacteur.selectInput.ReadWasPerformedThisFrame()) continue;

            interacteurMaintien = interacteur;
            debutMaintien = Time.time;
            maintienEnCours = true;
            if (logs) Debug.Log("[MakeTransparent] Debut du maintien sur " + gameObject.name + " par " + interacteur.name);
            return;
        }
    }

    private void AnnulerMaintien()
    {
        maintienEnCours = false;
        interacteurMaintien = null;
        CacherIndicateur();
    }

    private void Activer(XRBaseInputInteractor interacteur)
    {
        if (isTransparent || !isActiveAndEnabled) return;

        if (logs) Debug.Log("[MakeTransparent] Transparence activee sur " + gameObject.name);

        if (vibrationALaFin && interacteur != null)
            interacteur.SendHapticImpulse(amplitudeVibration, dureeVibration);

        activeRoutine = StartCoroutine(HandleTransparencyRoutine());
    }

    // ---------------------------------------------------------------- Indicateur

    private void CreerIndicateur()
    {
        if (prefabIndicateur != null)
        {
            indicateur = Instantiate(prefabIndicateur);
            indicateur.name = prefabIndicateur.name + " (" + gameObject.name + ")";
            imageRemplissage = TrouverImageRemplissage(indicateur);
            if (imageRemplissage == null)
                Debug.LogWarning("[MakeTransparent] Aucune Image en mode Filled trouvee dans le prefab indicateur. Mettre Image Type = Filled, Fill Method = Radial 360.", this);
        }
        else
        {
            indicateur = CreerIndicateurParDefaut(out imageRemplissage);
        }

        echelleIndicateur = indicateur.transform.localScale;

        // Le Canvas World Space a besoin d'une camera pour l'ordre d'affichage
        Canvas canvas = indicateur.GetComponentInChildren<Canvas>(true);
        if (canvas != null && canvas.renderMode == RenderMode.WorldSpace && canvas.worldCamera == null)
            canvas.worldCamera = Camera.main;

        // L'indicateur ne doit pas bloquer les rayons
        foreach (Graphic g in indicateur.GetComponentsInChildren<Graphic>(true))
            g.raycastTarget = false;

        indicateur.SetActive(false);
    }

    private Image TrouverImageRemplissage(GameObject racine)
    {
        Image[] images = racine.GetComponentsInChildren<Image>(true);

        if (!string.IsNullOrEmpty(nomImageRemplissage))
        {
            foreach (Image img in images)
                if (img.name == nomImageRemplissage) return img;
        }

        foreach (Image img in images)
            if (img.type == Image.Type.Filled) return img;

        return null;
    }

    private void AfficherIndicateur(float progression)
    {
        if (indicateur == null) return;

        if (!indicateur.activeSelf) indicateur.SetActive(true);

        if (imageRemplissage != null)
            imageRemplissage.fillAmount = courbeRemplissage.Evaluate(progression);

        PlacerIndicateur();
    }

    private void CacherIndicateur()
    {
        if (indicateur == null) return;
        if (imageRemplissage != null) imageRemplissage.fillAmount = 0f;
        if (indicateur.activeSelf) indicateur.SetActive(false);
    }

    private void PlacerIndicateur()
    {
        if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;

        Vector3 position = PositionBoutDuRayon();

        if (cam != null)
        {
            Vector3 versCamera = cam.transform.position - position;
            float distance = versCamera.magnitude;

            if (distance > 1e-4f)
            {
                Vector3 dir = versCamera / distance;
                position += dir * Mathf.Min(decalageVersCamera, distance * 0.5f);

                // Face a la camera (le Canvas regarde vers +Z, on l'oriente dos a la camera)
                indicateur.transform.rotation = Quaternion.LookRotation(-dir, cam.transform.up);
            }

            float distanceFinale = Vector3.Distance(cam.transform.position, position);
            indicateur.transform.localScale = tailleConstanteALEcran ? echelleIndicateur * distanceFinale : echelleIndicateur;
        }

        indicateur.transform.position = position;
    }

    private Vector3 PositionBoutDuRayon()
    {
        if (interacteurMaintien is ICurveInteractionDataProvider courbe &&
            courbe.TryGetCurveEndPoint(out Vector3 bout) != EndPointType.None)
        {
            return bout;
        }

        if (interacteurMaintien != null)
            return interacteurMaintien.transform.position + interacteurMaintien.transform.forward * 1f;

        return transform.position;
    }

    // Anneau genere par code, utilise si aucun prefab n'est renseigne
    private GameObject CreerIndicateurParDefaut(out Image remplissage)
    {
        GameObject racine = new GameObject("IndicateurMaintien (" + gameObject.name + ")");
        Canvas canvas = racine.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 100;

        RectTransform rt = racine.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(100f, 100f);
        // 100 unites UI * 0.0008 = 8 cm vus a 1 m
        racine.transform.localScale = Vector3.one * 0.0008f;

        Sprite anneau = CreerSpriteAnneau(128, 0.72f);

        Image fond = CreerImage("Fond", racine.transform, anneau);
        fond.color = new Color(0f, 0f, 0f, 0.35f);

        remplissage = CreerImage("Remplissage", racine.transform, anneau);
        remplissage.color = new Color(1f, 1f, 1f, 0.95f);
        remplissage.type = Image.Type.Filled;
        remplissage.fillMethod = Image.FillMethod.Radial360;
        remplissage.fillOrigin = (int)Image.Origin360.Top;
        remplissage.fillClockwise = true;
        remplissage.fillAmount = 0f;

        return racine;
    }

    private static Image CreerImage(string nom, Transform parent, Sprite sprite)
    {
        GameObject go = new GameObject(nom, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        Image img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.raycastTarget = false;
        return img;
    }

    private static Sprite CreerSpriteAnneau(int taille, float rayonInterieur)
    {
        Texture2D tex = new Texture2D(taille, taille, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        float centre = (taille - 1) * 0.5f;
        float rExt = centre;
        float rInt = centre * rayonInterieur;

        for (int y = 0; y < taille; y++)
        {
            for (int x = 0; x < taille; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(centre, centre));
                // Bords adoucis sur 1 pixel
                float a = Mathf.Clamp01(rExt - d) * Mathf.Clamp01(d - rInt);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, taille, taille), new Vector2(0.5f, 0.5f), 100f);
    }

    // ---------------------------------------------------------------- Transparence

    private IEnumerator HandleTransparencyRoutine()
    {
        isTransparent = true;

        if (xrTintScript != null) xrTintScript.enabled = false;
        // On desactive uniquement l'interactable pour garder le Collider actif pour la teleportation
        if (simpleInteractable != null) simpleInteractable.enabled = false;

        SetTransparencyState(true);

        yield return waitDuration;

        RestoreState();
        activeRoutine = null;
    }

    private void RestoreState()
    {
        SetTransparencyState(false);

        if (simpleInteractable != null) simpleInteractable.enabled = true;
        if (xrTintScript != null) xrTintScript.enabled = true;

        isTransparent = false;
    }

    private void SetTransparencyState(bool transparent)
    {
        if (runtimeMaterials == null || runtimeMaterials.Length == 0) return;

        float value = transparent ? 1f : 0f;
        int count = applyToAllMaterials ? runtimeMaterials.Length : 1;

        for (int i = 0; i < count; i++)
        {
            Material mat = runtimeMaterials[i];
            if (mat != null && mat.HasProperty(transparencyPropertyId))
            {
                mat.SetFloat(transparencyPropertyId, value);
            }
        }
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (disableDuration < 0f) disableDuration = 0f;
        if (dureeMaintien < 0f) dureeMaintien = 0f;
        if (delaiAvantAffichage < 0f) delaiAvantAffichage = 0f;
        if (rend == null) rend = GetComponent<Renderer>();
        if (simpleInteractable == null) simpleInteractable = GetComponent<XRSimpleInteractable>();
    }
#endif
}
