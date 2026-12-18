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
    [Tooltip("Si sedimentObject est vide : prend automatiquement l'enfant dont le nom contient \"sediment\" (ex: SedimentAcc0).")]
    public bool chercherSedimentsAuto = true;

    public double WaterLevel;
    public double Health;
    public double SedimentsFM;
    public int FQTFM;

    // AJOUT : numero de la noue lu a la fin du swaleId ("filter_media2" -> 2, "nbss_area0" -> 0), -1 si absent
    public int Index => ExtraireIndex(swaleId);

    // AJOUT : numero a la fin d'un texte, -1 si absent
    public static int ExtraireIndex(string id)
    {
        if (string.IsNullOrEmpty(id)) return -1;
        id = id.Trim();

        int debut = id.Length;
        while (debut > 0 && char.IsDigit(id[debut - 1])) debut--;
        if (debut == id.Length) return -1;

        return int.TryParse(id.Substring(debut), out int n) ? n : -1;
    }

    /// <summary>
    /// AJOUT : SwaleController qui represente la noue d'un objet (utilise pour la sante du tooltip).
    /// Priorite aux SwaleController dont le swaleId contient un numero de noue (ce sont eux que GAMA met a jour),
    /// d'abord sur l'objet et ses parents, puis sur ses enfants. A defaut, le premier trouve.
    /// </summary>
    public static SwaleController TrouverPour(Transform t)
    {
        if (t == null) return null;

        SwaleController[] parents = t.GetComponentsInParent<SwaleController>(true);
        foreach (SwaleController sc in parents)
            if (sc.Index >= 0) return sc;

        SwaleController[] enfants = t.GetComponentsInChildren<SwaleController>(true);
        foreach (SwaleController sc in enfants)
            if (sc.Index >= 0) return sc;

        if (parents.Length > 0) return parents[0];
        if (enfants.Length > 0) return enfants[0];
        return null;
    }

    /// <summary>
    /// AJOUT : numero de la noue d'un objet. Lu sur son SwaleController, sinon sur son nom ("Empty2", "Nbss_Area2"...). -1 si inconnu.
    /// </summary>
    public static int IndexDe(Transform t)
    {
        if (t == null) return -1;

        SwaleController sc = TrouverPour(t);
        if (sc != null && sc.Index >= 0) return sc.Index;

        return ExtraireIndex(t.name);
    }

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
        if (ResoudreSediments() == null) return;

        // Quantite transmise au visuel pour le message de survol
        SedimentPile pile = sedimentObject.GetComponent<SedimentPile>();
        if (pile != null) pile.SedimentsCm = SedimentsFM;

        SetActif(sedimentObject, SedimentsFM >= seuilSediments);
    }

    /// <summary>
    /// Renvoie le visuel des sediments : sedimentObject s'il est renseigne, sinon (chercherSedimentsAuto)
    /// le premier enfant dont le nom contient "sediment". Null si aucun.
    /// </summary>
    public GameObject ResoudreSediments()
    {
        if (sedimentObject != null || !chercherSedimentsAuto) return sedimentObject;

        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t == transform) continue;
            if (t.name.ToLowerInvariant().Contains("sediment"))
            {
                sedimentObject = t.gameObject;
                Debug.Log($"[Sediments] '{name}' ({swaleId}) : visuel des sediments trouve automatiquement : '{t.name}'.", this);
                break;
            }
        }
        return sedimentObject;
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
