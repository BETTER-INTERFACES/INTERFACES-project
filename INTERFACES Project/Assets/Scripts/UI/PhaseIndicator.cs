using System.Collections;
using UnityEngine;
using TMPro;

/// <summary>
/// Indique au joueur la phase de jeu en cours (Decouverte, Observation, Action, Bilan), sans ajouter de panneau :
/// - un texte de phase dans le HUD existant (champ "Phase Text" de l'UIRig, a placer au-dessus
///   de la barre "potentiel de biodiversite") ;
/// - un message SendingMessages a chaque changement de phase, affiche APRES les messages propres au scenario.
///
/// Le composant se cree tout seul au premier message GAMA s'il n'est pas dans la scene.
/// On peut aussi le poser sur un GameObject vide pour regler les textes, couleurs et delais dans l'inspecteur.
///
/// Appels :
/// - PhaseIndicator.Instance.Appliquer(message.scenario, message.phase) a chaque message GAMA
/// - PhaseIndicator.Instance.NoterMessageScenario() a chaque message_ recu de GAMA
/// - PhaseIndicator.Instance.SignalerActionRefusee() quand une selection est refusee
/// </summary>
public class PhaseIndicator : MonoBehaviour
{
    public enum Phase { Aucune, Decouverte, Observation, Action, Bilan }

    [System.Serializable]
    public class PhaseStyle
    {
        [Tooltip("Nom affiche dans le HUD")]
        public string nom;
        [Tooltip("Message affiche au changement de phase")]
        [TextArea] public string message;
        public Color couleur = Color.white;
    }

    [Header("Textes et couleurs des phases")]
    public PhaseStyle styleDecouverte = new PhaseStyle
    {
        nom = "Découverte",
        message = "Phase de découverte : explorez librement le site.",
        couleur = new Color(0.45f, 0.85f, 0.55f)
    };

    public PhaseStyle styleObservation = new PhaseStyle
    {
        nom = "Observation",
        message = "Phase d'observation : observez les noues et repérez les problèmes. Vous ne pouvez pas encore agir.",
        couleur = new Color(0.45f, 0.75f, 1f)
    };

    public PhaseStyle styleAction = new PhaseStyle
    {
        nom = "Action",
        message = "Phase d'action : sélectionnez un élément pour agir. Vos actions sont limitées.",
        couleur = new Color(1f, 0.7f, 0.3f)
    };

    public PhaseStyle styleBilan = new PhaseStyle
    {
        nom = "Bilan",
        message = "Phase de bilan : découvrez les conséquences de vos choix. Retour au menu à la fin du compte à rebours, ou avec Skip.",
        couleur = new Color(0.8f, 0.6f, 1f)
    };

    [Header("Texte du HUD")]
    [Tooltip("Optionnel : texte de phase. Vide : on prend le champ Phase Text de l'UIRig actif.")]
    public TMP_Text phaseText;
    [Tooltip("Prefixe ajoute devant le nom de la phase")]
    public string prefixe = "Phase : ";

    [Header("Message de phase")]
    [Tooltip("Duree d'affichage du message de phase (secondes)")]
    public float dureeMessage = 6f;
    [Tooltip("Attente minimale apres le changement de phase, pour laisser arriver les messages du scenario (secondes)")]
    public float delaiMinimum = 1.5f;
    [Tooltip("Duree d'affichage supposee d'un message de scenario (SendingMessages.Show : 7 s par defaut)")]
    public float dureeMessageScenario = 7f;
    [Tooltip("Marge apres la fin d'un message de scenario avant d'afficher le message de phase (secondes)")]
    public float marge = 1f;

    [Header("Action refusee")]
    [Tooltip("Message affiche quand le joueur essaie d'agir hors phase Action (vide : rien)")]
    public string messageActionRefusee = "Phase d'observation : aucune action possible pour l'instant.";
    public float dureeMessageRefus = 3f;

    [Header("Son (optionnel)")]
    public AudioClip sonChangementPhase;
    [Range(0f, 1f)] public float volume = 0.6f;

    // ---------------------------------------------------------------- Etat

    private static PhaseIndicator instance;

    public static PhaseIndicator Instance
    {
        get
        {
            if (instance == null)
            {
                instance = FindFirstObjectByType<PhaseIndicator>(FindObjectsInactive.Include);
                if (instance == null)
                {
                    instance = new GameObject("PhaseIndicator").AddComponent<PhaseIndicator>();
                }
            }
            return instance;
        }
    }

    public Phase PhaseCourante { get; private set; } = Phase.Aucune;

    /// <summary>
    /// Phase en cours, sans creer le composant s'il n'existe pas encore (Aucune dans ce cas).
    /// A utiliser pour une simple lecture (messages de survol, indicateur...).
    /// </summary>
    public static Phase PhaseActuelle => instance != null ? instance.PhaseCourante : Phase.Aucune;

    private Phase dernierePhaseGama = Phase.Aucune;
    private float occupeJusqua;        // heure (Time.unscaledTime) jusqu'a laquelle un message de scenario est affiche
    private Coroutine messageRoutine;
    private AudioSource audioSource;

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
    }

    // ================================================================= API publique

    /// <summary>
    /// A appeler a chaque message GAMA (scenario et phase peuvent etre vides).
    /// - scenario "menu" : texte masque
    /// - scenario "0" : Decouverte
    /// - phase "active" : Action
    /// - phase "bilan" : Bilan (envoyee par GAMA a la fin d'un scenario)
    /// - phase "passive" : Observation au lancement d'un scenario ("1" ou "2"), Bilan si elle suit une phase Action
    /// </summary>
    public void Appliquer(string scenario, string phase)
    {
        if (scenario == "menu")
        {
            dernierePhaseGama = Phase.Aucune;
            ChangerPhase(Phase.Aucune);
            return;
        }

        if (scenario == "0")
        {
            dernierePhaseGama = Phase.Aucune;
            ChangerPhase(Phase.Decouverte);
            return;
        }

        if (phase == "active")
        {
            dernierePhaseGama = Phase.Action;
            ChangerPhase(Phase.Action);
            return;
        }

        // Phase de bilan envoyee explicitement par GAMA (etats de fin des scenarios 1 et 2)
        if (phase == "bilan")
        {
            dernierePhaseGama = Phase.Bilan;
            ChangerPhase(Phase.Bilan);
            return;
        }

        if (phase == "passive")
        {
            bool lancementScenario = scenario == "1" || scenario == "2";
            Phase nouvelle = (!lancementScenario && dernierePhaseGama == Phase.Action) ? Phase.Bilan : Phase.Observation;
            dernierePhaseGama = nouvelle;
            ChangerPhase(nouvelle);
        }
    }

    /// <summary>
    /// A appeler quand un message propre au scenario (message_ GAMA) est affiche :
    /// le message de phase attendra qu'il soit termine.
    /// </summary>
    public void NoterMessageScenario()
    {
        occupeJusqua = Mathf.Max(occupeJusqua, Time.unscaledTime + dureeMessageScenario + marge);
    }

    /// <summary>Force une phase (utile pour tester depuis un autre script).</summary>
    public void ChangerPhase(Phase nouvelle)
    {
        if (nouvelle == PhaseCourante) return;
        PhaseCourante = nouvelle;

        MettreAJourTexte();

        if (messageRoutine != null)
        {
            StopCoroutine(messageRoutine);
            messageRoutine = null;
        }

        if (nouvelle == Phase.Aucune) return;

        messageRoutine = StartCoroutine(MessageApresScenario(StylePour(nouvelle)));
        Debug.Log($"[Phase] Nouvelle phase : {nouvelle}");
    }

    /// <summary>Rappelle au joueur qu'il ne peut pas agir dans la phase en cours.</summary>
    public void SignalerActionRefusee()
    {
        if (PhaseCourante != Phase.Observation && PhaseCourante != Phase.Decouverte) return;
        if (string.IsNullOrEmpty(messageActionRefusee)) return;
        if (Time.unscaledTime < occupeJusqua || messageRoutine != null) return; // ne coupe pas un message en cours

        SendingMessages.Show(messageActionRefusee, dureeMessageRefus, styleObservation.couleur, 0);
    }

    // ================================================================= Interne

    private PhaseStyle StylePour(Phase phase)
    {
        switch (phase)
        {
            case Phase.Decouverte: return styleDecouverte;
            case Phase.Observation: return styleObservation;
            case Phase.Action: return styleAction;
            case Phase.Bilan: return styleBilan;
            default: return styleObservation;
        }
    }

    private TMP_Text TexteHUD()
    {
        if (phaseText != null) return phaseText;
        UIRig rig = UIRig.Active;
        return rig != null ? rig.phaseText : null;
    }

    private void MettreAJourTexte()
    {
        TMP_Text txt = TexteHUD();
        if (txt == null) return;

        if (PhaseCourante == Phase.Aucune)
        {
            txt.text = "";
            txt.gameObject.SetActive(false);
            return;
        }

        PhaseStyle style = StylePour(PhaseCourante);
        txt.gameObject.SetActive(true);
        txt.text = prefixe + style.nom;
        txt.color = style.couleur;
    }

    // Attend que les messages du scenario soient passes, puis affiche le message de phase
    private IEnumerator MessageApresScenario(PhaseStyle style)
    {
        yield return new WaitForSecondsRealtime(delaiMinimum);

        while (Time.unscaledTime < occupeJusqua)
        {
            yield return null;
        }

        if (!string.IsNullOrEmpty(style.message))
        {
            // priorite 0 : un nouveau message de scenario peut le remplacer, les messages de survol (-1) non
            SendingMessages.Show(style.message, dureeMessage, style.couleur, 0);
        }
        JouerSon();
        messageRoutine = null;
    }

    private void JouerSon()
    {
        if (sonChangementPhase == null) return;
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
        }
        audioSource.PlayOneShot(sonChangementPhase, volume);
    }
}
