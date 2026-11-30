using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// USE 界面的按钮与模式状态机，和 EditManager 同一个套路：
/// 只管"现在是什么模式"，具体行为都在 UseMap 里。
/// </summary>
public class UseManager : MonoBehaviour
{
    [Header("引用")]
    [SerializeField] private UseMap useMap;
    [SerializeField] private ActiveMode activeMode;

    [Header("按钮")]
    [SerializeField] private Button quitButton;
    [SerializeField] private Button saveButton;
    [SerializeField] private Button startButton;
    [SerializeField] private Button goalButton;

    [Header("ACTIVE 进出")]
    [SerializeField] private Button activeEnterButton;
    [SerializeField] private Button activeExitButton;

    [Header("模式按钮配色")]
    [Tooltip("留空会自动取按钮自身的 targetGraphic")]
    [SerializeField] private Graphic startButtonGraphic;
    [SerializeField] private Graphic goalButtonGraphic;
    [SerializeField] private Color activeColor = new Color(0.25f, 0.9f, 0.35f, 1f);
    [SerializeField] private Color idleColor = Color.white;

    private const string MenuSceneName = "Menu";

    public UseMode CurrentMode { get; private set; }

    private void Awake()
    {
        if (useMap == null) useMap = FindObjectOfType<UseMap>();
        if (activeMode == null) activeMode = FindObjectOfType<ActiveMode>();
        if (startButtonGraphic == null && startButton != null) startButtonGraphic = startButton.targetGraphic;
        if (goalButtonGraphic == null && goalButton != null) goalButtonGraphic = goalButton.targetGraphic;

        if (quitButton != null) quitButton.onClick.AddListener(QuitToMenu);
        if (saveButton != null)
        {
            if (useMap != null) saveButton.onClick.AddListener(useMap.Save);
            else Debug.LogWarning("[UseManager] 场景里没有 UseMap，Save 按钮未绑定");
        }
        if (startButton != null) startButton.onClick.AddListener(ToggleStartMode);
        if (goalButton != null) goalButton.onClick.AddListener(ToggleGoalMode);
        if (activeEnterButton != null) activeEnterButton.onClick.AddListener(EnterActive);
        if (activeExitButton != null) activeExitButton.onClick.AddListener(ExitActive);

        CurrentMode = UseMode.None;
        RefreshModeVisual();
    }

    // ---------------- ACTIVE 子模式 ----------------

    public void EnterActive()
    {
        if (activeMode == null)
        {
            Debug.LogWarning("[UseManager] 场景里没有 ActiveMode");
            return;
        }

        SetMode(UseMode.None);   // 进入 ACTIVE 前先退出标点模式，避免误点穿到地图
        activeMode.Enter();
    }

    public void ExitActive()
    {
        if (activeMode != null) activeMode.Exit();
    }

    public void ToggleStartMode() { ToggleMode(UseMode.SetStart); }
    public void ToggleGoalMode() { ToggleMode(UseMode.SetGoal); }

    /// <summary>再按一次同一个按钮退出；按另一个按钮则直接切过去。</summary>
    public void ToggleMode(UseMode target)
    {
        SetMode(CurrentMode == target ? UseMode.None : target);
    }

    public void SetMode(UseMode target)
    {
        CurrentMode = target;
        if (useMap != null) useMap.SetMode(target);
        RefreshModeVisual();
    }

    private void RefreshModeVisual()
    {
        if (startButtonGraphic != null) startButtonGraphic.color = CurrentMode == UseMode.SetStart ? activeColor : idleColor;
        if (goalButtonGraphic != null) goalButtonGraphic.color = CurrentMode == UseMode.SetGoal ? activeColor : idleColor;
    }

    private void QuitToMenu()
    {
        // 按约定：不自动保存，未保存的改动由 UseMap 在退出时警告
        if (activeMode != null && activeMode.IsActive) activeMode.Exit();
        SceneManager.LoadScene(MenuSceneName);
    }
}
