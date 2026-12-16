using UnityEngine;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine.UI;

public class MenuRadialManager : MonoBehaviour
{
    public static MenuRadialManager Instance;

    [Header("Scenarios")]
    public Transform Scenario1;
    public Transform Scenario2;
    public TMP_Text actionCountText;

    [Header("Visuel du Menu")]
    public GameObject conteneurFilterMedia;
    public GameObject conteneurNBSSArea;
    public GameObject SC1_Buttons;
    public GameObject SC2_Buttons;
    public GameObject conteneurArrosage;

    [Header("Matériaux")]
    [Tooltip("Optionnel : materiau de l'herbe jaunie pour l'action Gazon. Sinon, le burntMat du SwaleController est utilise.")]
    [SerializeField] private Material yellowGrassMat;

    // Cette variable va mémoriser l'ID du filter_media sur lequel on a cliqué
    private string idObjetActuel = "";
    private float weight_score = 0.0f;
    // Mémorise l'heure exacte (en secondes) de la dernière mise à jour du score
    private float tempsDernierScore = 0f;

    [SerializeField] private ProgressBar progressBarObj;

    // ------------------------------------------------------------------
    // Actions deja realisees : une meme action ne peut etre faite qu'une fois par noue et par partie.
    // Cle = "<numero de noue>:<action>" (ex : "2:paillage"). Videe au lancement de chaque scenario
    // (UIManager.ReinitialiserScore -> ReinitialiserActions).
    // ------------------------------------------------------------------
    private static readonly HashSet<string> actionsRealisees = new HashSet<string>();

    // Methode appelee par le bouton (OnClick) -> action correspondante.
    // Les trois boutons d'arrosage partagent la meme cle : on n'arrose qu'une fois, quel que soit le moment choisi.
    private static readonly Dictionary<string, string> actionParMethode = new Dictionary<string, string>
    {
        { nameof(BoutonActionSensibilisation), "sensibilisation" },
        { nameof(BoutonActionPlanterArbre), "arbre" },
        { nameof(BoutonActionFlowers), "fleurs" },
        { nameof(BoutonActionArroser), "arrosage" },
        { "OuvrirSousMenuArrosage", "arrosage" }, // variante du bouton branchee sur UIManager
        { nameof(BoutonActionArroserMaintenant), "arrosage" },
        { nameof(BoutonArroserPlusTardOuTot), "arrosage" },
        { nameof(BoutonActionReplanter), "flore_locale" },
        { nameof(BoutonActionTondre), "tonte" },
        { nameof(BoutonActionPaillage), "paillage" },
        { nameof(BoutonActionBarriereVeg), "barriere_vegetale" },
        { nameof(BoutonActionMetalFence), "barriere_metal" },
        { nameof(BoutonActionGazon), "gazon" },
    };

    [Header("Actions deja realisees")]
    [Tooltip("Message affiche si le joueur relance une action deja faite sur cette noue")]
    [SerializeField] private string messageActionDejaRealisee = "Cette action a déjà été réalisée sur cette noue.";

    // AJOUT : racine du menu radial (UIRig.radialMenuRoot, sinon ce GameObject)
    private GameObject menuObject;
    private GameObject MenuObject => menuObject != null ? menuObject : gameObject;

    // AJOUT : place le menu pres de l'objet comme le TooltipManager (cree automatiquement)
    private RadialMenuAnchor anchor;
    private RadialMenuAnchor Anchor
    {
        get
        {
            if (anchor == null)
            {
                anchor = MenuObject.GetComponent<RadialMenuAnchor>();
                if (anchor == null) anchor = MenuObject.AddComponent<RadialMenuAnchor>();
            }
            return anchor;
        }
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);

        ApplyRig(); // AJOUT
    }

    // AJOUT : copie les references de la variante d'UI active (simulateur ou casque)
    private void ApplyRig()
    {
        UIRig rig = UIRig.Active;
        if (rig == null) return;

        actionCountText = rig.actionCountText;
        conteneurFilterMedia = rig.conteneurFilterMedia;
        conteneurNBSSArea = rig.conteneurNBSSArea;
        SC1_Buttons = rig.SC1_Buttons;
        SC2_Buttons = rig.SC2_Buttons;
        conteneurArrosage = rig.conteneurArrosage;
        progressBarObj = rig.progressBar;

        menuObject = rig.radialMenuRoot;
    }

    void Start()
    {
        FermerMenu();
    }

    private void OnEnable()
    {
        SimulationManagerInteraction.OnGAMAMessageReceived += TreatMessage;
    }
    private void OnDisable()
    {
        SimulationManagerInteraction.OnGAMAMessageReceived -= TreatMessage;
    }
    private void TreatMessage(GAMAMessage2 mes)
    {
        if (!string.IsNullOrWhiteSpace(mes.add_to_score))
        {
            if (Time.time - tempsDernierScore < 0.01f)
            {
                Debug.LogWarning("Doublon de score bloqué");
                return; // On arrête la lecture ici pour ce message précis
            }

            // On met à jour l'heure du dernier score pour le prochain coup
            tempsDernierScore = Time.time;

            Debug.Log("add to the score : " + mes.add_to_score);
            weight_score = float.Parse(mes.add_to_score, CultureInfo.InvariantCulture);
            progressBarObj.BarValue += weight_score;
            Dictionary<string, string> args = new Dictionary<string, string> {
                 {"id",ConnectionManager.Instance.GetConnectionId() },
                 {"mes",  progressBarObj.BarValue.ToString() }};
            ConnectionManager.Instance.SendExecutableAsk("receive_message", args);
        }
    }

    //Open radial menu
    public void OuvrirMenu(Transform positionCible, string objectId, string typeObjet)
    {
        if (!SimulationManagerInteraction.interactionsAutorisees) return;

        Debug.Log(SimulationManagerInteraction.interactionsAutorisees);

        Debug.Log("Le menu essaie de s'ouvrir pour l'objet : " + objectId);
        idObjetActuel = objectId; // On sauvegarde l'ID pour l'utiliser plus tard

        // On place le menu un peu au-dessus de l'objet
        conteneurFilterMedia.SetActive(false);
        conteneurNBSSArea.SetActive(false);

        // AJOUT : le menu est considere ferme tant qu'un Show ne le rouvre pas
        if (anchor != null) anchor.Hide();

        //Open menu when selecting nbss_area gameobject
        if (typeObjet == "NBSS_area")
        {
            if (SimulationManagerInteraction.scenario == 1) conteneurNBSSArea.SetActive(false);
            else 
            {
                conteneurNBSSArea.SetActive(true);
                Anchor.Show(positionCible, new Vector3(0, 0.2f, 0)); 
            }
        }
        //Open menu when selecting filter_media gameobject
        else if (typeObjet == "filter_media")
        {
            //transform.position = positionCible.position; //+ new Vector3(0, 3f, 0);
            conteneurFilterMedia.SetActive(true);
            Anchor.Show(positionCible, new Vector3(0, 0f, 0));
            if (SimulationManagerInteraction.scenario == 1)
            {
                SC1_Buttons.SetActive(true);
                SC2_Buttons.SetActive(false);
            }
            else if (SimulationManagerInteraction.scenario == 2)
            {
                SC1_Buttons.SetActive(false);
                SC2_Buttons.SetActive(true);
            }
        }
    }

    public void FermerMenu()
    {
        conteneurFilterMedia.SetActive(false);
        conteneurNBSSArea.SetActive(false);
        conteneurArrosage.SetActive(false);
        SC1_Buttons.SetActive(false);
        SC2_Buttons.SetActive(false);
        idObjetActuel = ""; // On nettoie l'ID par sécurité

        if (anchor != null) anchor.Hide(); // AJOUT

        
    }

    /// <summary>Oublie toutes les actions realisees (appele au lancement d'un scenario).</summary>
    public static void ReinitialiserActions()
    {
        actionsRealisees.Clear();
    }

    private static string Cle(int indexNoue, string action) => indexNoue + ":" + action;

    // Numero de la noue active (GameplayManager.activeSwale), -1 si aucune
    private static int IndexNoueActive()
    {
        SwaleController selected = GameplayManager.Instance != null ? GameplayManager.Instance.activeSwale : null;
        return selected != null ? ExtraireIndex(selected.swaleId) : -1;
    }

    /// <summary>Vrai si l'action a deja ete realisee sur la noue active.</summary>
    public bool ActionDejaRealisee(string action)
    {
        int idx = IndexNoueActive();
        return idx >= 0 && actionsRealisees.Contains(Cle(idx, action));
    }

    // A appeler en debut de bouton : si l'action est deja faite sur cette noue, previent le joueur,
    // ferme le menu et renvoie true (pas d'effet, pas d'action decomptee). Sinon l'enregistre et renvoie false.
    private bool BloquerSiDejaRealisee(string action, string nbssId)
    {
        int idx = ExtraireIndex(nbssId);
        if (idx < 0) return false;

        if (!actionsRealisees.Add(Cle(idx, action)))
        {
            Debug.Log($"[Menu] Action '{action}' deja realisee sur {nbssId} : ignoree.");
            SendingMessages.Show(messageActionDejaRealisee, 4f, Color.yellow);
            FermerMenu();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Grise les boutons des actions deja realisees sur la noue active.
    /// Appelee par UIManager a l'ouverture du menu radial et du sous-menu d'arrosage.
    /// </summary>
    public void ActualiserBoutons()
    {
        int idx = IndexNoueActive();
        ActualiserBoutons(SC2_Buttons, idx);
        ActualiserBoutons(conteneurNBSSArea, idx);
        ActualiserBoutons(conteneurArrosage, idx);
    }

    private static void ActualiserBoutons(GameObject conteneur, int idx)
    {
        if (conteneur == null) return;

        foreach (Button bouton in conteneur.GetComponentsInChildren<Button>(true))
        {
            string action = ActionDuBouton(bouton);
            if (action == null) continue;
            bouton.interactable = idx < 0 || !actionsRealisees.Contains(Cle(idx, action));
        }
    }

    // Action associee a un bouton, d'apres la methode branchee sur son OnClick (null si aucune connue)
    private static string ActionDuBouton(Button bouton)
    {
        int n = bouton.onClick.GetPersistentEventCount();
        for (int i = 0; i < n; i++)
        {
            string methode = bouton.onClick.GetPersistentMethodName(i);
            if (!string.IsNullOrEmpty(methode) && actionParMethode.TryGetValue(methode, out string action))
                return action;
        }
        return null;
    }

    // ------------------------------------------------------------------
    // Contexte de l'action : la noue active est choisie par GameplayManager.SelectionnerNoue
    // (le menu est ouvert par UIManager.OuvrirMenuRadial, pas par OuvrirMenu ci-dessus).
    // Les effets visuels utilisent les objets pre-places du SwaleController, plus de Find ni d'Instantiate.
    // ------------------------------------------------------------------

    private bool TryGetContext(out SwaleController swale, out string nbssId, out string filterId)
    {
        swale = null;
        nbssId = null;
        filterId = null;

        SwaleController selected = GameplayManager.Instance != null ? GameplayManager.Instance.activeSwale : null;
        if (selected == null)
        {
            Debug.LogError("[Menu] Aucune noue active (GameplayManager.activeSwale est vide) : l'objet selectionne n'a pas de SwaleController.");
            return false;
        }

        int idx = ExtraireIndex(selected.swaleId);
        if (idx < 0)
        {
            Debug.LogError($"[Menu] swaleId invalide sur '{selected.name}' : '{selected.swaleId}'. Attendu : nbss_area0..3 ou filter_media0..3.");
            return false;
        }

        // Le numero est commun aux deux elements d'une meme noue dans GAMA
        nbssId = "nbss_area" + idx;
        filterId = "filter_media" + idx;
        swale = TrouverControleurVisuel(selected);
        return true;
    }

    // Numero a la fin du swaleId ("filter_media2" -> 2), -1 si absent
    private static int ExtraireIndex(string id)
    {
        if (string.IsNullOrEmpty(id)) return -1;

        int end = id.Length;
        int start = end;
        while (start > 0 && char.IsDigit(id[start - 1])) start--;
        if (start == end) return -1;

        return int.Parse(id.Substring(start), CultureInfo.InvariantCulture);
    }

    private static bool PossedeElementsVisuels(SwaleController c)
    {
        return c.vegetalFenceGroup != null || c.metalFenceGroup != null || c.paillageObject != null
            || c.sensibilisationSign != null || c.plantedTree != null || c.grassObject != null
            || c.flowersGroup != null || c.localFloraGroup != null
            || (c.swaleRenderers != null && c.swaleRenderers.Length > 0);
    }

    // Le SwaleController de l'objet selectionne n'est pas forcement celui qui porte les objets pre-places :
    // on remonte la hierarchie jusqu'au premier controleur qui en possede.
    private static SwaleController TrouverControleurVisuel(SwaleController selected)
    {
        SwaleController c = selected;
        while (c != null)
        {
            if (PossedeElementsVisuels(c)) return c;
            Transform parent = c.transform.parent;
            c = parent != null ? parent.GetComponentInParent<SwaleController>(true) : null;
        }
        return selected;
    }

    // Remonte la hierarchie jusqu'au premier SwaleController dont flowersGroup est renseigne.
    // Si aucun ne l'est, renvoie le controleur de depart (VerifierReference affichera l'avertissement).
    private static SwaleController TrouverPorteurFleurs(SwaleController depart)
    {
        return TrouverPorteur(depart, c => c.flowersGroup != null);
    }

    // Meme principe pour la flore resistante (localFloraGroup)
    private static SwaleController TrouverPorteurFloreLocale(SwaleController depart)
    {
        return TrouverPorteur(depart, c => c.localFloraGroup != null);
    }

    // Remonte la hierarchie jusqu'au premier SwaleController qui verifie la condition, sinon renvoie le depart
    private static SwaleController TrouverPorteur(SwaleController depart, System.Func<SwaleController, bool> condition)
    {
        SwaleController c = depart;
        while (c != null)
        {
            if (condition(c)) return c;
            Transform parent = c.transform.parent;
            c = parent != null ? parent.GetComponentInParent<SwaleController>(true) : null;
        }
        return depart;
    }

    private static void VerifierReference(UnityEngine.Object obj, string nom, SwaleController sc)
    {
        if (obj == null)
            Debug.LogWarning($"[Menu] '{nom}' n'est pas renseigne sur le SwaleController '{sc.name}' : l'effet visuel n'apparaitra pas.");
    }

    // Compte l'action, met a jour le HUD, ferme le menu et applique la variation de score
    private void ValiderAction(float scoreDelta)
    {
        SimulationManagerInteraction.actionCount += 1;

        if (UIManager.Instance != null)
        {
            UIManager.Instance.UpdateActionCount(SimulationManagerInteraction.actionCount, SimulationManagerInteraction.actionLimit);
            UIManager.Instance.AddScore(scoreDelta);
        }
        else if (progressBarObj != null)
        {
            progressBarObj.BarValue += scoreDelta;
        }

        FermerMenu();
    }

    // Materiau de la noue (burntMat / healthyMat du SwaleController) et teinte de l'herbe
    private static void AppliquerAspect(SwaleController swale, Material mat, Color teinteHerbe)
    {
        if (mat != null) swale.AppliquerMateriau(mat);
        else Debug.LogWarning($"[Menu] Materiau non renseigne sur le SwaleController '{swale.name}' (burntMat / healthyMat).");

        if (swale.grassObject != null)
        {
            foreach (Renderer rend in swale.grassObject.GetComponentsInChildren<Renderer>(true))
            {
                if (rend != null) rend.material.color = teinteHerbe;
            }
        }
    }

    //Buttons -> to select, use inside button of controller

    //Button to put up signs for sensibilization
    public void BoutonActionSensibilisation()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("sensibilisation", nbssId)) return;

        VerifierReference(swale.sensibilisationSign, "sensibilisationSign", swale);
        swale.ActiverPanneau();
        ValiderAction(5f);
        SendingMessages.Show("La sensibilisation est la première ligne de défense de la noue.", 7f, Color.green);
        SimulationManager.Instance.SendMessageToGama(nbssId + ":" + "0"); //Updating swale health
    }

    public void BoutonActionPlanterArbre()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("arbre", nbssId)) return;

        VerifierReference(swale.plantedTree, "plantedTree", swale);
        swale.ActiverArbre();
        ValiderAction(15f);
        SendingMessages.Show("Planter des arbres permet de diversifier les strates de cet espace, et apporter un peu d'ombre et de fraîcheur à la noue.", 7f, Color.green);
        SimulationManager.Instance.SendMessageToGama(nbssId + ":" + "3");
    }

    // Scenario 1 : bouton « Effectuer curage ». Passe par GameplayManager.CurerFiltre, comme l'ancien curage direct :
    // message de l'action (Action_Curage), commande GAMA "curage" et quota d'actions geres au meme endroit.
    public void BoutonActionCurage()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }

        if (GameplayManager.Instance != null) GameplayManager.Instance.CurerFiltre(filterId);
        else EnvoyerCommandeGama("curage", filterId);

        FermerMenu();
    }

    public void BoutonActionFlowers()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("fleurs", nbssId)) return;

        // Affichage : fleurs posees a la main dans la scene (comme le paillage).
        // Le groupe peut etre renseigne sur le SwaleController de la zone ou sur un parent (ex : la racine NBSS).
        SwaleController porteurFleurs = TrouverPorteurFleurs(swale);
        VerifierReference(porteurFleurs.flowersGroup, "flowersGroup", porteurFleurs);
        porteurFleurs.ActiverFleurs();

        // Logique de jeu (sante, score, message) : geree par l'action plant_flowers de GAMA
        EnvoyerCommandeGama("plant_flowers", nbssId);
    }

    //Open submenu to choose at which time to water the plants
    public void BoutonActionArroser()
    {
        if (ActionDejaRealisee("arrosage"))
        {
            SendingMessages.Show(messageActionDejaRealisee, 4f, Color.yellow);
            FermerMenu();
            return;
        }

        conteneurArrosage.SetActive(true);
        SC1_Buttons.SetActive(false);
        SC2_Buttons.SetActive(false);
        ActualiserBoutons();
    }

    public void BoutonActionReplanter()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("flore_locale", nbssId)) return;

        // Affichage : flore resistante posee a la main dans la scene (comme les fleurs).
        // Le groupe peut etre renseigne sur le SwaleController de la zone ou sur un parent (ex : la racine NBSS).
        SwaleController porteurFlore = TrouverPorteurFloreLocale(swale);
        VerifierReference(porteurFlore.localFloraGroup, "localFloraGroup", porteurFlore);
        porteurFlore.ActiverFloreLocale();

        // Logique de jeu (sante, score, message) : geree par l'action planter_flore_locale de GAMA
        EnvoyerCommandeGama("planter_flore_locale", filterId);
    }

    public void BoutonActionTondre()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("tonte", nbssId)) return;

        VerifierReference(swale.grassObject, "grassObject", swale);
        swale.TondreHerbe();
        ValiderAction(-15f);
        SendingMessages.Show("Tondre à ras détruit l'ombre naturelle du sol ! L'humidité s'évapore et la biodiversité fuit.", 7f, Color.red);
        SimulationManager.Instance.SendMessageToGama(nbssId + ":" + "-15");
    }

    public void BoutonActionPaillage()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("paillage", nbssId)) return;

        VerifierReference(swale.paillageObject, "paillageObject", swale);
        swale.ActiverPaillage();
        ValiderAction(15f);
        SendingMessages.Show("Le paillage protège le sol de la chaleur et garde l’humidité.", 7f, new Color(119f / 255f, 178f / 255f, 107f / 255f));
        SimulationManager.Instance.SendMessageToGama(nbssId + ":" + "5");
    }

    public void BoutonActionBarriereVeg()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("barriere_vegetale", nbssId)) return;

        VerifierReference(swale.vegetalFenceGroup, "vegetalFenceGroup", swale);
        swale.ActiverBarriereVegetale();
        ValiderAction(20f);
        SendingMessages.Show("Les plantes locales protègent la noue du piétinement naturellement, et ralentissent le tassement de la terre.", 7f, new Color(119f / 255f, 178f / 255f, 107f / 255f));
        SimulationManager.Instance.SendMessageToGama(nbssId + ":" + "3");
    }

    public void BoutonActionMetalFence()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("barriere_metal", nbssId)) return;

        VerifierReference(swale.metalFenceGroup, "metalFenceGroup", swale);
        swale.ActiverBarriereMetal();
        ValiderAction(-5f);
        SendingMessages.Show("Le grillage bloque les piétons, mais aussi la faune locale ! Privilégiez une barrière végétale (haie).", 7f, Color.yellow);
        SimulationManager.Instance.SendMessageToGama(nbssId + ":" + "+10");
    }

    public void BoutonActionGazon()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("gazon", nbssId)) return;

        VerifierReference(swale.grassObject, "grassObject", swale);
        if (swale.grassObject != null)
        {
            Material mat = yellowGrassMat != null ? yellowGrassMat : swale.burntMat;
            foreach (Transform enfant in swale.grassObject.transform)
            {
                // Une partie de l'herbe disparait, le reste jaunit
                if (Random.Range(0f, 100f) < 50f)
                {
                    enfant.gameObject.SetActive(false);
                }
                else
                {
                    Renderer rend = enfant.GetComponent<Renderer>();
                    if (rend != null && mat != null) rend.sharedMaterial = mat;
                }
            }
        }

        ValiderAction(-20f);
        SendingMessages.Show("Une pelouse classique demande trop d'eau. Il faut privilégier des plantes locales adaptées à la sécheresse !", 7f, Color.red);
        SimulationManager.Instance.SendMessageToGama(nbssId + ":" + "-10");
    }

    public void BoutonActionArroserMaintenant()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("arrosage", nbssId)) return;

        AppliquerAspect(swale, swale.burntMat, Color.black);
        ValiderAction(-5f);
        SendingMessages.Show("Arroser en pleine canicule est un gaspillage : 60% de l'eau s'évapore avant de toucher les racines !", 7f, Color.red);
        SimulationManager.Instance.SendMessageToGama(nbssId + ":" + "-10");
    }

    public void BoutonArroserPlusTardOuTot()
    {
        if (!TryGetContext(out SwaleController swale, out string nbssId, out string filterId)) { FermerMenu(); return; }
        if (BloquerSiDejaRealisee("arrosage", nbssId)) return;

        AppliquerAspect(swale, swale.healthyMat, new Color(0, 58f / 255f, 0));
        EnvoyerCommandeGama("water_late_early", filterId);
    }

    //Notify Gama to execute task (id = nom de l'agent GAMA attendu par l'action)
    private void EnvoyerCommandeGama(string nomActionGama, string idAgentGama)
    {
        Dictionary<string, string> args = new Dictionary<string, string> {
            {"id", idAgentGama }
        };

        // On envoie l'action à GAMA
        ConnectionManager.Instance.SendExecutableAsk(nomActionGama, args);
        Debug.Log($"Action '{nomActionGama}' envoyée pour l'objet : {idAgentGama}");

        // Compte l'action et referme le menu (pas de variation de score locale : GAMA envoie add_to_score)
        ValiderAction(0f);
    }
}
