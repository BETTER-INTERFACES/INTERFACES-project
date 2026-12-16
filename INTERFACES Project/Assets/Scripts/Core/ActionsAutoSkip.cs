using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Passe automatiquement au bilan quelques secondes apres que le joueur a utilise toutes ses actions
/// (phase Action des scenarios 1 et 2 par defaut).
///
/// Fonctionnement : le composant surveille actionCount / actionLimit (SimulationManagerInteraction).
/// Quand le quota est atteint pendant la phase Action, il attend delaiSkip secondes (en affichant un message),
/// puis envoie le score courant et "skip" a GAMA, exactement comme le bouton Skip (InterfaceButton.SkipPhase).
///
/// Le composant se cree tout seul au chargement de la scene. On peut aussi le poser sur un GameObject
/// pour regler ses parametres dans l'Inspector.
///
/// Le passage est annule si la phase Action se termine avant la fin du delai
/// (bouton Skip presse a la main, fin du temps, retour au menu).
/// </summary>
public class ActionsAutoSkip : MonoBehaviour
{
    public static ActionsAutoSkip Instance { get; private set; }

    [Header("Scenarios concernes")]
    [Tooltip("Numeros des scenarios ou le passage automatique est actif (1 = hydraulique, 2 = canicule).")]
    [SerializeField] private List<int> scenarios = new List<int> { 1, 2 };

    [Header("Delai")]
    [Tooltip("Secondes entre la derniere action et le passage automatique au bilan.")]
    [SerializeField, Min(0f)] private float delaiSkip = 5f;

    [Header("Message")]
    [Tooltip("Message affiche pendant l'attente. {0} est remplace par le nombre de secondes restantes. Vide = aucun message.")]
    [SerializeField] private string messageAttente = "Toutes vos actions ont été utilisées. Bilan dans {0} secondes...";
    [Tooltip("Secondes avant d'afficher le message d'attente, pour laisser le temps de lire le retour de la derniere action.")]
    [SerializeField, Min(0f)] private float delaiAvantMessage = 2f;
    [SerializeField] private Color couleurMessage = new Color(1f, 0.7f, 0.3f);

    private Coroutine routine;
    // Evite de relancer le compte a rebours plusieurs fois dans la meme phase Action
    private bool dejaPlanifie;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreerSiAbsent()
    {
        if (FindFirstObjectByType<ActionsAutoSkip>(FindObjectsInactive.Include) == null)
            new GameObject("ActionsAutoSkip").AddComponent<ActionsAutoSkip>();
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
        if (!PhaseActionEnCours())
        {
            // Nouvelle phase Action plus tard : on pourra replanifier
            dejaPlanifie = false;
            return;
        }

        if (dejaPlanifie) return;

        int limite = SimulationManagerInteraction.actionLimit;
        if (limite > 0 && SimulationManagerInteraction.actionCount >= limite)
        {
            dejaPlanifie = true;
            if (routine != null) StopCoroutine(routine);
            routine = StartCoroutine(CompteARebours());
        }
    }

    /// <summary>Annule un passage automatique en attente.</summary>
    public static void Annuler()
    {
        if (Instance != null && Instance.routine != null)
        {
            Instance.StopCoroutine(Instance.routine);
            Instance.routine = null;
        }
    }

    private bool PhaseActionEnCours()
    {
        return SimulationManagerInteraction.scenarioEnCours
            && scenarios.Contains(SimulationManagerInteraction.scenario)
            && PhaseIndicator.PhaseActuelle == PhaseIndicator.Phase.Action;
    }

    private IEnumerator CompteARebours()
    {
        Debug.Log($"[AutoSkip] Toutes les actions utilisees : passage au bilan dans {delaiSkip} s");

        float ecoule = 0f;
        bool messageAffiche = string.IsNullOrEmpty(messageAttente);

        while (ecoule < delaiSkip)
        {
            // Phase Action terminee entre temps (skip manuel, fin du temps, menu) : on n'envoie rien
            if (!PhaseActionEnCours())
            {
                Debug.Log("[AutoSkip] Passage automatique annule (phase Action terminee)");
                routine = null;
                yield break;
            }

            if (!messageAffiche && ecoule >= delaiAvantMessage)
            {
                messageAffiche = true;
                int restant = Mathf.Max(1, Mathf.CeilToInt(delaiSkip - ecoule));
                SendingMessages.Show(string.Format(messageAttente, restant), restant + 1f, couleurMessage);
            }

            ecoule += Time.unscaledDeltaTime;
            yield return null;
        }

        routine = null;

        if (!PhaseActionEnCours()) yield break;

        EnvoyerSkip();
    }

    // Meme sequence que le bouton Skip (InterfaceButton.SkipPhase) : score courant puis "skip".
    // GAMA choisit alors la fin (succes ou echec) selon ce score.
    private static void EnvoyerSkip()
    {
        if (ConnectionManager.Instance == null)
        {
            Debug.LogError("[AutoSkip] ConnectionManager.Instance est null, skip automatique non envoye");
            return;
        }

        string id = ConnectionManager.Instance.GetConnectionId();

        UIRig rig = UIRig.Active;
        if (rig != null && rig.progressBar != null)
        {
            string score = rig.progressBar.BarValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
            ConnectionManager.Instance.SendExecutableAsk("receive_message",
                new Dictionary<string, string> { { "id", id }, { "mes", score } });
            Debug.Log($"[AutoSkip] Score envoye a GAMA : {score}");
        }
        else
        {
            Debug.LogWarning("[AutoSkip] Barre de score introuvable : GAMA garde le dernier score recu.");
        }

        ConnectionManager.Instance.SendExecutableAsk("receive_message",
            new Dictionary<string, string> { { "id", id }, { "mes", "skip" } });
        Debug.Log("[AutoSkip] Envoi du skip automatique");
    }
}
