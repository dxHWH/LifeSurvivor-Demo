using System;
using GamePlayArchitecture;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LifeSurvivor.Editor
{
    /// <summary>Connects the existing scene without replacing the player's authored components.</summary>
    public static class PlayerMovementSetup
    {
        private const string ScenePath = "Assets/Scenes/Survival.unity";

        [MenuItem("LifeSurvivor/Setup Player Movement")]
        public static void SetupPlayerMovement()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Exit Play Mode before setting up player movement.");
            }

            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                throw new InvalidOperationException("Open Assets/Scenes/Survival.unity before running this command.");
            }

            APawn pawn = FindUnique<APawn>(scene);
            AUnityController controller = FindUnique<AUnityController>(scene);
            AGameModeBase existingMode = FindUnique<AGameModeBase>(scene);
            if (pawn == null || pawn.GetComponent<Rigidbody2DPawnMovement>() == null)
            {
                throw new InvalidOperationException("The scene needs one Player with APawn and Rigidbody2DPawnMovement.");
            }

            if (existingMode != null && !(existingMode is ATopDownGameMode))
            {
                throw new InvalidOperationException("The scene already has a different GameMode. Keep one GameMode per scene.");
            }

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Set up LifeSurvivor player movement");

            if (controller == null)
            {
                var controllerObject = new GameObject("PlayerController");
                SceneManager.MoveGameObjectToScene(controllerObject, scene);
                Undo.RegisterCreatedObjectUndo(controllerObject, "Create PlayerController");
                controller = Undo.AddComponent<AUnityController>(controllerObject);
            }

            Undo.RecordObject(controller, "Set XY input plane");
            controller.InputPlane = MovementInputPlane.XY;
            EditorUtility.SetDirty(controller);

            var mode = existingMode as ATopDownGameMode;
            if (mode == null)
            {
                var modeObject = new GameObject("GameMode");
                SceneManager.MoveGameObjectToScene(modeObject, scene);
                Undo.RegisterCreatedObjectUndo(modeObject, "Create GameMode");
                mode = Undo.AddComponent<ATopDownGameMode>(modeObject);
            }

            var serializedMode = new SerializedObject(mode);
            serializedMode.FindProperty("playerPawn").objectReferenceValue = pawn;
            serializedMode.FindProperty("playerController").objectReferenceValue = controller;
            serializedMode.ApplyModifiedProperties();

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
            {
                throw new InvalidOperationException("Could not save Survival.unity.");
            }

            Selection.activeGameObject = mode.gameObject;
            Debug.Log("[LifeSurvivor] Player movement is configured. Enter Play Mode, focus Game, and use WASD.", mode);
        }

        private static T FindUnique<T>(Scene scene) where T : Component
        {
            T result = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (T candidate in root.GetComponentsInChildren<T>(true))
                {
                    if (result != null)
                    {
                        throw new InvalidOperationException("Expected at most one " + typeof(T).Name + " in Survival.unity.");
                    }

                    result = candidate;
                }
            }
            return result;
        }
    }
}
