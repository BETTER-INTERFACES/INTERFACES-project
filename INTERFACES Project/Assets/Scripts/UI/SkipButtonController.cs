using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Gere le bouton "Skip" (passer la phase) du HUD, en simulateur comme en casque.
///
/// - Le bouton est cache au debut de chaque phase et n'apparait qu'apres delaiApparition secondes (15 s par defaut).
/// - Le clic est branche par code : le bouton marche meme si l'appel OnClick de la scene n'a pas de cible
///   (c'etait le cas dans l'UI casque, d'ou un bouton inerte en VR).
/// - En casque, le Canvas recoit un TrackedDeviceGraphicRaycaster actif pour que le rayon des manettes touche le bouton.
/// - Apparence : par defaut le script NE TOUCHE PAS au bouton (position, taille, couleurs, texte, police).
///   On le regle directement dans la scene ou le prefab DisplayCanvas (objet SkipButton).
///   Cocher Piloter Apparence pour que le script impose a la place les valeurs de l'Inspector.
/// - Un clic envoie le score courant puis "skip" a GAMA (meme sequence qu'avant), annule le skip automatique
///   en attente (ActionsAutoSkip) et bloque le bouton jusqu'au changement de phase pour eviter les doubles envois.
///
/// Pour regler le delai et les options : poser ce composant sur un GameObject de la scene.
/// S'il est absent, il se cree tout seul avec les valeurs par defaut ci-dessous.
/// Le bouton est pris dans le champ Skip Button de l'UIRig actif, sinon cherche par nom (SkipButton) sous le Display Canvas.
/// </summary>
public class SkipButtonController : MonoBehaviour
{
    public static SkipButtonController Instance { get; private set; }

    [Header("Apparition")]
    [Tooltip("Secondes apres le debut d'une phase avant d'afficher le bouton.")]
    [SerializeField, Min(0f)] private float delaiApparition = 30f;
    [Tooltip("Duree du fondu d'apparition (secondes).")]
    [SerializeField, Min(0f)] private float dureeFondu = 0.4f;
    [Tooltip("Opacite du bouton une fois affiche (1 = opaque). Baisser pour un bouton plus discret.")]
    [SerializeField, Range(0.1f, 1f)] private float opaciteAffichee = 1f;
    [SerializeField] private bool skipEnDecouverte = true;
    [SerializeField] private bool skipEnObservation = true;
    [SerializeField] private bool skipEnAction = true;
    [SerializeField] private bool skipEnBilan = true;

    [Header("Message a l'apparition (optionnel)")]
    [Tooltip("Message court affiche quand le bouton apparait. Vide = aucun message.")]
    [SerializeField] private string messageApparition = "";
    [SerializeField, Min(0f)] private float dureeMessageApparition = 3f;
    [SerializeField] private Color couleurMessage = new Color(0.55f, 0.9f, 0.6f);

    [Header("Apparence")]
    [Tooltip("Decoche (defaut) : le bouton garde l'apparence reglee dans la scene. Coche : le script impose libelle, couleurs, taille et position ci-dessous.")]
    [SerializeField] private bool piloterApparence = false;
    [Tooltip("Agrandissement du bouton au survol du rayon (1 = aucun). Actif meme si Piloter Apparence est decoche.")]
    [SerializeField, Min(1f)] private float echelleSurvol = 1f;
    [Tooltip("Texte affiche pendant l'envoi du skip. Vide = le texte du bouton ne change pas.")]
    [SerializeField] private string texteEnvoi = "Patientez...";

    [Header("Libelle (si Piloter Apparence)")]
    [SerializeField] private string texteBouton = "Phase suivante";

    [Header("Couleurs (si Piloter Apparence)")]
    [SerializeField] private Color couleurNormale = new Color(0.12f, 0.45f, 0.25f, 0.92f);
    [SerializeField] private Color couleurSurvol = new Color(0.2f, 0.7f, 0.38f, 1f);
    [SerializeField] private Color couleurAppui = new Color(0.08f, 0.3f, 0.16f, 1f);
    [SerializeField] private Color couleurDesactive = new Color(0.25f, 0.25f, 0.25f, 0.7f);
    [SerializeField] private Color couleurTexte = Color.white;

    [Header("Mise en forme en casque (si Piloter Apparence)")]
    [Tooltip("Coche : en casque, le bouton est replace et agrandi avec les valeurs ci-dessous (repere : centre du Canvas 1920x1080).")]
    [SerializeField] private bool reformaterEnCasque = true;
    [SerializeField] private Vector2 positionCasque = new Vector2(0f, -320f);
    [SerializeField] private Vector2 tailleCasque = new Vector2(340f, 90f);
    [SerializeField] private float taillePoliceCasque = 40f;

    [Header("Mise en forme en simulateur (si Piloter Apparence)")]
    [SerializeField] private bool reformaterEnSimulateur = false;
    [SerializeField] private Vector2 tailleSimulateur = new Vector2(180f, 50f);
    [SerializeField] private float taillePoliceSimulateur = 24f;

    [Header("Securite")]
    [Tooltip("Si GAMA ne change pas de phase apres un clic, le bouton redevient cliquable apres ce delai (secondes).")]
    [SerializeField, Min(1f)] private float delaiDeblocage = 6f;

    // ---------------------------------------------------------------- Etat

    private UIRig rigCourant;
    private Button bouton;
    private CanvasGroup groupe;
    private TMP_Text texte;
    private RectTransform rect;
    private Vector3 echelleBase = Vector3.one;

    private PhaseIndicator.Phase phaseSuivie = PhaseIndicator.Phase.Aucune;
    private float debutPhase;
    private bool visible;
    private bool envoiEnCours;
    private float heureEnvoi;
    private Coroutine fondu;
    private string texteOriginal;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreerSiAbsent()
    {
        if (FindFirstObjectByType<SkipButtonController>(FindObjectsInactive.Include) == null)
            new GameObject("SkipButtonController").AddComponent<SkipButtonController>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Update()
    {
        if (!PreparerBouton()) return;

        PhaseIndicator.Phase phase = PhaseIndicator.PhaseActuelle;

        // Nouvelle phase : on cache le bouton et on relance le compte a rebours d'apparition
        if (phase != phaseSuivie)
        {
            phaseSuivie = phase;
            debutPhase = Time.unscaledTime;
            envoiEnCours = false;
            AppliquerVisible(false, true);
            MettreAJourLibelle();
        }

        // Securite : GAMA n'a pas change de phase apres le clic
        if (envoiEnCours && Time.unscaledTime - heureEnvoi > delaiDeblocage)
        {
            envoiEnCours = false;
            MettreAJourLibelle();
            Debug.LogWarning("[Skip] Pas de changement de phase apres le skip : bouton de nouveau actif.");
        }

        bool doitEtreVisible = PhaseAutorisee(phase) && Time.unscaledTime - debutPhase >= delaiApparition;

        if (doitEtreVisible != visible)
        {
            AppliquerVisible(doitEtreVisible, false);
            if (doitEtreVisible && !string.IsNullOrEmpty(messageApparition))
                SendingMessages.Show(messageApparition, dureeMessageApparition, couleurMessage, -1);
        }

        if (groupe != null)
        {
            groupe.interactable = visible && !envoiEnCours;
            groupe.blocksRaycasts = visible;
        }
    }

    // ================================================================= API publique

    /// <summary>Secondes restantes avant l'apparition du bouton dans la phase en cours (0 s'il est deja affiche).</summary>
    public float SecondesAvantApparition => Mathf.Max(0f, delaiApparition - (Time.unscaledTime - debutPhase));

    /// <summary>
    /// Envoie a GAMA le score courant puis "skip". Utilise par le bouton et par InterfaceButton.SkipPhase.
    /// GAMA choisit alors la suite (et la fin succes ou echec) selon ce score.
    /// </summary>
    public static void EnvoyerSkip()
    {
        if (ConnectionManager.Instance == null)
        {
            Debug.LogError("[Skip] ConnectionManager.Instance est null, skip non envoye");
            return;
        }

        // Evite un second skip envoye par le passage automatique en attente
        ActionsAutoSkip.Annuler();

        string id = ConnectionManager.Instance.GetConnectionId();
        if (string.IsNullOrEmpty(id))
            Debug.LogWarning("[Skip] Connection id vide : GAMA ne saura pas a quel joueur associer le skip.");

        UIRig rig = UIRig.Active;
        if (rig != null && rig.progressBar != null)
        {
            string score = rig.progressBar.BarValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
            ConnectionManager.Instance.SendExecutableAsk("receive_message",
                new Dictionary<string, string> { { "id", id }, { "mes", score } });
            Debug.Log($"[Skip] Score envoye a GAMA : {score}");
        }
        else
        {
            Debug.LogWarning("[Skip] Barre de score introuvable : GAMA garde le dernier score recu.");
        }

        ConnectionManager.Instance.SendExecutableAsk("receive_message",
            new Dictionary<string, string> { { "id", id }, { "mes", "skip" } });
        Debug.Log("[Skip] Envoi du skip a GAMA");
    }

    // ================================================================= Interne

    private void SurClic()
    {
        if (!visible || envoiEnCours) return;

        envoiEnCours = true;
        heureEnvoi = Time.unscaledTime;
        MettreAJourLibelle();
        if (rect != null) rect.localScale = echelleBase;

        Debug.Log($"[Skip] Bouton presse en phase {phaseSuivie}");
        EnvoyerSkip();
    }

    private bool PhaseAutorisee(PhaseIndicator.Phase phase)
    {
        switch (phase)
        {
            case PhaseIndicator.Phase.Decouverte: return skipEnDecouverte;
            case PhaseIndicator.Phase.Observation: return skipEnObservation;
            case PhaseIndicator.Phase.Action: return skipEnAction;
            case PhaseIndicator.Phase.Bilan: return skipEnBilan;
            default: return false;
        }
    }

    // Trouve et configure le bouton de la variante d'UI active. Renvoie false si rien n'est disponible.
    private bool PreparerBouton()
    {
        UIRig rig = UIRig.Active;
        if (rig == null) return false;

        if (rig == rigCourant && bouton != null) return true;

        rigCourant = rig;
        bouton = TrouverBouton(rig);
        if (bouton == null)
        {
            Debug.LogWarning("[Skip] Aucun bouton Skip trouve dans l'UIRig actif (champ Skip Button vide et aucun objet 'SkipButton').");
            enabled = false;
            return false;
        }

        rect = bouton.GetComponent<RectTransform>();
        texte = bouton.GetComponentInChildren<TMP_Text>(true);
        texteOriginal = texte != null ? texte.text : "";
        groupe = bouton.GetComponent<CanvasGroup>();
        if (groupe == null) groupe = bouton.gameObject.AddComponent<CanvasGroup>();

        bool casque = !PlatformModeSwitcher.IsSimulatorMode;

        BrancherClic();
        if (piloterApparence) AppliquerStyle(casque);
        AssurerRaycaster(casque);
        if (echelleSurvol > 1.001f) AjouterSurvol();

        if (rect != null) echelleBase = rect.localScale;
        bouton.gameObject.SetActive(true);

        // Repart de zero : le bouton sera cache puis reaffiche selon la phase
        phaseSuivie = (PhaseIndicator.Phase)(-1);
        visible = true;
        Debug.Log($"[Skip] Bouton configure ({(casque ? "casque" : "simulateur")}) : apparition {delaiApparition} s apres le debut de chaque phase.");
        return true;
    }

    private static Button TrouverBouton(UIRig rig)
    {
        if (rig.skipButton != null) return rig.skipButton;

        Transform racine = rig.displayCanvas != null ? rig.displayCanvas.transform : rig.transform;
        foreach (Button b in racine.GetComponentsInChildren<Button>(true))
        {
            if (b.name == "SkipButton") return b;
        }
        // Dernier recours : un bouton dont l'OnClick appelle SkipPhase
        foreach (Button b in racine.GetComponentsInChildren<Button>(true))
        {
            for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
            {
                if (b.onClick.GetPersistentMethodName(i) == "SkipPhase") return b;
            }
        }
        return null;
    }

    // Coupe les appels SkipPhase de la scene (cible parfois vide) et branche le clic par code
    private void BrancherClic()
    {
        for (int i = 0; i < bouton.onClick.GetPersistentEventCount(); i++)
        {
            if (bouton.onClick.GetPersistentMethodName(i) == "SkipPhase")
                bouton.onClick.SetPersistentListenerState(i, UnityEventCallState.Off);
        }
        bouton.onClick.RemoveListener(SurClic);
        bouton.onClick.AddListener(SurClic);
    }

    private void AppliquerStyle(bool casque)
    {
        Image image = bouton.targetGraphic as Image;
        if (image == null) image = bouton.GetComponent<Image>();
        if (image != null)
        {
            // Couleur de base blanche : la teinte du ColorBlock donne directement la couleur voulue
            image.color = Color.white;
            image.raycastTarget = true;
            bouton.targetGraphic = image;
        }

        bouton.transition = Selectable.Transition.ColorTint;
        ColorBlock cb = bouton.colors;
        cb.normalColor = couleurNormale;
        cb.highlightedColor = couleurSurvol;
        cb.selectedColor = couleurNormale; // en VR le bouton reste "selectionne" apres le clic : pas de couleur de survol figee
        cb.pressedColor = couleurAppui;
        cb.disabledColor = couleurDesactive;
        cb.colorMultiplier = 1f;
        cb.fadeDuration = 0.08f;
        bouton.colors = cb;

        // Pas de navigation clavier/manette : evite qu'il reste selectionne
        Navigation nav = bouton.navigation;
        nav.mode = Navigation.Mode.None;
        bouton.navigation = nav;

        bool reformater = casque ? reformaterEnCasque : reformaterEnSimulateur;

        if (rect != null && reformater)
        {
            if (casque)
            {
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = positionCasque;
                rect.sizeDelta = tailleCasque;
            }
            else
            {
                rect.sizeDelta = tailleSimulateur;
            }
            // Au premier plan du HUD : rien ne passe devant pour le rayon
            rect.SetAsLastSibling();
        }

        if (texte != null)
        {
            texte.text = texteBouton;
            texte.color = couleurTexte;
            texte.alignment = TextAlignmentOptions.Center;
            texte.raycastTarget = false;
            if (reformater)
            {
                texte.enableAutoSizing = false;
                texte.fontSize = casque ? taillePoliceCasque : taillePoliceSimulateur;
                texte.fontStyle = FontStyles.Bold;
            }
            // Le texte occupe tout le bouton
            RectTransform tr = texte.rectTransform;
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero;
            tr.offsetMax = Vector2.zero;
        }
    }

    // En casque, le rayon des manettes ne touche l'UI que via un TrackedDeviceGraphicRaycaster actif sur le Canvas
    private void AssurerRaycaster(bool casque)
    {
        Canvas canvas = bouton.GetComponentInParent<Canvas>(true);
        if (canvas == null) return;
        canvas = canvas.rootCanvas;

        if (canvas.renderMode == RenderMode.WorldSpace)
        {
            if (canvas.worldCamera == null && Camera.main != null) canvas.worldCamera = Camera.main;

            if (casque)
            {
                TrackedDeviceGraphicRaycaster tdgr = canvas.GetComponent<TrackedDeviceGraphicRaycaster>();
                if (tdgr == null)
                {
                    tdgr = canvas.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
                    Debug.Log("[Skip] TrackedDeviceGraphicRaycaster ajoute au Canvas du HUD casque.");
                }
                tdgr.enabled = true;
            }
        }
        else
        {
            // Screen Space (simulateur) : le GraphicRaycaster classique doit etre actif
            GraphicRaycaster gr = canvas.GetComponent<GraphicRaycaster>();
            if (gr == null) gr = canvas.gameObject.AddComponent<GraphicRaycaster>();
            gr.enabled = true;
        }

        if (casque && EventSystem.current != null
            && EventSystem.current.GetComponent<XRUIInputModule>() == null)
        {
            Debug.LogWarning("[Skip] L'EventSystem n'a pas de XRUIInputModule : le rayon des manettes ne pourra pas cliquer sur l'UI.");
        }
    }

    // Leger agrandissement au survol du rayon ou de la souris : retour visuel clair en VR
    private void AjouterSurvol()
    {
        EventTrigger trigger = bouton.GetComponent<EventTrigger>();
        if (trigger == null) trigger = bouton.gameObject.AddComponent<EventTrigger>();

        AjouterEntree(trigger, EventTriggerType.PointerEnter, _ =>
        {
            if (rect != null && visible && !envoiEnCours) rect.localScale = echelleBase * echelleSurvol;
        });
        AjouterEntree(trigger, EventTriggerType.PointerExit, _ =>
        {
            if (rect != null) rect.localScale = echelleBase;
        });
    }

    private static void AjouterEntree(EventTrigger trigger, EventTriggerType type, UnityAction<BaseEventData> action)
    {
        EventTrigger.Entry entree = new EventTrigger.Entry { eventID = type };
        entree.callback.AddListener(action);
        trigger.triggers.Add(entree);
    }

    private void MettreAJourLibelle()
    {
        if (texte == null) return;
        string normal = piloterApparence ? texteBouton : texteOriginal;
        texte.text = (envoiEnCours && !string.IsNullOrEmpty(texteEnvoi)) ? texteEnvoi : normal;
    }

    private void AppliquerVisible(bool afficher, bool immediat)
    {
        visible = afficher;
        if (groupe == null) return;

        if (!afficher && rect != null) rect.localScale = echelleBase;

        if (fondu != null)
        {
            StopCoroutine(fondu);
            fondu = null;
        }

        float cible = afficher ? opaciteAffichee : 0f;
        if (immediat || dureeFondu <= 0f || !isActiveAndEnabled)
        {
            groupe.alpha = cible;
        }
        else
        {
            fondu = StartCoroutine(Fondu(cible));
        }

        groupe.interactable = afficher && !envoiEnCours;
        groupe.blocksRaycasts = afficher;
    }

    private IEnumerator Fondu(float cible)
    {
        float depart = groupe.alpha;
        float t = 0f;
        while (t < dureeFondu)
        {
            t += Time.unscaledDeltaTime;
            groupe.alpha = Mathf.Lerp(depart, cible, t / dureeFondu);
            yield return null;
        }
        groupe.alpha = cible;
        fondu = null;
    }
}
