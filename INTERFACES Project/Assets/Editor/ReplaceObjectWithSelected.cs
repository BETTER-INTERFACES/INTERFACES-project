// ReplaceObjectWithSelected.cs
// Remplace les objets sélectionnés dans la scène par un prefab.
// Menu : Tools > Replace Object With Selected
// A placer dans un dossier "Editor".

using UnityEditor;
using UnityEngine;

public class ReplaceObjectWithSelected : EditorWindow
{
    private GameObject prefab;
    private bool keepRotation = true;
    private bool keepScale = true;
    private bool keepName = false;

    [MenuItem("Tools/Replace Object With Selected")]
    public static void Open()
    {
        GetWindow<ReplaceObjectWithSelected>("Replace Objects");
    }

    private void OnSelectionChange()
    {
        Repaint();
    }

    private void OnGUI()
    {
        prefab = (GameObject)EditorGUILayout.ObjectField("Prefab", prefab, typeof(GameObject), false);

        keepRotation = EditorGUILayout.Toggle("Garder la rotation", keepRotation);
        keepScale = EditorGUILayout.Toggle("Garder l'échelle", keepScale);
        keepName = EditorGUILayout.Toggle("Garder le nom", keepName);

        EditorGUILayout.Space();

        int count = Selection.gameObjects.Length;
        using (new EditorGUI.DisabledScope(prefab == null || count == 0))
        {
            if (GUILayout.Button($"Remplacer ({count})", GUILayout.Height(30f)))
                Replace();
        }
    }

    private void Replace()
    {
        Undo.SetCurrentGroupName("Replace Object With Selected");
        int group = Undo.GetCurrentGroup();

        GameObject[] targets = Selection.gameObjects;
        GameObject[] created = new GameObject[targets.Length];

        for (int i = 0; i < targets.Length; i++)
        {
            GameObject original = targets[i];
            if (original == null || EditorUtility.IsPersistent(original)) continue;

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, original.scene);
            if (instance == null) instance = Instantiate(prefab);
            Undo.RegisterCreatedObjectUndo(instance, "Replace Object");

            Transform o = original.transform;
            Transform t = instance.transform;

            t.SetParent(o.parent, false);
            t.localPosition = o.localPosition;
            if (keepRotation) t.localRotation = o.localRotation;
            if (keepScale) t.localScale = o.localScale;
            t.SetSiblingIndex(o.GetSiblingIndex());
            instance.name = keepName ? original.name : prefab.name;

            created[i] = instance;
            Undo.DestroyObjectImmediate(original);
        }

        Undo.CollapseUndoOperations(group);
        Selection.objects = System.Array.FindAll(created, g => g != null);
    }
}
