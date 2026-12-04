using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Ajoute une zone d'infos (sans barre de vie) au tooltip quand un controleur survole l'interactable.
/// Le script peut etre place sur n'importe quel objet : les champs "Objets references" permettent de pointer
/// vers un autre interactable / collider (detection du survol) et un autre objet (cible du tooltip).
/// </summary>
public class VRHoverObjetSimple : MonoBehaviour
{
    [Header("Configuration du texte")]
    [Tooltip("Texte affiche dans la zone d'infos du tooltip.")]
    public string messageAAfficher;

    [Header("Objets references (vide = cet objet)")]
    [Tooltip("XRSimpleInteractable qui detecte le survol. Prioritaire sur Hover Collider.")]
    public XRSimpleInteractable hoverInteractable;

    [Tooltip("Collider dont l'interactable (sur lui ou un parent) detecte le survol. Utilise si Hover Interactable est vide.")]
    public Collider hoverCollider;

    [Tooltip("Objet sur lequel le panneau s'ancre quand cette info est seule affichee. Si un tooltip principal est actif, le panneau reste sur la cible de celui-ci.")]
    public Transform tooltipTarget;

    [Header("Placement (utilise seulement si aucun survol principal n'est actif)")]
    [Tooltip("Decalage world space du panneau quand cette info est seule a etre affichee.")]
    public Vector3 offset = new Vector3(0f, -0.1f, 0f);

    [Tooltip("Recul horizontal du panneau quand cette info est seule a etre affichee.")]
    public float pushAway = 3f;

    private XRSimpleInteractable interactable;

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
            Debug.LogWarning("[VRHoverObjetSimple] Aucun XRSimpleInteractable trouve. Assigne Hover Interactable ou Hover Collider, ou ajoute un XRSimpleInteractable sur cet objet.", this);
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

        // Si le script est desactive pendant le survol, on retire sa zone d'infos
        if (TooltipManager.Instance != null)
        {
            TooltipManager.Instance.HideInfo(Target);
        }
    }

    private void OnHoverEnter(HoverEnterEventArgs args)
    {
        if (TooltipManager.Instance != null)
        {
            // Ajoute la zone d'infos au tooltip (sans barre de vie, sans remplacer le tooltip principal)
            TooltipManager.Instance.ShowInfo(messageAAfficher, Target, offset, pushAway);
        }
    }

    private void OnHoverExit(HoverExitEventArgs args)
    {
        // Un autre controleur survole encore cet interactable : on garde l'affichage
        if (interactable != null && interactable.isHovered) return;

        if (TooltipManager.Instance != null)
        {
            // Retire la zone d'infos seulement si c'est cette cible qui l'affiche
            TooltipManager.Instance.HideInfo(Target);
        }
    }
}
