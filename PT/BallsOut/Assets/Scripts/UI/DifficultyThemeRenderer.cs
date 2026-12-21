using UnityEngine;

/// <summary>
/// Recolours the renderers under this object (e.g. the desk behind the board) on
/// Hard / Very Hard levels through a property block, so the shared material stays untouched.
/// Also tints the main camera's clear colour: on tall screens the camera is zoomed out to fit
/// the board's width, so the desk no longer reaches the top edge and the clear colour shows there.
/// </summary>
public sealed class DifficultyThemeRenderer : MonoBehaviour
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    [SerializeField] private Color hardColor = new Color(0.62f, 0.08f, 0.11f);
    [SerializeField] private Color veryHardColor = new Color(0.27f, 0.02f, 0.05f);

    [Header("Camera background (shows above the desk on tall screens)")]
    [SerializeField] private bool tintCameraBackground = true;
    [SerializeField] private Color hardBackgroundColor = new Color(0.47f, 0.06f, 0.085f);
    [SerializeField] private Color veryHardBackgroundColor = new Color(0.205f, 0.015f, 0.038f);

    // Captured once, so a runtime that is rebuilt while a themed colour is active
    // never mistakes the red clear colour for the normal one.
    private static bool hasNormalBackground;
    private static Color normalBackground;

    private Renderer[] renderers;
    private MaterialPropertyBlock block;

    private void Awake()
    {
        renderers = GetComponentsInChildren<Renderer>(true);
        block = new MaterialPropertyBlock();
    }

    private void OnEnable()
    {
        GameEvents.OnLevelLoaded += HandleLevelLoaded;

        if (LevelManager.Instance != null)
            Apply(LevelManager.Instance.CurrentDifficulty);
    }

    private void OnDisable()
    {
        GameEvents.OnLevelLoaded -= HandleLevelLoaded;
    }

    private void HandleLevelLoaded(int _)
    {
        Apply(LevelManager.Instance != null
            ? LevelManager.Instance.CurrentDifficulty
            : LevelDifficulty.Normal);
    }

    private void Apply(LevelDifficulty difficulty)
    {
        ApplyCameraBackground(difficulty);

        foreach (Renderer target in renderers)
        {
            if (target == null)
                continue;

            if (difficulty == LevelDifficulty.Normal)
            {
                // Clearing the block restores the material's own colour.
                target.SetPropertyBlock(null);
                continue;
            }

            target.GetPropertyBlock(block);
            block.SetColor(BaseColorId, difficulty == LevelDifficulty.Hard ? hardColor : veryHardColor);
            target.SetPropertyBlock(block);
        }
    }

    private void ApplyCameraBackground(LevelDifficulty difficulty)
    {
        if (!tintCameraBackground)
            return;

        Camera camera = Camera.main;
        if (camera == null)
            return;

        if (!hasNormalBackground)
        {
            normalBackground = camera.backgroundColor;
            hasNormalBackground = true;
        }

        camera.backgroundColor = difficulty == LevelDifficulty.Hard ? hardBackgroundColor
            : difficulty == LevelDifficulty.VeryHard ? veryHardBackgroundColor
            : normalBackground;
    }
}
