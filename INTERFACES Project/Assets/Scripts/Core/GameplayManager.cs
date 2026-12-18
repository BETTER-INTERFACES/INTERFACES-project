using UnityEngine;
using System.Collections.Generic;

public class GameplayManager : MonoBehaviour
{
    public static GameplayManager Instance;

[Header("Actions du Scénario (ScriptableObjects)")]
    public SwaleActionData dataSensibilisation;
    public SwaleActionData dataPlanterArbre;
    public SwaleActionData dataPaillage;
    public SwaleActionData dataBarriereVeg;
    public SwaleActionData dataBarriereMetal;
    public SwaleActionData dataTondre;
    public SwaleActionData dataGazon;
    public SwaleActionData dataArroserMaintenant;
    public SwaleActionData dataArroserPlusTard;
    public SwaleActionData dataNettoyerDechets;
    public SwaleActionData dataCurage; // suffixe "curage" : appelle l'action curage de GAMA

    // Mémorise la noue activement sélectionnée par le joueur
    [HideInInspector] public SwaleController activeSwale;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    /// <summary>
    /// Méthode générique qui applique les données de n'importe quel ScriptableObject
    /// </summary>
    public void ExecuterAction(SwaleActionData data)
    {
        if (data == null || activeSwale == null)
        {
            Debug.LogWarning("Action ou cible introuvable.");
            return;
        }

        AppliquerAction(data, activeSwale.swaleId);
    }

    /// <summary>
    /// Feedback joueur + quota d'actions. Si gamaTargetId est vide, aucun message "id:suffixe" n'est envoye a GAMA
    /// (utile quand l'action GAMA est appelee directement, comme pour les dechets).
    /// </summary>
    private void AppliquerAction(SwaleActionData data, string gamaTargetId)
    {
        // 1. Mise à jour de la barre de progression UI
        if (UIManager.Instance != null && data.scoreDelta != 0)
        {
            UIManager.Instance.AddScore(data.scoreDelta);
        }

        // 2. Affichage du retour textuel
        if (!string.IsNullOrEmpty(data.messageTexte))
        {
            SendingMessages.Show(data.messageTexte, data.messageDuration, data.messageColor);
        }

        // 3. Notification envoyée à GAMA
        //    - suffixe numerique (ex: "-15") : message "id:valeur", GAMA ajoute la valeur a la sante de la noue ;
        //    - suffixe texte (ex: "curage", "water_late_early") : c'est le nom d'une action du unity_linker GAMA,
        //      appelee directement avec l'id de la noue (avant, ces actions n'etaient jamais executees dans GAMA).
        if (!string.IsNullOrEmpty(gamaTargetId) && !string.IsNullOrEmpty(data.gamaCommandSuffix))
        {
            string suffixe = data.gamaCommandSuffix.Trim();
            if (EstUnNombre(suffixe))
            {
                SimulationManager.Instance.SendMessageToGama($"{gamaTargetId}:{suffixe}");
            }
            else
            {
                Dictionary<string, string> args = new Dictionary<string, string> { { "id", gamaTargetId } };
                ConnectionManager.Instance.SendExecutableAsk(suffixe, args);
                Debug.Log($"[Gameplay] Action GAMA '{suffixe}' envoyee (id={gamaTargetId})");
            }
        }

        // 4. Décrémentation du quota d'actions
        SimulationManagerInteraction.actionCount++;
        if (UIManager.Instance != null)
        {
            UIManager.Instance.UpdateActionCount(
                SimulationManagerInteraction.actionCount,
                SimulationManagerInteraction.actionLimit
            );
            UIManager.Instance.FermerMenuRadial();
        }
    }

    /// <summary>
    /// Ramassage d'un dechet. Deux cas :
    /// - dechet pose a la main dans Unity (enfant d'un WastePile) : le tas gere l'affichage,
    ///   et seul le premier ramassage informe GAMA et compte comme une action ;
    /// - ancien cas, dechet envoye par GAMA (tag trash / weeds) : on le cache et on informe GAMA.
    /// Dans les deux cas GAMA garde la logique via son action maintenance_remove
    /// (sante de la noue, niveau d'eau, message).
    /// </summary>
    public void NettoyerDechet(GameObject dechet)
    {
        if (dechet == null) return;

        WastePile tas = dechet.GetComponentInParent<WastePile>(true);
        string idPourGama;

        if (tas != null)
        {
            bool premierRamassage = tas.Ramasser(dechet);
            if (!premierRamassage) return; // nettoyage deja compte : ramassage gratuit, purement visuel
            idPourGama = tas.swaleId;
        }
        else
        {
            dechet.SetActive(false);
            idPourGama = dechet.name;
        }

        // GAMA : action dediee du unity_linker (le nettoyage n'y est applique qu'une fois)
        Dictionary<string, string> args = new Dictionary<string, string> { { "id", idPourGama } };
        ConnectionManager.Instance.SendExecutableAsk("maintenance_remove", args);
        Debug.Log($"[Gameplay] Dechet ramasse ({dechet.name}) : maintenance_remove envoye a GAMA (id={idPourGama})");

        // Unity : score, message et quota d'actions. Pas de message "id:suffixe" en plus,
        // maintenance_remove applique deja la sante de la noue cote GAMA.
        if (dataNettoyerDechets != null)
        {
            AppliquerAction(dataNettoyerDechets, null);
        }
        else
        {
            Debug.LogWarning("[Gameplay] dataNettoyerDechets non renseigne : seule l'action GAMA est appliquee.");
            SimulationManagerInteraction.actionCount++;
            if (UIManager.Instance != null)
                UIManager.Instance.UpdateActionCount(SimulationManagerInteraction.actionCount, SimulationManagerInteraction.actionLimit);
        }
    }

    // Vrai si le texte est un nombre ("5", "-15", "2.5" ou "2,5")
    private static bool EstUnNombre(string texte)
    {
        return float.TryParse(texte.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                              System.Globalization.CultureInfo.InvariantCulture, out _);
    }

    /// <summary>
    /// Scenario 1 : curage du filtre filterId (ex: "filter_media0"). Appelee par le bouton « Effectuer curage » du menu radial
    /// (MenuRadialManager.BoutonActionCurage), ou directement si les sediments n'ont pas de filtre associe.
    /// GAMA (action curage) remet les sediments a 0 si ce filtre etait colmate : le visuel disparait a la mise a jour suivante.
    /// </summary>
    public void CurerFiltre(string filterId)
    {
        if (string.IsNullOrEmpty(filterId))
        {
            Debug.LogWarning("[Gameplay] CurerFiltre : id du filtre vide, curage ignore.");
            return;
        }

        if (dataCurage != null)
        {
            AppliquerAction(dataCurage, filterId);
            return;
        }

        // Fallback direct vers GAMA si pas de ScriptableObject pour le curage
        Dictionary<string, string> args = new Dictionary<string, string> { { "id", filterId } };
        ConnectionManager.Instance.SendExecutableAsk("curage", args);
        SimulationManagerInteraction.actionCount++;
        if (UIManager.Instance != null)
        {
            UIManager.Instance.UpdateActionCount(SimulationManagerInteraction.actionCount, SimulationManagerInteraction.actionLimit);
            UIManager.Instance.FermerMenuRadial();
        }
    }

    public void SelectionnerNoue(SwaleController swale, string tagObjet, Transform positionObjet)
    {
        activeSwale = swale;
        Debug.Log($"[Gameplay] SelectionnerNoue : tag='{tagObjet}', scenario={SimulationManagerInteraction.scenario}, swale={(swale != null ? swale.swaleId : "NULL")}");

        int scenario = SimulationManagerInteraction.scenario;

        if (scenario == 1)
        {
            // Scénario 1 : même principe que le scénario 2, le clic ouvre le menu radial (bouton « Effectuer curage »,
            // MenuRadialManager.BoutonActionCurage -> CurerFiltre). Uniquement sur un média filtrant :
            // avant, un clic sur la zone (nbss_area) envoyait "curage" avec l'id de la zone,
            // GAMA ne trouvait aucun filtre et une action etait quand meme decomptee.
            string id = swale != null && swale.swaleId != null ? swale.swaleId.Trim() : null;
            if (tagObjet != "filter_media" || string.IsNullOrEmpty(id) || !id.ToLowerInvariant().StartsWith("filter_media"))
            {
                Debug.Log($"[Gameplay] Scenario 1 : '{tagObjet}' ({id ?? "sans id"}) n'est pas un média filtrant, pas de menu de curage.");
                if (UIManager.Instance != null) UIManager.Instance.FermerMenuRadial(); // le clic referme le menu ouvert
                return;
            }
        }

        if (scenario == 1 || scenario == 2)
        {
            // Ouverture du menu radial (scénario 1 : boutons SC1, scénario 2 : boutons SC2)
            if (UIManager.Instance == null)
            {
                Debug.LogError("[Gameplay] UIManager.Instance est null : impossible d'ouvrir le menu radial.");
                return;
            }
            UIManager.Instance.OuvrirMenuRadial(positionObjet, tagObjet, scenario);
        }
        else
        {
            Debug.Log("[Gameplay] Aucun menu prevu pour le scenario " + scenario);
        }
    }

}