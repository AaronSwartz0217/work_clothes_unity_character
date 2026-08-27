using System;
using UnityEngine;

[RequireComponent(typeof(SimpleWASDController))]
public sealed class SimpleActionAnimator : MonoBehaviour
{
    [Header("Retargeted action clips")]
    [SerializeField] private AnimationClip jAction;
    [SerializeField] private AnimationClip kAction;
    [SerializeField] private float promptDuration = 2f;

    private static readonly int JActionId = Animator.StringToHash("JAction");
    private static readonly int KActionId = Animator.StringToHash("KAction");
    private Animator animator;
    private string promptText;
    private float promptUntil;
    private GUIStyle promptStyle;
    private Texture2D promptBackground;

    public event Action<int> ActionTriggered;
    public Animator Animator => animator;
    public AnimationClip JAction => jAction;
    public AnimationClip KAction => kAction;

    private void Awake()
    {
        animator = GetComponentInChildren<Animator>();
        if (animator != null &&
            (animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman))
        {
            Debug.LogError("角色 Animator 没有有效的 Humanoid Avatar，动画将显示为 T Pose。", animator);
        }
        ApplyOverrides();
    }

    private void Update()
    {
        if (animator == null)
            return;

        if (Input.GetKeyDown(KeyCode.J))
            TriggerJ();

        if (Input.GetKeyDown(KeyCode.K))
            TriggerK();
    }

    public void TriggerJ()
    {
        ShowPrompt("J：动作 J");
        if (jAction != null)
        {
            animator.SetTrigger(JActionId);
            ActionTriggered?.Invoke(0);
        }
        else
            Debug.LogWarning("J Action 尚未指定动画。", this);
    }

    public void TriggerK()
    {
        ShowPrompt("K：动作 K");
        if (kAction != null)
        {
            animator.SetTrigger(KActionId);
            ActionTriggered?.Invoke(1);
        }
        else
            Debug.LogWarning("K Action 尚未指定动画。", this);
    }

    private void ShowPrompt(string text)
    {
        promptText = text;
        promptUntil = Time.unscaledTime + promptDuration;
    }

    private void OnGUI()
    {
        if (string.IsNullOrEmpty(promptText) ||
            Time.unscaledTime > promptUntil)
            return;

        if (promptStyle == null)
        {
            promptBackground = new Texture2D(1, 1);
            promptBackground.SetPixel(
                0,
                0,
                new Color(0.04f, 0.04f, 0.04f, 0.88f));
            promptBackground.Apply();
            promptStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 34,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(22, 22, 8, 8),
                normal =
                {
                    textColor = new Color(1f, 0.9f, 0.15f),
                    background = promptBackground
                }
            };
        }
        GUI.Box(new Rect(24f, 24f, 300f, 68f), promptText, promptStyle);
    }

    private void OnDestroy()
    {
        if (promptBackground != null)
            Destroy(promptBackground);
    }

    private void ApplyOverrides()
    {
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        var overrideController = new AnimatorOverrideController(
            animator.runtimeAnimatorController);
        if (jAction != null)
            overrideController["J_Action_Placeholder"] = jAction;
        if (kAction != null)
            overrideController["K_Action_Placeholder"] = kAction;
        animator.runtimeAnimatorController = overrideController;
    }
}
