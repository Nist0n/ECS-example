using UnityEngine;
using UnityEngine.UI;

namespace Game.UI
{
    /// <summary>
    /// Runtime-built full-screen loading UI: dimmed background, title, stage label, percentage
    /// text and a progress bar. Created by <see cref="StartGameLoader"/> while the target scene
    /// loads; lives in the menu scene, so it is destroyed automatically when the game scene is
    /// activated. It covers the whole screen and blocks raycasts, so menu buttons behind it
    /// cannot be clicked again during loading.
    /// </summary>
    public sealed class LoadingScreen : MonoBehaviour
    {
        const int SortingOrder = 1000;

        Text m_StageText;
        Text m_PercentText;
        Slider m_ProgressBar;

        /// <summary>Builds the loading canvas as a standalone root object in the active scene.</summary>
        public static LoadingScreen Create()
        {
            var root = new GameObject("LoadingCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            UnityEngine.Object.DontDestroyOnLoad(root);
            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;

            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            LoadingScreen screen = root.AddComponent<LoadingScreen>();

            GameObject background = CreateImageObject(
                "Background", root.transform, new Color(0.05f, 0.06f, 0.08f, 1f), raycastTarget: true);
            Stretch(background.GetComponent<RectTransform>());

            CreateText(root.transform, "Title", "Loading...", 44, FontStyle.Bold,
                new Vector2(0f, 120f), new Vector2(900f, 70f));

            screen.m_StageText = CreateText(root.transform, "Stage", "Preparing...", 24, FontStyle.Normal,
                new Vector2(0f, -150f), new Vector2(900f, 40f));

            screen.m_PercentText = CreateText(root.transform, "Percent", "0%", 28, FontStyle.Bold,
                new Vector2(0f, 20f), new Vector2(400f, 40f));

            screen.m_ProgressBar = CreateProgressBar(root.transform);

            screen.SetProgress(0f);
            return screen;
        }

        /// <summary>Sets the progress bar and percentage text (0..1).</summary>
        public void SetProgress(float normalizedProgress)
        {
            float value = Mathf.Clamp01(normalizedProgress);
            if (m_ProgressBar != null)
                m_ProgressBar.value = value;
            if (m_PercentText != null)
                m_PercentText.text = Mathf.RoundToInt(value * 100f) + "%";
        }

        /// <summary>Sets the stage label shown below the progress bar.</summary>
        public void SetStage(string stage)
        {
            if (m_StageText != null)
                m_StageText.text = stage;
        }

        static Slider CreateProgressBar(Transform parent)
        {
            var bar = new GameObject("ProgressBar", typeof(RectTransform), typeof(Slider));
            bar.transform.SetParent(parent, false);
            RectTransform barRect = bar.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0.5f, 0.5f);
            barRect.anchorMax = new Vector2(0.5f, 0.5f);
            barRect.sizeDelta = new Vector2(520f, 26f);
            barRect.anchoredPosition = new Vector2(0f, -60f);

            GameObject background = CreateImageObject(
                "Background", bar.transform, new Color(0.15f, 0.16f, 0.19f, 1f), raycastTarget: false);
            Stretch(background.GetComponent<RectTransform>());

            GameObject fill = CreateImageObject(
                "Fill", bar.transform, new Color(0.25f, 0.65f, 1f, 1f), raycastTarget: false);
            RectTransform fillRect = fill.GetComponent<RectTransform>();
            fillRect.anchorMin = new Vector2(0f, 0f);
            fillRect.anchorMax = new Vector2(1f, 1f);
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;

            Slider slider = bar.GetComponent<Slider>();
            slider.transition = Selectable.Transition.None;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.wholeNumbers = false;
            slider.interactable = false;
            slider.targetGraphic = background.GetComponent<Image>();
            slider.fillRect = fillRect;
            slider.value = 0f;
            return slider;
        }

        static GameObject CreateImageObject(string name, Transform parent, Color color, bool raycastTarget)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = raycastTarget;
            return go;
        }

        static Text CreateText(Transform parent, string name, string content, int fontSize, FontStyle style,
            Vector2 anchoredPosition, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            rect.anchoredPosition = anchoredPosition;

            Text text = go.GetComponent<Text>();
            text.text = content;
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = fontSize;
            text.fontStyle = style;
            text.color = Color.white;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
