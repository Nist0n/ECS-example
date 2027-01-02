using UnityEngine;

namespace Game.UI
{
    /// <summary>
    /// Quit handler for the Exit button of the menu scene. Attach to the button and bind
    /// <c>Button.OnClick</c> to <see cref="QuitGame"/>. In the Editor it stops Play Mode, in a
    /// build it closes the application.
    /// </summary>
    public class QuitGameButton : MonoBehaviour
    {
        /// <summary>Bind to Button.OnClick in the Inspector.</summary>
        public void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
