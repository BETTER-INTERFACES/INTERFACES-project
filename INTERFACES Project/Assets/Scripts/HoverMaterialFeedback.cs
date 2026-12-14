using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Active / desactive un booleen (propriete Float 0 ou 1) sur le materiau d'un ou plusieurs Renderers.
/// Utilise un MaterialPropertyBlock : aucun materiau n'est duplique ni modifie sur disque.
/// Cote Shader Graph : propriete de type Boolean (pas Boolean Keyword), cochee "Exposed",
/// dont le champ "Reference" est exactement le nom saisi.
/// Des avertissements (une fois par cas) expliquent pourquoi rien ne se passe.
/// </summary>
public static class HoverMaterialFeedback
{
    private static MaterialPropertyBlock block;
    private static readonly HashSet<string> warned = new HashSet<string>();

    public static void Set(Renderer renderer, string property, bool on)
    {
        if (renderer == null || string.IsNullOrEmpty(property)) return;

        // Verifie que le materiau possede bien la propriete (sinon aucun effet visible)
        bool found = false;
        foreach (Material m in renderer.sharedMaterials)
        {
            if (m != null && m.HasProperty(property)) { found = true; break; }
        }
        if (!found)
        {
            Warn("prop:" + renderer.GetInstanceID(),
                $"[Hover] Le materiau de '{renderer.name}' n'a pas de propriete '{property}'. Verifie le champ Reference du booleen dans le Shader Graph (Exposed coche, type Boolean) et le nom saisi dans Hover Bool Property.", renderer);
        }

        if (block == null) block = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(block);
        block.SetFloat(property, on ? 1f : 0f);
        renderer.SetPropertyBlock(block);
    }

    // Liste de Renderers deja resolue (ex: swaleRenderers du SwaleController)
    public static void Set(Renderer[] renderers, string property, bool on, Object context)
    {
        if (renderers == null || renderers.Length == 0)
        {
            Warn("norend:" + (context != null ? context.GetInstanceID().ToString() : "null"),
                $"[Hover] Aucun Renderer a modifier pour '{(context != null ? context.name : "?")}' : renseigne 'swaleRenderers' sur son SwaleController ou ajoute un Mesh Renderer sur l'objet.", context);
            return;
        }

        foreach (Renderer r in renderers)
            Set(r, property, on);
    }

    // Tous les Renderers de l'objet et de ses enfants
    public static void Set(GameObject target, string property, bool on)
    {
        if (target == null) return;

        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            Warn("norend:" + target.GetInstanceID(),
                $"[Hover] Aucun Renderer sur '{target.name}' ni sur ses enfants : le feedback de survol ne peut rien afficher.", target);
            return;
        }

        foreach (Renderer r in renderers)
            Set(r, property, on);
    }

    private static void Warn(string key, string message, Object context)
    {
        if (warned.Add(key)) Debug.LogWarning(message, context);
    }
}
