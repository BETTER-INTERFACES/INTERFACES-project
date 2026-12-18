using UnityEngine;
using System.Collections.Generic;

public class InterfaceButton : MonoBehaviour
{
    // UI du mode actif (simulateur ou casque)
    private UIRig ui => UIRig.Active;

    void Start()
    {
        if (ui != null && ui.menuPanel != null)
        {
            SetActive(ui.displayCanvas, false);
            SetActive(ui.menuPanel, true);
            SetActive(ui.commandsPanel, false);
        }
    }

    public void LaunchSc1()
    {
        SetActive(ui.menuPanel, false);

        Debug.Log("Le scénario 1 commence !");

        SendScenarioMessage("scenario1");

        SetActive(ui.displayCanvas, true);
    }

    public void LaunchSc2()
    {
        SetActive(ui.menuPanel, false);

        Debug.Log("Le scénario 2 commence !");

        SendScenarioMessage("scenario2");

        SetActive(ui.displayCanvas, true);
    }

    public void LaunchSc0()
    {
        SetActive(ui.menuPanel, false);

        Debug.Log("Le scénario 0 commence");

        SendScenarioMessage("scenario0");

        SetActive(ui.displayCanvas, true);
    }

    /// <summary>
    /// Passe a la phase suivante. Le bouton Skip du HUD est desormais gere par SkipButtonController
    /// (apparition apres un delai, clic en VR). Cette methode reste disponible pour les autres boutons
    /// ou raccourcis et utilise la meme sequence : score courant (format invariant) puis "skip".
    /// </summary>
    public void SkipPhase()
    {
        Debug.Log("Skip to next phase");
        SkipButtonController.EnvoyerSkip();
    }

    public void SeeCommands()
    {
        Debug.Log("Commands menu");

        SetActive(ui.menuPanel, false);
        SetActive(ui.commandsPanel, true);
    }

    public void OK()
    {
        Debug.Log("OK");

        SetActive(ui.menuPanel, true);
        SetActive(ui.commandsPanel, false);
    }

    private void SendScenarioMessage(string mes)
    {
        if (ConnectionManager.Instance == null)
        {
            Debug.LogError("[InterfaceButton] ConnectionManager.Instance est null, message non envoyé : " + mes);
            return;
        }

        string id = ConnectionManager.Instance.GetConnectionId();

        if (string.IsNullOrEmpty(id))
        {
            Debug.LogWarning("[InterfaceButton] Connection id vide ou null, GAMA ne saura pas à quel joueur associer le message : " + mes);
        }

        Dictionary<string, string> args = new Dictionary<string, string> {
            {"id", id },
            {"mes", mes }};

        Debug.Log("[InterfaceButton] Envoi de receive_message avec id='" + id + "' et mes='" + mes + "'");

        ConnectionManager.Instance.SendExecutableAsk("receive_message", args);
    }

    private static void SetActive(GameObject go, bool active)
    {
        if (go != null) go.SetActive(active);
    }
}
