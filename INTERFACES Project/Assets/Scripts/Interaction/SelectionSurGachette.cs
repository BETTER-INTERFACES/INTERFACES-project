using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Met toutes les actions de jeu sur la gachette.
///
/// Par defaut dans XRI, la "Select" des interacteurs (NearFar, Ray, Direct) est sur le grip,
/// alors que les menus UI sont sur la gachette. Toutes nos actions branchees sur selectEntered
/// (dechets, sediments, noues, branches, zones pass-through, MakeTransparent...) partaient donc
/// sur le grip.
///
/// Ce script applique au lancement des "binding overrides" sur les actions Select / Select Value
/// des interacteurs : chaque binding manette qui pointe sur le grip est redirige vers la gachette.
/// Rien n'est modifie dans l'asset .inputactions : desactiver le composant restaure l'etat d'origine.
///
/// Le hand tracking (pinch) et la teleportation (joystick) ne sont pas touches : seuls les bindings
/// qui contiennent "grip" sont rediriges.
///
/// Mise en place : rien a faire, un objet "[SelectionSurGachette]" est cree automatiquement au
/// lancement si aucun SelectionSurGachette n'existe dans la premiere scene. Pour le regler a la main,
/// ajouter le composant sur un GameObject de la premiere scene chargee (ex: Game Manager).
/// </summary>
[DisallowMultipleComponent]
public class SelectionSurGachette : MonoBehaviour
{
    /// <summary>Passer a false pour ne plus creer l'objet automatiquement au lancement.</summary>
    public static bool CreationAutomatique = true;

    [Header("Remappage")]
    [Tooltip("Redirige la Select (grip) des interacteurs vers la gachette.")]
    [SerializeField] private bool selectionSurGachette = true;

    [Tooltip("Envoie l'Activate (gachette par defaut) sur le grip, pour eviter que la gachette declenche Select ET Activate en meme temps sur un objet selectionne.")]
    [SerializeField] private bool activateSurGrip = true;

    [Header("Detection des interacteurs")]
    [Tooltip("Intervalle (s) entre deux recherches d'interacteurs, pour couvrir les joueurs instancies apres le lancement.")]
    [SerializeField] private float intervalleRecherche = 1f;

    [Header("Debug")]
    [SerializeField] private bool logs = true;

    private readonly HashSet<InputAction> actionsTraitees = new HashSet<InputAction>();
    private readonly List<InputAction> actionsModifiees = new List<InputAction>();
    private Coroutine routineRecherche;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreerSiAbsent()
    {
        if (!CreationAutomatique) return;
        if (FindFirstObjectByType<SelectionSurGachette>(FindObjectsInactive.Include) != null) return;

        GameObject go = new GameObject("[SelectionSurGachette]");
        go.AddComponent<SelectionSurGachette>();
        DontDestroyOnLoad(go);
    }

    private void Awake()
    {
        // Une seule instance : si une autre est deja active (ex: l'instance automatique), celle-ci s'efface
        SelectionSurGachette[] instances = FindObjectsByType<SelectionSurGachette>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (SelectionSurGachette autre in instances)
        {
            if (autre != this && autre.isActiveAndEnabled)
            {
                enabled = false;
                Destroy(this);
                return;
            }
        }
    }

    private void OnEnable()
    {
        routineRecherche = StartCoroutine(RechercheReguliere());
    }

    private void OnDisable()
    {
        if (routineRecherche != null)
        {
            StopCoroutine(routineRecherche);
            routineRecherche = null;
        }
        Restaurer();
    }

    private IEnumerator RechercheReguliere()
    {
        WaitForSeconds attente = new WaitForSeconds(Mathf.Max(0.1f, intervalleRecherche));
        while (true)
        {
            Appliquer();
            yield return attente;
        }
    }

    /// <summary>Applique le remappage sur tous les interacteurs trouves (sans retraiter une action deja faite).</summary>
    public void Appliquer()
    {
        XRBaseInputInteractor[] interacteurs = FindObjectsByType<XRBaseInputInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (XRBaseInputInteractor interacteur in interacteurs)
        {
            if (interacteur == null) continue;

            if (selectionSurGachette)
            {
                Rediriger(ActionPerformed(interacteur.selectInput), "grip", "trigger", interacteur);
                Rediriger(ActionValue(interacteur.selectInput), "grip", "trigger", interacteur);
            }

            if (activateSurGrip)
            {
                Rediriger(ActionPerformed(interacteur.activateInput), "trigger", "grip", interacteur);
                Rediriger(ActionValue(interacteur.activateInput), "trigger", "grip", interacteur);
            }
        }
    }

    /// <summary>Retire tous les overrides poses par ce script.</summary>
    public void Restaurer()
    {
        foreach (InputAction action in actionsModifiees)
        {
            if (action != null) action.RemoveAllBindingOverrides();
        }
        if (logs && actionsModifiees.Count > 0)
            Debug.Log($"[SelectionSurGachette] {actionsModifiees.Count} action(s) restaurees.");

        actionsModifiees.Clear();
        actionsTraitees.Clear();
    }

    private void Rediriger(InputAction action, string depuis, string vers, XRBaseInputInteractor interacteur)
    {
        if (action == null || !actionsTraitees.Add(action)) return;

        bool modifiee = false;
        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];
            if (binding.isComposite) continue;

            string chemin = binding.path;
            if (string.IsNullOrEmpty(chemin)) continue;

            // Uniquement les manettes : on ne touche pas au hand tracking ni aux autres peripheriques
            if (!chemin.Contains("XRController") && !chemin.Contains("Controller")) continue;
            if (chemin.IndexOf(depuis, System.StringComparison.OrdinalIgnoreCase) < 0) continue;

            string nouveau = Remplacer(chemin, depuis, vers);
            if (nouveau == chemin) continue;

            action.ApplyBindingOverride(i, nouveau);
            modifiee = true;

            if (logs)
                Debug.Log($"[SelectionSurGachette] {interacteur.name} : {action.actionMap?.name}/{action.name} {chemin} -> {nouveau}");
        }

        if (modifiee) actionsModifiees.Add(action);
    }

    /// <summary>Remplace "grip" par "trigger" (ou l'inverse) en gardant la casse : {GripButton} -> {TriggerButton}, gripPressed -> triggerPressed.</summary>
    private static string Remplacer(string chemin, string depuis, string vers)
    {
        string depuisMaj = char.ToUpperInvariant(depuis[0]) + depuis.Substring(1);
        string versMaj = char.ToUpperInvariant(vers[0]) + vers.Substring(1);
        return chemin.Replace(depuisMaj, versMaj).Replace(depuis, vers);
    }

    private static InputAction ActionPerformed(XRInputButtonReader lecteur)
    {
        if (lecteur == null) return null;
        switch (lecteur.inputSourceMode)
        {
            case XRInputButtonReader.InputSourceMode.InputActionReference:
                return lecteur.inputActionReferencePerformed != null ? lecteur.inputActionReferencePerformed.action : null;
            case XRInputButtonReader.InputSourceMode.InputAction:
                return lecteur.inputActionPerformed;
            default:
                return null;
        }
    }

    private static InputAction ActionValue(XRInputButtonReader lecteur)
    {
        if (lecteur == null) return null;
        switch (lecteur.inputSourceMode)
        {
            case XRInputButtonReader.InputSourceMode.InputActionReference:
                return lecteur.inputActionReferenceValue != null ? lecteur.inputActionReferenceValue.action : null;
            case XRInputButtonReader.InputSourceMode.InputAction:
                return lecteur.inputActionValue;
            default:
                return null;
        }
    }
}
