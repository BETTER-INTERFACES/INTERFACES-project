using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Management;

/// <summary>
/// Fige la camera ET les manettes tant que le menu de debut (ou le panneau des
/// commandes) est ouvert, uniquement en mode XR Simulator (PC sans casque).
/// Avec un vrai casque, le script ne fait rien.
///
/// Fonctionnement : tant qu'un des panneaux surveilles est actif, le composant
/// du simulateur (XR Device Simulator ou XR Interaction Simulator) est desactive.
/// Les peripheriques simules gardent donc leur derniere pose : ni la tete ni les
/// manettes ne bougent. Des que le menu se ferme, le simulateur est reactive et
/// le controle normal revient, sans saut de camera.
///
/// La souris reste libre pendant le menu pour cliquer sur les boutons (UI en
/// Screen Space en mode simulateur).
///
/// A placer sur un objet toujours actif de la scene (par exemple le XR Origin).
/// </summary>
[DefaultExecutionOrder(1000)]
public class MenuCameraLock : MonoBehaviour
{
    public enum Mode { Auto, ForceLock, Disabled }

    [Header("Mode")]
    [Tooltip("Auto : actif uniquement si aucun casque XR n'est actif (XR Simulator).")]
    [SerializeField] private Mode mode = Mode.Auto;

    [Header("Panneaux qui bloquent la vue")]
    [Tooltip("Utilise automatiquement menuPanel et commandsPanel de l'UIRig actif.")]
    [SerializeField] private bool useUIRigPanels = true;
    [Tooltip("Panneaux supplementaires qui bloquent aussi la vue quand ils sont ouverts.")]
    [SerializeField] private GameObject[] extraPanels;

    [Header("Simulateur (optionnel)")]
    [Tooltip("Composants du simulateur a figer. Vide = recherche automatique de XRDeviceSimulator / XRInteractionSimulator.")]
    [SerializeField] private Behaviour[] simulatorComponents;

    [Header("Reglages")]
    [Tooltip("Nombre de frames laissees au simulateur pour placer la tete et les manettes avant le premier blocage.")]
    [SerializeField] private int warmupFrames = 5;
    [Tooltip("Libere et affiche le curseur pendant le menu pour pouvoir cliquer.")]
    [SerializeField] private bool freeCursorWhileLocked = true;

    private static readonly string[] SimulatorTypeNames = { "XRDeviceSimulator", "XRInteractionSimulator" };

    private bool active;
    private bool locked;
    private int startFrame;
    private readonly List<Behaviour> frozen = new List<Behaviour>();
    private CursorLockMode previousLockState;
    private bool previousCursorVisible;

    private void Start()
    {
        active = ShouldRun();
        startFrame = Time.frameCount;

        if (!active) return;

        if (simulatorComponents == null || simulatorComponents.Length == 0)
            simulatorComponents = FindSimulators();

        if (simulatorComponents.Length == 0)
            Debug.LogWarning("[MenuCameraLock] Aucun XR Device Simulator / XR Interaction Simulator trouve dans la scene.");
    }

    private bool ShouldRun()
    {
        switch (mode)
        {
            case Mode.ForceLock: return true;
            case Mode.Disabled: return false;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        // Build Quest / Android : jamais de simulateur
        return false;
#else
        XRGeneralSettings settings = XRGeneralSettings.Instance;
        bool headsetActive = settings != null && settings.Manager != null && settings.Manager.activeLoader != null;
        return !headsetActive;
#endif
    }

    private static Behaviour[] FindSimulators()
    {
        var result = new List<Behaviour>();
        Behaviour[] all = FindObjectsByType<Behaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (Behaviour b in all)
        {
            if (b == null) continue;
            string typeName = b.GetType().Name;
            foreach (string n in SimulatorTypeNames)
            {
                if (typeName == n) { result.Add(b); break; }
            }
        }
        return result.ToArray();
    }

    private void Update()
    {
        if (!active) return;

        // Laisse le simulateur placer la tete et les manettes au demarrage
        if (Time.frameCount - startFrame < warmupFrames) return;

        bool shouldLock = IsAnyPanelOpen();
        if (shouldLock && !locked) Lock();
        else if (!shouldLock && locked) Unlock();
    }

    private bool IsAnyPanelOpen()
    {
        if (useUIRigPanels)
        {
            UIRig rig = UIRig.Active;
            if (rig != null)
            {
                if (IsOpen(rig.menuPanel)) return true;
                if (IsOpen(rig.commandsPanel)) return true;
            }
        }

        if (extraPanels != null)
        {
            foreach (GameObject p in extraPanels)
                if (IsOpen(p)) return true;
        }

        return false;
    }

    private static bool IsOpen(GameObject go)
    {
        return go != null && go.activeInHierarchy;
    }

    private void Lock()
    {
        frozen.Clear();
        if (simulatorComponents != null)
        {
            foreach (Behaviour b in simulatorComponents)
            {
                if (b != null && b.enabled)
                {
                    b.enabled = false;
                    frozen.Add(b);
                }
            }
        }

        if (freeCursorWhileLocked)
        {
            previousLockState = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        locked = true;
        Debug.Log($"[MenuCameraLock] Menu ouvert : camera et manettes figees ({frozen.Count} simulateur(s)).");
    }

    private void Unlock()
    {
        foreach (Behaviour b in frozen)
            if (b != null) b.enabled = true;
        frozen.Clear();

        if (freeCursorWhileLocked)
        {
            Cursor.lockState = previousLockState;
            Cursor.visible = previousCursorVisible;
        }

        locked = false;
        Debug.Log("[MenuCameraLock] Menu ferme : controle rendu au simulateur.");
    }

    private void OnDisable()
    {
        if (locked) Unlock();
    }
}
