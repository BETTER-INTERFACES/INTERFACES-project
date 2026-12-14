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
    public SwaleActionData dataCurage; // <-- Ajoute cette ligne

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
        if (!string.IsNullOrEmpty(gamaTargetId) && !string.IsNullOrEmpty(data.gamaCommandSuffix))
        {
            SimulationManager.Instance.SendMessageToGama($"{gamaTargetId}:{data.gamaCommandSuffix}");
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

    public void SelectionnerNoue(SwaleController swale, string tagObjet, Transform positionObjet)
    {
        activeSwale = swale;
        Debug.Log($"[Gameplay] SelectionnerNoue : tag='{tagObjet}', scenario={SimulationManagerInteraction.scenario}, swale={(swale != null ? swale.swaleId : "NULL")}");

        if (SimulationManagerInteraction.scenario == 1)
        {
            // Scénario 1 : action de curage directe sans menu radial
            if (dataCurage != null)
            {
                ExecuterAction(dataCurage);
            }
            else
            {
                // Fallback direct vers GAMA si pas de ScriptableObject pour le curage
                Dictionary<string, string> args = new Dictionary<string, string> { { "id", swale != null ? swale.swaleId : "" } };
                ConnectionManager.Instance.SendExecutableAsk("curage", args);
                SimulationManagerInteraction.actionCount++;
                UIManager.Instance.UpdateActionCount(SimulationManagerInteraction.actionCount, SimulationManagerInteraction.actionLimit);
            }
        }
        else if (SimulationManagerInteraction.scenario == 2)
        {
            // Scénario 2 : ouverture du menu radial
            if (UIManager.Instance == null)
            {
                Debug.LogError("[Gameplay] UIManager.Instance est null : impossible d'ouvrir le menu radial.");
                return;
            }
            UIManager.Instance.OuvrirMenuRadial(positionObjet, tagObjet, SimulationManagerInteraction.scenario);
        }
        else
        {
            Debug.Log("[Gameplay] Aucun menu prevu pour le scenario " + SimulationManagerInteraction.scenario);
        }
    }

}