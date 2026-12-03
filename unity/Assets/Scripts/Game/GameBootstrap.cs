using UnityEngine;

namespace MysteryGame
{
    /// <summary>
    /// Starts the game in ANY scene (even an empty one): if no GameController exists after the
    /// scene loads, one is created. Put a GameController in a scene yourself to tweak its settings.
    /// </summary>
    public static class GameBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (GameController.Instance != null) return;
            var go = new GameObject("Game");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<GameController>();
        }
    }
}
