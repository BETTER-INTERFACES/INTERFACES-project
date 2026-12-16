using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Visuel des sediments accumules au fond d'une noue (ex: "SedimentAcc0").
/// Ajoute automatiquement au lancement par SimulationManagerInteraction sur le sedimentObject de chaque SwaleController
/// (renseigne a la main, ou trouve automatiquement : enfant dont le nom contient "sediment").
/// On peut aussi l'ajouter a la main pour regler les messages dans l'inspector.
///
/// Role :
/// - au survol du filtre (filter_media) de la noue, les sediments visibles sont surlignes (le filtre est cache dessous)
///   et le message indique la quantite de sediments et l'etat du filtre (colmate) ;
/// - si les sediments ont un collider, il devient interactable : les viser revient a viser le filtre (survol, menu de curage au clic) ;
/// - alerte une seule fois par partie quand le joueur s'approche d'une noue colmatee (scenario 1).
/// L'affichage (actif / inactif) reste pilote par SwaleController.MettreAJourSediments a partir de SedimentsFM envoye par GAMA.
/// </summary>
public class SedimentPile : MonoBehaviour
{
    [Tooltip("Numero de la noue. -1 = automatique : chiffre a la fin du nom de l'objet (SedimentAcc0 -> 0), sinon numero du SwaleController parent.")]
    public int indexNoue = -1;

    [Header("Survol")]
    [Tooltip("Message au survol. {cm} est remplace par la quantite de sediments recue de GAMA.")]
    [TextArea(2, 4)] public string messageSurvol = "Sédiments accumulés : {cm} cm.\nLe filtre de la noue est colmaté, l'eau ne s'infiltre plus.";
    [Tooltip("Message au survol quand GAMA n'a pas encore envoye la quantite de sediments.")]
    [TextArea(2, 4)] public string messageSurvolSansValeur = "Des sédiments se sont accumulés au fond de la noue.\nLe filtre est colmaté, l'eau ne s'infiltre plus.";
    [Tooltip("Ajoute au message en phase d'action, quand il reste des actions.")]
    [TextArea(1, 3)] public string messageAction = "Clique sur le filtre, puis sur « Effectuer curage » (1 action).";
    [Tooltip("Ajoute au message en phase d'observation (avant la phase d'action) uniquement.")]
    [TextArea(1, 3)] public string messageObservation = "Tu pourras curer le filtre pendant la phase d'action.";
    [Tooltip("Ajoute au message en phase d'action quand toutes les actions ont ete utilisees.")]
    [TextArea(1, 3)] public string messageQuotaAtteint = "Tu n'as plus d'action disponible.";
    [Tooltip("Nom (Reference) du booleen du Shader Graph des sediments, passe a 1 au survol et a 0 ensuite (ex: _Hover). Boolean, Exposed coche.")]
    public string hoverBoolProperty = "_Hover";
    [SerializeField] private AudioClip hoverSfx;
    [SerializeField, Range(0f, 1f)] private float hoverSfxVolume = 1f;

    [Header("Alerte de colmatage (scenario 1)")]
    [Tooltip("Affiche un message une seule fois par lancement du scenario 1 quand le joueur s'approche de sediments visibles.")]
    public bool alerteProximite = true;
    [Tooltip("Distance (m) entre la tete du joueur et les sediments qui declenche l'alerte.")]
    public float distanceAlerte = 4f;
    [TextArea(2, 4)] public string messageAlerte = "Beaucoup de sédiments se sont accumulés au fond de cette noue... Son filtre semble colmaté.";
    public float dureeAlerte = 7f;

    private static readonly List<SedimentPile> tous = new List<SedimentPile>();

    /// <summary>Ce que le joueur peut faire sur un filtre a curer, selon la phase en cours (scenario 1).</summary>
    public enum EtatCurage
    {
        Aucun,          // hors scenario 1, ou phase de bilan : rien a indiquer
        Observation,    // phase d'observation : le curage viendra en phase d'action
        Possible,       // phase d'action, il reste des actions : un clic cure le filtre
        QuotaAtteint    // phase d'action, plus aucune action disponible
    }

    /// <summary>
    /// Etat du curage, lu au moment de l'appel (pas de valeur gardee en memoire).
    /// La phase vient de PhaseIndicator (meme source que le texte "Phase : ..." du HUD).
    /// Avant, seul interactionsAutorisees etait lu : le message d'observation s'affichait aussi
    /// en phase d'action quand le quota d'actions etait atteint.
    /// </summary>
    public static EtatCurage EtatActuel()
    {
        if (SimulationManagerInteraction.scenario != 1 || !SimulationManagerInteraction.scenarioEnCours) return EtatCurage.Aucun;

        bool resteActions = SimulationManagerInteraction.actionCount < SimulationManagerInteraction.actionLimit;

        switch (PhaseIndicator.PhaseActuelle)
        {
            case PhaseIndicator.Phase.Action:
                return resteActions ? EtatCurage.Possible : EtatCurage.QuotaAtteint;
            case PhaseIndicator.Phase.Bilan:
                return EtatCurage.Aucun;
            case PhaseIndicator.Phase.Observation:
            case PhaseIndicator.Phase.Decouverte:
                return EtatCurage.Observation;
            default:
                // PhaseIndicator absent : on se fie aux interactions autorisees
                if (!SimulationManagerInteraction.interactionsAutorisees)
                    return SimulationManagerInteraction.actionLimit > 0 ? EtatCurage.QuotaAtteint : EtatCurage.Observation;
                return resteActions ? EtatCurage.Possible : EtatCurage.QuotaAtteint;
        }
    }

    /// <summary>Quantite de sediments (cm) recue de GAMA. Negative tant qu'aucune valeur n'est arrivee.</summary>
    public double SedimentsCm { get; set; } = -1.0;

    private XRBaseInteractable interactable;
    private bool initialise;
    private bool alerteDonnee;
    private SwaleController filtreCache;
    private Camera cameraJoueur;

    public int IndexNoue
    {
        get
        {
            if (indexNoue >= 0) return indexNoue;
            int i = SwaleController.ExtraireIndex(name);
            if (i >= 0) return i;
            return SwaleController.IndexDe(transform.parent);
        }
    }

    public XRBaseInteractable Interactable
    {
        get { Initialiser(); return interactable; }
    }

    /// <summary>Renvoie le SedimentPile de l'objet, en l'ajoutant si besoin.</summary>
    public static SedimentPile Preparer(GameObject obj, int index)
    {
        if (obj == null) return null;
        SedimentPile pile = obj.GetComponent<SedimentPile>();
        if (pile == null)
        {
            pile = obj.AddComponent<SedimentPile>();
            if (SwaleController.ExtraireIndex(obj.name) < 0) pile.indexNoue = index;
        }
        pile.Initialiser();
        return pile;
    }

    /// <summary>Les alertes de colmatage pourront de nouveau s'afficher (appele au lancement du scenario 1).</summary>
    public static void ReinitialiserAlertes()
    {
        foreach (SedimentPile p in tous)
            if (p != null) p.alerteDonnee = false;
    }

    private void Awake()
    {
        Initialiser();
    }

    private void OnDestroy()
    {
        tous.Remove(this);
    }

    /// <summary>
    /// Ajoute un XRSimpleInteractable si besoin. Fonctionne aussi sur un objet desactive.
    /// </summary>
    public void Initialiser()
    {
        if (initialise) return;
        initialise = true;
        if (!tous.Contains(this)) tous.Add(this);

        interactable = GetComponent<XRBaseInteractable>();
        if (interactable == null)
        {
            // Sans collider (cas normal : meshes SM_Sediments_01), le rayon les traverse.
            // Le survol passe alors par le filtre de la noue, qui affiche le message et surligne les sediments.
            if (GetComponentInChildren<Collider>(true) == null)
            {
                Debug.Log($"[Sediments] '{name}' (noue {IndexNoue}) : pas de collider, le survol passe par le filtre de la noue.", this);
                return;
            }
            interactable = gameObject.AddComponent<XRSimpleInteractable>();
        }

        Debug.Log($"[Sediments] '{name}' pret (noue {IndexNoue}) : interactable {(interactable != null ? "OK" : "absent")}.");
    }

    /// <summary>SwaleController du filtre de la meme noue (swaleId "filter_media&lt;index&gt;"), null si introuvable.</summary>
    public SwaleController TrouverSwaleFiltre()
    {
        if (filtreCache != null) return filtreCache;

        string idFiltre = "filter_media" + IndexNoue;
        foreach (SwaleController sc in FindObjectsByType<SwaleController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (sc != null && !string.IsNullOrEmpty(sc.swaleId) && sc.swaleId.Trim() == idFiltre)
            {
                filtreCache = sc;
                break;
            }
        }
        return filtreCache;
    }

    /// <summary>Message a afficher au survol.</summary>
    public string MessageSurvol()
    {
        string msg = SedimentsCm > 0.0
            ? messageSurvol.Replace("{cm}", SedimentsCm.ToString("0.#"))
            : messageSurvolSansValeur;

        string suite;
        switch (EtatActuel())
        {
            case EtatCurage.Possible: suite = messageAction; break;
            case EtatCurage.Observation: suite = messageObservation; break;
            case EtatCurage.QuotaAtteint: suite = messageQuotaAtteint; break;
            default: suite = null; break;
        }

        return string.IsNullOrEmpty(suite) ? msg : msg + "\n" + suite;
    }

    /// <summary>Feedback de survol : booleen du materiau (comme pour les noues), et son.</summary>
    public void Survol(bool on)
    {
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            AppliquerSurvol(r, on);

        if (on && hoverSfx != null)
            AudioSource.PlayClipAtPoint(hoverSfx, Centre(), hoverSfxVolume);
    }

    private void Update()
    {
        if (!alerteProximite || alerteDonnee) return;
        if (SimulationManagerInteraction.scenario != 1) return;

        if (cameraJoueur == null || !cameraJoueur.isActiveAndEnabled) cameraJoueur = Camera.main;
        if (cameraJoueur == null) return;

        Vector3 tete = cameraJoueur.transform.position;
        float distance = Mathf.Sqrt(Bornes().SqrDistance(tete));
        if (distance > distanceAlerte) return;

        alerteDonnee = true;
        if (!string.IsNullOrEmpty(messageAlerte))
            SendingMessages.Show(messageAlerte, dureeAlerte);
    }

    private Bounds Bornes()
    {
        Renderer[] rs = GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(transform.position, Vector3.zero);
        Bounds b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
        return b;
    }

    private Vector3 Centre()
    {
        Renderer r = GetComponentInChildren<Renderer>();
        return r != null ? r.bounds.center : transform.position;
    }

    // Meme fonctionnement que les noues : booleen du materiau via MaterialPropertyBlock.
    // Si le materiau n'a pas la propriete, HoverMaterialFeedback l'indique une fois dans la console.
    private void AppliquerSurvol(Renderer r, bool on)
    {
        if (r == null || string.IsNullOrEmpty(hoverBoolProperty)) return;
        HoverMaterialFeedback.Set(r, hoverBoolProperty, on);
    }
}
