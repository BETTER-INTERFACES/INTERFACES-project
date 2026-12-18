using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Ajoute un message d'information sous l'étiquette de survol (HoverIndicator) quand le rayon survole
/// l'interactable ou la zone de hover transparente (PassThroughHoverZone) de cet objet.
///
/// Le message s'affiche dans la même étiquette que le nom et la vie de la noue, à côté du pointeur.
/// Sur un objet sans catégorie reconnue (ex : panneau d'information du scénario 0), l'étiquette n'affiche que le message.
///
/// Le script peut être placé sur n'importe quel objet : les champs "Objets référencés" permettent de pointer
/// vers une zone, un autre interactable ou un collider qui détecte le survol.
/// Il ne dépend plus de TooltipManager.
/// </summary>
public class VRHoverObjetSimple : MonoBehaviour
{
    [Header("Configuration du texte")]
    [Tooltip("Texte affiché sous l'étiquette de survol. Les retours à la ligne sont conservés, les lignes trop longues sont coupées automatiquement.")]
    [TextArea(2, 6)]
    public string messageAAfficher;

    [Header("Objets référencés (vide = cet objet)")]
    [Tooltip("PassThroughHoverZone qui détecte le survol. Prioritaire sur Hover Interactable et Hover Collider.")]
    public PassThroughHoverZone hoverZone;

    [Tooltip("XRSimpleInteractable qui détecte le survol. Prioritaire sur Hover Collider.")]
    public XRSimpleInteractable hoverInteractable;

    [Tooltip("Collider dont l'interactable (sur lui ou un parent) détecte le survol. Utilisé si Hover Interactable est vide.")]
    public Collider hoverCollider;

    // Instances actives, lues par HoverIndicator
    private static readonly List<VRHoverObjetSimple> actifs = new List<VRHoverObjetSimple>();

    // Interactable ou zone qui déclenche ce message
    private Object source;

    /// <summary>Message actif associé à cet interactable ou à cette zone. Null si aucun.</summary>
    public static VRHoverObjetSimple TrouverPour(Object hoverSource)
    {
        if (hoverSource == null) return null;

        for (int i = 0; i < actifs.Count; i++)
        {
            VRHoverObjetSimple v = actifs[i];
            if (v != null && v.source == hoverSource && !string.IsNullOrEmpty(v.messageAAfficher)) return v;
        }
        return null;
    }

    void OnEnable()
    {
        source = ResolveSource();

        if (source == null)
        {
            Debug.LogWarning("[VRHoverObjetSimple] Aucun survol trouvé. Assigne Hover Zone, Hover Interactable ou Hover Collider, ou ajoute un XRSimpleInteractable ou une PassThroughHoverZone sur cet objet.", this);
            return;
        }

        if (!actifs.Contains(this)) actifs.Add(this);
    }

    void OnDisable()
    {
        actifs.Remove(this);
        source = null;
    }

    // Priorité : zone explicite, puis interactable (explicite, via collider, sur cet objet), puis zone sur cet objet
    private Object ResolveSource()
    {
        if (hoverZone != null) return hoverZone;
        if (hoverInteractable != null) return hoverInteractable;

        if (hoverCollider != null)
        {
            XRSimpleInteractable fromCollider = hoverCollider.GetComponentInParent<XRSimpleInteractable>();
            if (fromCollider != null) return fromCollider;
        }

        XRSimpleInteractable own = GetComponent<XRSimpleInteractable>();
        if (own != null) return own;

        return GetComponent<PassThroughHoverZone>();
    }
}
