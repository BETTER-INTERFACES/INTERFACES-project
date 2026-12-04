using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Affiche le tooltip principal (message + barre de vie) quand un controleur survole l'interactable.
/// Le script peut etre place sur n'importe quel objet : les champs "Objets references" permettent de pointer
/// vers un autre interactable / collider (detection du survol) et un autre objet (cible du tooltip).
/// </summary>
public class VRHoverObjet : MonoBehaviour
{
    [Header("Configuration du texte")]
    public string messageAAfficher;

    [Header("Swale Health")]
    public float health = 0.5f;

    [Header("Identifiant unique")]
    public int idGama;

    [Header("Objets references (vide = cet objet)")]
    [Tooltip("XRSimpleInteractable qui detecte le survol. Prioritaire sur Hover Collider.")]
    public XRSimpleInteractable hoverInteractable;

    [Tooltip("Collider dont l'interactable (sur lui ou un parent) detecte le survol. Utilise si Hover Interactable est vide.")]
    public Collider hoverCollider;

    [Tooltip("Objet sur lequel le tooltip s'ancre. Son SwaleController (sur lui, un parent ou un enfant) donne la barre de vie en direct. Son nom EmptyN sert a retrouver la sante du SimulationManager.")]
    public Transform tooltipTarget;

    private XRSimpleInteractable interactable;
    private bool warnedBadName;

    private Transform Target => tooltipTarget != null ? tooltipTarget : transform;

    private XRSimpleInteractable ResolveInteractable()
    {
        if (hoverInteractable != null) return hoverInteractable;

        if (hoverCollider != null)
        {
            XRSimpleInteractable fromCollider = hoverCollider.GetComponentInParent<XRSimpleInteractable>();
            if (fromCollider != null) return fromCollider;
        }

        return GetComponent<XRSimpleInteractable>();
    }

    void OnEnable()
    {
        interactable = ResolveInteractable();
        if (interactable == null)
        {
            Debug.LogWarning("[VRHoverObjet] Aucun XRSimpleInteractable trouve. Assigne Hover Interactable ou Hover Collider, ou ajoute un XRSimpleInteractable sur cet objet.", this);
            return;
        }

        interactable.hoverEntered.AddListener(OnHoverEnter);
        interactable.hoverExited.AddListener(OnHoverExit);
    }

    void OnDisable()
    {
        if (interactable == null) return;

        interactable.hoverEntered.RemoveListener(OnHoverEnter);
        interactable.hoverExited.RemoveListener(OnHoverExit);
        interactable = null;

        // Si le script est desactive pendant le survol, on retire son tooltip
        if (TooltipManager.Instance != null)
        {
            TooltipManager.Instance.MasquerTooltip(Target);
        }
    }

    private void OnHoverEnter(HoverEnterEventArgs args)
    {
        // Valeur de secours : le champ health. Utilisee si le nom de la cible ne suit pas le format "EmptyN"
        // ou si le SimulationManager est absent. Une exception ici bloquerait les autres listeners du meme survol.
        float currentHealth = health;

        if (SimulationManager.Instance != null)
        {
            if (int.TryParse(Target.name.Replace("Empty", ""), out int idx))
            {
                currentHealth = SimulationManager.Instance.GetHealth("nbss_area" + idx);
            }
            else if (!warnedBadName)
            {
                warnedBadName = true;
                Debug.LogWarning("[VRHoverObjet] Le nom \"" + Target.name + "\" ne suit pas le format EmptyN, la valeur du champ health est utilisee.", this);
            }
        }

        //Calling upon Tooltip manager to display message and health bar
        if (TooltipManager.Instance != null)
        {
            TooltipManager.Instance.AfficherTooltip(messageAAfficher, currentHealth, true, Target);
        }
    }

    private void OnHoverExit(HoverExitEventArgs args)
    {
        // Un autre controleur survole encore cet interactable : on garde l'affichage
        if (interactable != null && interactable.isHovered) return;

        // Disable display (seulement si c'est cette cible qui l'affiche)
        if (TooltipManager.Instance != null)
        {
            TooltipManager.Instance.MasquerTooltip(Target);
        }
    }
}
