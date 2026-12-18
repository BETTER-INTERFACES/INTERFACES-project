using UnityEngine;
using System.Collections.Generic;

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
    // (EtatInitial() avant chaque modification : l'etat d'origine est memorise avant la 1re action)
    public void ActiverBarriereVegetale() { EtatInitial(); SetActif(vegetalFenceGroup, true); }
    public void ActiverBarriereMetal() { EtatInitial(); SetActif(metalFenceGroup, true); }
    public void ActiverPaillage() { EtatInitial(); SetActif(paillageObject, true); }
    public void ActiverPanneau() { EtatInitial(); SetActif(sensibilisationSign, true); }
    public void ActiverArbre() { EtatInitial(); SetActif(plantedTree, true); }
    public void ActiverFleurs() { EtatInitial(); SetActif(flowersGroup, true); }
    public void ActiverFloreLocale() { EtatInitial(); SetActif(localFloraGroup, true); }
    public void TondreHerbe() { EtatInitial(); SetActif(grassObject, false); }

    // ------------------------------------------------------------------
    // REINITIALISATION : les actions du joueur (barrieres, paillage, panneau, arbre, fleurs, flore locale,
    // tonte, gazon jauni, materiau brule / sain) modifient la scene et rien ne les annulait :
    // en relancant le scenario 2, on retrouvait les modifs de la partie precedente.
    // L'etat d'origine est memorise au premier reveil du composant, puis restaure par Reinitialiser().
    // ------------------------------------------------------------------

    private bool etatMemorise;
    private readonly Dictionary<GameObject, bool> actifsInitiaux = new Dictionary<GameObject, bool>();
    private readonly Dictionary<Renderer, Material[]> materiauxInitiaux = new Dictionary<Renderer, Material[]>();

    private void Awake()
    {
        EtatInitial();
    }

    /// <summary>Memorise l'etat d'origine (une seule fois) : objets actifs/inactifs et materiaux.</summary>
    public void EtatInitial()
    {
        if (etatMemorise) return;
        etatMemorise = true;

        MemoriserActif(vegetalFenceGroup);
        MemoriserActif(metalFenceGroup);
        MemoriserActif(paillageObject);
        MemoriserActif(sensibilisationSign);
        MemoriserActif(plantedTree);
        MemoriserActif(flowersGroup);
        MemoriserActif(localFloraGroup);

        // Herbe : l'action Gazon cache une partie des brins et jaunit les autres, l'arrosage change leur teinte
        if (grassObject != null)
        {
            foreach (Transform t in grassObject.GetComponentsInChildren<Transform>(true))
                MemoriserActif(t.gameObject);
            foreach (Renderer r in grassObject.GetComponentsInChildren<Renderer>(true))
                MemoriserMateriaux(r);
        }

        // Materiau de la noue (burntMat / healthyMat appliques par l'arrosage)
        if (swaleRenderers != null)
            foreach (Renderer r in swaleRenderers)
                MemoriserMateriaux(r);
    }

    private void MemoriserActif(GameObject obj)
    {
        if (obj != null && !actifsInitiaux.ContainsKey(obj)) actifsInitiaux[obj] = obj.activeSelf;
    }

    private void MemoriserMateriaux(Renderer r)
    {
        if (r != null && !materiauxInitiaux.ContainsKey(r)) materiauxInitiaux[r] = r.sharedMaterials;
    }

    /// <summary>
    /// Remet la noue dans son etat d'origine (avant toute action du joueur).
    /// Les sediments ne sont pas concernes : ils suivent les valeurs envoyees par GAMA.
    /// </summary>
    public void Reinitialiser()
    {
        if (!etatMemorise) return; // jamais reveille, donc jamais modifie

        foreach (KeyValuePair<GameObject, bool> e in actifsInitiaux)
            if (e.Key != null && e.Key.activeSelf != e.Value) e.Key.SetActive(e.Value);

        foreach (KeyValuePair<Renderer, Material[]> e in materiauxInitiaux)
        {
            if (e.Key == null) continue;

            // "rend.material.color = ..." (arrosage) a cree des copies de materiau : on les detruit avant de remettre l'original
            foreach (Material m in e.Key.sharedMaterials)
                if (m != null && System.Array.IndexOf(e.Value, m) < 0 && m.name.EndsWith("(Instance)")) Destroy(m);

            e.Key.sharedMaterials = e.Value;
        }
    }

    /// <summary>Reinitialise toutes les noues de la scene (actives ou non). Appelee au lancement de chaque scenario.</summary>
    public static void ReinitialiserTous()
    {
        int n = 0;
        foreach (SwaleController sc in FindObjectsByType<SwaleController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            sc.Reinitialiser();
            n++;
        }
        Debug.Log($"[Swale] {n} noue(s) remise(s) dans leur etat d'origine.");
    }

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
