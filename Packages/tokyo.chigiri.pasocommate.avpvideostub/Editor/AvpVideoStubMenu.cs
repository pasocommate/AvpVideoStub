using UnityEditor;
using UnityEngine;

namespace AvpVideoStub
{
    internal static class AvpVideoStubMenu
    {
        private const string MenuPath = "_PasocomMate-Dev/AVPro Video Stub/Create EditorOnly Setup Object";
        private const string SetupPrefabPath = "Packages/tokyo.chigiri.vrchat.avpvideostub/Prefabs/AvpVideoStubSetup.prefab";

        [MenuItem(MenuPath, false, 1000)]
        private static void CreateEditorOnlySetupObject()
        {
            var setupPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SetupPrefabPath);
            GameObject root;

            if (setupPrefab != null)
            {
                root = (GameObject)PrefabUtility.InstantiatePrefab(setupPrefab);
                Undo.RegisterCreatedObjectUndo(root, "Create AVPro Video Stub Setup Object");
            }
            else
            {
                root = new GameObject("AvpVideoStubSetup");
                root.tag = "EditorOnly";
                Undo.RegisterCreatedObjectUndo(root, "Create AVPro Video Stub Setup Object");
                Undo.AddComponent<AvpVideoStubConfig>(root);
            }

            if (Selection.activeGameObject != null)
                GameObjectUtility.SetParentAndAlign(root, Selection.activeGameObject);

            Selection.activeGameObject = root;
            EditorGUIUtility.PingObject(root);
        }
    }
}
