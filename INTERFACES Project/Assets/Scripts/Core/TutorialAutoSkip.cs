using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Passe automatiquement a la suite (retour au menu) quelques secondes apres la fin du tutoriel (scenario 0).
///
/// Utilisation : RemoveObjects appelle TutorialAutoSkip.Planifier() quand le dechet du tutoriel est ramasse.
/// Le composant peut etre pose sur un objet de la scene pour regler ses parametres dans l'Inspector ;
/// s'il est absent, il est cree automatiquement avec les valeurs par defaut.
///
/// Le passage est annule si le joueur quitte le scenario 0 avant la fin du delai
/// (bouton Skip presse a la main, retour au menu envoye par GAMA, autre scenario lance).
/// </summary>
public class TutorialAutoSkip : MonoBehaviour
{
    public static TutorialAutoSkip Instance { get; private set; }

    [Header("Delai")]
    [Tooltip("Secondes entre la fin du tutoriel et le passage automatique a la suite.")]
    [SerializeField, Min(0f)] private float delaiSkip = 5f;

    [Header("Message")]
    [Tooltip("Message affiche pendant l'attente. {0} est remplace par le nombre de secondes restantes. Vide = aucun message.")]
    [SerializeField] private string messageAttente = "Bravo, tutoriel termine ! Retour au menu dans {0} secondes.";
    [Tooltip("Secondes avant d'afficher le message d'attente, pour laisser le temps de lire le message du dechet ramasse.")]
    [SerializeField, Min(0f)] private float delaiAvantMessage = 2f;

    private Coroutine routine;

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

    /// <summary>Lance le compte a rebours de fin de tutoriel (sans effet hors du scenario 0).</summary>
    public static void Planifier()
    {
        if (!TutorielEnCours())
            return;

        if (Instance == null)
        {
            Instance = FindFirstObjectByType<TutorialAutoSkip>();
            if (Instance == null)
                Instance = new GameObject("TutorialAutoSkip").AddComponent<TutorialAutoSkip>();
        }

        Instance.Demarrer();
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

    private void Demarrer()
    {
        if (routine != null) StopCoroutine(routine);
        routine = StartCoroutine(CompteARebours());
    }

    private static bool TutorielEnCours()
    {
        return SimulationManagerInteraction.scenarioEnCours && SimulationManagerInteraction.scenario == 0;
    }

    private IEnumerator CompteARebours()
    {
        Debug.Log($"[Tutoriel] Termine : passage automatique dans {delaiSkip} s");

        float ecoule = 0f;
        bool messageAffiche = string.IsNullOrEmpty(messageAttente);

        while (ecoule < delaiSkip)
        {
            // Le joueur a quitte le tutoriel entre temps : on ne renvoie pas de skip
            if (!TutorielEnCours())
            {
                Debug.Log("[Tutoriel] Passage automatique annule (scenario quitte)");
                routine = null;
                yield break;
            }

            if (!messageAffiche && ecoule >= delaiAvantMessage)
            {
                messageAffiche = true;
                int restant = Mathf.Max(1, Mathf.CeilToInt(delaiSkip - ecoule));
                SendingMessages.Show(string.Format(messageAttente, restant), restant + 1f);
            }

            ecoule += Time.unscaledDeltaTime;
            yield return null;
        }

        routine = null;

        if (!TutorielEnCours()) yield break;

        EnvoyerSkip();
    }

    // Meme message que le bouton Skip (InterfaceButton.SkipPhase) : GAMA quitte alors situation0 et renvoie le menu
    private static void EnvoyerSkip()
    {
        if (ConnectionManager.Instance == null)
        {
            Debug.LogError("[Tutoriel] ConnectionManager.Instance est null, skip automatique non envoye");
            return;
        }

        Dictionary<string, string> args = new Dictionary<string, string> {
            {"id", ConnectionManager.Instance.GetConnectionId() },
            {"mes", "skip" }};

        Debug.Log("[Tutoriel] Envoi du skip automatique");
        ConnectionManager.Instance.SendExecutableAsk("receive_message", args);
    }
}
