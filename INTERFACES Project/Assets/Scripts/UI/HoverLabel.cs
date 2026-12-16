using UnityEngine;

/// <summary>
/// Optionnel : personnalise l'indicateur de survol (HoverIndicator) pour cet objet et ses enfants.
/// Sans ce composant, HoverIndicator reconnait seul les noues (média filtrant, zone), les déchets,
/// les mauvaises herbes et les sédiments. A ajouter seulement pour un objet non reconnu,
/// pour changer le texte d'un objet précis, ou pour masquer l'indicateur sur un objet.
/// </summary>
[DisallowMultipleComponent]
public class HoverLabel : MonoBehaviour
{
    [Tooltip("Texte court affiché au survol (ex : \"Panneau\"). Vide = texte de la catégorie reconnue automatiquement.")]
    public string label;

    [Tooltip("Clé du LocalizationManager. Prioritaire sur Label si elle est renseignée et que le LocalizationManager existe.")]
    public string localizationKey;

    [Tooltip("Utilise la couleur ci-dessous pour la pastille au lieu de celle de la catégorie.")]
    public bool overrideColor;

    public Color color = Color.white;

    [Tooltip("Coché : aucun indicateur sur cet objet ni sur ses enfants.")]
    public bool hideIndicator;
}
