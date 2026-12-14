using UnityEngine;

public class SwaleController : MonoBehaviour
{
    public string swaleId; // ex: "nbss_area0" ou "filter_media0"

    [Header("Objets pré-placés dans la scène (Désactivés par défaut)")]
    public GameObject vegetalFenceGroup;
    public GameObject metalFenceGroup;
    public GameObject paillageObject;
    public GameObject sensibilisationSign;
    public GameObject plantedTree;
    public GameObject grassObject;
    public GameObject sedimentObject;
    public GameObject flowersGroup; // Fleurs posees a la main (scenario 2, action "Planter des fleurs")
    public GameObject localFloraGroup; // Flore resistante posee a la main (scenario 2, action "Replanter flore locale")

    [Header("Renderers & Matériaux spécifiques")]
    public Renderer[] swaleRenderers;
    public Material burntMat;
    public Material healthyMat;

    public double WaterLevel;  
    public double Health;
    public double SedimentsFM;
    public int FQTFM;

     

    // Méthodes simples appelées par le GameManager
    public void ActiverBarriereVegetale() => SetActif(vegetalFenceGroup, true);
    public void ActiverBarriereMetal() => SetActif(metalFenceGroup, true);
    public void ActiverPaillage() => SetActif(paillageObject, true);
    public void ActiverPanneau() => SetActif(sensibilisationSign, true);
    public void ActiverArbre() => SetActif(plantedTree, true);
    public void ActiverFleurs() => SetActif(flowersGroup, true);
    public void ActiverFloreLocale() => SetActif(localFloraGroup, true);
    public void TondreHerbe() => SetActif(grassObject, false);

    // "?." ne marche pas avec les objets Unity : un champ vide de l'inspector n'est pas un vrai null pour C#.
    // On utilise donc la comparaison Unity (!= null) pour ignorer proprement les champs non renseignes.
    private static void SetActif(GameObject obj, bool actif)
    {
        if (obj != null) obj.SetActive(actif);
    }

    public void AppliquerMateriau(Material mat)
    {
        foreach (var r in swaleRenderers)
            if (r != null) r.sharedMaterial = mat;
    }
}