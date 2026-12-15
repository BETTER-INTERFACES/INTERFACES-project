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
    public GameObject sedimentObject; // Visuel des sediments (ex: SedimentAcc0), pilote par SedimentsFM recu de GAMA
    public GameObject flowersGroup; // Fleurs posees a la main (scenario 2, action "Planter des fleurs")
    public GameObject localFloraGroup; // Flore resistante posee a la main (scenario 2, action "Replanter flore locale")

    [Header("Renderers & Matériaux spécifiques")]
    public Renderer[] swaleRenderers;
    public Material burntMat;
    public Material healthyMat;

    [Header("Sédiments (filtre)")]
    [Tooltip("sedimentObject est affiche quand SedimentsFM (cm de sediments accumules dans GAMA, partpoll_acc) atteint ce seuil.\nScenario 1 : 2 cm sur la noue 0, puis 0 apres le curage. Accumulation normale : +0.3 cm par an.")]
    public double seuilSediments = 1.0;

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

    /// <summary>
    /// Affiche ou cache le visuel des sediments selon SedimentsFM.
    /// Appelee par SimulationManagerInteraction a chaque mise a jour des noues envoyee par GAMA.
    /// </summary>
    public void MettreAJourSediments()
    {
        SetActif(sedimentObject, SedimentsFM >= seuilSediments);
    }

    // "?." ne marche pas avec les objets Unity : un champ vide de l'inspector n'est pas un vrai null pour C#.
    // On utilise donc la comparaison Unity (!= null) pour ignorer proprement les champs non renseignes.
    private static void SetActif(GameObject obj, bool actif)
    {
        if (obj != null && obj.activeSelf != actif) obj.SetActive(actif);
    }

    public void AppliquerMateriau(Material mat)
    {
        foreach (var r in swaleRenderers)
            if (r != null) r.sharedMaterial = mat;
    }
}